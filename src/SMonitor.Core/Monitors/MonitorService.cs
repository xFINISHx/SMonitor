using System.Runtime.InteropServices;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.Core.Monitors;

public sealed class MonitorService
{
    private readonly MonitorSettings _s;
    private readonly Dictionary<string, POINT> _lastCursor = new();
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow",
    };

    public DisplayTopologyService Topology { get; } = new();

    public event Action<MonitorInfo>? Switched;
    public event Action? TopologyChanged;

    public MonitorService(MonitorSettings settings) => _s = settings;

    public MonitorLayout GetLayout()
    {
        var list = new List<MonitorInfo>();
        Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT rc, IntPtr _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (Win32.GetMonitorInfo(h, ref mi))
            {
                uint dpi = 96;
                try { if (Win32.GetDpiForMonitor(h, 0, out var dx, out _) == 0) dpi = dx; } catch { }
                list.Add(new MonitorInfo(0, h, mi.szDevice ?? "", mi.rcMonitor, mi.rcWork, dpi, (mi.dwFlags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return new MonitorLayout(list);
    }

    public MonitorInfo? CurrentMonitor(MonitorLayout layout)
    {
        Win32.GetCursorPos(out var p);
        return layout.FromPoint(p.X, p.Y);
    }

    // ------------------------------------------------------------------ switching

    /// <param name="delta">+1 next, -1 previous</param>
    public bool SwitchRelative(int delta)
    {
        var layout = GetLayout();
        if (layout.Count < 2)
        {
            if (Topology.GetPhysicalDisplays(layout).Count >= 2)
                return ToggleDisplayMode();
            return false;
        }
        var cur = CurrentMonitor(layout);
        if (cur == null) return false;
        var target = layout.Step(cur, delta, _s.WrapAround);
        if (target == null || target.Index == cur.Index) return false;
        return SwitchTo(layout, cur, target);
    }

    public bool SwitchToIndex(int index1)
    {
        var layout = GetLayout();
        if (layout.Count >= 2)
        {
            var target = layout.Get(index1);
            var cur = CurrentMonitor(layout);
            if (target != null && cur != null)
            {
                if (target.Index == cur.Index) { Switched?.Invoke(target); return true; }
                return SwitchTo(layout, cur, target);
            }
        }

        var phys = Topology.GetPhysicalDisplays(layout);
        var pTarget = phys.FirstOrDefault(d => d.Index == index1);
        if (pTarget == null) return false;
        if (pTarget.IsActive && layout.Count == 1)
        {
            if (layout.Monitors.FirstOrDefault() is { } only) Switched?.Invoke(only);
            return true;
        }

        bool ok = Topology.ActivateOnlyDisplay(pTarget, layout);
        if (ok) NotifyTopologyChanged();
        return ok;
    }

    public bool SetDisplayMode(DisplayTopology mode)
    {
        bool ok = Topology.SetTopology(mode);
        if (ok) NotifyTopologyChanged();
        return ok;
    }

    public bool ToggleDisplayMode()
    {
        bool ok = Topology.ToggleSingleDisplay();
        if (ok) NotifyTopologyChanged();
        return ok;
    }

    private void NotifyTopologyChanged()
    {
        Task.Run(async () =>
        {
            await Task.Delay(550);
            var newLayout = GetLayout();
            var m = CurrentMonitor(newLayout) ?? newLayout.Monitors.FirstOrDefault();
            if (m != null) Switched?.Invoke(m);
            TopologyChanged?.Invoke();
        });
    }

    private bool SwitchTo(MonitorLayout layout, MonitorInfo cur, MonitorInfo target)
    {
        Win32.GetCursorPos(out var p);
        _lastCursor[cur.DeviceName] = p;

        POINT dest = _s.CursorMode switch
        {
            CursorMode.Center => new POINT(target.CenterX, target.CenterY),
            CursorMode.KeepRelative => MonitorLayout.MapPoint(p.X, p.Y, cur, target),
            _ => _lastCursor.TryGetValue(target.DeviceName, out var saved) && target.Contains(saved.X, saved.Y)
                    ? saved : new POINT(target.CenterX, target.CenterY),
        };
        Win32.SetCursorPos(dest.X, dest.Y);

        if (_s.FocusWindow) FocusTopWindow(layout, target, dest);
        Switched?.Invoke(target);
        return true;
    }

    // ------------------------------------------------------------------ focus

    private bool IsCandidate(IntPtr hwnd)
    {
        if (!Win32.IsWindowVisible(hwnd) || Win32.IsIconic(hwnd)) return false;
        if (Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return false;
        long ex = Win32.GetWindowLong(hwnd, Win32.GWL_EXSTYLE);
        if ((ex & Win32.WS_EX_TOOLWINDOW) != 0 && (ex & Win32.WS_EX_APPWINDOW) == 0) return false;
        if ((ex & Win32.WS_EX_NOACTIVATE) != 0) return false;
        if (ShellClasses.Contains(Win32.GetWindowClass(hwnd))) return false;
        if (!Win32.GetWindowRect(hwnd, out var r) || r.Width < 80 || r.Height < 40) return false;
        return true;
    }

    private void FocusTopWindow(MonitorLayout layout, MonitorInfo target, POINT cursor)
    {
        IntPtr found = IntPtr.Zero;

        // 1) the window directly under the cursor, if it is a regular top-level window
        var under = Win32.WindowFromPoint(cursor);
        if (under != IntPtr.Zero)
        {
            var root = Win32.GetAncestor(under, 2 /*GA_ROOT*/);
            if (root != IntPtr.Zero && IsCandidate(root)) found = root;
        }

        // 2) otherwise the top-most (Z-order) window that mostly lives on the target monitor
        if (found == IntPtr.Zero)
        {
            Win32.EnumWindows((h, _) =>
            {
                if (!IsCandidate(h)) return true;
                Win32.GetWindowRect(h, out var r);
                var m = layout.FromRect(r);
                if (m != null && m.Index == target.Index) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
        }

        if (found != IntPtr.Zero) ForceForeground(found);
        else
        {
            var shell = Win32.GetShellWindow();
            if (shell != IntPtr.Zero) ForceForeground(shell);
        }
    }

    public static void ForceForeground(IntPtr hwnd, bool allowAltHack = true)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return;
        if (Win32.IsIconic(hwnd)) Win32.ShowWindow(hwnd, Win32.SW_RESTORE);
        if (Win32.GetForegroundWindow() == hwnd) return;

        // 1) Try standard foreground activation (does not disturb menus/caret)
        Win32.SetForegroundWindow(hwnd);
        if (Win32.GetForegroundWindow() == hwnd) return;

        // 2) Try AttachThreadInput without sending Alt
        uint curThread = Win32.GetCurrentThreadId();
        var fg = Win32.GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? Win32.GetWindowThreadProcessId(fg, out _) : 0;
        uint targetThread = Win32.GetWindowThreadProcessId(hwnd, out _);
        bool attachedFg = false, attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != curThread)
                attachedFg = Win32.AttachThreadInput(curThread, fgThread, true);
            if (targetThread != 0 && targetThread != curThread && targetThread != fgThread)
                attachedTarget = Win32.AttachThreadInput(curThread, targetThread, true);

            Win32.BringWindowToTop(hwnd);
            Win32.SetForegroundWindow(hwnd);
            if (Win32.GetForegroundWindow() == hwnd) return;

            // 3) Last resort only if Windows refused and caller allows Alt hack
            if (allowAltHack)
            {
                Win32.keybd_event(0x12, 0, 0, UIntPtr.Zero);
                Win32.keybd_event(0x12, 0, Win32.KEYEVENTF_KEYUP, UIntPtr.Zero);
                Win32.BringWindowToTop(hwnd);
                Win32.SetForegroundWindow(hwnd);
            }
        }
        finally
        {
            if (attachedTarget) Win32.AttachThreadInput(curThread, targetThread, false);
            if (attachedFg) Win32.AttachThreadInput(curThread, fgThread, false);
        }
    }

    // ------------------------------------------------------------------ move window

    public bool MoveWindowRelative(int delta)
    {
        var layout = GetLayout();
        var hwnd = Win32.GetForegroundWindow();
        if (layout.Count < 2 || !IsMovable(hwnd)) return false;
        var cur = layout.FromRect(GetRect(hwnd));
        if (cur == null) return false;
        var target = layout.Step(cur, delta, _s.WrapAround);
        return target != null && target.Index != cur.Index && MoveWindowTo(layout, hwnd, cur, target);
    }

    public bool MoveWindowToIndex(int index1)
    {
        var layout = GetLayout();
        var hwnd = Win32.GetForegroundWindow();
        var target = layout.Get(index1);
        if (target == null || !IsMovable(hwnd)) return false;
        var cur = layout.FromRect(GetRect(hwnd));
        return cur != null && target.Index != cur.Index && MoveWindowTo(layout, hwnd, cur, target);
    }

    private static bool IsMovable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return false;
        if (ShellClasses.Contains(Win32.GetWindowClass(hwnd))) return false;
        return true;
    }

    private static RECT GetRect(IntPtr hwnd)
    {
        Win32.GetWindowRect(hwnd, out var r);
        return r;
    }

    private bool MoveWindowTo(MonitorLayout layout, IntPtr hwnd, MonitorInfo cur, MonitorInfo target)
    {
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (Win32.IsZoomed(hwnd) && Win32.GetWindowPlacement(hwnd, ref wp))
        {
            // Maximised: re-place the "restored" rectangle on the target monitor, then keep it maximised there.
            wp.rcNormalPosition = MonitorLayout.MapRect(wp.rcNormalPosition, cur, target);
            wp.showCmd = Win32.SW_MAXIMIZE;
            Win32.SetWindowPlacement(hwnd, ref wp);
        }
        else
        {
            var r = MonitorLayout.MapRect(GetRect(hwnd), cur, target);
            Win32.SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            // DPI change may resize the window asynchronously – apply the size once more.
            Win32.SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        }

        // Cursor follows the window to the new monitor so the user keeps working with it.
        Win32.GetCursorPos(out var p);
        _lastCursor[cur.DeviceName] = p;
        var np = MonitorLayout.MapPoint(p.X, p.Y, cur, target);
        Win32.SetCursorPos(np.X, np.Y);
        ForceForeground(hwnd);
        Switched?.Invoke(target);
        return true;
    }
}
