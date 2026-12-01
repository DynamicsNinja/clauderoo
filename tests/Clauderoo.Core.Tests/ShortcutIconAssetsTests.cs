using System.Drawing;
using System.Reflection;

namespace Clauderoo.Core.Tests;

public class ShortcutIconAssetsTests
{
    private static readonly string[] Ids =
        "rocket leaf cat coffee planet star bolt flame moon sun mountain wave flower music game book code bug gear heart".Split(' ');
    private static readonly int[] Sizes = { 16, 24, 32, 48, 256 };

    [Fact]
    public void EveryPictureAndSize_IsEmbedded_TransparentWithWhite()
    {
        var asm = typeof(Clauderoo.Tray.AppIcons).Assembly;
        foreach (var id in Ids)
            foreach (var size in Sizes)
            {
                var name = $"Clauderoo.Tray.Icons.Shortcut.{id}-{size}.png";
                using var s = asm.GetManifestResourceStream(name);
                Assert.True(s != null, $"missing resource {name}");
                using var bmp = new Bitmap(s!);
                Assert.Equal(size, bmp.Width);
                Assert.Equal(size, bmp.Height);
                Assert.Equal(0, bmp.GetPixel(0, 0).A);
                bool white = false;
                for (int y = 0; y < size && !white; y++)
                    for (int x = 0; x < size && !white; x++)
                    {
                        var p = bmp.GetPixel(x, y);
                        white = p.A > 200 && p.R > 230 && p.G > 230 && p.B > 230;
                    }
                Assert.True(white, $"{name} has no opaque white pixel");
            }
    }
}
