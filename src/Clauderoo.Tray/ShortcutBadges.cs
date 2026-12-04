using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// The corner badge on a shortcut's icon that says what it opens: the real icon of the shell a Terminal shortcut runs
/// (cmd, pwsh, powershell) or of VS Code (vscode), taken from the installed exe. When the exe can't be found or read, a
/// drawn stand-in takes its place (a console glyph, or a blue code glyph for VS Code), so an icon is always made.
/// </summary>
internal static class ShortcutBadges
{
    public const string VsCode = "vscode";

    public static IReadOnlyList<string> All { get; } = [.. TerminalChoice.Shells, VsCode];

    public static bool IsBadge(string? s) => s is not null && All.Contains(s);

    /// <summary>The badge for a shortcut: its shell for Terminal, vscode for VS Code.</summary>
    public static string For(ShortcutKind kind, string shell) => kind == ShortcutKind.VsCode ? VsCode : shell;

    // The badge's box on the 64-unit grid (the free bottom-right corner) and the transparent outline cut around it.
    private const float BoxAt = 34, BoxSide = 30, Gap = 2.5f, Radius = 6;

    /// <summary>
    /// Draws <paramref name="badge"/> into the bottom-right corner of <paramref name="icon"/> (a square, 32bpp ARGB).
    /// A thin transparent outline that follows the badge's own shape is cut first, so the badge stands out on any tile
    /// colour; only the outline, never a whole square, or a logo that doesn't fill its box (VS Code) would sit on a
    /// hole that shows the taskbar or desktop behind it.
    /// </summary>
    public static void Apply(Bitmap icon, string badge, Func<string, int, Bitmap?> load)
    {
        var size = icon.Width;
        var k = size / 64f;
        var at = (int)Math.Round(BoxAt * k);
        var side = Math.Max(1, size - at - (int)Math.Round((64 - BoxAt - BoxSide) * k));
        Bitmap? loaded = null;
        try { loaded = load(badge, side); }
        catch (Exception e) when (e is ExternalException or ArgumentException or IOException or UnauthorizedAccessException) { }
        using var art = Fit(loaded, side) ?? StandIn(badge, side, size);
        CutOutline(icon, art, at, Math.Max(1f, Gap * k));
        using var g = Graphics.FromImage(icon);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(art, at, at, side, side);
    }

    // The loaded icon as a side×side ARGB bitmap (Windows may hand back the nearest size it has); null when there's none.
    private static Bitmap? Fit(Bitmap? loaded, int side)
    {
        if (loaded is null) return null;
        if (loaded.Width == side && loaded.Height == side && loaded.PixelFormat == System.Drawing.Imaging.PixelFormat.Format32bppArgb)
            return loaded;
        using (loaded)
        {
            var b = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(b);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(loaded, 0, 0, side, side);
            return b;
        }
    }

    /// <summary>
    /// Makes the icon transparent within <paramref name="gap"/> pixels of the badge's opaque pixels (placed at
    /// <paramref name="at"/>, at): a dilation of the badge's alpha, anti-aliased by distance.
    /// </summary>
    private static void CutOutline(Bitmap icon, Bitmap art, int at, float gap)
    {
        var size = icon.Width;
        var side = art.Width;
        var alpha = new byte[side * side];
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
                alpha[y * side + x] = art.GetPixel(x, y).A;

        var r = (int)Math.Ceiling(gap);
        var rect = new Rectangle(0, 0, size, size);
        var data = icon.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var stride = data.Stride;
            var pixels = new byte[stride * size];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            for (var y = Math.Max(0, at - r); y < Math.Min(size, at + side + r); y++)
                for (var x = Math.Max(0, at - r); x < Math.Min(size, at + side + r); x++)
                {
                    // How strongly this pixel is covered by the outline: the badge's alpha nearby, fading over the last pixel.
                    var cover = 0f;
                    for (var dy = -r; dy <= r && cover < 1; dy++)
                        for (var dx = -r; dx <= r; dx++)
                        {
                            int bx = x - at + dx, by = y - at + dy;
                            if (bx < 0 || by < 0 || bx >= side || by >= side) continue;
                            var a = alpha[by * side + bx];
                            if (a == 0) continue;
                            var reach = Math.Clamp(gap + .5f - MathF.Sqrt(dx * dx + dy * dy), 0, 1);
                            cover = Math.Max(cover, a / 255f * reach);
                        }
                    if (cover <= 0) continue;
                    var i = y * stride + x * 4 + 3;
                    pixels[i] = (byte)Math.Round(pixels[i] * (1 - cover));
                }
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally { icon.UnlockBits(data); }
    }

