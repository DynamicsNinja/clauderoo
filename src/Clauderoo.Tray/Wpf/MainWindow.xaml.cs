using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Clauderoo.Core;
using WpfMessageBox = System.Windows.MessageBox;

namespace Clauderoo.Tray;

/// <summary>
/// The main window: profiles and app pages in a sidebar, the profile's header, usage, tabs and page, and the Ctrl+K
/// command bar. One per tray; <see cref="Open"/> shows it (or brings it to the front) on a profile, tab or page.
/// The state and the rules are <see cref="MainShellModel"/>'s and <see cref="CommandBarModel"/>'s.
/// <para>Keys: Enter starts a session of the profile shown (Ctrl+Enter too, as before), Ctrl+S saves the page,
/// Ctrl+N is the tray's New profile…, Ctrl+K opens the command bar.</para>
/// </summary>
internal partial class MainWindow : ClauderooWindow
{
    private readonly ShellServices _s;
    private readonly CommandBarModel _bar;
    private readonly DispatcherTimer _runningTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _syncing;
    private bool _runningBusy; // a background read of the running sessions is in flight

    /// <param name="tab">Makes a profile tab by key (tests); default <see cref="ShellPages.ProfileTab"/>.</param>
    /// <param name="app">Makes an app page by key (tests); default <see cref="ShellPages.AppPage"/>.</param>
    public MainWindow(ShellServices services, Func<string, IShellPage>? tab = null, Func<string, IShellPage>? app = null)
    {
        _s = services;
        ShellPages.Services = services;
        AskLeave = question => ToLeaveAnswer(WpfMessageBox.Show(this, question, MainShellModel.LeaveCaption,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
        Model = new MainShellModel(services.Pm, q => AskLeave(q), services.Usage, tab, app, services.StartSession, services.Gate)
        {
            ShowError = ShowError,
        };
        _bar = new CommandBarModel(services.Pm, services.Now, services.DirExists);
        InitializeComponent();
        DataContext = Model;

        InputBindings.Add(new KeyBinding(new Relay(NewProfile), Key.N, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Relay(OpenCommandBar), Key.K, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Relay(() => Guard(() => { if (Model.SaveRevertVisible) Model.Save(); })), Key.S, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Relay(StartSession), Key.Enter, ModifierKeys.Control));

        Model.PropertyChanged += OnModelChanged;
        _runningTimer.Tick += (_, _) => RefreshRunning();
        Loaded += (_, _) =>
        {
            RefreshRunning();
            _runningTimer.Start();
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _runningTimer.Stop();
            Model.PropertyChanged -= OnModelChanged;
            Model.Detach();
        };
    }

    public MainShellModel Model { get; }

    /// <summary>Asks "Save changes to x?" with Yes, No and Cancel (a message box); tests replace it.</summary>
    internal Func<string, LeaveAnswer> AskLeave { get; set; }

    /// <summary>The message box's answer to the leave question: Yes saves, No throws the edits away, else Cancel.</summary>
    internal static LeaveAnswer ToLeaveAnswer(MessageBoxResult r) => r switch
    {
        MessageBoxResult.Yes => LeaveAnswer.Save,
        MessageBoxResult.No => LeaveAnswer.Discard,
        _ => LeaveAnswer.Cancel,
    };

    /// <summary>
    /// Shows the window (Mica) or brings it to the front, on <paramref name="profile"/> and <paramref name="page"/>: a
    /// profile tab ("account", "folders", "env", "sharing") or an app page ("folders-launcher", "conversations",
    /// "auto-switch", "settings"). Asks first when the page shown has unsaved edits. No profile and no page: the profile
    /// shown, or the first.
    /// </summary>
    public void Open(string? profile = null, string? page = null)
    {
        if (!IsVisible) WpfHost.ShowModeless(this);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (ShowActivated) Activate();
        Guard(() => Model.Open(profile, page));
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
        if (e.PropertyName is "" or null) SyncLists();
    }

    // The sidebar and the tabs follow the model; done here, after the model changed, so a refused move snaps back.
    private void SyncLists()
    {
        _syncing = true;
        try
        {
            if (!ReferenceEquals(ProfileList.ItemsSource, Model.Profiles)) ProfileList.ItemsSource = Model.Profiles;
            if (!ReferenceEquals(AppList.ItemsSource, Model.AppItems)) AppList.ItemsSource = Model.AppItems;
            if (!ReferenceEquals(TabList.ItemsSource, Model.Tabs)) TabList.ItemsSource = Model.Tabs;
            ProfileList.SelectedItem = Model.Profiles.FirstOrDefault(p => p.Name == Model.SelectedProfile);
            AppList.SelectedItem = Model.AppItems.FirstOrDefault(a => a.Key == Model.PageKey);
            TabList.SelectedItem = Model.Tabs.FirstOrDefault(t => t.Key == Model.TabKey);
            OpenProblemsButton.Visibility = Model.StatusHasProblems && _s.ShowProblems != null ? Visibility.Visible : Visibility.Collapsed;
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

    // ---------- actions ----------

    private void OnStart(object sender, RoutedEventArgs e) => StartSession();

    private void StartSession() => Guard(() => Model.StartSession());

    private async void OnSetDefault(object sender, RoutedEventArgs e) => await Model.SetDefaultAsync();

    private async void OnRefreshUsage(object sender, RoutedEventArgs e) => await Model.RefreshUsageAsync();

    private void OnSave(object sender, RoutedEventArgs e) => Guard(() => Model.Save());

    private void OnRevert(object sender, RoutedEventArgs e) => Guard(Model.Revert);

    private void OnNewProfile(object sender, RoutedEventArgs e) => NewProfile();

    // The tray's own New profile… (the same entry point as its menu); the tray refreshes this window afterwards.
    private void NewProfile() => Guard(_s.NewProfile);

    private void OnOpenProblems(object sender, RoutedEventArgs e) => Guard(() => _s.ShowProblems?.Invoke());

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        bool close = false;
        Guard(() => close = Model.CanClose());
        if (!close) e.Cancel = true;
    }

    // Re-reads, off the UI thread, which profiles have clauderoo-started sessions running. The sessions file is read
    // under a machine-wide lock that can take seconds; when it can't tell, the last shown counts stay.
    private void RefreshRunning()
    {
        if (_runningBusy || !IsLoaded) return;
        _runningBusy = true;
        var sessions = _s.Pm.Sessions;
        Task.Run(() =>
        {
            IReadOnlyList<RunningSession>? now;
            try { now = sessions.TryRunning(); }
            catch (Exception) { now = null; }
            Dispatcher.BeginInvoke(() =>
            {
                _runningBusy = false;
                if (now != null && IsLoaded) Model.ApplyRunning(now);
            });
        });
    }

    // ---------- the command bar ----------

    private void OnCommandBarButton(object sender, RoutedEventArgs e) => OpenCommandBar();

    /// <summary>Opens the command bar (Ctrl+K), empty, with the search box focused.</summary>
    internal void OpenCommandBar()
    {
        CommandBarSearch.Text = "";
        FillCommands();
        CommandBarPanel.Visibility = Visibility.Visible;
        CommandBarSearch.Focus();
        Keyboard.Focus(CommandBarSearch);
    }

    internal void CloseCommandBar() => CommandBarPanel.Visibility = Visibility.Collapsed;

    private void FillCommands()
    {
        IReadOnlyList<Command> list = [];
        Guard(() => list = _bar.Search(CommandBarSearch.Text));
        CommandBarResults.ItemsSource = list;
        CommandBarResults.SelectedIndex = list.Count > 0 ? 0 : -1;
    }

    private void OnCommandBarText(object sender, TextChangedEventArgs e) => FillCommands();

    private void OnCommandBarBackdrop(object sender, MouseButtonEventArgs e) => CloseCommandBar();

    private void OnCommandBarDoubleClick(object sender, MouseButtonEventArgs e) => RunSelectedCommand();

    private void OnCommandBarKey(object sender, System.Windows.Input.KeyEventArgs e)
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
                e.Handled = true; // not Start session as well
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
                    _s.StartSession(c.Profile!);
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
        WpfMessageBox.Show(this, message, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);

    private sealed class Relay(Action run) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }
}
