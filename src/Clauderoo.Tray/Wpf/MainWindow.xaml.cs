using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfContextMenu = System.Windows.Controls.ContextMenu;

namespace Clauderoo.Tray;

/// <summary>
/// The main window: profiles and app pages in a sidebar, the profile's header, usage, tabs and page, and the Ctrl+K
/// command bar. One per tray; <see cref="Open"/> shows it (or brings it to the front) on a profile, tab or page.
/// The state and the rules are <see cref="MainShellModel"/>'s and <see cref="CommandBarModel"/>'s.
/// <para>Keys: Enter starts a session when the focus is on the profile list or the header, and saves the page when the
/// focus is in one of its fields (as the old window's Save); Ctrl+Enter starts a session, Ctrl+S saves, Ctrl+N is New
/// profile, Ctrl+K opens the command bar. F2 renames and Delete removes the profile picked in the list.</para>
/// </summary>
internal partial class MainWindow : ClauderooWindow
{
    private readonly ShellServices _s;
    private readonly CommandBarModel _bar;
    private readonly DispatcherTimer _runningTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _folderCheckTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _syncing;
    private bool _runningBusy; // a background read of the running sessions is in flight
    private IInputElement? _beforeBar;

    /// <param name="prompts">The actions' dialogs (tests); default: the real ones, owned by this window.</param>
    /// <param name="tab">Makes a profile tab by key (tests); default <see cref="ShellPages.ProfileTab"/>.</param>
    /// <param name="app">Makes an app page by key (tests); default <see cref="ShellPages.AppPage"/>.</param>
    public MainWindow(ShellServices services, IShellPrompts? prompts = null,
        Func<string, IShellPage>? tab = null, Func<string, IShellPage>? app = null)
    {
        _s = services;
        ShellPages.Services = services;
        AskLeave = DefaultAskLeave ?? (question => ToLeaveAnswer(ThemedMessage.Show(this, question, MainShellModel.LeaveCaption,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question)));
        Model = new MainShellModel(services, q => AskLeave(q), prompts ?? new WindowPrompts(this), tab, app)
        {
            ShowError = ShowError,
        };
        // Pages that saved something right away: the sidebar, header and tab counts follow (the page stays).
        services.ProfilesChanged = () =>
        {
            if (Dispatcher.CheckAccess()) Model.ProfilesChanged();
            else Dispatcher.BeginInvoke(Model.ProfilesChanged);
        };
        Model.RefreshRunning = RefreshRunning;
        _bar = new CommandBarModel(services.Pm, services.Now, services.DirExists);
        InitializeComponent();
        DataContext = Model;

        InputBindings.Add(new KeyBinding(new Relay(() => Guard(Model.NewProfile), () => !IsCommandBarOpen), Key.N, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Relay(OpenCommandBar), Key.K, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Relay(() => Guard(() => { if (Model.SaveRevertVisible) Model.Save(); }), () => !IsCommandBarOpen),
            Key.S, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Relay(StartSession, () => !IsCommandBarOpen), Key.Enter, ModifierKeys.Control));
        KeyDown += OnWindowKey;

        ProfileList.ContextMenu = ProfileMenu();
        Model.PropertyChanged += OnModelChanged;
        _runningTimer.Tick += (_, _) => RefreshRunning();
        _folderCheckTimer.Tick += (_, _) => _ = _bar.RefreshFolders();
        Loaded += (_, _) =>
        {
            RefreshRunning();
            _runningTimer.Start();
            _bar.Reload();
            _ = _bar.RefreshFolders();
            _folderCheckTimer.Start();
        };
        SizeChanged += (_, _) => AlignCommandBarButton();
        Loaded += (_, _) => Dispatcher.BeginInvoke(AlignCommandBarButton, DispatcherPriority.Loaded);
        Closing += OnClosing;
        Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnEndSession);
        Closed += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
            _runningTimer.Stop();
            _folderCheckTimer.Stop();
            Model.PropertyChanged -= OnModelChanged;
            Model.Detach();
        };
    }

    public MainShellModel Model { get; }

    /// <summary>Test hook: when set, the default of <see cref="AskLeave"/> for new windows (so a forgotten answer fails, not hangs).</summary>
    internal static Func<string, LeaveAnswer>? DefaultAskLeave { get; set; }

    /// <summary>Asks "Save changes to x?" with Yes, No and Cancel (a message box); tests replace it.</summary>
    internal Func<string, LeaveAnswer> AskLeave { get; set; }

    /// <summary>The message box's answer to the leave question: Yes saves, No throws the edits away, else Cancel.</summary>
    internal static LeaveAnswer ToLeaveAnswer(MessageBoxResult r) => r switch
    {
        MessageBoxResult.Yes => LeaveAnswer.Save,
        MessageBoxResult.No => LeaveAnswer.Discard,
        _ => LeaveAnswer.Cancel,
    };

    /// <summary>Collapsed for an empty string (the result line's link).</summary>
    public static IValueConverter NonEmptyToVisible { get; } = new NonEmptyConverter();

    /// <summary>
    /// Shows the window (Mica) or brings it to the front, on <paramref name="profile"/> and <paramref name="page"/>: a
    /// profile tab ("account", "folders", "env", "sharing") or an app page ("folders-launcher", "conversations",
    /// "auto-switch", "settings"). Asks first when the page shown has unsaved edits. No profile and no page: the profile
    /// shown, or the first.
    /// </summary>
    public void Open(string? profile = null, string? page = null)
    {
        BringToFront();
        Guard(() => Model.Open(profile, page));
    }

    /// <summary>The tray's New profile… while the window is open: the window's own (Ctrl+N), in front.</summary>
    public void NewProfile()
    {
        BringToFront();
        Guard(Model.NewProfile);
    }

    /// <summary>
    /// A profile the tray created (see <see cref="MainShellModel.ShowNewProfile"/>), shown in front. False when it
    /// wasn't (the page shown kept its unsaved edits).
    /// </summary>
    public bool ShowNewProfile(NewProfileResult made, SyncReport report)
    {
        BringToFront();
        var shown = false;
        Guard(() => shown = Model.ShowNewProfile(made, report));
        return shown;
    }

    private void BringToFront()
    {
        if (!IsVisible) WpfHost.ShowModeless(this);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (ShowActivated) Activate();
    }

    /// <summary>The profile list changed elsewhere (default, auto-switch, a new profile): the window follows.</summary>
    public void RefreshList() => Guard(Model.RefreshList);

    // ---------- the model drives the lists ----------

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnModelChanged(sender, e));
            return;
        }
        if (e.PropertyName is "" or null or nameof(MainShellModel.Status)) AnnounceStatus();
        // The pills, the name or the default button changed: the name's room is worked out again once laid out.
        if (e.PropertyName is "" or null or nameof(MainShellModel.Labels))
            Dispatcher.BeginInvoke(FitHeader, DispatcherPriority.Loaded);
        if (e.PropertyName is "" or null)
        {
            SyncLists();
            // A new page opens at its top, never part-way down where the last one was scrolled (B-20).
            if (!ReferenceEquals(_shownPage, Model.Page))
            {
                _shownPage = Model.Page;
                PageScroller.ScrollToHome();
            }
        }
    }

    private IShellPage? _shownPage;
    private string _announced = "";

    /// <summary>Has a screen reader read a new result (B-21: results are the footer's now). Tests replace it.</summary>
    internal Action<UIElement> Announce { get; set; } = FieldMessage.Announce;

    // Each new, non-empty result is read out once (the model raises "" for many other changes too).
    private void AnnounceStatus()
    {
        var status = Model.Status;
        if (status == _announced) return;
        _announced = status;
        if (status.Length > 0) Announce(StatusText);
    }

    // ---------- the header in a narrow window (B-18) ----------

    /// <summary>Below this header width, Set as default shows its star only (its name is the tooltip).</summary>
    internal const double CompactHeaderWidth = 560;

    internal bool HeaderIsCompact { get; private set; }

    private void OnHeaderSize(object sender, SizeChangedEventArgs e) => FitHeader();

    // The name trims before the pills: it gets what the pills leave. Narrow: Set as default loses its words, not its
    // access key (the label stays in the tree at no width).
    private void FitHeader()
    {
        var compact = HeaderPanel.ActualWidth > 0 && HeaderPanel.ActualWidth < CompactHeaderWidth;
        if (compact != HeaderIsCompact)
        {
            HeaderIsCompact = compact;
            DefaultLabel.MaxWidth = compact ? 0 : double.PositiveInfinity;
            DefaultIcon.Margin = compact ? new Thickness(0) : new Thickness(0, 0, 6, 0);
            DefaultButton.Padding = compact ? new Thickness(0) : new Thickness(12, 0, 12, 0);
            DefaultButton.Width = compact ? DefaultButton.MinHeight : double.NaN;
        }
        HeaderLabels.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var room = HeaderTitleRow.ActualWidth - HeaderLabels.DesiredSize.Width;
        HeaderTitle.MaxWidth = room > 0 ? room : 0;
    }

    // ---------- the title bar's search, on the main column (B-25) ----------

    // The Ctrl+K button starts where the page's content starts (the sidebar's width plus the page margin), as wide as
    // fits up to 400; the title bar puts its centre content after the app's name, so the offset is worked out here.
    internal const double CommandBarMaxWidth = 400;

    internal void AlignCommandBarButton()
    {
        if (VisualTreeHelper.GetParent(CommandBarButton) is not UIElement host || !host.IsVisible || !MainArea.IsVisible) return;
        var hostLeft = host.TranslatePoint(new System.Windows.Point(0, 0), this).X;
        var contentLeft = MainArea.TranslatePoint(new System.Windows.Point(0, 0), this).X;
        var left = Math.Max(0, contentLeft - hostLeft);
        if (Math.Abs(CommandBarButton.Margin.Left - left) > 0.5) CommandBarButton.Margin = new Thickness(left, 0, 0, 0);
        // As wide as fits before the caption buttons (minimise, maximise, close), up to 400.
        var width = Math.Clamp(CaptionButtonsLeft() - (double)FindResource("SpaceL") - contentLeft, 0, CommandBarMaxWidth);
        if (double.IsNaN(CommandBarButton.Width) || Math.Abs(CommandBarButton.Width - width) > 0.5) CommandBarButton.Width = width;
    }

    private void OnMainAreaSize(object sender, SizeChangedEventArgs e) => AlignCommandBarButton();

    /// <summary>
    /// Where the title bar's caption buttons (minimise, maximise, close) start: measured from WPF-UI's TitleBarButtons;
    /// before they're laid out, the window's width less three 46 px Windows caption buttons.
    /// </summary>
    private double CaptionButtonsLeft()
    {
        var left = double.PositiveInfinity;
        foreach (var b in Descendants(AppTitleBar).OfType<Wpf.Ui.Controls.TitleBarButton>())
            if (b.IsVisible && b.ActualWidth > 0) left = Math.Min(left, b.TranslatePoint(new System.Windows.Point(0, 0), this).X);
        return double.IsPositiveInfinity(left) ? ActualWidth - 3 * 46 : left;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    // The sidebar and the tabs follow the model; done here, after the model changed, so a refused move snaps back.
    // A list is replaced only when the model made a new one (profiles came or went), so focus stays on its row.
    private void SyncLists()
    {
        _syncing = true;
        try
        {
            if (!ReferenceEquals(ProfileList.ItemsSource, Model.Profiles)) ProfileList.ItemsSource = Model.Profiles;
            if (!ReferenceEquals(AppList.ItemsSource, Model.AppItems)) AppList.ItemsSource = Model.AppItems;
            if (!ReferenceEquals(TabList.ItemsSource, Model.Tabs)) TabList.ItemsSource = Model.Tabs;
            var p = Model.Profiles.FirstOrDefault(x => x.Name == Model.SelectedProfile);
            if (!ReferenceEquals(ProfileList.SelectedItem, p)) ProfileList.SelectedItem = p;
            var a = Model.AppItems.FirstOrDefault(x => x.Key == Model.PageKey);
            if (!Equals(AppList.SelectedItem, a)) AppList.SelectedItem = a;
            var t = Model.Tabs.FirstOrDefault(x => x.Key == Model.TabKey);
            if (!Equals(TabList.SelectedItem, t)) TabList.SelectedItem = t;
        }
        finally { _syncing = false; }
    }

    private void OnProfilePicked(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || ProfileList.SelectedItem is not ShellProfileItem item) return;
        Guard(() => Model.SelectProfile(item.Name));
        SyncLists();
    }

    private void OnAppPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || AppList.SelectedItem is not ShellAppItem item) return;
        Guard(() => Model.OpenPage(item.Key));
        SyncLists();
    }

    private void OnTabPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || TabList.SelectedItem is not ShellTab tab) return;
        Guard(() => Model.SelectTab(tab.Key));
        SyncLists();
    }

    // ---------- keys ----------

    // Enter, after the focused control had its turn (buttons click, grids move): on the profile list or the header it
    // starts a session; in a page's field it saves the page when it has unsaved edits, as the old window's Save did.
    private void OnWindowKey(object sender, WpfKeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || IsCommandBarOpen) return;
        var focus = e.OriginalSource as DependencyObject ?? Keyboard.FocusedElement as DependencyObject;
        if (IsInside(focus, ProfileList) || IsInside(focus, HeaderPanel))
        {
            StartSession();
            e.Handled = true;
        }
        else if (IsInside(focus, PageHost))
        {
            if (Model.SaveRevertVisible) Guard(() => Model.Save());
            e.Handled = true;
        }
    }

    private void OnProfileListKey(object sender, WpfKeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.F2:
                if (Model.CanRename) Guard(Model.Rename);
                e.Handled = true;
                break;
            case Key.Delete:
                if (Model.CanRemove) Guard(Model.Remove);
                e.Handled = true;
                break;
        }
    }

    internal static bool IsInside(DependencyObject? element, DependencyObject owner)
    {
        for (var d = element; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, owner)) return true;
        return false;
    }

    // ---------- actions ----------

    private void OnStart(object sender, RoutedEventArgs e) => StartSession();

    private void StartSession() => Guard(() => Model.StartSession());

    private async void OnSetDefault(object sender, RoutedEventArgs e) => await Model.SetDefaultAsync();

    private async void OnRefreshUsage(object sender, RoutedEventArgs e) => await Model.RefreshUsageAsync();

    private void OnSave(object sender, RoutedEventArgs e) => Guard(() => Model.Save());

    private void OnRevert(object sender, RoutedEventArgs e) => Guard(Model.Revert);

    private void OnNewProfile(object sender, RoutedEventArgs e) => Guard(Model.NewProfile);

    private void OnStatusLink(object sender, RoutedEventArgs e) => Guard(Model.RunStatusLink);

    private volatile bool _sessionEnding;

    /// <summary>
    /// Windows is signing out or shutting down (raised on SystemEvents' thread): the window then closes without the
    /// leave question, which nobody would be there to answer. Internal: tests raise it.
    /// </summary>
    internal void OnSessionEnding(object? sender, Microsoft.Win32.SessionEndingEventArgs e) => _sessionEnding = true;

    private const int WM_ENDSESSION = 0x16;

    // WM_ENDSESSION with wParam 0: the sign-out or shutdown was cancelled (another app refused), so a later close asks
    // about unsaved edits again.
    private IntPtr OnEndSession(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_ENDSESSION && wParam == IntPtr.Zero) _sessionEnding = false;
        return IntPtr.Zero;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_sessionEnding) return;
        bool close = false;
        Guard(() => close = Model.CanClose());
        if (!close) e.Cancel = true;
    }

    // ---------- the profile menu: ⋯ in the header, and a right click on a profile in the list ----------

    internal WpfContextMenu ProfileMenu()
    {
        var rename = new WpfMenuItem { Header = "Rena_me…", InputGestureText = "F2" };
        var duplicate = new WpfMenuItem { Header = "_Duplicate…" };
        var remove = new WpfMenuItem { Header = "Remo_ve", InputGestureText = "Del" };
        ToolTipService.SetShowOnDisabled(remove, true);
        rename.Click += (_, _) => Guard(Model.Rename);
        duplicate.Click += (_, _) => Guard(Model.Duplicate);
        remove.Click += (_, _) => Guard(Model.Remove);
        var menu = new WpfContextMenu { Items = { rename, duplicate, new Separator(), remove } };
        // The window's UI font size (WPF-UI's menu style is smaller), on the menu and each item.
        foreach (var fe in new FrameworkElement[] { menu, rename, duplicate, remove })
            fe.SetBinding(FontSizeProperty, new System.Windows.Data.Binding(nameof(FontSize)) { Source = this });
        // Enabled as the old buttons were; a disabled Remove says why.
        menu.Opened += (_, _) => UpdateMenu(menu);
        UpdateMenu(menu);
        return menu;
    }

    internal void UpdateMenu(WpfContextMenu menu)
    {
        var items = menu.Items.OfType<WpfMenuItem>().ToList();
        items[0].IsEnabled = Model.CanRename;
        items[1].IsEnabled = Model.CanDuplicate;
        items[2].IsEnabled = Model.CanRemove;
        items[2].ToolTip = Model.RemoveWhy;
        System.Windows.Automation.AutomationProperties.SetHelpText(items[2], Model.RemoveWhy ?? "");
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var menu = MoreMenu ??= ProfileMenu();
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>The ⋯ button's menu (made on first use).</summary>
    internal WpfContextMenu? MoreMenu { get; private set; }

    // As the menu opens (right click, or the menu key): the profile under it is picked first, through the question when
    // the page has unsaved edits. Yes or No: the menu opens in the same gesture; Cancel: no menu.
    private void OnProfileMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var item = ItemsControl.ContainerFromElement(ProfileList, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (item?.DataContext is ShellProfileItem p && !PickForMenu(p.Name)) e.Handled = true;
        else if (ProfileList.ContextMenu is { } menu) UpdateMenu(menu);
    }

    /// <summary>Picks <paramref name="name"/> for the right-click menu; false when the question was cancelled.</summary>
    internal bool PickForMenu(string name)
    {
        var ok = false;
        Guard(() => ok = Model.SelectProfile(name));
        SyncLists();
        return ok;
    }

    // ---------- running sessions ----------

    // Re-reads, off the UI thread, which profiles have clauderoo-started sessions running. The sessions file is read
    // under a machine-wide lock that can take seconds; when it can't tell, the last shown counts stay.
    private void RefreshRunning()
    {
        if (_runningBusy || !IsLoaded) return;
        _runningBusy = true;
        var tryRunning = _s.TryRunning;
        Task.Run(() =>
        {
            IReadOnlyList<RunningSession>? now;
            try { now = tryRunning(null); }
            catch (Exception) { now = null; }
            Dispatcher.BeginInvoke(() =>
            {
                _runningBusy = false;
                if (now != null && IsLoaded) Model.ApplyRunning(now);
            });
        });
    }

    // ---------- the command bar ----------

    internal bool IsCommandBarOpen => CommandBarPanel.Visibility == Visibility.Visible;

    private void OnCommandBarButton(object sender, RoutedEventArgs e) => OpenCommandBar();

    /// <summary>Opens the command bar (Ctrl+K), empty, with the search box focused; the focus comes back when it closes.</summary>
    internal void OpenCommandBar()
    {
        if (!IsCommandBarOpen) _beforeBar = Keyboard.FocusedElement;
        Guard(_bar.Reload); // once per opening; typing reads nothing from disk
        CommandBarSearch.Text = "";
        FillCommands();
        CommandBarPanel.Visibility = Visibility.Visible;
        CommandBarSearch.Focus();
        Keyboard.Focus(CommandBarSearch);
    }

    /// <summary>Closes the bar and puts the focus back where it was.</summary>
    internal void CloseCommandBar()
    {
        if (!IsCommandBarOpen) return;
        CommandBarPanel.Visibility = Visibility.Collapsed;
        if (_beforeBar is UIElement { IsVisible: true } back) Keyboard.Focus(back);
        _beforeBar = null;
    }

    private void FillCommands()
    {
        IReadOnlyList<Command> list = [];
        Guard(() => list = _bar.Search(CommandBarSearch.Text));
        CommandBarResults.ItemsSource = list;
        CommandBarResults.SelectedIndex = list.Count > 0 ? 0 : -1;
        var query = CommandBarSearch.Text.Trim();
        var said = CommandBarEmpty.Text;
        CommandBarEmpty.Text = list.Count == 0 && query.Length > 0 ? CommandBarEmptyText(query) : "";
        CommandBarEmpty.Visibility = CommandBarEmpty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (CommandBarEmpty.Text.Length > 0 && CommandBarEmpty.Text != said) Announce(CommandBarEmpty);
    }

    /// <summary>The command bar's line when nothing matches (B-19).</summary>
    internal static string CommandBarEmptyText(string query) => $"No profile, folder or page matches '{query}'.";

    private void OnCommandBarText(object sender, TextChangedEventArgs e) => FillCommands();

    private void OnCommandBarBackdrop(object sender, MouseButtonEventArgs e) => CloseCommandBar();

    private void OnCommandBarDoubleClick(object sender, MouseButtonEventArgs e) => RunSelectedCommand();

    // At the panel, before any control in it: the same keys wherever the focus is inside the bar.
    private void OnCommandBarKey(object sender, WpfKeyEventArgs e)
    {
        var n = CommandBarResults.Items.Count;
        switch (e.Key)
        {
            case Key.Down when n > 0:
                CommandBarResults.SelectedIndex = (CommandBarResults.SelectedIndex + 1) % n;
                CommandBarResults.ScrollIntoView(CommandBarResults.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when n > 0:
                CommandBarResults.SelectedIndex = (CommandBarResults.SelectedIndex - 1 + n) % n;
                CommandBarResults.ScrollIntoView(CommandBarResults.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                RunSelectedCommand();
                e.Handled = true; // never the window's Enter as well
                break;
            case Key.Escape:
                CloseCommandBar();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Runs the command picked in the bar (Enter) and closes the bar.</summary>
    internal void RunSelectedCommand()
    {
        if (CommandBarResults.SelectedItem is not Command c) return;
        CloseCommandBar();
        Guard(() =>
        {
            switch (c.Kind)
            {
                case CommandKind.StartProfile:
                    Model.StartProfile(c.Profile!);
                    break;
                case CommandKind.OpenProfile:
                    Model.Open(c.Profile, null);
                    break;
                case CommandKind.OpenPage:
                    Model.OpenPage(c.Page!);
                    break;
                case CommandKind.FolderTerminal or CommandKind.FolderCode:
                    _ = OpenFolderAsync(c);
                    break;
            }
        });
    }

    // As the folder launcher: the CLI on a worker thread, with the launcher's Previous choice; the folder is marked used.
    private async Task OpenFolderAsync(Command c)
    {
        var args = CommandBarModel.CliArgs(c, _bar.Previous());
        var result = await Task.Run(() => _s.RunCli(args));
        if (result.Code != 0)
        {
            var text = result.Err.Trim();
            ShowError(text.Length > 0 ? text : "The folder couldn't be opened.");
            return;
        }
        try
        {
            var state = LauncherState.Load(_s.Pm.Paths);
            state.MarkUsed(c.Dir!, _s.Now());
            state.Save(_s.Pm.Paths);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only the launcher's order */ }
    }

    // ---------- helpers ----------

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { ShowError(e.Message); }
    }

    private void ShowError(string message) =>
        ThemedMessage.Show(this, message, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);

    private sealed class Relay(Action run, Func<bool>? can = null) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => can?.Invoke() ?? true;
        public void Execute(object? parameter)
        {
            if (CanExecute(parameter)) run();
        }
    }

    private sealed class NonEmptyConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
    }

    /// <summary>The real dialogs, owned by the window: InputDialog, message boxes and the New profile dialog.</summary>
    private sealed class WindowPrompts(MainWindow w) : IShellPrompts
    {
        public string? AskName(string title, string prompt, string? initial, Func<string, string?> rule) =>
            InputDialog.Ask(title, prompt, new Owner(new WindowInteropHelper(w).Handle), initial, rule, InputDialog.ProfileNameHint, lowercase: true);

        public bool Confirm(string text) =>
            ThemedMessage.Show(w, text, "clauderoo", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

        public void Inform(string text) =>
            ThemedMessage.Show(w, text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Information);

        public NewProfileResult? AskNewProfile(IReadOnlyList<string> existing) =>
            NewProfileDialog.Ask(existing, new WindowInteropHelper(w).Handle);

        private sealed class Owner(IntPtr handle) : System.Windows.Forms.IWin32Window
        {
            public IntPtr Handle { get; } = handle;
        }
    }
}
