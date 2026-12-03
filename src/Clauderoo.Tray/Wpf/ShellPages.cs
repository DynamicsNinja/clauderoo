using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// A page of the main window: a profile tab (Account, Folders, Environment, Sharing) or an app page (Folders &amp;
/// launcher, Conversations, Auto-switch, Settings). Implemented by a WPF <c>UserControl</c> in Wpf/Pages, which the
/// window hosts as is (so the class must be a <see cref="System.Windows.FrameworkElement"/>).
/// <para>
/// The shell (<see cref="MainShellModel"/>) makes a new page each time it's shown, calls <see cref="Load"/> once with
/// the profile (null for an app page), and shows Save and Revert in its footer while <see cref="IsDirty"/>. Before it
/// leaves a dirty page (another profile, tab or page, or closing the window) it asks today's "Save changes to x?":
/// Yes calls <see cref="Save"/> (and stays when it returns false), No calls <see cref="Revert"/>.
/// </para>
/// </summary>
internal interface IShellPage
{
    /// <summary>The page's name: an app page's header, and the "Save changes to …?" question on an app page.</summary>
    string Title { get; }

    /// <summary>True while the page holds edits that aren't saved. Raise <see cref="DirtyChanged"/> when it changes.</summary>
    bool IsDirty { get; }

    /// <summary>Fills the page for <paramref name="profile"/> (null: an app page). Called once, after construction.</summary>
    void Load(string? profile);

    /// <summary>Saves the edits; false (after showing why) when nothing was saved. Clean afterwards on success.</summary>
    bool Save();

    /// <summary>Throws the edits away: the page shows what is saved again.</summary>
    void Revert();

    /// <summary>Raised when <see cref="IsDirty"/> may have changed.</summary>
    event Action? DirtyChanged;

    /// <summary>
    /// True for a page that saves through the footer (Account, Environment, Auto-switch): the footer keeps Revert and
    /// Save in place, disabled while clean, so the page doesn't jump on the first edit (B-26).
    /// </summary>
    bool HasFooterSave => false;
}

/// <summary>
/// A page's result line (B-21). Hosted by the shell, the text goes to the footer's result line and the page's own line
/// stays hidden (it keeps the text, for tests); a page on its own shows its line. A clear only clears the footer while
/// the footer still shows this page's result.
/// </summary>
internal static class PageResult
{
    /// <summary>Shows <paramref name="text"/>; true when the shell took it (the caller then keeps its own line hidden).</summary>
    /// <param name="ownLine">The page's own line, hidden when the shell takes the text; null for a page with none.</param>
    /// <param name="passive">
    /// A note about the page rather than the result of something the user did (Conversations' count, "Looking for…"): it
    /// never replaces a result the user can still act on (the shell's Undo after a remove), so opening the page doesn't
    /// end that offer. It is dropped while one is pending.
    /// </param>
    public static bool Show(ShellServices s, object page, System.Windows.UIElement? ownLine, string text, bool problems = false,
        Action? link = null, string? linkText = null, bool passive = false)
    {
        if (s.ShowStatus is not { } show) return false;
        if (ownLine != null) ownLine.Visibility = System.Windows.Visibility.Collapsed;
        if (passive && s.ResultPending()) return true;
        show(page, text, problems, link, linkText);
        return true;
    }
}

/// <summary>
/// What pages need from the tray: the profile manager, the usage readings, the write gate and the tray's actions.
/// The tray builds one for the main window (<see cref="MainWindow"/>), which hands it to <see cref="ShellPages"/>;
/// a page test builds its own and passes it to the page's constructor.
/// </summary>
internal sealed class ShellServices(ProfileManager pm)
{
    public ProfileManager Pm { get; } = pm;

    /// <summary>The tray's usage readings and Refresh; null: usage says nothing is known yet.</summary>
    public UsageView? Usage { get; init; }

    /// <summary>The tray's write gate: the window's writes take turns with the tray's (syncs, auto-switch).</summary>
    public WriteGate? Gate { get; init; }