    // The drawn stand-in on its own side×side bitmap.
    private static Bitmap StandIn(string badge, int side, int size)
    {
        var b = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        DrawStandIn(g, badge, new RectangleF(0, 0, side, side), size);
        return b;
    }

    /// <summary>The real icon at <paramref name="px"/> pixels, from the exe the badge stands for; null when there's none.</summary>
    public static Bitmap? Load(string badge, int px) => ExePath(badge) is { } exe ? ExtractIcon(exe, px) : null;

    /// <summary>The installed exe whose icon <paramref name="badge"/> shows, or null when it isn't installed.</summary>
    public static string? ExePath(string badge)
    {
        string? path = badge switch
        {
            TerminalChoice.Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            TerminalChoice.PowerShell => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            TerminalChoice.Pwsh => OnPath("pwsh.exe"),
            VsCode => VsCodeExe(),
            _ => null,
        };
        return path is not null && File.Exists(path) ? path : null;
    }

    private static string? VsCodeExe()
    {
        try
        {
            var cmd = EditorLaunch.Resolve(EditorLaunch.VsCode);
            if (cmd.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return cmd.FileName;
        }
        catch (ClauderooException) { }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return new[] { Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe"), Path.Combine(programs, @"Microsoft VS Code\Code.exe") }
            .FirstOrDefault(File.Exists);
    }

    private static string? OnPath(string exe)
    {
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var f = Path.Combine(d.Trim('"'), exe);
                if (File.Exists(f)) return f;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    // The exe's first icon, drawn by Windows at the requested size (it picks the nearest image in the exe and scales it).
    private static Bitmap? ExtractIcon(string exe, int px)
    {
        var handles = new IntPtr[1];
        var ids = new uint[1];
        if (PrivateExtractIcons(exe, 0, px, px, handles, ids, 1, 0) != 1 || handles[0] == IntPtr.Zero) return null;
        try
        {
            using var icon = Icon.FromHandle(handles[0]);
            return icon.ToBitmap();
        }
        finally { DestroyIcon(handles[0]); }
    }

    // A console (dark, ">_") or VS Code (blue, "<>") stand-in; the glyph only from 32 px, below that the colour says it.
    private static void DrawStandIn(Graphics g, string badge, RectangleF box, int size)
    {
        var vscode = badge == VsCode;
        var k = size / 64f;
        using (var fill = new SolidBrush(vscode ? Color.FromArgb(0x00, 0x7A, 0xCC) : Color.FromArgb(0x2B, 0x2B, 0x2B)))
        using (var path = Rounded(box.X, box.Y, box.Width, box.Height, Radius * k))
            g.FillPath(fill, path);
        if (size < 32) return;
        using var pen = new Pen(Color.White, 3 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        PointF P(float x, float y) => new(box.X + x * box.Width, box.Y + y * box.Height);
        if (vscode)
        {
            g.DrawLines(pen, [P(.42f, .3f), P(.22f, .5f), P(.42f, .7f)]);
            g.DrawLines(pen, [P(.58f, .3f), P(.78f, .5f), P(.58f, .7f)]);
        }
        else
        {
            g.DrawLines(pen, [P(.22f, .3f), P(.42f, .5f), P(.22f, .7f)]);
            g.DrawLine(pen, P(.5f, .72f), P(.78f, .72f));
        }
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var d = r * 2;
        var p = new GraphicsPath();
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[] ids, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
