using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;

namespace Clauderoo.Tray;

/// <summary>The tray icon on a WPF window's title bar and taskbar button, as the old forms had it.</summary>
internal static class WindowIcons
{
    public static void Apply(Window window, TitleBar? bar)
    {
        try
        {
            using var icon = AppIcons.Load(AppIconState.Normal, SystemParameters.HighContrast);
            var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze(); // a copy of the pixels: the GDI icon can go
            window.Icon = source;
            if (bar != null) bar.Icon = new ImageIcon { Source = source };
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // No icon is better than no window.
        }
    }
}