    /// <summary>Starts a session of the profile (the tray's Start; throws plain words when it fails).</summary>
    public Action<string> StartSession { get; init; } = _ => { };

    /// <summary>
    /// Pages call this after they saved something right away (a folder added, sharing changed, a start folder): the
    /// window reads the profiles again and updates the sidebar, the header and the tab captions and counts. The page
    /// shown, and any unsaved edits on it, stay. The main window sets it; it's a no-op for a page on its own.
    /// </summary>
    public Action ProfilesChanged { get; set; } = () => { };

    /// <summary>
    /// A page saved the profile's edits itself (Account's Save and check), not through the footer: the shell shows its
    /// restart note as after a footer Save. The shell's model sets it; it's a no-op for a page on its own.
    /// </summary>
    public Action PageSaved { get; set; } = () => { };

    /// <summary>
    /// The shell's result line (B-21): a page reports what its action did here (owner: the page; text, "" to clear its
    /// own line; problems: shown as an error; link and its text: Open Problems… unless given, as Folders' Undo), so every
    /// result shows in one place, the footer.
    /// Null for a page on its own (tests): the page then shows its own line. See <see cref="PageResult"/>.
    /// </summary>
    public Action<object, string, bool, Action?, string?>? ShowStatus { get; set; }

    /// <summary>
    /// True while the shell's result line offers something to act on (Undo after a remove): a page's passive note
    /// (<see cref="PageResult.Show"/>) then leaves it alone. The shell's model sets it.
    /// </summary>
    public Func<bool> ResultPending { get; set; } = () => false;

    /// <summary>
    /// The Account page's setup checks: each profile's last one, and the one running (T10). Default the tray's own
    /// (<see cref="SetupChecks.Shared"/>, kept for the life of the process); a test gives its own.
    /// </summary>
    public SetupChecks Checks { get; init; } = SetupChecks.Shared;

    private Func<ProfileInfo, ShellCheck?>? _lastCheck;
    private Action<string>? _beforeMoves;
    private Action<string, string>? _afterRenamed;
    private Action<string>? _afterRemoved;

    /// <summary>A profile's last setup check for the sidebar's badge (null: none). Default <see cref="SetupChecks.Badge"/>.</summary>
    public Func<ProfileInfo, ShellCheck?>? LastCheck
    {
        get => _lastCheck ?? Checks.Badge;
        set => _lastCheck = value;
    }

    /// <summary>
    /// Called before a profile's folder moves (Rename, Remove), with its name: a setup check running in it is stopped,
    /// as the old window did (StopCheckAndWait). Default <see cref="SetupChecks.StopAndWait"/>.
    /// </summary>
    public Action<string>? BeforeProfileMoves
    {
        get => _beforeMoves ?? Checks.StopAndWait;
        set => _beforeMoves = value;
    }

    /// <summary>
    /// Called after a rename succeeded, with the old and the new name: the setup-check record moves to the new name, as
    /// the old window did (LastChecks). Default <see cref="SetupChecks.Rename"/>.
    /// </summary>
    public Action<string, string>? AfterProfileRenamed
    {
        get => _afterRenamed ?? Checks.Rename;
        set => _afterRenamed = value;
    }

    /// <summary>
    /// Called after a profile was removed, with its name: its setup-check record goes, as the old window did
    /// (LastChecks.Remove). Default <see cref="SetupChecks.Forget"/>.
    /// </summary>
    public Action<string>? AfterProfileRemoved
    {
        get => _afterRemoved ?? Checks.Forget;
        set => _afterRemoved = value;
    }

    private Func<string?, IReadOnlyList<RunningSession>?>? _tryRunning;

