using Wpf.Ui.Controls;

namespace Clauderoo.Tray;

/// <summary>
/// The base of every WPF window in the tray. <b>All new windows must derive from it</b> (a test checks the Tray
/// assembly for any that don't).
/// <para>
/// Its constructor starts WPF (<see cref="WpfHost.EnsureStarted"/>) before the derived constructor's
/// InitializeComponent runs: a window's StaticResource styles (Styles.xaml) need the application's resources while it
/// is being built, and WPF otherwise starts only on the first <see cref="WpfHost.ShowModeless"/> or ShowDialog, after
/// the window exists. Construct windows on the tray's UI thread, as EnsureStarted requires.
/// </para>
/// <para>
/// It is a WPF-UI <see cref="FluentWindow"/>, as the design asks of new windows: FluentWindow extends the frame into the
/// client area, which the Mica and Acrylic materials need to show through, and WpfHost sets its WindowBackdropType.
/// Windows put a WPF-UI TitleBar at the top (ExtendsContentIntoTitleBar).
/// </para>
/// </summary>
internal abstract class ClauderooWindow : FluentWindow
{
    protected ClauderooWindow() => WpfHost.EnsureStarted();
}
