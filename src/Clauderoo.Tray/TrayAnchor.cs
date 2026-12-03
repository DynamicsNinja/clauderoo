using System.Reflection;
using System.Runtime.InteropServices;

namespace Clauderoo.Tray;

/// <summary>Where the taskbar is, as seen from a tray icon and its monitor's work area.</summary>
internal enum TaskbarEdge { Bottom, Top, Left, Right }

/// <summary>
/// Places the tray flyout next to the tray icon and fully inside the work area, for a taskbar on any edge and on any
/// monitor (negative coordinates included). Everything is in the process's screen pixels, as Shell_NotifyIconGetRect,
/// <see cref="Screen.WorkingArea"/> and SetWindowPos use them.
/// </summary>
internal static class TrayAnchor
{
    /// <summary>The space kept between the flyout and the taskbar or the screen's edge.</summary>
    public const int Gap = 12;

    /// <summary>The flyout's top-left corner for an icon at <paramref name="iconRect"/>.</summary>
    public static Point Place(Rectangle iconRect, Rectangle workArea, Size flyout)
    {
        var cx = iconRect.Left + iconRect.Width / 2;
        var cy = iconRect.Top + iconRect.Height / 2;
        var (x, y) = EdgeOf(iconRect, workArea) switch
        {
            TaskbarEdge.Top => (cx - flyout.Width / 2, workArea.Top + Gap),
            TaskbarEdge.Left => (workArea.Left + Gap, cy - flyout.Height / 2),
            TaskbarEdge.Right => (workArea.Right - flyout.Width - Gap, cy - flyout.Height / 2),
            _ => (cx - flyout.Width / 2, workArea.Bottom - flyout.Height - Gap),
        };
        return new Point(Clamp(x, workArea.Left, workArea.Right, flyout.Width), Clamp(y, workArea.Top, workArea.Bottom, flyout.Height));
    }

    /// <summary>Inside [lo + Gap, hi - size - Gap]; at <paramref name="lo"/> when it doesn't fit at all.</summary>
    private static int Clamp(int v, int lo, int hi, int size)
    {
        var min = lo + Gap;
        var max = hi - size - Gap;
        if (max >= min) return Math.Clamp(v, min, max);
        return Math.Max(lo, Math.Min(v, hi - size)); // no room for the gap: flush with the edge, or at lo if too big
    }

    /// <summary>
    /// The taskbar's edge: the side of the work area the icon lies beyond, or (an icon inside the work area: the
    /// overflow area, or an auto-hidden taskbar) the side it is nearest to.
    /// </summary>
    internal static TaskbarEdge EdgeOf(Rectangle icon, Rectangle work)
    {
        if (icon.Top >= work.Bottom) return TaskbarEdge.Bottom;
        if (icon.Bottom <= work.Top) return TaskbarEdge.Top;
        if (icon.Right <= work.Left) return TaskbarEdge.Left;
        if (icon.Left >= work.Right) return TaskbarEdge.Right;
        var cx = icon.Left + icon.Width / 2;
        var cy = icon.Top + icon.Height / 2;
        var d = new[]
        {
            (TaskbarEdge.Bottom, work.Bottom - cy),
            (TaskbarEdge.Top, cy - work.Top),
            (TaskbarEdge.Left, cx - work.Left),
            (TaskbarEdge.Right, work.Right - cx),
        };
        return d.MinBy(e => e.Item2).Item1;
    }

    // ---------- the icon's rectangle ----------

    /// <summary>
    /// The tray icon's rectangle on screen (Shell_NotifyIconGetRect), or null when Windows doesn't say (the icon is
    /// hidden in a closed overflow area) or the icon's identity can't be read. Callers fall back to the cursor.
    /// </summary>
    public static Rectangle? IconRect(NotifyIcon icon)
    {
        if (Identity(icon) is not var (hwnd, id) || hwnd == IntPtr.Zero) return null;
        var nii = new NOTIFYICONIDENTIFIER { cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(), hWnd = hwnd, uID = id };
        try
        {
            if (Shell_NotifyIconGetRect(ref nii, out var r) != 0) return null;
            var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            return rect.Width > 0 && rect.Height > 0 ? rect : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary>
    /// The window and id NotifyIcon registered the icon with. WinForms keeps them private (<c>_window</c>, a
    /// NativeWindow, and <c>_id</c>); a test checks they are still found, and a miss falls back to the cursor.
    /// </summary>
    internal static (IntPtr Hwnd, uint Id)? Identity(NotifyIcon icon)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var t = typeof(NotifyIcon);
        if (t.GetField("_window", flags)?.GetValue(icon) is not NativeWindow window) return null;
        var idValue = t.GetField("_id", flags)?.GetValue(icon);
        if (idValue == null) return null;
        return (window.Handle, Convert.ToUInt32(idValue));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);
}
