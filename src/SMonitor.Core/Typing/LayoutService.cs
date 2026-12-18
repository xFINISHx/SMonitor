using System.Text;
using SMonitor.Core.Native;

namespace SMonitor.Core.Typing;

/// <summary>A physical key press captured while typing, independent of the active layout.</summary>
public sealed record TypedKey(uint Scan, uint Vk, bool Shift, bool Caps, string Lang, string? Literal = null);

public interface ILayoutProvider
{
    /// <summary>Languages that are enabled in settings AND have an installed keyboard layout.</summary>
    IReadOnlyList<string> EnabledLangs { get; }
    /// <summary>Character produced by the key in the given language layout, or null (dead key / no char).</summary>
    string? Translate(TypedKey key, string lang);
}

/// <summary>Maps installed Windows keyboard layouts to language codes ("ru", "en") and translates physical keys.</summary>
public sealed class LayoutService : ILayoutProvider
{
    private readonly Func<IEnumerable<string>> _enabled;
    private Dictionary<string, IntPtr> _layouts = new();
    private long _refreshedAt;

    public LayoutService(Func<IEnumerable<string>> enabledLangs) => _enabled = enabledLangs;

    public static string? LangOf(IntPtr hkl) => (hkl.ToInt64() & 0x3FF) switch
    {
        0x09 => "en",
        0x19 => "ru",
        _ => null,
    };

    public IReadOnlyDictionary<string, IntPtr> Installed { get { Refresh(); return _layouts; } }

    public IReadOnlyList<string> EnabledLangs
    {
        get
        {
            Refresh();
            return _enabled().Where(l => _layouts.ContainsKey(l)).ToList();
        }
    }

    public IntPtr? HklFor(string lang) { Refresh(); return _layouts.TryGetValue(lang, out var h) ? h : null; }

    private void Refresh(bool force = false)
    {
        long now = Environment.TickCount64;
        if (!force && now - _refreshedAt < 3000 && _layouts.Count > 0) return;
        _refreshedAt = now;
        int n = Win32.GetKeyboardLayoutList(0, null);
        if (n <= 0) return;
        var arr = new IntPtr[n];
        Win32.GetKeyboardLayoutList(n, arr);
        var map = new Dictionary<string, IntPtr>();
        foreach (var h in arr)
        {
            var lang = LangOf(h);
            if (lang == null) continue;
            // prefer the standard US layout for English, otherwise first one wins
            if (!map.ContainsKey(lang) || (lang == "en" && (h.ToInt64() & 0xFFFF) == 0x0409)) map[lang] = h;
        }
        _layouts = map;
    }

    public string? Translate(TypedKey key, string lang)
    {
        if (key.Literal != null) return key.Literal;
        var hkl = HklFor(lang);
        return hkl == null ? null : TranslateScan(key.Scan, key.Shift, key.Caps, hkl.Value);
    }

    /// <summary>Layout-independent translation of a scan code via ToUnicodeEx (does not disturb dead-key state).</summary>
    public static string? TranslateScan(uint scan, bool shift, bool caps, IntPtr hkl)
    {
        uint vk = Win32.MapVirtualKeyEx(scan, 3 /*MAPVK_VSC_TO_VK_EX*/, hkl);
        if (vk == 0) return null;
        var state = new byte[256];
        if (shift) { state[Win32.VK_SHIFT] = 0x80; state[Win32.VK_LSHIFT] = 0x80; }
        if (caps) state[Win32.VK_CAPITAL] = 0x01;
        var sb = new StringBuilder(8);
        int r = Win32.ToUnicodeEx(vk, scan, state, sb, sb.Capacity, 0x4 /*do not change keyboard state*/, hkl);
        if (r != 1) return null;
        char c = sb[0];
        return char.IsControl(c) ? null : c.ToString();
    }

    /// <summary>Scan codes of the printable "typewriter" block (digits row .. bottom letter row + ISO key).</summary>
    public static bool IsPrintableScan(uint scan) =>
        (scan >= 0x02 && scan <= 0x0D) || (scan >= 0x10 && scan <= 0x1B) ||
        (scan >= 0x1E && scan <= 0x29) || (scan >= 0x2B && scan <= 0x35) || scan == 0x56;

    // ---- string level conversion (used for search queries and manual conversion) ----

    private readonly Dictionary<string, Dictionary<char, (uint scan, bool shift)>> _charMaps = new();

    private Dictionary<char, (uint scan, bool shift)> CharMap(string lang)
    {
        lock (_charMaps)
        {
            if (_charMaps.TryGetValue(lang, out var m)) return m;
            m = new();
            var hkl = HklFor(lang);
            if (hkl != null)
                foreach (uint scan in Enumerable.Range(0, 0x57).Select(i => (uint)i).Where(IsPrintableScan))
                    foreach (bool shift in new[] { false, true })
                    {
                        var s = TranslateScan(scan, shift, false, hkl.Value);
                        if (s is { Length: 1 } && !m.ContainsKey(s[0])) m[s[0]] = (scan, shift);
                    }
            return _charMaps[lang] = m;
        }
    }

    /// <summary>Re-types <paramref name="text"/> as if the same physical keys were pressed in <paramref name="toLang"/> layout.</summary>
    public string ConvertText(string text, string fromLang, string toLang)
    {
        var from = CharMap(fromLang);
        var to = HklFor(toLang);
        if (to == null) return text;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (from.TryGetValue(c, out var k) && TranslateScan(k.scan, k.shift, false, to.Value) is { } t) sb.Append(t);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public void InvalidateCache()
    {
        lock (_charMaps) _charMaps.Clear();
        Refresh(true);
    }
}
