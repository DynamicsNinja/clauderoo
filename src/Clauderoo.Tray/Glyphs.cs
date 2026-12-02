using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Clauderoo.Tray;

/// <summary>Icons for the tray's right-click menu (Segoe Fluent Icons code points; the same ones exist in Segoe MDL2 Assets).</summary>
internal enum Glyph
{
    Play,          // E768  Start session
    FolderOpen,    // E838  Open a folder…, Show the settings file
    Settings,      // E713  Manage profiles…, Settings…
    Add,           // E710  New profile…
    Warning,       // E7BA
    Error,         // EB90  StatusErrorFull
    Info,          // E946
    Exit,          // E7E8  PowerButton
    Refresh,       // E72C
    Download,      // E896  Update to vX
    History,       // E81C  Continue a conversation
}

/// <summary>
/// Renders <see cref="Glyph"/>s to bitmaps at a given DPI with Segoe Fluent Icons (Windows 11), falling back to
/// Segoe MDL2 Assets (Windows 10) and then to plain text. Grayscale anti-aliasing, so the bitmaps have clean alpha.
/// </summary>
internal static class Glyphs
{
    static readonly FontFamily? IconFamily = FindFamily("Segoe Fluent Icons") ?? FindFamily("Segoe MDL2 Assets");

    public static char CodePoint(Glyph glyph) => glyph switch
    {
        Glyph.Play => '',
        Glyph.FolderOpen => '',
        Glyph.Settings => '',
        Glyph.Add => '',
        Glyph.Warning => '',
        Glyph.Error => '',
        Glyph.Info => '',
        Glyph.Exit => '',
        Glyph.Refresh => '',
        Glyph.Download => '\uE896',
        Glyph.History => '\uE81C',
        _ => throw new ArgumentOutOfRangeException(nameof(glyph), glyph, null),
    };

    // Used only when neither icon font is installed (pre-Windows 10): ASCII or WGL4 characters every Windows font has.
    static string FallbackText(Glyph glyph) => glyph switch
    {
        Glyph.Play => "►",
        Glyph.FolderOpen => "□",
        Glyph.Settings => "*",
        Glyph.Add => "+",
        Glyph.Warning => "!",
        Glyph.Error => "X",
        Glyph.Info => "i",
        Glyph.Exit => "x",
        Glyph.Refresh => "↕",
        Glyph.Download => "v",
        Glyph.History => "@",
        _ => "?",
    };

    static readonly Dictionary<(Glyph, int, int, int), Bitmap> Cache = [];

    /// <summary>
    /// Like <see cref="Render"/>, but returns a <b>shared, cached</b> bitmap (one per glyph, size, DPI and colour).
    /// Callers must not dispose or modify it. Use this for menu items and buttons; use <see cref="Render"/> when
    /// you need a bitmap you own.
    /// </summary>
    public static Bitmap Get(Glyph glyph, int logicalSize, int dpi, Color? color = null)
    {
        var ink = color ?? SystemColors.ControlText;
        var key = (glyph, logicalSize, dpi, ink.ToArgb());
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var bmp)) Cache[key] = bmp = Render(glyph, logicalSize, dpi, ink);
            return bmp;
        }
    }

    /// <summary>
    /// A square bitmap of <paramref name="logicalSize"/> × <paramref name="dpi"/>/96 pixels (16 logical at 144 DPI → 24 px)
    /// with the glyph drawn in <paramref name="color"/> (default <see cref="SystemColors.ControlText"/>). A new bitmap that
    /// the caller owns and disposes; see <see cref="Get"/> for the cached, shared variant.
    /// </summary>
    public static Bitmap Render(Glyph glyph, int logicalSize, int dpi, Color? color = null)
    {
        var px = Math.Max(1, (int)Math.Round(logicalSize * dpi / 96.0));
        var bmp = new Bitmap(px, px, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(color ?? SystemColors.ControlText);

        if (IconFamily is { } family)
        {
            // The icon fonts draw each glyph inside a 1 em square that sits on the baseline; put that square on the bitmap.
            using var font = new Font(family, px, GraphicsUnit.Pixel);
            var ascent = px * family.GetCellAscent(FontStyle.Regular) / (float)family.GetEmHeight(FontStyle.Regular);
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.FormatFlags |= StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
            g.DrawString(CodePoint(glyph).ToString(), font, brush, 0, MathF.Round(px - ascent), format);
        }
        else
        {
            using var font = new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, px * 0.75f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(FallbackText(glyph), font, brush, new RectangleF(0, 0, px, px), format);
        }
        return bmp;
    }

    static FontFamily? FindFamily(string name)
    {
        using var installed = new InstalledFontCollection();
        return installed.Families.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Fluent status colours for the menu's problem header (about 4.5:1 or better on the menu background). In High
/// Contrast they become <see cref="SystemColors.WindowText"/>: the glyph's shape carries the meaning.
/// </summary>
internal static class StatusColors
{
    static readonly Color WarnColor = Color.FromArgb(0x9D, 0x5D, 0x00);
    static readonly Color FailColor = Color.FromArgb(0xC4, 0x2B, 0x1C);

    public static Color Warn => SystemInformation.HighContrast ? SystemColors.WindowText : WarnColor;
    public static Color Fail => SystemInformation.HighContrast ? SystemColors.WindowText : FailColor;
}