    /// <summary>
    /// The clauderoo-started sessions running (of one profile, or all with null); null when that can't be told right
    /// now. Default <see cref="SessionTracker.TryRunning"/>, under its machine-wide lock; tests give their own.
    /// </summary>
    public Func<string?, IReadOnlyList<RunningSession>?> TryRunning
    {
        get => _tryRunning ?? (name => Pm.Sessions.TryRunning(name));
        init => _tryRunning = value;
    }

    private Func<Task<IReadOnlyList<Conversation>>>? _loadConversations;

    /// <summary>
    /// T14: reads every conversation across the profiles (on a worker thread; the result comes back to the caller's
    /// thread). Default <see cref="ConversationIndex.List"/>; <see cref="UiWindows.ShowConversations"/> hands in the tray's.
    /// </summary>
    public Func<Task<IReadOnlyList<Conversation>>> LoadConversations
    {
        get => _loadConversations ?? (() => Task.Run(() => ConversationIndex.List(Pm)));
        set => _loadConversations = value;
    }

    private Func<Conversation, ContinueTarget, Task<CopyOutcome>>? _continueConversation;

    /// <summary>
    /// T14: copies a conversation into the chosen profile and opens a new tab resuming it (the tray's; plain words on
    /// failure). The default can't launch anything, so it says so.
    /// </summary>
    public Func<Conversation, ContinueTarget, Task<CopyOutcome>> ContinueConversation
    {
        get => _continueConversation ?? ((_, _) => throw new ClauderooException("Continuing a conversation isn't available here."));
        set => _continueConversation = value;
    }

    /// <summary>Opens the tray's Problems window; null: a result lists problem titles only.</summary>
    public Action? ShowProblems { get; init; }

    /// <summary>Called after the Auto-switch settings were saved (the tray decides again).</summary>
    public Action? AutoSwitchChanged { get; init; }

    /// <summary>
    /// Raised by the tray after it changed the config on its own (the auto-switch toggle). A clean page shows the new
    /// state; a page with edits keeps them. Subscribers marshal to the UI thread themselves.
    /// </summary>
    public event Action? ConfigChanged;

    /// <summary>Raises <see cref="ConfigChanged"/>.</summary>
    public void RaiseConfigChanged() => ConfigChanged?.Invoke();

    /// <summary>Runs the CLI hidden (folder launches), as the launcher and desktop shortcuts do.</summary>
    public Func<IReadOnlyList<string>, (int Code, string Err)> RunCli { get; init; } = ShortcutLaunch.RunCliHidden;

    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

    public Func<string, bool> DirExists { get; init; } = Directory.Exists;

    private Func<IntPtr, Task<bool>>? _changeLauncherHotkey;

    /// <summary>
    /// Opens the hotkey dialog (above the window with handle <c>owner</c>, 0 for none) and applies the hotkey it returns;
    /// false when cancelled. The default only saves it (Pm.SetLauncherHotkey in the write gate), and the tray registers
    /// it when it next reads the config. The tray supplies a version that suspends the hotkey while the dialog is open
    /// and says when it's in use (T17); the Folders page and the Settings page (T16) both call this.
    /// </summary>
    public Func<IntPtr, Task<bool>> ChangeLauncherHotkey
    {
        get => _changeLauncherHotkey ?? SaveLauncherHotkeyAsync;
        init => _changeLauncherHotkey = value;
    }

    private async Task<bool> SaveLauncherHotkeyAsync(IntPtr owner)
    {
        var current = Hotkey.FromConfig(Pm.Config.LauncherHotkey)?.ToString();
        var value = HotkeyDialog.Ask(current, owner == IntPtr.Zero ? null : new WindowHandle(owner));
        if (value == null) return false;
        await RunWriteAsync(() => { Pm.SetLauncherHotkey(value); return true; });
        return true;
    }

