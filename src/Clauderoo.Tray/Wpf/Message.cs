using System.Windows;
using WpfWindow = System.Windows.Window;

namespace Clauderoo.Tray.Themed;

/// <summary>
/// A message box in the app's theme (WPF-UI), the replacement for <c>MessageBox.Show</c> in the WPF windows.
/// Same buttons, icons and answers as the system one; Esc or the X answers Cancel (else No, else OK).
/// </summary>
internal static class Message
{
    /// <param name="owner">
    /// What to stack above and centre on: a WinForms window (<see cref="IWin32Window"/>), a WPF window, or null (then it
    /// is centred on the screen and on top, as the tray needs).
    /// </param>
    /// <param name="defaultResult">The button that takes Enter; the first one when it isn't among the buttons.</param>
    public static MessageBoxResult Show(object? owner, string text, string caption,
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var w = new MessageWindow(text, caption, buttons, icon, defaultResult);
        Open(w, owner);
        return w.Result;
    }

    /// <summary>
    /// A question answered with a verb, as Windows' own dialogs do (C-22): <paramref name="primary"/> ("Remove", "Delete")
    /// on the right in the accent, and <paramref name="cancel"/> to its left. True when the verb was chosen. Destructive:
    /// Cancel takes Enter and the focus, so Enter never destroys anything. Esc and the X answer Cancel.
    /// </summary>
    /// <param name="heading">An optional short question above the text, in the heading style.</param>
    public static bool Confirm(object? owner, string? heading, string text, string primary, bool destructive = false,
        string caption = MessageWindow.AppCaption, string cancel = "Cancel", MessageBoxImage icon = MessageBoxImage.Warning)
    {
        var w = new MessageWindow(heading, text, caption, primary, cancel, destructive, icon);
        Open(w, owner);
        return w.Result == MessageBoxResult.OK;
    }

    private static void Open(MessageWindow w, object? owner)
    {
        switch (owner)
        {
            case WpfWindow { IsVisible: true } wpf:
                w.Owner = wpf;
                w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                WpfHost.ShowDialog(w);
                break;
            case IWin32Window win32 when win32.Handle != IntPtr.Zero:
                w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                WpfHost.ShowDialog(w, win32.Handle);
                break;
            default:
                w.Topmost = true;
                WpfHost.ShowDialog(w);
                break;
        }
    }
}
