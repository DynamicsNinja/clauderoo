using System.Diagnostics;
using System.Runtime.InteropServices;
using Clauderoo.Core;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace Clauderoo.Tray;

sealed class TrayContext : ApplicationContext
{
    private static readonly string[] SharedFileNames = ["settings.json", "CLAUDE.md", "keybindings.json"];
    private static readonly TimeSpan NoticeGap = TimeSpan.FromSeconds(10);

    private readonly ClauderooPaths _paths;
    private readonly ProfileManager _pm;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly Timer _debounce = new() { Interval = 2000 };
    private readonly Timer _runningTimer = new() { Interval = 15000 };
    private TrayFlyout? _flyout; // built once (at the warm-up, or at the first click) and reused
    private string? _flyoutKey;  // what the open flyout shows (TrayFlyoutModel.ShownKey), to bind again only on a change
    private readonly FolderChecks _folderChecks = new(Directory.Exists); // the flyout's search lists only folders that exist
    /// <summary>For tests: replaces starting a terminal (profile, folder, isolated), so no window opens.</summary>
    internal static Action<string, string?, bool>? StartSessionForTests { get; set; }
    /// <summary>For tests and the start-time check: how long a left click took to show the flyout.</summary>
    internal static Action<TimeSpan>? FlyoutShown { get; set; }
    private readonly Timer _noticeTimer = new();
    private readonly Timer _wpfWarmUp = new();
    /// <summary>How long after the icon is up WPF is started (see the constructor); 0 leaves it to the first window.</summary>
    internal static int WpfWarmUpDelayMs { get; set; } = 1500;
    private readonly Timer _updateTimer = new() { Interval = 60_000 }; // first check a minute after start, then hourly
    private readonly UpdateStore _updateStore;
    private UpdateState _updateState;
    private bool _updateChecking;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly SynchronizationContext _ui;
    private readonly OwnerWindow _owner;
    private readonly HotkeyListener _hotkey = new();
    private readonly LauncherHotkeyController _launcherHotkey;
    private readonly ProblemTracker _alerted = new();
    private readonly EventWaitHandle _manageSignal;
    // Usage: one long-lived client (and its handler) for the life of the tray, polled on a background task.
    private readonly HttpClientHandler _usageHandler = UsageClient.CreateHandler();
    private readonly UsageClient _usageClient;
    private readonly UsagePoller _poller;
    private readonly UsageView _usage = new();
    private string? _watchedKey;
    private readonly EventWaitHandle _restartSignal;
    private readonly ShellServices _services; // the main window's, made once at start (UiWindows.Init)

    // Current state: kept between syncs, shown by the icon, tooltip, menu and Problems window.
    private IReadOnlyList<Problem> _problems = [];
    private IReadOnlyList<ProfileInfo> _profiles = [];
    private IReadOnlyDictionary<string, int> _running = new Dictionary<string, int>();
    private ConfigError? _configError;
    private bool _seeded;        // the first sync's problems are already known (no balloon for them)
    private readonly WriteGate _gate = new(); // one default/config writer at a time (pass, Set default, Fix, syncs…)
    private bool _countingRunning;
    private bool _autoSwitching;   // an auto-switch pass is queued or running: passes don't overlap
    private bool _autoSwitchAgain; // new readings arrived during a pass: run another one after it
    private string? _autoSwitchError; // the last pass's failure, shown once

    private Icon? _trayIcon;
    private (AppIconState State, bool HighContrast, Size Size)? _trayIconKey;

    private readonly List<string> _pendingNotices = [];
    private readonly List<string> _recent = []; // for the Problems window's "Recent messages", handed over once
    private const int RecentMax = 20;
    private DateTime _lastBalloon = DateTime.MinValue;
    private Action? _balloonClick; // what clicking the last balloon does (open Problems, make a profile the default…)

    private sealed record ConfigError(ConfigIssue Issue, string Headline, string Detail, string Message);

