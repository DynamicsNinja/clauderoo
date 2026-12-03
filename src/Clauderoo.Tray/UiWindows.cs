using System.Runtime.InteropServices;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// Every window the tray opens, one at a time each: opened on first use, brought to the front afterwards. TrayContext
/// goes through here only, so moving a window to WPF changes its method bodies here and nothing in TrayContext. The
/// parameters are what TrayContext passes; <c>ready</c> is its config check before a window is first opened.
/// </summary>
internal static class UiWindows
{
    private static ProblemsForm? _problems;
    private static LauncherWindow? _launcher;
    private static DoctorForm? _doctor;
    private static UpdateForm? _update;

    // ---------- the main window ----------

    private static ShellServices? _services;
    private static Action? _mainClosed;

    /// <summary>
    /// At tray start: the services every page of the one main window gets (<see cref="ShellPages.Services"/> too), and
    /// what runs each time that window closes (the tray picks up what was changed there).
    /// </summary>
    public static void Init(ShellServices services, Action? closed = null)
    {
        _services = services;
        ShellPages.Services = services;
        _mainClosed = closed;
    }

    /// <summary>The main window's services (<see cref="Init"/>); throws when the tray hasn't set them up.</summary>
    internal static ShellServices Services =>
        _services ?? throw new InvalidOperationException("The main window's services aren't set: UiWindows.Init must be called at tray start.");

    /// <summary>Tests: the services as they are (null before <see cref="Init"/>), and setting them back.</summary>
    internal static ShellServices? ServicesForTest
    {
        get => _services;
        set => _services = value;
    }

    /// <summary>The one main window while it's open (every page, profile and tab is in it); null when it's closed.</summary>
    internal static MainWindow? Main { get; set; }

    /// <summary>The open main window, or a new one once <paramref name="ready"/> (asked only when there is none).</summary>
    private static MainWindow? EnsureMain(Func<bool> ready)
    {
        if (Main is { } open) return open;
        if (!ready()) return null;
        var w = new MainWindow(Services);
        w.Closed += (_, _) =>
        {
            if (Main == w) Main = null;
            _mainClosed?.Invoke();
        };
        Main = w;
        return w;
    }

    /// <summary>
    /// The main window on <paramref name="profile"/> and <paramref name="page"/> (see <see cref="MainWindow.Open"/>):
    /// made on first use once <paramref name="ready"/>, brought to the front afterwards.
    /// </summary>
    public static void ShowMain(string? profile, string? page, Func<bool> ready)
    {
        if (EnsureMain(ready) is { } w) w.Open(profile, page);
    }

    /// <summary>
    /// Manage profiles…, --manage, the Problems window's link and a tile's Profile settings…: the main window on
    /// <paramref name="profile"/> (and its <paramref name="tab"/>). With no profile it stays on the profile shown, or
    /// opens on the default. Already open: the list is read again first, as the old Profiles window did.
    /// </summary>
    public static void ShowProfiles(string? profile, Func<bool> ready, string? tab = null)
    {
        var existed = Main != null;
        if (EnsureMain(ready) is not { } w) return;
        if (existed) w.RefreshList();
        if (profile == null && w.Model.Current == null) profile = DefaultProfile();
        w.Open(profile, tab);
    }