    private sealed class WindowHandle(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    /// <summary>A write on a worker thread, waiting its turn in the tray's write gate (the window never blocks).</summary>
    public Task<T> RunWriteAsync<T>(Func<T> write) => Gate != null ? Gate.RunAsync(write) : Task.Run(write);

    /// <summary>
    /// A write on the UI thread inside the tray's write gate. The gate is only tried, never waited on: while another
    /// write runs (a sync, an automatic switch) this throws <see cref="TrayText.Busy"/>, shown as a message.
    /// </summary>
    public T Write<T>(Func<T> write)
    {
        if (Gate == null) return write();
        using var held = Gate.TryEnter() ?? throw new ClauderooException(TrayText.Busy);
        return write();
    }

    public void Write(Action write) => Write(() => { write(); return true; });

    /// <summary>The Settings page's tray state and handlers (T16); the defaults change nothing on this PC.</summary>
    public SettingsHooks Settings { get; init; } = new();
}

/// <summary>
/// The main window's pages, by key: one line in <see cref="Tabs"/> or <see cref="Pages"/> makes each page, e.g.
/// <code>["env"] = () => new EnvironmentPage(Services),</code>
/// A page gets the tray's services through its constructor (<see cref="Services"/>, set by the main window).
/// </summary>
internal static class ShellPages
{
    /// <summary>The profile tabs, in the order the window shows them.</summary>
    public static readonly IReadOnlyList<string> ProfileTabKeys = ["account", "folders", "env", "sharing"];

    /// <summary>The app pages, in the order the sidebar shows them.</summary>
    public static readonly IReadOnlyList<string> AppPageKeys = ["folders-launcher", "conversations", "auto-switch", "settings"];

    /// <summary>The services the pages are made with; the main window sets them when it's created.</summary>
    public static ShellServices? Services { get; set; }

    private static ShellServices S =>
        Services ?? throw new InvalidOperationException("ShellPages.Services isn't set: the main window sets it.");

    private static readonly Dictionary<string, Func<IShellPage>> Tabs = new(StringComparer.Ordinal)
    {
        ["account"] = () => new AccountPage(S),
        ["folders"] = () => new FoldersPage(S),
        ["env"] = () => new EnvironmentPage(S),
        ["sharing"] = () => new SharingPage(S),
    };

    private static readonly Dictionary<string, Func<IShellPage>> Pages = new(StringComparer.Ordinal)
    {
        ["folders-launcher"] = () => new FoldersPage(S, appPage: true),
        ["conversations"] = () => new ConversationsPage(S),
        ["auto-switch"] = () => new AutoSwitchPage(S),
        ["settings"] = () => new SettingsPage(S),
    };

    /// <summary>Makes the profile tab <paramref name="key"/>: "account", "folders", "env" or "sharing".</summary>
    public static Func<IShellPage> ProfileTab(string key) =>
        Tabs.TryGetValue(key, out var make) ? make : throw new ArgumentException($"No profile tab '{key}'.", nameof(key));

    /// <summary>Makes the app page <paramref name="key"/>: "folders-launcher", "conversations", "auto-switch" or "settings".</summary>
    public static Func<IShellPage> AppPage(string key) =>
        Pages.TryGetValue(key, out var make) ? make : throw new ArgumentException($"No app page '{key}'.", nameof(key));

    /// <summary>True for an app page's key (the rest are profile tabs).</summary>
    public static bool IsAppPage(string key) => Pages.ContainsKey(key);

    /// <summary>The sidebar's name for an app page.</summary>
    public static string AppPageTitle(string key) => key switch
    {
        "folders-launcher" => "Folders & launcher",
        "conversations" => "Conversations",
        "auto-switch" => "Auto-switch",
        "settings" => "Settings",
        _ => throw new ArgumentException($"No app page '{key}'.", nameof(key)),
    };

    /// <summary>The app page's icon (a WPF-UI symbol name), the same in the sidebar and the command bar.</summary>
    public static string AppPageIcon(string key) => key switch
    {
        "folders-launcher" => "Folder24",
        "conversations" => "History24",
        "auto-switch" => "ArrowSwap24",
        "settings" => "Settings24",
        _ => throw new ArgumentException($"No app page '{key}'.", nameof(key)),
    };
}