    /// <param name="isolatedHome">
    /// Only for the start-time measurement (GateSwitches' --measure-start): the tray runs on this throwaway home instead
    /// of the user's, keeps its Windows Terminal fragment there, uses an in-memory environment instead of the user's
    /// (so CLAUDE_CONFIG_DIR is never read or written), and doesn't listen for --manage or `cr upgrade`'s restart,
    /// which belong to the user's own tray.
    /// </param>
    public TrayContext(bool openProfiles = false, ClauderooPaths? isolatedHome = null)
    {
        _paths = isolatedHome ?? ClauderooPaths.ForCurrentUser();
        _launcherHotkey = new LauncherHotkeyController(_hotkey, ReportHotkeyNotice,
            now => QueueNotices([TrayText.HotkeyChanged(now)], now: true));
        if (SynchronizationContext.Current == null)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        _ui = SynchronizationContext.Current!;
        IEnvStore env = isolatedHome == null ? new WindowsEnvStore() : new MemoryEnvStore();
        _pm = new ProfileManager(_paths, env, () => DateTime.Now) {
            WtFragmentFile = isolatedHome == null ? WtFragment.DefaultFile() : Path.Combine(isolatedHome.Root, "wt-fragment.json"),
        };
        _owner = new OwnerWindow(() => Guard(() => UpdateStatus(forceIcon: true)));

        var version = typeof(TrayContext).Assembly.GetName().Version?.ToString(3) ?? "0";
        _usageClient = new UsageClient(_usageHandler, () => DateTimeOffset.UtcNow, version);
        var cache = new UsageCache(_paths);
        _poller = new UsagePoller((t, ct) => _usageClient.FetchAsync(t.Name, t.ConfigDir, t.Entry, ct), cache, () => DateTimeOffset.UtcNow);
        // Raised on a worker thread. New readings may move the default (auto-switch).
        _poller.Updated += results => Post(() => Guard(() =>
        {
            _usage.Apply(results);
            RebindOpenFlyout();
            _ = AutoSwitchAsync();
        }));
        _usage.Refresh = _poller.RefreshNowAsync;
        // Last known readings first (the cache's lock can take a moment: off the UI thread), then live ones.
        Task.Run(() =>
        {
            try
            {
                var cached = cache.Load();
                Post(() => Guard(() => _usage.Seed(cached)));
            }
            catch (Exception) { /* no cache yet, or locked: the first poll fills it */ }
        });

        _menu.Opening += (_, e) =>
        {
            RebuildMenu();
            e.Cancel = false; // the menu is rebuilt while opening; never let an empty-at-start menu cancel itself
        };
        _icon = new NotifyIcon { Text = "clauderoo", ContextMenuStrip = _menu };
        UpdateStatus(forceIcon: true);
        _icon.Visible = true;

        // WPF (and WPF-UI) take about a second to start. Started shortly after the icon is up, so the tray's start
        // isn't slower; the flyout is then built and laid out off screen, so the first click only binds and shows it.
        if (WpfWarmUpDelayMs > 0)
        {
            _wpfWarmUp.Interval = WpfWarmUpDelayMs;
            _wpfWarmUp.Tick += (_, _) =>
            {
                _wpfWarmUp.Stop();
                try
                {
                    WpfHost.EnsureStarted();
                    PrebuildFlyout();
                }
                catch (Exception e) { AppLog.Warn($"Tray: starting WPF failed: {e.GetType().Name}: {e.Message}"); }
            };
            _wpfWarmUp.Start();
        }

        // A left click opens the flyout at once (there's no double-click to wait for any more); the right click's
        // short menu is the NotifyIcon's ContextMenuStrip. The foreground is taken at the click itself, while
        // Windows still allows it.
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            SetForegroundWindow(_owner.Handle);
            Guard(() => ShowFlyout());
        };
        // A double-click is two clicks: the first opens the flyout, the second's mouse-down takes its activation (it
        // hides), and Windows sends the double-click instead of a second click. Show it again, so a double-click
        // ends with the flyout open rather than flashing it. It starts nothing.
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            SetForegroundWindow(_owner.Handle);
            Guard(() => ShowFlyout(evenIfJustHidden: true));
        };
        _icon.BalloonTipClicked += (_, _) => { if (_balloonClick is { } click) Guard(click); };

        _hotkey.Pressed += () => Guard(OpenLauncher);
        _launcherHotkey.Apply(ReadLauncherHotkey());

        // The one main window's services (every page of it); made now, the window itself on first use.
        _services = MainServices();
        UiWindows.Init(_services, closed: Kick); // closing it: pick up what was changed there

        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Guard(FullSyncGated);
        };
        _runningTimer.Tick += async (_, _) => await RefreshRunningInBackground();
        _runningTimer.Start();
        _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); FlushNotices(); };
        _updateStore = UpdateStore.For(_paths);
        _updateState = _updateStore.Load();
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = 3_600_000;
            Guard(CheckForUpdate);
        };
        _updateTimer.Start();

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        // `clauderoow.exe --manage` from another process arrives here (on a background thread).
        _manageSignal = isolatedHome != null ? new EventWaitHandle(false, EventResetMode.AutoReset)
            : ManageSignal.Listen(() => Post(() => Guard(ShowProfiles)));
        // `cr upgrade` installed a new version: hand over to it.
        _restartSignal = isolatedHome != null ? new EventWaitHandle(false, EventResetMode.AutoReset)
            : ManageSignal.ListenRestart(() => Post(() => Guard(RestartSelf)));
        if (openProfiles) Post(() => Guard(ShowProfiles));

        // Learn the current problems right away (quietly: icon and tooltip only) instead of waiting for a change.
        // The first sync also hands the poller its profiles; it starts polling after that.
        Post(() => Guard(FullSyncGated));
        Post(() => Guard(_poller.Start));
    }

    // ---------- state ----------

    /// <summary>
    /// Loads the config, or records why it can't be loaded. Only "isn't set up yet" gets a balloon (once); a damaged or
    /// unreadable file shows on the icon, tooltip and menu. When the config comes back, a sync is started.
    /// </summary>
    private ClauderooConfig? LoadConfig()
    {
        try
        {
            var cfg = _pm.Config;
            if (_configError != null)
            {
                _configError = null;
                UpdateStatus();
                Kick();
            }
            return cfg;
        }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException)
        {
            var issue = !File.Exists(_paths.ConfigFile) ? ConfigIssue.Missing
                : e is ClauderooException ? ConfigIssue.Damaged
                : ConfigIssue.Unreadable;
            var previous = _configError;
            var (headline, detail) = TrayText.ConfigProblem(issue, e.Message);
            _configError = new ConfigError(issue, headline, detail, e.Message);
            _profiles = [];
            _problems = [];
            UiWindows.ShowProblemsConfigError(headline);
            UpdateStatus();
            if (issue == ConfigIssue.Missing && previous?.Issue != ConfigIssue.Missing)
                Balloon($"{headline}. Click the tray icon to set it up.", ToolTipIcon.Info);
            return null;
        }
    }

    /// <summary>
    /// <see cref="FullSync"/> when no other write is running (the gate is only tried, never waited on: the UI thread
    /// never blocks); otherwise it is retried after the debounce delay.
    /// </summary>
    private void FullSyncGated()
    {
        using var held = _gate.TryEnter();
        if (held == null) { Kick(); return; }
        FullSync();
    }

    /// <summary>Syncs every profile and replaces the problem list with what it found. Callers hold the write gate.</summary>
    private void FullSync()
    {
        if (LoadConfig() is not { } cfg) return;
        EnsureWatchers(cfg);
        ApplySync(_pm.SyncAll());
    }

    /// <summary>A full sync's result on the UI thread: profiles, problems and notices.</summary>
    private void ApplySync(SyncReport report)
    {
        var first = !_seeded;
        RefreshProfiles();
        SetProblems(WithTokenAge(report.ProblemItems));
        // The first sync's notices are what changed while the tray wasn't running: no balloon at startup, but kept
        // for the Problems window's "Recent messages".
        if (first) AddRecent(report.Notices);
        else QueueNotices(report.Notices);
    }

    /// <summary>Shown in the Problems window right away when it's open; otherwise kept until it's next opened.</summary>
    private void AddRecent(IEnumerable<string> lines)
    {
        var list = lines.ToList();
        if (list.Count == 0) return;
        if (UiWindows.TryAddRecent(list)) return;
        _recent.AddRange(list);
        if (_recent.Count > RecentMax) _recent.RemoveRange(0, _recent.Count - RecentMax);
    }

    private void SetProblems(IReadOnlyList<Problem> problems)
    {
        _problems = problems;
        var fresh = _alerted.NewOnly(problems.Select(TrayText.Key));
        UiWindows.SetProblems(problems);
        UpdateStatus();
        var first = !_seeded;
        _seeded = true;
        if (fresh.Count > 0 && !first) // problems already there at startup: icon and tooltip only
            Balloon(TrayText.ProblemBalloon(problems), ToolTipIcon.Warning, opensProblems: true);
    }

    private void RefreshProfiles()
    {
        try { _profiles = _pm.List(); }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { LoadConfig(); }
        RefreshRunning();
        UpdateStatus();
    }

    private void RefreshRunning()
    {
        try { _running = TrayMenuState.CountRunning(_pm); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* keep the last known counts */ }
        UpdateUsageTargets();
    }

    /// <summary>Claude-login profiles (home included) are polled for usage; one with a session running more often.</summary>
    private void UpdateUsageTargets() =>
        _poller.SetTargets(_profiles
            .Where(TrayMenuState.TracksUsage)
            .Select(p => new PollTarget(p.Name, p.Dir, new ProfileEntry { Home = p.IsHome },
                _running.GetValueOrDefault(p.Name) > 0)));

    // The 15 s refresh probes processes and waits on the sessions lock: done on a worker thread.
    private async Task RefreshRunningInBackground()
    {
        if (_countingRunning) return;
        _countingRunning = true;
        try
        {
            _running = await Task.Run(() => TrayMenuState.CountRunning(_pm)); // resumes on the UI thread
            UpdateUsageTargets();
            UpdateStatus();
            RebindOpenFlyout();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* keep the last known counts */ }
        catch (Exception) { /* never take the tray down from a timer */ }
        finally { _countingRunning = false; }
    }

    /// <summary>Icon badge and tooltip from the current state.</summary>
    private void UpdateStatus(bool forceIcon = false)
    {
        var total = _running.Values.Sum();
        var state = _configError != null ? AppIconState.Error : TrayText.IconState(_problems, total);
        var key = (state, SystemInformation.HighContrast, SystemInformation.SmallIconSize);
        if (forceIcon || _trayIconKey != key)
        {
            var old = _trayIcon;
            _trayIcon = AppIcons.Load(key.state, key.SmallIconSize, key.HighContrast);
            _trayIconKey = key;
            _icon.Icon = _trayIcon;
            old?.Dispose();
        }

        var text = _configError is { } err
            ? TrayText.Cut($"{err.Headline}\nClick the icon for options")
            : TrayText.Tooltip(_profiles.FirstOrDefault(p => p.IsDefault) ?? _profiles.FirstOrDefault(p => p.IsHome),
                _problems.Count, total);
        if (_icon.Text != text) _icon.Text = text;
    }

    // ---------- menu ----------

    /// <summary>
    /// The left click: binds the flyout to the current state (what the tray already holds: no syncing, no process
    /// probing) and shows it next to the icon; then does what opening the menu did (<see cref="SyncOnOpen"/>) and
    /// binds again if that changed anything.
    /// </summary>
    private void ShowFlyout(bool evenIfJustHidden = false)
    {
        var clock = Stopwatch.StartNew();
        // This click took the open flyout's activation: it stays closed (a second click closes it).
        if (_flyout is { JustHidden: true } && !evenIfJustHidden) return;
        var flyout = EnsureFlyout();
        var cfg = LoadConfig();
        BindFlyout(flyout, cfg);
        if (cfg?.Folders is { Count: > 0 } folders) _ = _folderChecks.Prime(folders.Keys); // for the search, in the background
        var icon = TrayAnchor.IconRect(_icon) ?? new Rectangle(Cursor.Position, new Size(1, 1));
        var work = Screen.FromPoint(new Point(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2)).WorkingArea;
        flyout.ShowAt(icon, work);
        FlyoutShown?.Invoke(clock.Elapsed);
        Post(() => Guard(() =>
        {
            if (_flyout is not { IsVisible: true }) return;
            if (LoadConfig() is { } now) SyncOnOpen(now);
            RebindOpenFlyout();
        }));
    }

    private void BindFlyout(TrayFlyout flyout, ClauderooConfig? cfg) => BindFlyout(flyout, FlyoutModel(cfg));

    private void BindFlyout(TrayFlyout flyout, TrayFlyoutModel model)
    {
        flyout.Bind(model);
        _flyoutKey = model.ShownKey;
    }

    /// <summary>
    /// The open flyout shows the tray's state as it changes (new usage readings, sessions starting or ending, an
    /// automatic switch): bound again only when what it shows changed (<see cref="TrayFlyoutModel.ShownKey"/>), so a
    /// poll with the same numbers doesn't rebuild it or drop the focus; the "as of" time is updated in place. Not
    /// while a tile's ⋯ menu is open, which would lose its tile: closing the menu catches up (TileMenuClosed).
    /// </summary>
    private void RebindOpenFlyout()
    {
        if (_flyout is not { IsVisible: true, IsTileMenuOpen: false } open) return;
        var model = FlyoutModel(LoadConfig());
        if (model.ShownKey == _flyoutKey) open.ShowUsageAsOf(model.UsageAsOf);
        else BindFlyout(open, model);
    }

    private TrayFlyout EnsureFlyout()
    {
        if (_flyout != null) return _flyout;
        // Before the window exists: its base (FluentWindow) looks its style up in the application's resources while it
        // is being constructed, before ClauderooWindow's own constructor starts WPF. A click before the warm-up got a
        // window with no template (empty, 745 px tall) without this.
        WpfHost.EnsureStarted();
        _flyout = new TrayFlyout { OpenSettings = _ => Guard(ShowSettings) };
        _flyout.TileMenuClosed += () => Guard(RebindOpenFlyout); // what changed while the menu was open
        return _flyout;
    }

    /// <summary>The warm-up's second half: the flyout is built, bound and laid out off screen, then hidden.</summary>
    internal void PrebuildFlyout()
    {
        if (_flyout != null) return;
        var flyout = EnsureFlyout();
        BindFlyout(flyout, _configError == null ? TryConfig() : null);
        flyout.Prebuild();
        _ = Screen.FromPoint((TrayAnchor.IconRect(_icon) ?? Rectangle.Empty).Location); // the click's other first-time costs
    }

    /// <summary>The config without the side effects of <see cref="LoadConfig"/> (no balloon, no state change).</summary>
    private ClauderooConfig? TryConfig()
    {
        try { return ConfigStore.Load(_paths); }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { return null; }
    }

    private TrayFlyoutModel FlyoutModel(ClauderooConfig? cfg) =>
        TrayFlyoutModel.From(MenuState(cfg), MenuActions(), () => LauncherState.Load(_paths), _folderChecks.Exists);

    /// <summary>The flyout's gear and the short menu's Settings…: the main window's Settings page.</summary>
    private void ShowSettings() =>
        UiWindows.ShowMain(profile: null, page: "settings", ready: () => RequireConfig() != null);

    /// <summary>What the main window's pages get from the tray (made once, at start).</summary>
    private ShellServices MainServices() =>
        new(_pm)
        {
            Usage = _usage,
            Gate = _gate,
            StartSession = StartFromProfiles,
            ShowProblems = () => Guard(ShowProblems),
            AutoSwitchChanged = () => _ = AutoSwitchAsync(),
            // Conversations: read on a worker thread; Continue copies, then opens a tab resuming it.
            LoadConversations = () => Task.Run(() => ConversationIndex.List(_pm)),
            ContinueConversation = ContinueConversation,
            // The tray's: suspends the hotkey while the dialog is open, registers the new one, says when it's in use.
            ChangeLauncherHotkey = owner => ChooseLauncherHotkeyAsync(owner),
            Settings = new SettingsHooks
            {
                AutoStartOn = AutoStart.IsOn,
                SetAutoStart = on => AutoStart.Set(on, AutoStart.ResolveExe(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.ProcessPath!)),
                LauncherHotkey = () => _launcherHotkey.Registered?.ToString(), // what pressing it does now
                AddRecent = line => AddRecent([line]),
                UpdateChecksAvailable = () => !string.IsNullOrEmpty(AppVersion.Repo),
                UpdateChecksOn = () => _updateState.CheckEnabled,
                SetUpdateChecks = SetUpdateChecks,
                CheckUpdatesNow = CheckUpdatesNow,
                CheckThisPc = ShowDoctor,
                OpenProfilesFolder = OpenProfilesFolder,
            },
        };

    /// <summary>
    /// After a menu action that stayed open (Refresh usage, Set as default) finishes: rebuilds the menu in place so it
    /// shows the result. Does nothing when the menu was closed meanwhile.
    /// </summary>
    private void RedrawOpenMenu()
    {
        // The flyout stays open for the same actions (Refresh usage, Set as default): it shows the result too.
        if (_flyout is { IsVisible: true } flyout) BindFlyout(flyout, LoadConfig());
        if (!_menu.Visible || _menu.IsDisposed) return;
        // Rebuilt with painting off, then shown in one go: no flash of an empty or half-built menu.
        SendMessage(_menu.Handle, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
        _menu.SuspendLayout();
        try { RebuildMenu(); }
        catch (Exception e) { AppLog.Warn($"Tray: redrawing the menu failed: {e.Message}"); }
        finally
        {
            _menu.ResumeLayout(true);
            SendMessage(_menu.Handle, WmSetRedraw, (IntPtr)1, IntPtr.Zero);
            _menu.Invalidate(true);
            _menu.Update();
        }
    }

    private const int WmSetRedraw = 0x000B;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>The right click: the short menu, or the fallback menu when the settings can't be loaded.</summary>
    private void RebuildMenu()
    {
        var actions = MenuActions();
        var cfg = LoadConfig();
        if (cfg != null) SyncOnOpen(cfg);
        if (_configError is { } err)
        {
            TrayMenu.BuildFallback(_menu, err.Issue, err.Headline, err.Detail, actions);
            return;
        }
        TrayMenu.BuildShort(_menu, MenuState(cfg), actions);
    }

    /// <summary>
    /// On opening the menu or the flyout: the watchers, a hand-edited launcher hotkey or theme, then the profiles and
    /// running sessions.
    /// </summary>
    private void SyncOnOpen(ClauderooConfig cfg)
    {
        try { EnsureWatchers(cfg); } catch (Exception e) when (e is IOException or ArgumentException) { }
        var hotkey = _launcherHotkey.Registered;
        _launcherHotkey.Sync(Hotkey.FromConfig(cfg.LauncherHotkey)); // a hand-edited config.json
        var themed = SyncTheme(cfg);
        // The Settings page shows both: a clean open page follows the hand edit.
        if (themed || !Equals(hotkey, _launcherHotkey.Registered)) _services.RaiseConfigChanged();
        RefreshProfiles();
    }

    /// <summary>What the tray's menus and the flyout do.</summary>
    private TrayMenuActions MenuActions() =>
        new()
        {
            Start = name => Guard(() => StartSession(name, null)),
            StartInFolder = name => Guard(() => StartInFolder(name)),
            StartIsolated = name => Guard(() => StartSession(name, null, isolated: true)),
            SetDefault = name => _ = SetDefaultAsync(name),
            ShowProblems = () => Guard(ShowProblems),
            ShowProfiles = () => Guard(ShowProfiles),
            NewProfile = () => _ = NewProfileAsync(),
            ContinueConversation = () => Guard(ShowConversations),
            CheckThisPc = () => Guard(ShowDoctor),
            OpenProfilesFolder = () => Guard(OpenProfilesFolder),
            SetAutoStart = on => Guard(() => AutoStart.Set(on, AutoStart.ResolveExe(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.ProcessPath!))),
            UpdateNow = () => Guard(UpdateNow),
            CheckUpdatesNow = () => Guard(CheckUpdatesNow),
            SetUpdateChecks = on => Guard(() => SetUpdateChecks(on)),
            SetUp = () => Guard(SetUp),
            Retry = () => Guard(FullSyncGated),
            CopyConfigDetails = () => Guard(() => Clipboard.SetText(
                $"{_configError?.Headline}\r\n{_configError?.Message}\r\nSettings file: {_paths.ConfigFile}")),
            ShowConfigFile = () => Guard(ShowConfigFile),
            Exit = () => Guard(Exit),
            RefreshUsage = () => _ = RefreshUsageAsync(),
            SetAutoSwitch = on => _ = SetAutoSwitchAsync(on),
            OpenInCode = name => Guard(() => OpenInCode(name)),
            SetTerminal = t => _ = SetLaunchSettingsAsync(t, null),
            SetShell = sh => _ = SetLaunchSettingsAsync(null, sh),
            OpenLauncher = () => Guard(OpenLauncher),
            ChooseLauncherHotkey = () => _ = ChooseLauncherHotkeyAsync(),
            SetTheme = t => _ = SetThemeAsync(t),
            StartFolder = (name, dir) => _ = StartFolderAsync(name, dir),
            ProfileSettings = name => Guard(() => UiWindows.ShowProfiles(name, () => RequireConfig() != null, tab: "account")),
            OpenSettings = () => Guard(ShowSettings),
        };

    /// <summary>The state the menus and the flyout show: what the tray holds, plus the settings' problem if any.</summary>
    private TrayMenuState MenuState(ClauderooConfig? cfg)
    {
        var autoOn = false;
        try { autoOn = AutoStart.IsOn(); } catch (Exception) { }
        var releaseBuild = !string.IsNullOrEmpty(AppVersion.Repo);
        var newer = releaseBuild ? UpdateCheck.NewerThan(_updateState, AppVersion.Current) : null;
        return new TrayMenuState(_profiles, _problems, _running, autoOn, _recent.Count,
            newer?.ToString(), _updateState.CheckEnabled, releaseBuild,
            _usage.Readings, _usage.Results, DateTimeOffset.Now, cfg?.AutoSwitch,
            cfg is null ? TerminalChoice.Wt : TerminalChoice.TerminalOf(cfg),
            cfg is null ? TerminalChoice.Cmd : TerminalChoice.ShellOf(cfg),
            LauncherHotkey: _launcherHotkey.Registered?.ToString(), // what pressing it does now, not just the setting
            Theme: ThemeService.Parse(cfg?.Theme),
            Fallback: _configError is { } err ? new TrayFallback(err.Issue, err.Headline, err.Detail) : null,
            Config: cfg);
    }

    // The fetch runs on a worker thread; the result comes back through the poller's Updated event.
    private async Task RefreshUsageAsync()
    {
        try { await _usage.Refresh(); }
        catch (Exception) { /* shutting down; a failed fetch is shown as the profile's usage status */ }
        // The readings arrive through Updated (posted before this); redraw once they're applied.
        Post(() => Guard(RedrawOpenMenu));
    }

    // ---------- update check ----------

    // Runs on the UI timer, does the network call on a background task and marshals the result back with Post.
    private void CheckForUpdate()
    {
        var repo = AppVersion.Repo;
        if (string.IsNullOrEmpty(repo) || _updateChecking) return;
        var state = _updateState;
        if (!UpdateCheck.IsDue(state, DateTime.UtcNow)) return;
        _updateChecking = true;
        _ = Task.Run(async () =>
        {
            UpdateState? result = null;
            try
            {
                using var handler = new SocketsHttpHandler();
                result = await UpdateCheck.RunAsync(state, new Updater(handler, repo), DateTime.UtcNow, default);
            }
            catch (Exception) { /* offline or unwritable: try again at the next due check */ }
            Post(() => Guard(() => FinishUpdateCheck(result)));
        });
    }

    private void FinishUpdateCheck(UpdateState? result)
    {
        _updateChecking = false;
        if (result == null) return;
        // Keep a toggle the user flipped while the check ran.
        _updateState = UpdateCheck.Merge(result, _updateState);
        var newer = UpdateCheck.NewerThan(result, AppVersion.Current);
        var announce = newer != null && result.NotifiedVersion != newer.ToString();
        if (announce) result.NotifiedVersion = newer!.ToString();
        SaveUpdateState();
        if (announce) Balloon(TrayText.UpdateBalloon(newer!.ToString()), ToolTipIcon.Info);
    }

    // A check from the update window counts as the scheduled one too: the menu shows (or drops) "Update to vX".
    private void RecordCheck(ReleaseInfo? found)
    {
        _updateState.LastCheckUtc = DateTime.UtcNow;
        _updateState.LatestVersion = found?.Version.ToString();
        _updateState.LatestTag = found?.Tag;
        if (found != null) _updateState.NotifiedVersion = found.Version.ToString(); // seen in the window: no balloon
        SaveUpdateState();
        UpdateStatus();
    }

    private void SaveUpdateState()
    {
        var copy = UpdateCheck.Snapshot(_updateState); // taken on the UI thread; the write happens in the background
        _ = Task.Run(() => { try { _updateStore.Save(copy); } catch (Exception) { } });
    }

    private void SetUpdateChecks(bool on)
    {
        _updateState.CheckEnabled = on;
        SaveUpdateState();
    }

    // Downloads and installs the update in a window, then restarts the tray on the new version. With askFirst
    // ("Check for updates now") it only checks, and installs when the user then clicks Update now.
    private void UpdateNow() => ShowUpdate(askFirst: false);

    private void CheckUpdatesNow() => ShowUpdate(askFirst: true);

    private void ShowUpdate(bool askFirst)
    {
        if (string.IsNullOrEmpty(AppVersion.Repo))
            throw new ClauderooException("This build wasn't made from a GitHub release, so it can't update itself.");
        UiWindows.ShowUpdate(AppVersion.Repo, () => Guard(RestartSelf), askFirst, found => Guard(() => RecordCheck(found)));
    }

    /// <summary>
    /// Starts the installed tray (which waits for this one to let go of the single-instance lock) and exits. If the
    /// Profiles window keeps this one open (unsaved changes, Cancel), the new one takes over when it does close.
    /// </summary>
    private void RestartSelf()
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "clauderoo", "clauderoow.exe");
        var exe = File.Exists(installed) ? installed : Path.Combine(AppContext.BaseDirectory, "clauderoow.exe");
        AppLog.Info($"Tray: restarting from {exe}");
        Process.Start(new ProcessStartInfo(exe, TrayInstance.RestartedArgument) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
        UiWindows.CloseUpdate();
        Exit();
    }

    /// <summary>
    /// Closes the windows first, so the Profiles window asks about unsaved changes (ExitThread alone would skip its
    /// FormClosing). Cancel there keeps the tray running.
    /// </summary>
    private void Exit()
    {
        if (!UiWindows.CloseForExit()) return;
        ExitThread();
    }

    // ---------- actions ----------

    /// <summary>The config is needed: shows the plain headline (never the CLI wording) when it can't be loaded.</summary>
    private ClauderooConfig? RequireConfig()
    {
        var cfg = LoadConfig();
        if (cfg == null && _configError is { } err)
            Balloon($"{err.Headline}. Click the tray icon for options.", ToolTipIcon.Warning);
        return cfg;
    }

    // Manage profiles…: the main window on the profile shown (or the default); made on first use.
    private void ShowProfiles() => UiWindows.ShowProfiles(null, ready: () => RequireConfig() != null);

    // The main window's Conversations page.
    private void ShowConversations() => UiWindows.ShowConversations(ready: () => RequireConfig() != null);

    // Copies the conversation into the chosen profile (worker thread), then opens a new tab running
    // `clauderoo run <profile> -- --resume <id>` in the conversation's own folder; that tab injects a token profile's
    // token itself. Errors come back as plain words for the picker's status line.
    private async Task<CopyOutcome> ContinueConversation(Conversation c, ContinueTarget target)
    {
        try
        {
            if (RequireConfig() is not { } cfg) throw new ClauderooException("clauderoo's settings can't be read right now.");
            // The folder check touches the disk (it may be a slow network share), so it runs with the copy.
            var outcome = await Task.Run(() =>
            {
                if (ConversationPicker.Refusal(c, Directory.Exists) is { } refusal) throw new ClauderooException(refusal);
                return ConversationIndex.CopyTo(_pm, c, target.Profile, target.Isolated);
            }); // back on the UI thread
            using var _ = Launcher.Start(Launcher.NewWindow(cfg, _paths, target.Profile, c.Cwd!,
                ["--resume", c.Id], Launcher.WtAvailable(), isolated: target.Isolated));
            return outcome;
        }
        catch (Exception e)
        {
            var (text, unknown) = TrayText.PlainError(e);
            if (unknown) AddRecent([TrayText.RecentError(e.Message)]);
            throw new ClauderooException(text);
        }
    }

    // A Claude token near or past its one-year life is listed with the sync problems (no Fix: it needs a new token).
    private IReadOnlyList<Problem> WithTokenAge(IReadOnlyList<Problem> problems)
    {
        try { return [.. problems, .. _pm.TokenAgeProblems()]; }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { return problems; }
    }

    // The read-only `cr doctor` checklist in a window; one at a time.
    private void ShowDoctor() => UiWindows.ShowDoctor(_paths, _pm.Env);

    private void ShowProblems()
    {
        UiWindows.ShowProblems(FixAsync, () => Guard(ShowProfiles), _configError?.Headline, _problems, _recent);
        _recent.Clear(); // seen: the window keeps them while it's open
    }

    /// <summary>
    /// Runs the fix and then a re-check of every profile on a worker thread, both inside the write gate. A fix that
    /// worked is reported as fixed even if the follow-up sync fails; that is said separately.
    /// </summary>
    private async Task<FixOutcome> FixAsync(Problem p)
    {
        var (report, after) = await _gate.RunAsync(() =>
        {
            var fixReport = _pm.Fix(p); // throws with a message the window shows
            SyncReport? sync = null;
            try { sync = _pm.SyncAll(); }
            catch (Exception) { /* said below */ }
            return (fixReport, sync);
        });

        QueueNotices(report.Notices, now: true);
        const string NotRechecked =
            "Fixed. clauderoo couldn't re-check your profiles just now; it will try again the next time Claude's settings change.";
        if (after == null) return new FixOutcome(true, NotRechecked);
        try
        {
            // As FullSync does: a fix can change the config (and its home paths), so reload it and the watchers.
            if (LoadConfig() is { } cfg)
            {
                try { EnsureWatchers(cfg); }
                catch (Exception e) when (e is IOException or ArgumentException) { /* the next sync tries again */ }
            }
            ApplySync(after);
        }
        catch (Exception)
        {
            return new FixOutcome(true, NotRechecked);
        }
        return _problems.Any(q => TrayText.Key(q) == TrayText.Key(p))
            ? new FixOutcome(false, "clauderoo tried, but the problem is still there. Copy the details and send them to whoever helps you with clauderoo.")
            : new FixOutcome(true, "Fixed.");
    }

    private void StartInFolder(string name)
    {
        using var dlg = new FolderBrowserDialog { Description = $"Start a '{name}' session in folder" };
        if (dlg.ShowDialog() == DialogResult.OK) StartSession(name, dlg.SelectedPath);
    }

    // The new terminal runs `clauderoo run [--isolated]`, which records the session (and prepares an isolated folder)
    // itself; the running count follows within 15 s.
    /// <summary>
    /// The flyout's search started a mapped folder: the launcher's way (<see cref="FolderStart"/>). A missing folder or
    /// a failed start is a balloon.
    /// </summary>
    private async Task StartFolderAsync(string name, string dir)
    {
        try
        {
            if (RequireConfig() is null) return;
            var error = await FolderStart.RunAsync(name, dir, _folderChecks, _paths, FolderCli, () => DateTimeOffset.Now);
            if (error != null) Balloon(error, ToolTipIcon.Warning);
        }
        catch (Exception e) { ReportError(e); }
    }

    /// <summary>The hidden CLI the folder launcher runs; replaced in tests.</summary>
    internal static Func<IReadOnlyList<string>, (int Code, string Err)> FolderCli { get; set; } = ShortcutLaunch.RunCliHidden;

    private void StartSession(string name, string? dir, bool isolated = false)
    {
        if (StartSessionForTests is { } fake) { fake(name, dir, isolated); return; }
        if (RequireConfig() is not { } cfg) return;
        dir ??= _pm.Get(name).StartDir
                ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        using var _ = Launcher.Start(Launcher.NewWindow(cfg, _paths, name, dir, [], Launcher.WtAvailable(), isolated: isolated));
    }

    // Runs `clauderoo code <name> <dir>` (hidden): the CLI is the only place a token profile's token is read, and it
    // starts VS Code with the profile's environment. Its error, if any, comes back as a balloon.
    private void OpenInCode(string name)
    {
        if (RequireConfig() is null) return;
        var dir = _pm.Get(name).StartDir;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            using var dlg = new FolderBrowserDialog { Description = $"Open a folder in VS Code with '{name}'" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            dir = dlg.SelectedPath;
        }
        var exe = HelperExePath.Resolve();
        if (!File.Exists(exe)) throw new ClauderooException("clauderoo isn't installed properly — reinstall it.");
        var psi = new System.Diagnostics.ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
            WorkingDirectory = dir,
        };
        foreach (var a in new[] { "code", name, dir }) psi.ArgumentList.Add(a);
        var p = System.Diagnostics.Process.Start(psi) ?? throw new ClauderooException("Couldn't start clauderoo.");
        _ = Task.Run(async () =>
        {
            using (p)
            {
                var errText = p.StandardError.ReadToEndAsync();
                await p.StandardOutput.ReadToEndAsync();
                await p.WaitForExitAsync();
                var msg = (await errText).Trim();
                if (p.ExitCode != 0)
                    Post(() => ReportError(new ClauderooException(msg.Length > 0 ? msg : "VS Code couldn't be opened.")));
            }
        });
    }

    private async Task SetLaunchSettingsAsync(string? terminal, string? shell)
    {
        try
        {
            if (RequireConfig() == null) return;
            await _gate.RunAsync(() => { _pm.SetLaunchSettings(terminal, shell); return true; });
            var cfg = _pm.Config;
            QueueNotices([$"New sessions open in {TerminalChoice.TerminalName(TerminalChoice.TerminalOf(cfg))} with "
                          + $"{TerminalChoice.ShellName(TerminalChoice.ShellOf(cfg))}."], now: true);
        }
        catch (Exception e) { ReportError(e); }
    }

    // The Profiles window shows a failed start in a message box: give it the plain words too.
    private void StartFromProfiles(string name)
    {
        try { StartSession(name, null); }
        catch (Exception e)
        {
            var (text, unknown) = TrayText.PlainError(e);
            if (unknown) AddRecent([TrayText.RecentError(e.Message)]);
            throw new ClauderooException(text);
        }
    }

    /// <summary>
    /// A default chosen by hand, inside the write gate on a worker thread (SetDefault syncs). Notes a manual hold, so
    /// auto-switch doesn't move straight off a profile picked while it is over the threshold.
    /// </summary>
    private async Task SetDefaultAsync(string name)
    {
        try
        {
            var report = await _gate.RunAsync(() => _pm.SetDefaultByUser(name));
            RefreshProfiles();
            UiWindows.RefreshProfilesList();
            QueueNotices([$"Default is now {name}. New terminals will use it.", .. report.Notices], now: true);
            Kick();
        }
        catch (Exception e) { ReportError(e); }
        RedrawOpenMenu(); // the star moves (or the item comes back if it failed)
    }

    // ---------- folder launcher hotkey ----------

    /// <summary>
    /// Opens the folder launcher (from the tray menu or the hotkey); one at a time, brought to the front when it is
    /// already open. Called while handling WM_HOTKEY, so Windows lets this process take the foreground.
    /// </summary>
    private void OpenLauncher() =>
        // The readings the tray already holds (seeded from the usage cache): no network, no waiting on its lock.
        UiWindows.ShowLauncher(RequireConfig, _paths, _usage.Readings, ShortcutLaunch.RunCliHidden, () => DateTimeOffset.Now, Directory.Exists);

    private Hotkey? ReadLauncherHotkey()
    {
        try { return Hotkey.FromConfig(ConfigStore.Load(_paths)?.LauncherHotkey); }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { return Hotkey.FromConfig(null); }
    }

    /// <summary>Why the folder-launcher hotkey couldn't be registered: logged, kept in Recent messages and shown once.</summary>
    private void ReportHotkeyNotice(string text)
    {
        AppLog.Warn("Tray: " + text);
        AddRecent([text]);
        Balloon(text, ToolTipIcon.Warning);
    }

    /// <summary>
    /// Folder launcher hotkey… (Settings and Folders pages, with the main window as <paramref name="owner"/>; the tray
    /// menu with none): the dialog, then the new hotkey is registered, and saved inside the write gate only when it
    /// registered. True only when the hotkey changed; false when cancelled, already open, refused or failed.
    /// </summary>
    private async Task<bool> ChooseLauncherHotkeyAsync(IntPtr owner = default)
    {
        if (HotkeyDialog.ActivateOpen()) return false; // a second click while it is open
        try
        {
            var cfg = RequireConfig();
            if (cfg == null) return false;
            return await _launcherHotkey.ChooseAsync(Hotkey.FromConfig(cfg.LauncherHotkey), owner,
                stored => _gate.RunAsync(() => { _pm.SetLauncherHotkey(stored); return true; }));
        }
        catch (Exception e)
        {
            ReportError(e);
            return false;
        }
    }

    // ---------- theme ----------

    /// <summary>Settings › Theme: saved inside the write gate, then applied to the WPF windows.</summary>
    private async Task SetThemeAsync(AppTheme theme)
    {
        try
        {
            if (RequireConfig() == null) return;
            await _gate.RunAsync(() => { _pm.SetTheme(ThemeService.ToConfig(theme)); return true; }); // resumes on the UI thread
            ThemeService.Apply(theme);
        }
        catch (Exception e) { ReportError(e); }
    }

    /// <summary>A hand-edited config.json: the WPF windows follow its theme. True when it changed.</summary>
    private static bool SyncTheme(ClauderooConfig cfg)
    {
        var theme = ThemeService.Parse(cfg.Theme);
        if (theme == ThemeService.Setting) return false;
        ThemeService.Apply(theme);
        return true;
    }

    // ---------- auto-switch ----------

    /// <summary>What a pass decided, and the default before it (the one a switch moved away from).</summary>
    private sealed record AutoSwitchOutcome(Decision Decision, string? From, SyncReport? Report);

    /// <summary>
    /// Runs <see cref="AutoSwitchPass"/> on a worker thread with the latest readings, then shows what it did. One pass
    /// at a time: readings that arrive meanwhile get one more pass afterwards.
    /// </summary>
    private async Task AutoSwitchAsync()
    {
        if (_autoSwitching) { _autoSwitchAgain = true; return; }
        _autoSwitching = true;
        try
        {
            do
            {
                _autoSwitchAgain = false;
                if (_configError != null) return;
                var readings = _usage.Readings; // replaced, never changed, by UsageView: safe to hand over
                AutoSwitchOutcome? outcome;
                try { outcome = await _gate.RunAsync(() => AutoSwitchPass(readings)); } // resumes on the UI thread
                catch (Exception e)
                {
                    // The switch failed; nothing was saved, so the next readings try again. The same failure again
                    // only goes to Recent messages: no balloon every few minutes.
                    if (e.Message == _autoSwitchError) AddRecent([TrayText.RecentError(e.Message)]);
                    else ReportError(e);
                    _autoSwitchError = e.Message;
                    return;
                }
                _autoSwitchError = null;
                if (outcome != null) Guard(() => ShowAutoSwitch(outcome));
            } while (_autoSwitchAgain);
        }
        catch (Exception) { /* never take the tray down from a background pass */ }
        finally
        {
            _autoSwitching = false;
            Guard(RebindOpenFlyout); // the default may have moved
        }
    }

    /// <summary>
    /// Worker thread, inside the write gate, so no other tray write (manual Set default, settings, syncs) interleaves:
    /// the shared <see cref="AutoSwitchRunner.RunPass(ProfileManager, IReadOnlyDictionary{string, UsageReading}, DateTimeOffset)"/>.
    /// A failed switch throws (reported, nothing saved). Null when the config or state can't be read right now: that
    /// is shown elsewhere, and the next readings try again.
    /// </summary>
    private AutoSwitchOutcome? AutoSwitchPass(IReadOnlyDictionary<string, UsageReading> readings)
    {
        var r = AutoSwitchRunner.RunPass(_pm, readings, DateTimeOffset.UtcNow);
        return r.ReadError != null ? null : new AutoSwitchOutcome(r.Decision, r.From, r.Report);
    }

    private void ShowAutoSwitch(AutoSwitchOutcome o)
    {
        switch (o.Decision)
        {
            case Decision.SwitchTo to:
                RefreshProfiles();
                UiWindows.RefreshProfilesList();
                _services.RaiseConfigChanged(); // the Auto-switch page's Last switch
                Balloon(TrayText.AutoSwitchBalloon(to.Reason, to.Profile), ToolTipIcon.Info);
                if (o.Report != null) QueueNotices(o.Report.Notices); // after the switch balloon, not over it
                Kick();
                break;
            case Decision.NoTarget nt:
                Balloon(TrayText.NoTargetBalloon(nt.Reason, o.From ?? ""), ToolTipIcon.Warning);
                break;
            case Decision.Recovered rec:
                var name = rec.Profile;
                Balloon(TrayText.RecoveredBalloon(name), ToolTipIcon.Info, onClick: () =>
                {
                    if (RequireConfig() is { } cfg && cfg.DefaultProfile != name) _ = SetDefaultAsync(name);
                });
                break;
        }
    }

    /// <summary>
    /// The Advanced menu's checkbox, saved inside the write gate (read, change and save in one go, so a running switch
    /// can't put back the old value). Turning it on decides right away with the readings already known.
    /// </summary>
    private async Task SetAutoSwitchAsync(bool on)
    {
        try
        {
            if (RequireConfig() == null) return;
            var s = await _gate.RunAsync(() => ConfigStore.Update(_paths, cfg =>
            {
                var settings = cfg.AutoSwitch ??= new AutoSwitchSettings();
                settings.Enabled = on;
                return settings;
            }));
            _services.RaiseConfigChanged(); // a clean Auto-switch page shows it
            QueueNotices([TrayText.AutoSwitchToggled(s)], now: true);
            if (on) _ = AutoSwitchAsync();
        }
        catch (Exception e) { ReportError(e); }
    }

    /// <summary>
    /// The tray's New profile…, the same path as the main window's: the dialog, then the new profile shown in the main
    /// window (another sign-in on its Account tab, with that provider picked) with what to do next. While the window is
    /// open it's the window's own New profile. Only when the window kept a page's unsaved edits is it a balloon.
    /// </summary>
    private async Task NewProfileAsync()
    {
        try
        {
            if (RequireConfig() is not { } cfg) return;
            if (UiWindows.NewProfileInMain())
            {
                RefreshProfiles();
                Kick();
                return;
            }
            if (NewProfileDialog.Ask(cfg.Profiles.Keys) is not { } made) return;
            var name = made.Name;
            var report = await _gate.RunAsync(() => _pm.Add(name)); // resumes on the UI thread
            RefreshProfiles();
            if (!UiWindows.ShowNewProfile(made, report, ready: () => true))
                QueueNotices([NewProfileModel.FollowUp(name, made.Provider, canOpenSettings: false), .. report.Notices], now: true);
            Kick();
        }
        catch (Exception e) { ReportError(e); }
    }

    private void OpenProfilesFolder()
    {
        Directory.CreateDirectory(_paths.ProfilesDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.ProfilesDir}\"") { UseShellExecute = true })?.Dispose();
    }

    private void ShowConfigFile()
    {
        var args = File.Exists(_paths.ConfigFile) ? $"/select,\"{_paths.ConfigFile}\"" : $"\"{_paths.Root}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true })?.Dispose();
    }

    private void SetUp()
    {
        using var held = _gate.TryEnter();
        if (held == null)
        {
            Balloon(TrayText.Busy, ToolTipIcon.Info);
            return;
        }
        try
        {
            _pm.Init();
        }
        catch (ClauderooException e)
        {
            Balloon(TrayText.SetUpFailed(e.Message), ToolTipIcon.Warning);
            return;
        }
        Balloon("clauderoo is set up. Your current Claude login is the 'personal' profile.", ToolTipIcon.Info);
        FullSync();
    }

    // ---------- watchers ----------

    // (Re)creates the watchers when there are none or the config's home paths changed.
    private void EnsureWatchers(ClauderooConfig cfg)
    {
        var key = cfg.HomeDir + "|" + cfg.HomeJson;
        if (_watchers.Count > 0 && key == _watchedKey) return;

        DisposeWatchers();
        _watchedKey = key;

        if (Directory.Exists(cfg.HomeDir))
            AddWatcher(cfg.HomeDir, "*", n => SharedFileNames.Contains(n, StringComparer.OrdinalIgnoreCase));

        var jsonDir = Path.GetDirectoryName(cfg.HomeJson);
        if (!string.IsNullOrEmpty(jsonDir) && Directory.Exists(jsonDir))
            AddWatcher(jsonDir, ".claude.json", _ => true);
    }

    private void DisposeWatchers()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }

    private void AddWatcher(string dir, string filter, Func<string, bool> accept)
    {
        var w = new FileSystemWatcher(dir)
        {
            Filter = filter,
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        w.Changed += (_, e) => { if (e.Name != null && accept(e.Name)) Kick(); };
        w.Created += (_, e) => { if (e.Name != null && accept(e.Name)) Kick(); };
        w.Deleted += (_, e) => { if (e.Name != null && accept(e.Name)) Kick(); };
        w.Renamed += (_, e) => { if (e.Name != null && accept(e.Name)) Kick(); };
        w.Error += (_, _) => OnWatcherError();
        w.EnableRaisingEvents = true;
        _watchers.Add(w);
    }

    // Overflow or a deleted watched dir: drop the watchers (recreated by EnsureWatchers) and resync.
    private void OnWatcherError() => Post(() => { DisposeWatchers(); _watchedKey = null; Kick(); });

    // Watcher events arrive on thread-pool threads; post to the UI thread to (re)start the timer.
    private void Kick() => Post(() => { _debounce.Stop(); _debounce.Start(); });

    private void Post(Action action)
    {
        try { _ui.Post(_ => action(), null); }
        catch (Exception) { /* shutting down */ }
    }

    // ---------- display changes ----------

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color or UserPreferenceCategory.General)
            Post(() => Guard(() => UpdateStatus())); // reloads the icon when High Contrast changed
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Post(() => Guard(() => UpdateStatus(forceIcon: true)));

    // ---------- balloons ----------

    /// <summary>
    /// Notices (backups kept, model updated…) need no action: combined into one balloon, at most one every 10 s.
    /// <paramref name="now"/>: the user just did something, so answer right away.
    /// </summary>
    private void QueueNotices(IEnumerable<string> notices, bool now = false)
    {
        _pendingNotices.AddRange(notices);
        if (_pendingNotices.Count == 0) return;
        if (now) { FlushNotices(force: true); return; }
        var wait = _lastBalloon + NoticeGap - DateTime.UtcNow;
        if (wait <= TimeSpan.Zero) FlushNotices();
        else if (!_noticeTimer.Enabled)
        {
            _noticeTimer.Interval = Math.Max(1, (int)wait.TotalMilliseconds);
            _noticeTimer.Start();
        }
    }

    private void FlushNotices(bool force = false)
    {
        if (_pendingNotices.Count == 0) return;
        if (!force && DateTime.UtcNow - _lastBalloon < NoticeGap) { QueueNotices([]); return; }
        var text = TrayText.Notices(_pendingNotices);
        _pendingNotices.Clear();
        Balloon(text, ToolTipIcon.Info);
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { ReportError(e); }
    }

    // Core and the launcher speak to the command line: known errors get plain words, the rest a short balloon that
    // opens the Problems window, where the original text is listed under Recent messages.
    private void ReportError(Exception e)
    {
        var (text, unknown) = TrayText.PlainError(e);
        AppLog.Warn($"Tray: {e.GetType().Name}: {e.Message}");
        if (unknown) AddRecent([TrayText.RecentError(e.Message)]);
        Balloon(text, ToolTipIcon.Warning, opensProblems: unknown);
    }

    // Every balloon decides for itself what clicking it does: open the Problems window, run onClick, or nothing.
    /// <summary>For tests: sees each balloon's text.</summary>
    internal static Action<string>? BalloonForTests { get; set; }

    private void Balloon(string text, ToolTipIcon kind, bool opensProblems = false, Action? onClick = null)
    {
        try
        {
            _balloonClick = onClick ?? (opensProblems ? new Action(ShowProblems) : null);
            _lastBalloon = DateTime.UtcNow;
            BalloonForTests?.Invoke(text);
            _icon.ShowBalloonTip(5000, "clauderoo", TrayText.Cut(text, 250), kind);
        }
        catch (Exception) { }
    }

    private bool _disposed;

    /// <summary>
    /// Safe to call more than once: Application.Run disposes the context when its thread exits, so a caller's own
    /// Dispose (a `using`) must not run everything again (UsagePoller's token source, for one, would throw).
    /// </summary>
    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            DisposeWatchers();
            _hotkey.Dispose();
            UiWindows.DisposeAll();
            _manageSignal.Dispose();
            _restartSignal.Dispose();
            _poller.Dispose();      // stops the loop first, then the client it uses
            _usageClient.Dispose();
            _usageHandler.Dispose();
            _debounce.Dispose();
            _runningTimer.Dispose();
            _flyout?.Close();
            _noticeTimer.Dispose();
            _updateTimer.Dispose();
            _wpfWarmUp.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
            _trayIcon?.Dispose();
            _owner.DestroyHandle();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>
    /// An invisible top-level window, brought to the foreground before the menu is shown from a left click (so an
    /// outside click closes it). The app is system-DPI-aware (the default; Program.cs doesn't change it), so Windows
    /// doesn't send it WM_DPICHANGED today: scaling changes reach the tray through DisplaySettingsChanged. The
    /// handler stays so the icon also follows the DPI if the app is ever made per-monitor aware.
    /// </summary>
    private sealed class OwnerWindow : NativeWindow
    {
        private const int WmDpiChanged = 0x02E0;
        private readonly Action _dpiChanged;

        public OwnerWindow(Action dpiChanged)
        {
            _dpiChanged = dpiChanged;
            CreateHandle(new CreateParams { Caption = "clauderoo-tray-owner" });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmDpiChanged) _dpiChanged();
            base.WndProc(ref m);
        }
    }
}

/// <summary>An environment that lives only in memory: the isolated tray of the start-time measurement uses it.</summary>
internal sealed class MemoryEnvStore : IEnvStore
{
    private readonly Dictionary<string, string> _user = new(StringComparer.OrdinalIgnoreCase);
    public string? GetProcess(string name) => null;
    public string? GetUser(string name) => _user.TryGetValue(name, out var v) ? v : null;
    public void SetUser(string name, string? value)
    {
        if (value == null) _user.Remove(name);
        else _user[name] = value;
    }
}
