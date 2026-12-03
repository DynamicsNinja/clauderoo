using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace Clauderoo.Tray;

/// <summary>
/// The base of every WPF window in the tray. <b>All new windows must derive from it</b> (a test checks the Tray
/// assembly for any that don't).
/// <para>
/// Its constructor starts WPF (<see cref="WpfHost.EnsureStarted"/>) before the base constructors and the derived
/// constructor's InitializeComponent run: a window's StaticResource styles (Styles.xaml) need the application's resources while it
/// is being built, and WPF otherwise starts only on the first <see cref="WpfHost.ShowModeless"/> or ShowDialog, after
/// the window exists. Construct windows on the tray's UI thread, as EnsureStarted requires. Derived classes must not
/// use field initializers that need the application's resources (styles, tokens, brushes): field initializers run
/// before the base constructor chain, so before WPF has started.
/// </para>
/// <para>
/// It is a WPF-UI <see cref="FluentWindow"/>, as the design asks of new windows: FluentWindow extends the frame into the
/// client area, which the Mica and Acrylic materials need to show through, and WpfHost sets its WindowBackdropType.
/// Windows put a WPF-UI TitleBar at the top (ExtendsContentIntoTitleBar).
/// </para>
/// <para>
/// The dialog template (Styles.xaml, "Dialogs") relies on two things done here for every window: the app icon on the
/// window and its TitleBar (audit C-03), and the control named by <see cref="Dialog.FocusOnOpenProperty"/> focused once
/// the window is loaded (audit C-06).
/// </para>
/// </summary>
internal abstract class ClauderooWindow : FluentWindow
{
    // WPF must start before FluentWindow's (and Window's) constructor runs: they look the window's style up in the
    // application's resources and register it in Application.Windows. A constructor body runs too late, after the
    // base constructors, so WPF is started while the chained constructor's argument is evaluated, which comes first.
    protected ClauderooWindow() : this(WpfHost.StartedToken()) { }

    private ClauderooWindow(object? started)
    {
        Loaded += (_, _) => Dialog.GetFocusOnOpen(this)?.Focus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowIcons.Apply(this, FindTitleBar(this));
    }

    /// <summary>The window's WPF-UI TitleBar: the first one in its content, searched breadth first.</summary>
    internal static TitleBar? FindTitleBar(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is TitleBar bar) return bar;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) queue.Enqueue(child);
        }
        return null;
    }
}
