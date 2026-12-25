using System.Collections.Concurrent;
using SMonitor.Core.Input;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.Core.Typing;

/// <summary>
/// Connects the keyboard hook to <see cref="TypingEngine"/>: key events are captured cheaply on the hook thread,
/// analysed on a worker thread, and corrections are applied with SendInput.
/// </summary>
public sealed class TypingService : IDisposable
{
    private abstract record Rec;
    private sealed record KeyRec(uint Vk, uint Scan, bool Shift, bool Caps, bool Combo, IntPtr Hkl, IntPtr Fg) : Rec;
    private sealed record ResetRec : Rec;
    private sealed record UndoRec : Rec;
    private sealed record WordRec : Rec;
    private sealed record LineRec : Rec;
    private sealed record AcceptHintRec : Rec;

    private readonly TypingSettings _s;
    private readonly LayoutService _layouts;
    private readonly SoundService _sound;
    private readonly TypingEngine _engine;
    private readonly BlockingCollection<Rec> _queue = new(2000);
    private readonly Thread _worker;

    private volatile bool _undoArmed;
    private volatile string? _activeHintSuffix;
    private volatile string? _activeHintLang;
    private bool _swallowBackspaceUp;
    private bool _swallowTabUp;
    private bool _caps;
    private Hotkey _wordKey, _lineKey;
    private bool _swallowWordUp, _swallowLineUp;
    private IntPtr _lastFg;
    private bool _lastFgExcluded;
    private string _excludedSource = "\0";
    private HashSet<string> _excluded = new(StringComparer.OrdinalIgnoreCase);

    public bool Suspended { get; set; }
    public int LayoutFixes { get; private set; }
    public int TypoFixes { get; private set; }
    public int RuleFixes { get; private set; }
    /// <summary>Returns true if the focused control is a password box. Provided by the UI layer (UI Automation).</summary>
    public Func<bool>? IsPasswordFocused { get; set; }
    public event Action<Correction>? Corrected;
    public event Action<string>? WordIgnored;
    /// <summary>Raised when cursor autocomplete hint changes: (prefix, completionSuffix) or (null, null) to hide.</summary>
    public event Action<string?, string?>? HintChanged;

    public TypingService(TypingSettings settings, LayoutService layouts, ISpellChecker spell, SoundService sound)
    {
        _s = settings; _layouts = layouts; _sound = sound;
        _engine = new TypingEngine(layouts, spell, settings);
        _engine.IgnoreRequested += w => WordIgnored?.Invoke(w);
        _caps = (Win32.GetKeyState(Win32.VK_CAPITAL) & 1) != 0;
        UpdateHotkeys();
        _worker = new Thread(Work) { IsBackground = true, Name = "SMonitor.Typing" };
        _worker.Start();
    }

    public TypingEngine Engine => _engine;

    public void UpdateHotkeys()
    {
        _wordKey = Hotkey.Parse(_s.ConvertWordHotkey);
        _lineKey = Hotkey.Parse(_s.ConvertLineHotkey);
    }

    // ------------------------------------------------------------------ hook thread (must be fast)

    public bool OnKey(KeyEvent e)
    {
        if (e.OwnInjected) return false;

        if (e.Vk == Win32.VK_BACK && !e.Down && _swallowBackspaceUp) { _swallowBackspaceUp = false; return true; }
        if (e.Vk == Win32.VK_TAB && !e.Down && _swallowTabUp) { _swallowTabUp = false; return true; }
        if (!e.Down)
        {
            if (_swallowWordUp && _wordKey.VirtualKey == e.Vk) { _swallowWordUp = false; return true; }
            if (_swallowLineUp && _lineKey.VirtualKey == e.Vk) { _swallowLineUp = false; return true; }
            return false;
        }
        if (e.Injected) return false; // other tools' synthetic input is not "typing"
        if (!_s.Enabled || Suspended) return false;

        if (e.Vk == Win32.VK_CAPITAL) { _caps = !_caps; return false; }
        if (Hotkey.IsModifierVk(e.Vk)) return false;

        bool shift = InputSender.IsDown(Win32.VK_SHIFT);
        bool ctrl = InputSender.IsDown(Win32.VK_CONTROL), alt = InputSender.IsDown(Win32.VK_MENU),
             win = InputSender.IsDown(Win32.VK_LWIN) || InputSender.IsDown(Win32.VK_RWIN);

        // user-configured manual conversion hotkeys
        uint mods = (ctrl ? Win32.MOD_CONTROL : 0) | (alt ? Win32.MOD_ALT : 0) | (shift ? Win32.MOD_SHIFT : 0) | (win ? Win32.MOD_WIN : 0);
        if (!_wordKey.IsEmpty && _wordKey.VirtualKey == e.Vk && _wordKey.Modifiers == mods)
        { _swallowWordUp = true; Enqueue(new WordRec()); return true; }
        if (!_lineKey.IsEmpty && _lineKey.VirtualKey == e.Vk && _lineKey.Modifiers == mods)
        { _swallowLineUp = true; Enqueue(new LineRec()); return true; }

        if (e.Vk == Win32.VK_TAB && !ctrl && !alt && !shift && !win && _activeHintSuffix != null && _s.CursorHints)
        {
            _swallowTabUp = true;
            Enqueue(new AcceptHintRec());
            return true;
        }
        if (e.Vk == Win32.VK_ESCAPE && _activeHintSuffix != null)
        {
            ClearHint();
            return false;
        }

        if (e.Vk == Win32.VK_BACK && !ctrl && !alt && !win && _undoArmed && _s.UndoWithBackspace)
        {
            _undoArmed = false;
            _swallowBackspaceUp = true;
            Enqueue(new UndoRec());
            return true;
        }
        _undoArmed = false;

        Enqueue(new KeyRec(e.Vk, e.Scan, shift, _caps, ctrl || alt || win, e.Hkl, Win32.GetForegroundWindow()));
        return false;
    }