    // The default profile (else home, else none): where Manage profiles… opens when no profile is shown.
    private static string? DefaultProfile()
    {
        try
        {
            var list = Services.Pm.List();
            return (list.FirstOrDefault(p => p.IsDefault) ?? list.FirstOrDefault(p => p.IsHome))?.Name;
        }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The tray's New profile… while the main window is open: the window's own New profile (Ctrl+N).</summary>
    public static bool NewProfileInMain()
    {
        if (Main is not { } w) return false;
        w.NewProfile();
        return true;
    }

    /// <summary>
    /// The tray made <paramref name="made"/> (its dialog, then Add): the main window shows it, with its Account tab and
    /// provider for another sign-in, and says what to do next. False when it wasn't shown (the window's page kept
    /// unsaved edits): the tray says it instead.
    /// </summary>
    public static bool ShowNewProfile(NewProfileResult made, SyncReport report, Func<bool> ready) =>
        EnsureMain(ready) is { } w && w.ShowNewProfile(made, report);

    /// <summary>The profile list changed elsewhere (default, auto-switch, a new profile): the open main window follows.</summary>
    public static void RefreshProfilesList() => Main?.RefreshList();

    // ---------- Problems ----------

    /// <summary>
    /// The Problems window with the config error (when <paramref name="configError"/> is set) or the problems, and
    /// the recent messages added; the caller clears its own list of them afterwards.
    /// </summary>
    public static void ShowProblems(Func<Problem, Task<FixOutcome>> fix, Action openProfiles, string? configError,
        IReadOnlyList<Problem> problems, IReadOnlyList<string> recent)
    {
        var form = _problems;
        if (form is not { IsDisposed: false })
        {
            form = new ProblemsForm(fix, openProfiles);
            var created = form;
            form.Closed += (_, _) => { if (_problems == created) _problems = null; };
            _problems = form;
        }
        if (configError is { } headline) form.ShowConfigError(headline);
        else form.SetProblems(problems);
        form.AddRecent(recent);
        form.ShowAndActivate();
    }

    /// <summary>The config can't be loaded: an existing Problems window says so.</summary>
    public static void ShowProblemsConfigError(string headline) => _problems?.ShowConfigError(headline);

    /// <summary>New problems: an existing Problems window lists them.</summary>
    public static void SetProblems(IReadOnlyList<Problem> problems) => _problems?.SetProblems(problems);

    /// <summary>Adds the lines to the Problems window when it is open and visible; false when it isn't (keep them).</summary>
    public static bool TryAddRecent(IReadOnlyList<string> lines)
    {
        if (_problems is not { IsDisposed: false, Visible: true } form) return false;
        form.AddRecent(lines);
        return true;
    }

    // ---------- Conversations ----------

    /// <summary>
    /// The conversation picker: the main window's Conversations page (its list and Continue are the services' own).
    /// <paramref name="ready"/> is asked only when the window isn't open. Already on the page: the list is read again,
    /// as the old window did when brought to the front.
    /// </summary>
    public static void ShowConversations(Func<bool> ready)
    {
        var existed = Main != null;
        if (EnsureMain(ready) is not { } w) return;
        if (existed && w.Model.PageKey == "conversations" && w.Model.Page is ConversationsPage p) _ = p.ReloadAsync();
        w.Open(page: "conversations");
    }

    // ---------- folder launcher ----------

    /// <summary>
    /// The folder launcher, brought to the foreground (called while handling WM_HOTKEY, when Windows lets this
    /// process take it). <paramref name="config"/> is asked only when the launcher isn't open; null: not opened.
    /// </summary>
    public static void ShowLauncher(Func<ClauderooConfig?> config, ClauderooPaths paths, IReadOnlyDictionary<string, UsageReading> usage,
        Func<IReadOnlyList<string>, (int Code, string Err)> runCli, Func<DateTimeOffset> now, Func<string, bool> dirExists)
    {
        if (_launcher is not { IsClosed: false } form)
        {
            if (config() is not { } cfg) return;
            form = new LauncherWindow(cfg, paths, usage, runCli, now, dirExists);
            var created = form;
            form.Closed += (_, _) => { if (_launcher == created) _launcher = null; };
            _launcher = form;
        }
        form.ShowAndActivate();
        SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(form).Handle);
    }

    // ---------- update ----------

    /// <summary>The update window (check, download, install).</summary>
    public static void ShowUpdate(string repo, Func<bool> restart, bool askFirst, Action<ReleaseInfo?> checkedLatest)
    {
        if (_update is not { IsClosed: false } form)
        {
            form = new UpdateForm(repo, restart, askFirst, checkedLatest);
            var created = form;
            form.Closed += (_, _) => { if (_update == created) _update = null; };
            _update = form;
            WpfHost.ShowModeless(form);
        }
        if (form.WindowState == System.Windows.WindowState.Minimized) form.WindowState = System.Windows.WindowState.Normal;
        form.Activate();
    }

    /// <summary>Before restarting on a new version.</summary>
    public static void CloseUpdate() => _update?.Close();

    // ---------- Check this PC ----------

    /// <summary>The read-only `cr doctor` checklist.</summary>
    public static void ShowDoctor(ClauderooPaths paths, IEnvStore env)
    {
        if (_doctor is not { IsDisposed: false } form)
        {
            form = new DoctorForm(paths, env);
            var created = form;
            form.Closed += (_, _) => { if (_doctor == created) _doctor = null; };
            _doctor = form;
        }
        form.ShowAndActivate();
    }

    // ---------- exit ----------

    /// <summary>
    /// Closes the windows before exiting. False when the main window stayed open (unsaved changes, Cancel): the
    /// tray keeps running.
    /// </summary>
    public static bool CloseForExit()
    {
        _problems?.Close();
        _launcher?.Close();
        if (Main is { } main)
        {
            main.Close(); // asks about unsaved edits first
            if (main.IsVisible) return false;
        }
        return true;
    }

    /// <summary>When the tray is disposed.</summary>
    public static void DisposeAll()
    {
        _problems?.Dispose();
        _launcher?.Close(); // a WPF window has no Dispose
        _doctor?.Dispose();
        _update?.Close(); // a WPF window: closing is its disposal
        Main?.Close();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
