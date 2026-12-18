using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.Core.Input;

/// <summary>
/// Turns "hold Ctrl+V" (or every Ctrl+V) into a request to show the paste-picker popup, while a quick
/// Ctrl+V tap still pastes normally (the key is held back for a moment and replayed on release).
/// </summary>
public sealed class PasteHoldHandler : IDisposable
{
    private enum State { None, Pending, Shown }

    private readonly Func<PasteMode> _mode;
    private readonly Func<int> _holdMs;
    private readonly Func<bool> _canIntercept;
    private readonly Action _replayPaste;
    private readonly Func<bool> _ctrlDown, _otherModsDown;
    private readonly object _gate = new();
    private State _state = State.None;
    private bool _vHeld;
    private Timer? _timer;

    public event Action? ShowRequested;

    public PasteHoldHandler(Func<PasteMode> mode, Func<int> holdMs, Func<bool> canIntercept,
        Action? replayPaste = null, Func<bool>? ctrlDown = null, Func<bool>? otherModsDown = null)
    {
        _mode = mode; _holdMs = holdMs; _canIntercept = canIntercept;
        _replayPaste = replayPaste ?? InputSender.PasteChord;
        _ctrlDown = ctrlDown ?? (() => InputSender.IsDown(Win32.VK_CONTROL));
        _otherModsDown = otherModsDown ?? (() =>
            InputSender.IsDown(Win32.VK_SHIFT) || InputSender.IsDown(Win32.VK_MENU) ||
            InputSender.IsDown(Win32.VK_LWIN) || InputSender.IsDown(Win32.VK_RWIN));
    }

    public bool IsPopupOpen { get { lock (_gate) return _state == State.Shown; } }

    /// <summary>Called when the popup has been closed (paste done / cancelled).</summary>
    public void PopupClosed()
    {
        lock (_gate) { if (_state == State.Shown) _state = State.None; }
    }

    /// <summary>Returns true when the key must be swallowed.</summary>
    public bool Handle(KeyEvent e)
    {
        if (e.OwnInjected || e.Vk != Win32.VK_V) return false;

        if (e.Down)
        {
            lock (_gate)
            {
                if (_vHeld) return true; // auto-repeat of a key we already own
                var mode = _mode();
                if (mode == PasteMode.Off || _state == State.Shown) return false;
                if (!_ctrlDown() || _otherModsDown() || !_canIntercept()) return false;

                _vHeld = true;
                if (mode == PasteMode.Always)
                {
                    _state = State.Shown;
                    ThreadPool.QueueUserWorkItem(_ => ShowRequested?.Invoke());
                }
                else
                {
                    _state = State.Pending;
                    _timer?.Dispose();
                    _timer = new Timer(OnTimer, null, Math.Clamp(_holdMs(), 120, 2000), Timeout.Infinite);
                }
                return true;
            }
        }

        // key up
        bool replay = false;
        lock (_gate)
        {
            if (!_vHeld) return false;
            _vHeld = false;
            if (_state == State.Pending)
            {
                _timer?.Dispose();
                _state = State.None;
                replay = true;
            }
        }
        // SendInput must never run inside the hook callback itself (it would wait for this very thread).
        if (replay) ThreadPool.QueueUserWorkItem(_ => _replayPaste());
        return true;
    }

    private void OnTimer(object? _)
    {
        bool show = false;
        lock (_gate)
        {
            if (_state == State.Pending) { _state = State.Shown; show = true; }
        }
        if (show) ShowRequested?.Invoke();
    }

    public void Dispose() { lock (_gate) _timer?.Dispose(); }
}
