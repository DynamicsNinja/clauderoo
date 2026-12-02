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
    private static ProfilesForm? _profiles;
    private static ProblemsForm? _problems;
    private static ConversationsForm? _conversations;
    private static LauncherWindow? _launcher;
    private static DoctorForm? _doctor;
    private static UpdateForm? _update;
    private static MainWindow? _main;

    // ---------- Profiles ----------

    /// <summary>The Profiles window: reloaded and brought to the front when open; <paramref name="closed"/> runs when it closes.</summary>
    public static void ShowProfiles(ProfileManager pm, Action<string> startSession, Action showProblems, UsageView usage,
        WriteGate gate, Action autoSwitchChanged, Func<bool> ready, Action closed)
    {
        if (_profiles is { IsDisposed: false })
        {
            _profiles.ShowAndActivate(reload: true);
            return;
        }
        if (!ready()) return;
        var form = new ProfilesForm(pm, startSession, showProblems, usage, gate, autoSwitchChanged: autoSwitchChanged);
        form.FormClosed += (_, _) =>
        {
            if (_profiles == form) _profiles = null;
            closed(); // pick up what was changed there
        };
        _profiles = form;
        form.ShowAndActivate(reload: false);
    }

    /// <summary>The profile list changed elsewhere (default, auto-switch, a new profile): the open Profiles window follows.</summary>
    public static void RefreshProfilesList()
    {
        if (_profiles is { IsDisposed: false } f) f.RefreshList();
    }

    // ---------- main window ----------

    /// <summary>
    /// The main window on <paramref name="profile"/> and <paramref name="page"/> (see <see cref="MainWindow.Open"/>):
    /// made on first use with <paramref name="services"/> once <paramref name="ready"/>, brought to the front afterwards.
    /// </summary>
    public static void ShowMain(Func<ShellServices> services, string? profile, string? page, Func<bool> ready)
    {
        if (_main is not { } w)
        {
            if (!ready()) return;
            w = new MainWindow(services());
            var created = w;
            w.Closed += (_, _) => { if (_main == created) _main = null; };
            _main = w;
        }
        w.Open(profile, page);
    }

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

    /// <summary>The conversation picker.</summary>
    public static void ShowConversations(Func<Task<IReadOnlyList<Conversation>>> load, Func<IReadOnlyList<ProfileInfo>> profiles,
        Func<Conversation, ContinueTarget, Task<CopyOutcome>> continueAsync, Func<bool> ready)
    {
        if (_conversations is { IsDisposed: false } open)
        {
            _ = open.ShowAndActivate();
            return;
        }
        if (!ready()) return;
        var form = new ConversationsForm(load, profiles, continueAsync);
        form.FormClosed += (_, _) => { if (_conversations == form) _conversations = null; };
        _conversations = form;
        _ = form.ShowAndActivate();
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
    public static void ShowUpdate(string repo, Action restart, bool askFirst, Action<ReleaseInfo?> checkedLatest)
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
    /// Closes the windows before exiting. False when the Profiles or main window stayed open (unsaved changes, Cancel): the
    /// tray keeps running.
    /// </summary>
    public static bool CloseForExit()
    {
        _problems?.Close();
        _conversations?.Close();
        _launcher?.Close();
        if (_main is { } main)
        {
            main.Close(); // asks about unsaved edits first
            if (main.IsVisible) return false;
        }
        if (_profiles is { IsDisposed: false } profiles)
        {
            profiles.Close();
            if (!profiles.IsDisposed && profiles.Visible) return false;
        }
        return true;
    }

    /// <summary>When the tray is disposed.</summary>
    public static void DisposeAll()
    {
        _profiles?.Dispose();
        _problems?.Dispose();
        _conversations?.Dispose();
        _launcher?.Close(); // a WPF window has no Dispose
        _doctor?.Dispose();
        _update?.Close(); // a WPF window: closing is its disposal
        _main?.Close();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
