using System.Drawing;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

public class ShortcutIconsTests
{
    // A white square of half the icon's size, centred on transparent.
    private static Bitmap Fake(string id, int size)
    {
        var b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.Transparent);
        g.FillRectangle(Brushes.White, size / 4, size / 4, size / 2, size / 2);
        return b;
    }

    private static void Near(Color expected, Color actual, int tol = 3)
    {
        Assert.InRange(actual.R, expected.R - tol, expected.R + tol);
        Assert.InRange(actual.G, expected.G - tol, expected.G + tol);
        Assert.InRange(actual.B, expected.B - tol, expected.B + tol);
    }

    [Fact]
    public void Lists_MatchSpec()
    {
        Assert.Equal("rocket leaf cat coffee planet star bolt flame moon sun mountain wave flower music game book code bug gear heart".Split(' '),
            ShortcutIcons.Pictures.Select(p => p.Id));
        Assert.Equal(20, ShortcutIcons.Pictures.Count);
        Assert.Equal("Rocket", ShortcutIcons.Pictures[0].Name);
        Assert.Equal("terracotta ocean forest plum amber teal rose indigo slate lime coral sky grape mustard mint ruby cocoa magenta steel graphite".Split(' '),
            ShortcutIcons.Colors.Select(c => c.Id));
        Assert.Equal(("ocean", "Ocean"), (ShortcutIcons.Colors[1].Id, ShortcutIcons.Colors[1].Name));
        Assert.Equal(Color.FromArgb(0x3B, 0x82, 0xC4).ToArgb(), ShortcutIcons.Colors[1].Color.ToArgb());
        Assert.Equal(Color.FromArgb(0x3F, 0x46, 0x50).ToArgb(), ShortcutIcons.Colors[19].Color.ToArgb());
    }

    [Fact]
    public void Render_FrontSquareIsTheColour()
    {
        using var bmp = ShortcutIcons.Render("code", "ocean", 256, Fake);
        Near(Color.FromArgb(0x3B, 0x82, 0xC4), bmp.GetPixel(60, 225)); // inside the front square, clear of the picture
        Assert.Equal(255, bmp.GetPixel(60, 225).A);
    }

    [Fact]
    public void Render_ArbitraryColour_FillsFrontSquare()
    {
        var grey = Color.FromArgb(0x8A, 0x8F, 0x98);
        using var bmp = ShortcutIcons.Render("code", grey, 256, Fake);
        Near(grey, bmp.GetPixel(40, 230));
        Assert.Throws<ArgumentException>(() => ShortcutIcons.Render("nope", grey, 32, Fake));
    }

    [Theory]
    [InlineData(28)]
    [InlineData(32)]
    [InlineData(64)]
    public void Thumbnail_IsTheRequestedSize(int target)
    {
        using var bmp = ShortcutIcons.Thumbnail("code", Color.Gray, target, Fake);
        Assert.Equal(new Size(target, target), bmp.Size);
        Assert.True(bmp.GetPixel(target / 2, target / 2).A > 0);          // the picture, inside the front square
        Assert.Equal(255, bmp.GetPixel(target / 5, target * 4 / 5).A);    // front square, clear of the picture
    }

    [Fact]
    public void Render_BackSquareIsTranslucent()
    {
        using var bmp = ShortcutIcons.Render("code", "ocean", 256, Fake);
        var p = bmp.GetPixel(200, 30); // back square's upper-right, outside the front square
        Assert.InRange(p.A, 90, 140);
        Near(Color.FromArgb(0x3B, 0x82, 0xC4), p);
    }

    [Fact]
    public void Render_CornerTransparent()
    {
        using var bmp = ShortcutIcons.Render("code", "ocean", 256, Fake);
        Assert.True(bmp.GetPixel(0, 255).A < 10);
        Assert.True(bmp.GetPixel(255, 0).A < 10);
    }

    [Fact]
    public void ComposeIco_HasFiveSizes()
    {
        var frames = IcoFile.Read(ShortcutIcons.ComposeIco("code", "ocean", Fake));
        Assert.Equal([16, 24, 32, 48, 256], frames.Select(f => f.Width));
    }

    [Fact]
    public void EnsureIcon_PathAndReuse()
    {
        using var h = new TempHome();
        var path = ShortcutIcons.EnsureIcon(h.Paths, "code", "ocean", Fake);
        Assert.Equal(Path.Combine(h.Paths.Root, "icons"), h.Paths.IconsDir);
        Assert.Equal(Path.Combine(h.Paths.IconsDir, "code-ocean.ico"), path);
        Assert.True(File.Exists(path));
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = File.GetLastWriteTimeUtc(path);
        Assert.Equal(path, ShortcutIcons.EnsureIcon(h.Paths, "code", "ocean", Fake));
        Assert.Equal(before, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void EnsureIcon_RegeneratesDeleted()
    {
        using var h = new TempHome();
        var path = ShortcutIcons.EnsureIcon(h.Paths, "code", "ocean", Fake);
        File.Delete(path);
        ShortcutIcons.EnsureIcon(h.Paths, "code", "ocean", Fake);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void EnsureIcon_ZeroByteFile_IsRegenerated()
    {
        using var h = new TempHome();
        Directory.CreateDirectory(h.Paths.IconsDir);
        var path = Path.Combine(h.Paths.IconsDir, "code-ocean.ico");
        File.WriteAllBytes(path, []);
        Assert.Equal(path, ShortcutIcons.EnsureIcon(h.Paths, "code", "ocean", Fake));
        Assert.True(new FileInfo(path).Length > 0);
    }

    [Fact]
    public void UnknownIds_Throw()
    {
        using var h = new TempHome();
        Assert.Throws<ArgumentException>(() => ShortcutIcons.EnsureIcon(h.Paths, "nope", "ocean", Fake));
        Assert.Throws<ArgumentException>(() => ShortcutIcons.EnsureIcon(h.Paths, "code", "nope", Fake));
        Assert.Throws<ArgumentException>(() => ShortcutIcons.Render("nope", "ocean", 32, Fake));
    }
}
