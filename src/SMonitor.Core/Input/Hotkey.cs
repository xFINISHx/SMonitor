using SMonitor.Core.Native;

namespace SMonitor.Core.Input;

/// <summary>A keyboard shortcut like "Ctrl+Alt+Right". Parsed from / formatted to a stable string.</summary>
public readonly record struct Hotkey(uint Modifiers, uint VirtualKey)
{
    private static readonly Dictionary<string, uint> NameToVk = BuildNames();
    private static readonly Dictionary<uint, string> VkToName = NameToVk
        .GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.First().Key);

    public bool IsEmpty => VirtualKey == 0;

    private static Dictionary<string, uint> BuildNames()
    {
        var d = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            ["Backspace"] = 0x08, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Pause"] = 0x13, ["Esc"] = 0x1B, ["Escape"] = 0x1B,
            ["Space"] = 0x20, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["PrintScreen"] = 0x2C,
            ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["`"] = 0xC0, ["-"] = 0xBD, ["="] = 0xBB, ["["] = 0xDB,
            ["]"] = 0xDD, ["\\"] = 0xDC, [";"] = 0xBA, ["'"] = 0xDE, [","] = 0xBC, ["."] = 0xBE, ["/"] = 0xBF,
            ["ScrollLock"] = 0x91,
        };
        for (char c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c;
        for (char c = '0'; c <= '9'; c++) d[c.ToString()] = c;
        for (int i = 1; i <= 24; i++) d["F" + i] = (uint)(0x6F + i);
        for (int i = 0; i <= 9; i++) d["Num" + i] = (uint)(0x60 + i);
        return d;
    }

    public static string KeyName(uint vk) => VkToName.TryGetValue(vk, out var n) ? n : "";

    public static bool IsModifierVk(uint vk) =>
        vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        uint mods = 0, vk = 0;
        // "+" itself can never be a key name in our table, so a simple split is safe.
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= Win32.MOD_CONTROL; break;
                case "alt": mods |= Win32.MOD_ALT; break;
                case "shift": mods |= Win32.MOD_SHIFT; break;
                case "win": case "windows": mods |= Win32.MOD_WIN; break;
                default:
                    if (vk != 0 || !NameToVk.TryGetValue(raw, out vk)) return false;
                    break;
            }
        }
        if (vk == 0) return false;
        hotkey = new Hotkey(mods, vk);
        return true;
    }

    public static Hotkey Parse(string? text) => TryParse(text, out var h) ? h : default;

    public static string Format(uint modifiers, uint vk)
    {
        var parts = new List<string>();
        if ((modifiers & Win32.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & Win32.MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & Win32.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & Win32.MOD_WIN) != 0) parts.Add("Win");
        var n = KeyName(vk);
        if (n.Length > 0) parts.Add(n);
        return string.Join("+", parts);
    }

    public override string ToString() => Format(Modifiers, VirtualKey);

    /// <summary>Parses only a modifier combination such as "Ctrl+Alt".</summary>
    public static uint ParseModifiers(string? text)
    {
        uint mods = 0;
        foreach (var raw in (text ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            mods |= raw.ToLowerInvariant() switch
            {
                "ctrl" or "control" => Win32.MOD_CONTROL,
                "alt" => Win32.MOD_ALT,
                "shift" => Win32.MOD_SHIFT,
                "win" or "windows" => Win32.MOD_WIN,
                _ => 0u,
            };
        return mods;
    }
}
