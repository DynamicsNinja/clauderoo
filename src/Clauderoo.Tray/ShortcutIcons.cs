using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// Desktop-shortcut icons: one of 20 white pictures (or any Fluent System Icon, <c>fluent:Name</c>) on the clauderoo
/// two-square shape in one of 20 colours, composed into a multi-size .ico and cached under <c>~/.clauderoo/icons</c>.
/// <para>The choice is stored there, in the file's name: <c>{picture}-{colour}.ico</c> for a quick pick (rocket-ocean.ico,
/// as always) and <c>fluent-{Name}-{colour}.ico</c> for a Fluent icon (<see cref="FileName"/>); the shortcut points at
/// that file. Nothing reads the name back to draw it, so an older clauderoo meeting a fluent-… file just leaves it, and
/// the shortcut keeps its icon.</para>
/// </summary>
internal static class ShortcutIcons
{
    public static readonly IReadOnlyList<(string Id, string Name)> Pictures =
        "rocket leaf cat coffee planet star bolt flame moon sun mountain wave flower music game book code bug gear heart"
            .Split(' ').Select(id => (id, Capitalise(id))).ToArray();

    public static readonly IReadOnlyList<(string Id, string Name, Color Color)> Colors =
    [
        C("terracotta", "D97757"), C("ocean", "3B82C4"), C("forest", "2F9E5B"), C("plum", "9B59B6"),
        C("amber", "E0A526"), C("teal", "1FA2A0"), C("rose", "D9577F"), C("indigo", "5865D9"),
        C("slate", "5B6B7F"), C("lime", "7DB534"), C("coral", "F06A5A"), C("sky", "3FB1E3"),
        C("grape", "6C4AB6"), C("mustard", "C99A1E"), C("mint", "38B58F"), C("ruby", "C0392B"),
        C("cocoa", "8B5E3C"), C("magenta", "C2459E"), C("steel", "46779B"), C("graphite", "3F4650"),
    ];

    public static readonly int[] Sizes = [16, 24, 32, 48, 256];

    private static string Capitalise(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>A quick-pick id (rocket…) or a Fluent key this build knows (fluent:FolderOpen).</summary>
    public static bool IsPicture(string? picture) =>
        picture is not null && (Pictures.Any(p => p.Id == picture) || FluentIcons.TryParseKey(picture, out _));

    /// <summary>
    /// The cached .ico's file name: rocket-ocean.ico, fluent-FolderOpen-ocean.ico (no ':' in a file name), and with a
    /// badge (<see cref="ShortcutBadges"/>: a shell id or vscode, never a colour id) rocket-ocean-pwsh.ico.
    /// </summary>
    public static string FileName(string picture, string colour, string? badge = null) =>
        (FluentIcons.IsKey(picture) ? "fluent-" + picture[FluentIcons.KeyPrefix.Length..] : picture) + $"-{colour}"
        + (badge is null ? "" : "-" + badge) + ".ico";

    /// <inheritdoc cref="TryParseFileName(string, out string, out string, out string?)"/>
    public static bool TryParseFileName(string fileName, out string picture, out string colour) =>
        TryParseFileName(fileName, out picture, out colour, out _);

    /// <summary>
    /// The picture, colour and badge a cached .ico's <see cref="FileName"/> stands for; false for any other file. The
    /// inverse of FileName, kept so the stored form is proven unambiguous (tests) and so an existing shortcut can be
    /// given its badge (its picture and colour are read back from the icon it points at).
    /// </summary>
    public static bool TryParseFileName(string fileName, out string picture, out string colour, out string? badge)
    {
        picture = colour = "";
        badge = null;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (!string.Equals(Path.GetExtension(fileName), ".ico", StringComparison.OrdinalIgnoreCase)) return false;
        var dash = stem.LastIndexOf('-');
        if (dash > 0 && ShortcutBadges.IsBadge(stem[(dash + 1)..]))
        {
            badge = stem[(dash + 1)..];
            stem = stem[..dash];
            dash = stem.LastIndexOf('-');
        }
        if (dash <= 0 || Colors.All(c => c.Id != stem[(dash + 1)..])) { badge = null; return false; }
        colour = stem[(dash + 1)..];
        var head = stem[..dash];
        picture = head.StartsWith("fluent-", StringComparison.Ordinal) ? FluentIcons.KeyPrefix + head["fluent-".Length..] : head;
        return IsPicture(picture);
    }

    private static (string, string, Color) C(string id, string hex) =>
        (id, Capitalise(id), Color.FromArgb(Convert.ToInt32(hex[..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..], 16)));

    /// <summary>
    /// The coloured two-square shape with the white picture on top. <paramref name="loadPicture"/> returns a square
    /// bitmap of side <c>size</c> with the picture already placed where it lands on the icon; Render owns the bitmap
    /// it gets back only for the duration of the call (it is disposed here).
    /// </summary>
    public static Bitmap Render(string picture, string colour, int size, Func<string, int, Bitmap> loadPicture,
        string? badge = null, Func<string, int, Bitmap?>? loadBadge = null)
    {
        if (!IsPicture(picture)) throw new ArgumentException($"Unknown picture '{picture}'.", nameof(picture));
        var color = Colors.FirstOrDefault(c => c.Id == colour);
        if (color.Id is null) throw new ArgumentException($"Unknown colour '{colour}'.", nameof(colour));
        return Render(picture, color.Color, size, loadPicture, badge, loadBadge);
    }

    /// <summary>
    /// Render in an arbitrary colour (the dialog's neutral grey tiles); the id-based overload is the public face. A
    /// <paramref name="badge"/> (<see cref="ShortcutBadges"/>) is drawn last, in the bottom-right corner: the real icon
    /// of what the shortcut opens, from <paramref name="loadBadge"/> (null for <see cref="ShortcutBadges.Load"/>).
    /// </summary>
    internal static Bitmap Render(string picture, Color color, int size, Func<string, int, Bitmap> loadPicture,
        string? badge = null, Func<string, int, Bitmap?>? loadBadge = null)
    {
        if (!IsPicture(picture)) throw new ArgumentException($"Unknown picture '{picture}'.", nameof(picture));
        if (badge is not null && !ShortcutBadges.IsBadge(badge)) throw new ArgumentException($"Unknown badge '{badge}'.", nameof(badge));

        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        try
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                var k = size / 64f;
                using (var back = new SolidBrush(Color.FromArgb((int)Math.Round(255 * .45), color)))
                using (var path = Rounded(18 * k, 4 * k, 42 * k, 42 * k, 9 * k))
                    g.FillPath(back, path);
                using (var front = new SolidBrush(color))
                using (var path = Rounded(4 * k, 18 * k, 42 * k, 42 * k, 9 * k))
                    g.FillPath(front, path);

                using var pic = loadPicture(picture, size);
                // Pixel-rect overload with flipped edge tiles, so bicubic sampling doesn't bleed transparent edge pixels in.
                using var attrs = new ImageAttributes();
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(pic, new Rectangle(0, 0, size, size), 0, 0, pic.Width, pic.Height, GraphicsUnit.Pixel, attrs);
            }
            // After the tile's Graphics is gone: the badge edits the bitmap's pixels to cut its outline.
            if (badge is not null) ShortcutBadges.Apply(bmp, badge, loadBadge ?? ShortcutBadges.Load);
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }

