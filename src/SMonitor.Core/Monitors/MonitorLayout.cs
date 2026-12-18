using SMonitor.Core.Native;

namespace SMonitor.Core.Monitors;

public sealed record MonitorInfo(
    int Index,            // 1-based, ordered left→right then top→bottom
    IntPtr Handle,
    string DeviceName,
    RECT Bounds,
    RECT Work,
    uint Dpi,
    bool IsPrimary)
{
    public string Title => $"Монитор {Index}";
    public int CenterX => Bounds.Left + Bounds.Width / 2;
    public int CenterY => Bounds.Top + Bounds.Height / 2;
    public bool Contains(int x, int y) => x >= Bounds.Left && x < Bounds.Right && y >= Bounds.Top && y < Bounds.Bottom;
}

/// <summary>Pure geometry / navigation logic over a set of monitors (unit-testable, no Win32 calls).</summary>
public sealed class MonitorLayout
{
    public IReadOnlyList<MonitorInfo> Monitors { get; }

    public MonitorLayout(IEnumerable<MonitorInfo> monitors)
    {
        Monitors = monitors
            .OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top)
            .Select((m, i) => m with { Index = i + 1 })
            .ToList();
    }

    public int Count => Monitors.Count;

    public MonitorInfo? Get(int index1) => index1 >= 1 && index1 <= Count ? Monitors[index1 - 1] : null;

    public MonitorInfo? FromPoint(int x, int y) =>
        Monitors.FirstOrDefault(m => m.Contains(x, y)) ?? Nearest(x, y);

    public MonitorInfo? Nearest(int x, int y) =>
        Monitors.OrderBy(m =>
        {
            long dx = Math.Max(Math.Max(m.Bounds.Left - x, 0), x - (m.Bounds.Right - 1));
            long dy = Math.Max(Math.Max(m.Bounds.Top - y, 0), y - (m.Bounds.Bottom - 1));
            return dx * dx + dy * dy;
        }).FirstOrDefault();

    /// <summary>Monitor with the biggest overlap with <paramref name="r"/>.</summary>
    public MonitorInfo? FromRect(RECT r)
    {
        MonitorInfo? best = null; long bestArea = -1;
        foreach (var m in Monitors)
        {
            long w = Math.Min(r.Right, m.Bounds.Right) - Math.Max(r.Left, m.Bounds.Left);
            long h = Math.Min(r.Bottom, m.Bounds.Bottom) - Math.Max(r.Top, m.Bounds.Top);
            long a = w > 0 && h > 0 ? w * h : 0;
            if (a > bestArea) { bestArea = a; best = m; }
        }
        return bestArea > 0 ? best : Nearest(r.Left + r.Width / 2, r.Top + r.Height / 2);
    }

    public MonitorInfo? Step(MonitorInfo current, int delta, bool wrap)
    {
        if (Count == 0) return null;
        int i = current.Index - 1 + delta;
        if (wrap) i = ((i % Count) + Count) % Count;
        else i = Math.Clamp(i, 0, Count - 1);
        return Monitors[i];
    }

    /// <summary>Keeps the same relative position inside the monitor.</summary>
    public static POINT MapPoint(int x, int y, MonitorInfo from, MonitorInfo to)
    {
        double rx = (x - from.Bounds.Left) / (double)Math.Max(1, from.Bounds.Width);
        double ry = (y - from.Bounds.Top) / (double)Math.Max(1, from.Bounds.Height);
        rx = Math.Clamp(rx, 0, 0.999); ry = Math.Clamp(ry, 0, 0.999);
        return new POINT(to.Bounds.Left + (int)(rx * to.Bounds.Width), to.Bounds.Top + (int)(ry * to.Bounds.Height));
    }

    /// <summary>Maps a window rectangle from one monitor's work area to another's, keeping relative position and clamping size.</summary>
    public static RECT MapRect(RECT w, MonitorInfo from, MonitorInfo to)
    {
        var fw = from.Work; var tw = to.Work;
        double sx = tw.Width / (double)Math.Max(1, fw.Width);
        double sy = tw.Height / (double)Math.Max(1, fw.Height);
        // Same-size monitors keep the exact size; different ones get proportional position and a size clamped to fit.
        int width = Math.Min(w.Width, tw.Width);
        int height = Math.Min(w.Height, tw.Height);
        double relX = (w.Left - fw.Left) * sx;
        double relY = (w.Top - fw.Top) * sy;
        int left = tw.Left + (int)Math.Round(relX);
        int top = tw.Top + (int)Math.Round(relY);
        left = Math.Clamp(left, tw.Left, Math.Max(tw.Left, tw.Right - width));
        top = Math.Clamp(top, tw.Top, Math.Max(tw.Top, tw.Bottom - height));
        return new RECT(left, top, left + width, top + height);
    }
}