    public void OnMouse() { _undoArmed = false; ClearHint(); Enqueue(new ResetRec()); }

    private void ClearHint()
    {
        if (_activeHintSuffix != null)
        {
            _activeHintSuffix = null;
            _activeHintLang = null;
            HintChanged?.Invoke(null, null);
        }
    }

    private void Enqueue(Rec r) { try { _queue.TryAdd(r); } catch (InvalidOperationException) { } }

    // ------------------------------------------------------------------ worker

    private void Work()
    {
        try
        {
            foreach (var rec in _queue.GetConsumingEnumerable())
            {
                try { Process(rec); }
                catch { _engine.Reset(); }
                _undoArmed = _engine.CanUndo;
            }
        }
        catch (InvalidOperationException) { }
    }

    private bool IsExcludedApp(IntPtr fg)
    {
        if (fg == _lastFg && _excludedSource == _s.ExcludedApps) return _lastFgExcluded;
        if (_excludedSource != _s.ExcludedApps)
        {
            _excludedSource = _s.ExcludedApps;
            _excluded = new HashSet<string>(
                (_s.ExcludedApps ?? "").Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.OrdinalIgnoreCase);
        }
        Win32.GetWindowThreadProcessId(fg, out var pid);
        bool ex = pid == (uint)Environment.ProcessId || _excluded.Contains(Win32.GetProcessNameFromPid(pid));
        _lastFg = fg; _lastFgExcluded = ex;
        return ex;
    }

