using System.Windows;
using System.Windows.Media;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

/// <summary>Helpers for tests of WPF windows (run on the WPF thread, see <see cref="Sta.RunWpf"/>).</summary>
internal static class WpfWindowTestUtil
{
    /// <summary>Shows the window off screen, without taking the focus or a taskbar button, and lets it load.</summary>
    public static void ShowOffScreen(Window w, Backdrop backdrop = Backdrop.None)
    {
        w.Left = -20000;
        w.Top = -20000;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.ShowActivated = false;
        w.ShowInTaskbar = false;
        WpfHost.ShowModeless(w, backdrop);
        Sta.DoEvents();
    }

    /// <summary>Lets the dispatcher run until <paramref name="done"/>, or fails after <paramref name="seconds"/>.</summary>
    public static void PumpUntil(Func<bool> done, double seconds = 10)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, "Timed out waiting for the window.");
            Sta.DoEvents();
            Thread.Sleep(5);
        }
    }

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }
}
