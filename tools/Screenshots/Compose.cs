// Compose: turns a window's rendered client area into the picture the docs and the promo video use: the window alone, cut
// to its rounded corners on a transparent surround, with the 1 px edge Windows 11 draws around it, and (docs only) a soft
// shadow baked in with transparent padding, so a window doesn't melt into GitHub's light or dark page.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Clauderoo.Tray;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Brushes = System.Windows.Media.Brushes;

static class Compose
{
    /// <summary>Windows 11's window corner (DWMWCP_ROUND): 8 DIP.</summary>
    public const double WindowRadius = 8;
    /// <summary>Windows 11's menu corner (DWMWCP_ROUNDSMALL, what the tray menu asks for): 4 DIP.</summary>
    public const double MenuRadius = 4;

    /// <summary>The docs shadow: one for every picture. Padding is what the blur needs on each side.</summary>
    public const double ShadowPadding = 32;
    static DropShadowEffect DocsShadow() => new() { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.28, Color = Colors.Black };

    /// <summary>The 1 px edge DWM draws around a window in each theme (about Windows 11's own: a faint dark line on a light
    /// window, a faint light one on a dark window).</summary>
    public static WpfColor WindowEdge(bool dark) => dark ? WpfColor.FromArgb(34, 255, 255, 255) : WpfColor.FromArgb(30, 0, 0, 0);

    /// <summary>
    /// The window's pixels (<paramref name="raw"/>, rendered at <paramref name="scale"/>), with transparent corners of
    /// <paramref name="radius"/> DIP and an edge of one device pixel in <paramref name="edge"/> (null: none); with
    /// <paramref name="shadow"/>, the docs shadow around it on <see cref="ShadowPadding"/> of transparent padding.
    /// </summary>
    public static BitmapSource Finish(BitmapSource raw, double scale, double radius, WpfColor? edge, bool shadow)
    {
        var w = raw.PixelWidth / scale;
        var h = raw.PixelHeight / scale;
        var pad = shadow ? ShadowPadding : 0;
        var shape = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius);

        var window = new Grid { Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        if (shadow)
            window.Children.Add(new Border { CornerRadius = new CornerRadius(radius), Background = Brushes.Black, Effect = DocsShadow() });
        var image = new WpfImage { Source = raw, Width = w, Height = h, Stretch = Stretch.Fill, Clip = shape };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        window.Children.Add(image);
        if (edge is { } c)
        {
            // Inside the edge of the picture, as DWM's border lies on the window's outermost pixels.
            var t = 1 / scale;
            window.Children.Add(new System.Windows.Shapes.Path
            {
                Data = new RectangleGeometry(new Rect(t / 2, t / 2, w - t, h - t), Math.Max(0, radius - t / 2), Math.Max(0, radius - t / 2)),
                Stroke = new SolidColorBrush(c), StrokeThickness = t,
            });
        }

        var root = new Grid { Width = w + 2 * pad, Height = h + 2 * pad, Background = Brushes.Transparent };
        window.Margin = new Thickness(pad);
        root.Children.Add(window);
        var size = new System.Windows.Size(root.Width, root.Height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();

        var rtb = new RenderTargetBitmap((int)Math.Round(root.Width * scale), (int)Math.Round(root.Height * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>A WinForms bitmap as a WPF one, at <paramref name="scale"/> (its pixels per DIP).</summary>
    public static BitmapSource FromGdi(System.Drawing.Bitmap bmp, double scale)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;
        var decoded = BitmapFrame.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var dpi = 96 * scale;
        var src = new FormatConvertedBitmap(decoded, PixelFormats.Pbgra32, null, 0);
        var stride = src.PixelWidth * 4;
        var pixels = new byte[stride * src.PixelHeight];
        src.CopyPixels(pixels, stride, 0);
        var result = BitmapSource.Create(src.PixelWidth, src.PixelHeight, dpi, dpi, PixelFormats.Pbgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    public static void SavePng(BitmapSource bmp, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>The window's client area as RenderTargetBitmap sees it, at <paramref name="scale"/>.</summary>
    public static BitmapSource RenderWindow(Window w, double scale)
    {
        w.UpdateLayout();
        var width = (int)Math.Ceiling(w.ActualWidth * scale);
        var height = (int)Math.Ceiling(w.ActualHeight * scale);
        var rtb = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(w);
        rtb.Freeze();
        return rtb;
    }

    public static bool IsDark => ThemeService.IsDark;
}
