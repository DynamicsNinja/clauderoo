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

    /// <summary>Sends a key press (down and up, preview and bubbling) to <paramref name="target"/>.</summary>
    public static void PressKey(UIElement target, System.Windows.Input.Key key)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("Show the window first.");
        foreach (var routed in new[] { System.Windows.Input.Keyboard.PreviewKeyDownEvent, System.Windows.Input.Keyboard.KeyDownEvent,
                     System.Windows.Input.Keyboard.PreviewKeyUpEvent, System.Windows.Input.Keyboard.KeyUpEvent })
            target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = routed });
    }

    /// <summary>Clicks a button as a mouse or key would: raises its Click.</summary>
    public static void Click(System.Windows.Controls.Primitives.ButtonBase b) =>
        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>The text buttons Tab reaches, in order, walking from <paramref name="start"/> until it comes round again.</summary>
    public static List<string> TabButtons(UIElement start)
    {
        var seen = new List<string>();
        UIElement? cur = start;
        for (var i = 0; i < 60; i++)
        {
            cur.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            cur = System.Windows.Input.FocusManager.GetFocusedElement(System.Windows.Input.FocusManager.GetFocusScope(start)) as UIElement;
            if (cur == null || cur == start) break;
            if (cur is System.Windows.Controls.Button { Content: string s } && !seen.Contains(s)) seen.Add(s);
        }
        return seen;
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