    private static bool IsFullscreen(IntPtr fg)
    {
        if (fg == IntPtr.Zero || !Win32.GetWindowRect(fg, out var r)) return false;
        var cls = Win32.GetWindowClass(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        var mon = Win32.MonitorFromWindow(fg, Win32.MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        if (!Win32.GetMonitorInfo(mon, ref mi)) return false;
        bool covers = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        return covers && (Win32.GetWindowLong(fg, Win32.GWL_STYLE) & Win32.WS_CAPTION) != Win32.WS_CAPTION;
    }

    private bool Allowed(IntPtr fg)
    {
        if (fg == IntPtr.Zero) return false;
        if (IsExcludedApp(fg)) return false;
        if (_s.DisableInFullscreen && IsFullscreen(fg)) return false;
        return true;
    }

    private void Process(Rec rec)
    {
        switch (rec)
        {
            case ResetRec: ClearHint(); _engine.Reset(); break;
            case AcceptHintRec:
            {
                var suffix = _activeHintSuffix;
                var lang = _activeHintLang;
                ClearHint();
                if (!string.IsNullOrEmpty(suffix) && !string.IsNullOrEmpty(lang)
                    && Allowed(Win32.GetForegroundWindow())
                    && IsPasswordFocused?.Invoke() != true)
                {
                    InputSender.Replace(0, suffix);
                    _engine.AppendLiteral(suffix, lang);
                    if (_s.Sound) _sound.Play(_s.SoundStyle, _s.SoundVolume);
                }
                break;
            }
            case UndoRec:
            {
                var c = _engine.Undo();
                if (c != null) Apply(c, null);
                else InputSender.Replace(1, ""); // nothing to undo after all: behave like a normal Backspace
                break;
            }
            case WordRec:
                if (Allowed(Win32.GetForegroundWindow()) && _engine.ConvertLastWord() is { } w) Apply(w, null);
                break;
            case LineRec:
                if (Allowed(Win32.GetForegroundWindow()) && _engine.ConvertLine() is { } l) Apply(l, null);
                break;
            case KeyRec k: ProcessKey(k); break;
        }
    }

    private static bool IsNumpad(uint vk) => vk >= 0x60 && vk <= 0x6F;

    /// <summary>Feeds one key into the engine. Returns a correction when a word was completed with Space.</summary>
    private Correction? Feed(KeyRec k, out TypedKey? typedKey)
    {
        typedKey = null;
        if (k.Combo) { _engine.Reset(); return null; }
        string? lang = LayoutService.LangOf(k.Hkl);

        if (LayoutService.IsPrintableScan(k.Scan) && !IsNumpad(k.Vk) && k.Vk != Win32.VK_SPACE)
        {
            if (lang == null) { _engine.Reset(); return null; }
            typedKey = new TypedKey(k.Scan, k.Vk, k.Shift, k.Caps, lang);
            _engine.OnKey(typedKey);
            return null;
        }
        if (IsNumpad(k.Vk) && k.Vk <= 0x69)
        {
            _engine.OnKey(new TypedKey(0, k.Vk, false, false, lang ?? "?", ((char)('0' + (k.Vk - 0x60))).ToString()));
            return null;
        }
        switch (k.Vk)
        {
            case Win32.VK_SPACE: return _engine.OnSpace();
            case Win32.VK_RETURN: case Win32.VK_TAB: _engine.OnEnter(); return null;
            case Win32.VK_BACK: _engine.OnBackspace(); return null;
            default: _engine.Reset(); return null;
        }
    }

    private void ProcessKey(KeyRec k)
    {
        if (k.Fg != _lastFg) { ClearHint(); _engine.Reset(); }
        if (!Allowed(k.Fg)) { ClearHint(); _engine.Reset(); return; }

        var corr = Feed(k, out var typedKey);
        if (corr == null)
        {
            if (_s.CursorHints && (typedKey != null || k.Vk == Win32.VK_BACK)
                && _engine.TryGetCurrentToken(out var prefix, out var lang)
                && prefix.Length >= 4
                && _engine.Predictor.Predict(lang, prefix) is { } pred
                && IsPasswordFocused?.Invoke() != true)
            {
                _activeHintSuffix = pred.Suffix;
                _activeHintLang = lang;
                HintChanged?.Invoke(prefix, pred.Suffix);
            }
            else
            {
                ClearHint();
            }
            return;
        }
        ClearHint();

        // The word was completed – but the user may already be typing the next one. Collect those keys.
        var extras = new List<TypedKey>();
        while (_queue.TryTake(out var more))
        {
            if (more is KeyRec mk && !mk.Combo && LayoutService.IsPrintableScan(mk.Scan) && !IsNumpad(mk.Vk) && mk.Vk != Win32.VK_SPACE
                && LayoutService.LangOf(mk.Hkl) is { } lg)
            {
                var tk = new TypedKey(mk.Scan, mk.Vk, mk.Shift, mk.Caps, lg);
                _engine.OnKey(tk);
                extras.Add(tk);
            }
            else
            {
                // something else was typed in between – too risky to rewrite text, give up on this correction.
                _engine.Reset();
                Process(more);
                return;
            }
        }

        if (IsPasswordFocused?.Invoke() == true) { _engine.Reset(); return; }
        Apply(corr, extras);
    }

    private void Apply(Correction c, List<TypedKey>? extras)
    {
        if (InputSender.AnyModifierDown()) { _engine.Reset(); return; }

        int back = c.Backspaces;
        string text = c.Text;
        string? switchTo = c.SwitchToLang;

        if (extras is { Count: > 0 })
        {
            string? origLang = extras[0].Lang;
            string typedExtra = _engine.Render(extras, origLang) ?? "";
            string newExtra = switchTo != null ? _engine.Render(extras, switchTo) ?? typedExtra : typedExtra;
            back += typedExtra.Length;
            text += newExtra;
            if (switchTo != null) _engine.RetagToken(switchTo);
        }
        else if (switchTo != null) _engine.RetagToken(switchTo);

        InputSender.Replace(back, text);

        if (switchTo != null && _layouts.HklFor(switchTo) is { } hkl) InputSender.SwitchLayout(hkl);
        if (_s.Sound) _sound.Play(_s.SoundStyle, _s.SoundVolume);

        if (c.Kind == CorrectionKind.Layout) LayoutFixes++;
        else if (c.Kind == CorrectionKind.Typo) TypoFixes++;
        else if (c.Kind == CorrectionKind.Rule) RuleFixes++;
        Corrected?.Invoke(c);
    }

    public void RequestConvertWord() => Enqueue(new WordRec());
    public void RequestConvertLine() => Enqueue(new LineRec());

    public void Dispose()
    {
        _queue.CompleteAdding();
        _worker.Join(500);
    }
}
