using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using SMonitor.App.Services;
using SMonitor.Core.Monitors;
using SMonitor.Core.Native;

namespace SMonitor.App.UI.Helpers;

public static class DpiHelper
{
    public static double ScaleOf(MonitorInfo m) => Math.Max(1.0, m.Dpi / 96.0);

    public static Point ToDip(POINT px, MonitorInfo m)
    {
        double s = ScaleOf(m);
        return new Point(px.X / s, px.Y / s);
    }

    public static Rect ToDip(RECT px, MonitorInfo m)
    {
        double s = ScaleOf(m);
        return new Rect(px.Left / s, px.Top / s, px.Width / s, px.Height / s);
    }

    /// <summary>
    /// Places a popup of logical size (width x height) near <paramref name="anchorPx"/>
    /// (physical screen coords) clamped within the target monitor's work area.
    /// </summary>
    public static Point PositionPopup(POINT anchorPx, double widthDip, double heightDip, MonitorInfo target, double yOffsetDip = 8)
    {
        double s = ScaleOf(target);
        double ax = anchorPx.X / s;
        double ay = anchorPx.Y / s + yOffsetDip;

        double wl = target.Work.Left / s;
        double wt = target.Work.Top / s;
        double wr = target.Work.Right / s;
        double wb = target.Work.Bottom / s;

        double x = ax;
        double y = ay;

        if (x + widthDip > wr - 8) x = wr - widthDip - 8;
        if (x < wl + 8) x = wl + 8;

        if (y + heightDip > wb - 8)
        {
            // Flip above anchor if there is room, otherwise clamp to bottom
            double above = anchorPx.Y / s - heightDip - 16;
            y = above >= wt + 8 ? above : Math.Max(wt + 8, wb - heightDip - 8);
        }
        if (y < wt + 8) y = wt + 8;

        return new Point(x, y);
    }

    /// <summary>
    /// Attempts to find the physical screen coordinates of the foreground text caret
    /// via Win32 GUIThreadInfo, then time-boxed UI Automation TextPattern, then cursor if inside foreground window.
    /// </summary>
    public static bool TryGetCaretScreenPoint(out POINT pt, int uiaTimeoutMs = 60)
    {
        pt = default;
        var fg = Win32.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        try
        {
            uint tid = Win32.GetWindowThreadProcessId(fg, out _);
            var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            if (Win32.GetGUIThreadInfo(tid, ref gti) && gti.hwndCaret != IntPtr.Zero)
            {
                if (gti.rcCaret.Right != 0 || gti.rcCaret.Bottom != 0 || gti.rcCaret.Left != 0 || gti.rcCaret.Top != 0)
                {
                    var p = new POINT(gti.rcCaret.Left, gti.rcCaret.Bottom);
                    if (Win32.ClientToScreen(gti.hwndCaret, ref p))
                    {
                        pt = p;
                        return true;
                    }
                }
            }
        }
        catch { }

        try
        {
            var task = Task.Run(() =>
            {
                var el = AutomationElement.FocusedElement;
                if (el == null) return (POINT?)null;
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out var pat) && pat is TextPattern tp)
                {
                    var sel = tp.GetSelection();
                    if (sel != null && sel.Length > 0)
                    {
                        var rects = sel[0].GetBoundingRectangles();
                        if (rects != null && rects.Length > 0 && rects[0].Width >= 0 && rects[0].Height > 0)
                            return new POINT((int)Math.Round(rects[0].Right), (int)Math.Round(rects[0].Bottom));
                    }
                }
                return (POINT?)null;
            });
            if (task.Wait(uiaTimeoutMs) && task.Result is { } uiaPt)
            {
                pt = uiaPt;
                return true;
            }
        }
        catch { }

        // Fallback: mouse cursor if inside foreground window bounds
        if (Win32.GetCursorPos(out var cur) && Win32.GetWindowRect(fg, out var wr)
            && cur.X >= wr.Left && cur.X <= wr.Right && cur.Y >= wr.Top && cur.Y <= wr.Bottom)
        {
            pt = cur;
            return true;
        }
        return false;
    }

    /// <summary>Gets the physical screen coordinates of the foreground text caret, or falls back to cursor position.</summary>
    public static POINT GetCaretOrCursorScreenPoint()
    {
        if (TryGetCaretScreenPoint(out var pt)) return pt;
        Win32.GetCursorPos(out var cursor);
        return cursor;
    }
}

public static class TimeFormat
{
    public static string Relative(DateTime utc)
    {
        var diff = DateTime.UtcNow - utc;
        if (diff.TotalSeconds < 45) return Loc.T("только что", "just now");
        if (diff.TotalMinutes < 60)
        {
            int m = Math.Max(1, (int)diff.TotalMinutes);
            return Loc.T($"{m} мин назад", $"{m}m ago");
        }
        if (diff.TotalHours < 24)
        {
            int h = (int)diff.TotalHours;
            return Loc.T($"{h} ч назад", $"{h}h ago");
        }
        if (diff.TotalDays < 2) return Loc.T("вчера", "yesterday");
        return utc.ToLocalTime().ToString("dd.MM.yyyy");
    }
}

/// <summary>Loads frozen thumbnails from disk into memory without ever holding file locks.</summary>
public static class ThumbnailCache
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, BitmapSource> Cache = new();
    private static readonly Queue<string> Order = new();
    private const int MaxEntries = 120;

    public static BitmapSource? GetThumbnail(string? path, int decodeWidth = 180)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        string key = $"{path}|{decodeWidth}";
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();

            lock (Gate)
            {
                if (!Cache.ContainsKey(key))
                {
                    Cache[key] = bmp;
                    Order.Enqueue(key);
                    while (Order.Count > MaxEntries)
                    {
                        var old = Order.Dequeue();
                        Cache.Remove(old);
                    }
                }
            }
            return bmp;
        }
        catch { return null; }
    }
}