    /// <summary>
    /// A <paramref name="target"/>-pixel square preview: rendered at the nearest icon size at or above it and scaled down,
    /// because the picture sources only exist at <see cref="Sizes"/>. The caller disposes it.
    /// </summary>
    internal static Bitmap Thumbnail(string picture, Color color, int target, Func<string, int, Bitmap>? loadPicture = null,
        string? badge = null, Func<string, int, Bitmap?>? loadBadge = null)
    {
        var size = Sizes.FirstOrDefault(s => s >= target);
        if (size == 0) size = Sizes[^1];
        using var full = Render(picture, color, size, loadPicture ?? LoadPicture, badge, loadBadge);
        if (size == target) return new Bitmap(full);
        var bmp = new Bitmap(target, target, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        g.DrawImage(full, new Rectangle(0, 0, target, target));
        return bmp;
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

    public static byte[] ComposeIco(string picture, string colour, Func<string, int, Bitmap> loadPicture,
        string? badge = null, Func<string, int, Bitmap?>? loadBadge = null)
    {
        var frames = new List<IcoFile.Frame>();
        foreach (var size in Sizes)
        {
            using var bmp = Render(picture, colour, size, loadPicture, badge, loadBadge);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            frames.Add(new IcoFile.Frame(size, size, ms.ToArray()));
        }
        using var output = new MemoryStream();
        IcoFile.Write(output, frames);
        return output.ToArray();
    }

    /// <summary>The cached icon for this picture, colour and badge, composed first when it isn't there yet.</summary>
    public static string EnsureIcon(ClauderooPaths paths, string picture, string colour,
        Func<string, int, Bitmap>? loadPicture = null, string? badge = null, Func<string, int, Bitmap?>? loadBadge = null)
    {
        if (!IsPicture(picture)) throw new ArgumentException($"Unknown picture '{picture}'.", nameof(picture));
        if (Colors.All(c => c.Id != colour)) throw new ArgumentException($"Unknown colour '{colour}'.", nameof(colour));
        if (badge is not null && !ShortcutBadges.IsBadge(badge)) throw new ArgumentException($"Unknown badge '{badge}'.", nameof(badge));
        var dir = paths.IconsDir;
        var file = Path.Combine(dir, FileName(picture, colour, badge));
        if (File.Exists(file) && new FileInfo(file).Length > 0) return file; // a zero-byte file is a failed earlier write
        Directory.CreateDirectory(dir);
        AtomicFile.WriteAllBytes(file, ComposeIco(picture, colour, loadPicture ?? LoadPicture, badge, loadBadge));
        return file;
    }

    /// <summary>
    /// The white picture at <paramref name="size"/>, placed on the tile: a quick pick's embedded PNG, or a Fluent icon drawn
    /// to the same contract (<see cref="FluentIcons.RenderPicture"/>), so both get the same colour, shape and layering.
    /// </summary>
    internal static Bitmap LoadPicture(string picture, int size) =>
        FluentIcons.TryParseKey(picture, out var icon) ? FluentIcons.RenderPicture(icon, size) : LoadEmbedded(picture, size);

    private static Bitmap LoadEmbedded(string picture, int size)
    {
        var name = $"Clauderoo.Tray.Icons.Shortcut.{picture}-{size}.png";
        using var s = typeof(ShortcutIcons).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded resource {name}.");
        using var img = new Bitmap(s);
        return new Bitmap(img); // detached from the stream
    }
}
