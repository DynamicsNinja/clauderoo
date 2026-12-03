using System.ComponentModel;
using System.Globalization;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>The answer to "Save changes to x?": Yes, No or Cancel.</summary>
internal enum LeaveAnswer { Save, Discard, Cancel }

/// <summary>
/// A profile's last setup check, for the sidebar: its status (null: no result) and the short text next to the glyph
/// (the time of an OK check, as the old list showed). T10 supplies it through <see cref="ShellServices.LastCheck"/>.
/// </summary>
internal sealed record ShellCheck(CheckStatus? Status, string Text)
{
    /// <summary>A check that ran but couldn't verify the sign-in (a key or token without the live test): ⓘ in the sidebar.</summary>
    public bool Unverified => Status == null;
}

/// <summary>
/// A profile in the sidebar. Updated in place (running count, usage line, default star, check), so a refresh doesn't
/// rebuild the list and keyboard focus stays on its row.
/// </summary>
internal sealed class ShellProfileItem(ProfileInfo info, int running, string subline, ShellCheck? check) : INotifyPropertyChanged
{
    public ProfileInfo Info { get; private set; } = info;
    public int Running { get; private set; } = running;
    public string Subline { get; private set; } = subline;
    public ShellCheck? Check { get; private set; } = check;

    public string Name => Info.Name;
    public bool IsDefault => Info.IsDefault;
    public bool IsHome => Info.IsHome;
    public bool IsRunning => Running > 0;

    /// <summary>The row's accessible name, as the old Profiles list's: "work, default — Claude login · someone@…".</summary>
    public string AccessibleName =>
        Name + (IsDefault ? ", default" : "") + (IsHome ? ", home" : "") + " — " + TrayText.Describe(Info);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Takes the new values; raises a change only when something differs. True when it did.</summary>
    internal bool Update(ProfileInfo info, int running, string subline, ShellCheck? check)
    {
        if (ReferenceEquals(info, Info) && running == Running && subline == Subline && Equals(check, Check)) return false;
        (Info, Running, Subline, Check) = (info, running, subline, check);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
        return true;
    }
}

/// <summary>An app page in the sidebar; <see cref="Icon"/> is a WPF-UI symbol name, <see cref="Meta"/> the note on the right.</summary>
internal sealed record ShellAppItem(string Key, string Title, string Icon, string Meta);

/// <summary>A tab of the profile shown: its key (see <see cref="ShellPages"/>) and caption ("Folders (2)").</summary>
internal sealed record ShellTab(string Key, string Caption);

/// <summary>One usage window: "5-hour", 42, "42%, resets 15:40" (the bar's text), "42%" and "resets 15:40" (a tile's).</summary>
internal sealed record UsageBarRow(string Name, double Percent, string Value, string Big, string Reset, UsageLevel Level)
{
    /// <summary>As the old window's bar: "5-hour usage: 42%, resets 15:40".</summary>
    public string AccessibleName => $"{Name} usage: {Value}";
}

/// <summary>The questions and messages the shell's actions show; the window shows real dialogs, tests answer them.</summary>
internal interface IShellPrompts
{
    /// <summary>A name (InputDialog): title, prompt, initial text, the rule. Null when cancelled.</summary>
    string? AskName(string title, string prompt, string? initial, Func<string, string?> rule);

    /// <summary>
    /// A destructive question answered with a verb (<c>Message.Confirm</c>): the heading, the text, and the verb's button
    /// ("_Remove"), with Cancel taking Enter. True when the verb was chosen.
    /// </summary>
    bool Confirm(string? heading, string text, string verb);

    /// <summary>An OK message with an information sign.</summary>
    void Inform(string text);

    /// <summary>The New profile dialog, given the names that exist. Null when cancelled.</summary>
    NewProfileResult? AskNewProfile(IReadOnlyList<string> existing);
}

/// <summary>
/// The main window, with no UI: the profiles and app pages in the sidebar, which one is shown (and its tab), the page
/// itself, the header and usage, the profile actions (New, Rename, Remove with Undo, Duplicate, Set as default, Start),
/// and the guard that asks before unsaved edits on a page are left behind, with today's question.
/// </summary>
internal sealed class MainShellModel : INotifyPropertyChanged
{
    /// <summary>The caption of the "Save changes to x?" message box, as today's ConfirmLeave.</summary>
    public const string LeaveCaption = "clauderoo";

    /// <summary>Today's ConfirmLeave question (Yes, No, Cancel).</summary>
    public static string LeaveQuestion(string name) => $"Save changes to {name}?";

    private readonly ShellServices _s;
    private readonly ProfileManager _pm;
    private readonly Func<string, LeaveAnswer> _ask;
    private readonly IShellPrompts? _prompts;
    private readonly Func<string, IShellPage> _tab;
    private readonly Func<string, IShellPage> _app;
    private IReadOnlyList<ProfileInfo> _infos = [];
    private Dictionary<string, int> _running = new(StringComparer.Ordinal);
    private int _warnFrom = TrayText.DefaultWarn; // read with the profiles, so a usage poll touches no file
    private bool _settingDefault;
    private bool _refreshingUsage;
    private bool _saved;        // the profile shown was saved here: the restart note may apply
    private string? _undoName;  // removed profile the result line offers to restore
    private Action? _statusLink;
    private object? _statusOwner; // the page whose result the line shows (B-21); null: the shell's own

    /// <param name="ask">Asks "Save changes to x?" (the window shows a message box).</param>
    /// <param name="prompts">The actions' dialogs; null: the actions that need one do nothing.</param>
    /// <param name="tab">Makes a profile tab by key; default <see cref="ShellPages.ProfileTab"/>.</param>
    /// <param name="app">Makes an app page by key; default <see cref="ShellPages.AppPage"/>.</param>
    public MainShellModel(ShellServices services, Func<string, LeaveAnswer> ask, IShellPrompts? prompts = null,
        Func<string, IShellPage>? tab = null, Func<string, IShellPage>? app = null)
    {
        _s = services;
        _pm = services.Pm;
        _ask = ask;
        _prompts = prompts;
        _tab = tab ?? (k => ShellPages.ProfileTab(k)());
        _app = app ?? (k => ShellPages.AppPage(k)());
        if (_s.Usage != null) _s.Usage.Changed += OnUsageChanged;
        _s.PageSaved = MarkSaved;
        _s.ShowStatus = ShowPageStatus;
        _s.ResultPending = () => _undoName != null;
        RefreshRunning = () =>
        {
            IReadOnlyList<RunningSession>? now;
            try { now = _s.TryRunning(null); }
            catch (Exception) { now = null; }
            if (now != null) ApplyRunning(now);
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Shows a failure (a message box in the window).</summary>
    public Action<string> ShowError { get; set; } = _ => { };

    // ---------- state ----------

    /// <summary>The sidebar's profiles. A new list only when profiles come or go; otherwise the rows update in place.</summary>
    public IReadOnlyList<ShellProfileItem> Profiles { get; private set; } = [];

    public IReadOnlyList<ShellAppItem> AppItems { get; private set; } = [];

    /// <summary>The profile shown; null while an app page is shown (or there are no profiles).</summary>
    public ProfileInfo? Current { get; private set; }

    public string? SelectedProfile => Current?.Name;

    /// <summary>The profile's tab shown (a <see cref="ShellPages.ProfileTabKeys"/> key); null on an app page.</summary>
    public string? TabKey { get; private set; }

    /// <summary>The app page shown (a <see cref="ShellPages.AppPageKeys"/> key); null while a profile is shown.</summary>
    public string? PageKey { get; private set; }

    /// <summary>The page shown: the profile's tab, or the app page.</summary>
    public IShellPage? Page { get; private set; }

    /// <summary>The tabs of the profile shown, with their counts; worked out on navigation and refresh only.</summary>
    public IReadOnlyList<ShellTab> Tabs { get; private set; } = [];

    public bool IsProfileView => Current != null;

    /// <summary>"clauderoo", with " •" while the page has unsaved edits (as the old window's title).</summary>
    public string WindowTitle => "clauderoo" + (Page?.IsDirty == true ? " •" : "");

    public string HeaderName => Current?.Name ?? (PageKey != null ? ShellPages.AppPageTitle(PageKey) : "No profile selected");

    /// <summary>The line under the name: provider · account (· ● 1 running), from the saved settings.</summary>
    public string HeaderSubline
    {
        get
        {
            if (Current is not { } info) return AppPageSubline(PageKey);
            var parts = new List<string> { TrayText.ProviderName(info.IsHome ? Providers.Login : info.Provider) };
            if (TrayText.Account(info) is { } a) parts.Add(a);
            if (_running.TryGetValue(info.Name, out var n) && n > 0) parts.Add($"● {n} running"); // as in the list
            return string.Join(" · ", parts);
        }
    }

    /// <summary>An app page's line under its name (A-21, B-15): only where it says something the page doesn't.</summary>
    internal static string AppPageSubline(string? page) => page switch
    {
        "conversations" => "Pick one to continue, in any profile",
        _ => "",
    };

    /// <summary>The pills after the name: "Default", "Home" (sentence case, B-36).</summary>
    public IReadOnlyList<string> Labels =>
        Current is not { } info ? [] : [.. info.IsDefault ? new[] { "Default" } : [], .. info.IsHome ? new[] { "Home" } : []];

    public bool IsDefault => Current?.IsDefault == true;

    /// <summary>The default button: "Default" (disabled) on the default profile, else "Set as _default" (as today).</summary>
    public string DefaultText => IsDefault ? "Default" : "Set as _default";

    /// <summary>The default button's accessible name: "Default" or "Set as default".</summary>
    public string DefaultName => IsDefault ? "Default" : "Set as default";

    public bool CanSetDefault => Current != null && !Current.IsDefault && !_settingDefault;
    public bool CanStart => Current != null;
    public bool CanRename => Current != null;
    public bool CanDuplicate => Current != null;
    public bool CanRemove => Current is { IsHome: false, IsDefault: false };

    /// <summary>Why Remove is off: the old window's tooltip.</summary>
    public string? RemoveWhy => Current switch
    {
        null => null,
        { IsHome: true } => "The home profile can't be removed.",
        { IsDefault: true } => "Choose another default first.",
        _ => null,
    };

    /// <summary>Save and Revert are enabled (and, on a page without a footer save, shown) while the page has unsaved edits.</summary>
    public bool SaveRevertVisible => Page?.IsDirty == true;

    /// <summary>
    /// Revert and Save keep their place in the footer: on a page that saves through it (disabled while clean, B-26),
    /// or while any page has edits.
    /// </summary>
    public bool SaveRevertShown => Page?.HasFooterSave == true || SaveRevertVisible;

    /// <summary>The result line: what the last action did.</summary>
    public string Status { get; private set; } = "";

    /// <summary>The last result had problems: the line is an error.</summary>
    public bool StatusHasProblems { get; private set; }

    /// <summary>The link after the result line: "Undo" after a remove, "Open Problems…" after problems; "" for none.</summary>
    public string StatusLink { get; private set; } = "";

    /// <summary>The removed profile Undo restores (null when it isn't offered).</summary>
    public string? UndoName => _undoName;

    /// <summary>As the old window: after a save of a profile that has sessions running, they pick it up when restarted.</summary>
    public string RestartNote =>
        _saved && Current is { } i && _running.TryGetValue(i.Name, out var n) && n > 0 ? "Running sessions pick up changes when restarted." : "";

    // ---------- usage (no file is read here: a poll arrives every few minutes) ----------

    private UsageReading? Reading => Current is { } i ? _s.Usage?.Readings.GetValueOrDefault(i.Name) : null;
    private UsageResult? LastResult => Current is { } i ? _s.Usage?.Results.GetValueOrDefault(i.Name) : null;

    /// <summary>
    /// Usage shows for a signed-in Claude login (home too). Vertex, API key and token: never polled, nothing to show.
    /// Signed out: the header says so.
    /// </summary>
    public bool UsageVisible => Current is { } i && TrayText.UsageNotTrackedFor(i) == null && i.Email != null;

    public IReadOnlyList<UsageBarRow> UsageRows
    {
        get
        {
            if (!UsageVisible || Reading is not { } r) return [];
            var now = DateTimeOffset.Now;
            return r.Windows.Select(w => new UsageBarRow(TrayText.UsageWindowName(w.Name), Math.Clamp(w.Percent, 0, 100),
                TrayText.UsageValue(w, now), Pct(w.Percent), w.ResetsAt is { } at ? "resets " + TrayText.UsageTime(at, now) : "",
                TrayText.UsageLevelOf(w.Percent, _warnFrom))).ToList();
        }
    }

    /// <summary>"Plan: Max · as of 15:40" (see <see cref="TrayText.UsageInfo"/>).</summary>
    public string UsageInfo
    {
        get
        {
            if (!UsageVisible || Current is not { } i) return "";
            DateTimeOffset? at = _s.Usage?.CheckedAt.TryGetValue(i.Name, out var t) == true ? t : null;
            return TrayText.UsageInfo(Reading, at, signedIn: true, DateTimeOffset.Now);
        }
    }

    /// <summary>Why the last check didn't give a reading; empty when it did.</summary>
    public string UsageStatus => UsageVisible ? TrayText.UsageStatus(LastResult) ?? "" : "";

    public bool UsageRefreshVisible => UsageVisible && _s.Usage != null && LastResult is not UsageResult.Expired;
    public bool UsageRefreshEnabled => !_refreshingUsage;

    /// <summary>An expired sign-in: Start session to renew it, instead of Refresh.</summary>
    public bool UsageRenewVisible => UsageVisible && LastResult is UsageResult.Expired;

    private static string Pct(double p) => Math.Round(p, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";

    private void OnUsageChanged()
    {
        UpdateItems();
        Raise(nameof(UsageVisible), nameof(UsageRows), nameof(UsageInfo), nameof(UsageStatus), nameof(UsageRefreshVisible),
            nameof(UsageRenewVisible));
    }

    /// <summary>Fetches every profile's usage now; the readings arrive through the UsageView's Changed event.</summary>
    public async Task RefreshUsageAsync()
    {
        if (_s.Usage == null || _refreshingUsage) return;
        _refreshingUsage = true;
        Raise(nameof(UsageRefreshEnabled));
        try { await _s.Usage.Refresh(); }
        catch (Exception) { /* a failed check shows as the status line */ }
        finally
        {
            _refreshingUsage = false;
            Raise(nameof(UsageRefreshEnabled));
        }
    }

    /// <summary>Stops following the usage readings (the window closed).</summary>
    public void Detach()
    {
        if (_s.Usage != null) _s.Usage.Changed -= OnUsageChanged;
        SetPage(null);
    }

    // ---------- loading ----------

    /// <summary>
    /// Reads the profiles again and shows <paramref name="select"/> (or the profile shown, or the first). While an app
    /// page is shown and nothing is asked for, it stays. Never asks: callers check the page first (see RefreshList).
    /// </summary>
    public void Reload(string? select)
    {
        if (!ReadProfiles()) return;
        if (select == null && PageKey != null)
        {
            RaiseAll();
            return;
        }
        select ??= Current?.Name;
        var info = _infos.FirstOrDefault(p => p.Name == select) ?? _infos.FirstOrDefault();
        Show(info, info == null ? null : TabFor(info, TabKey), null);
    }

    /// <summary>
    /// The profile list changed elsewhere (default, auto-switch, a new profile): reads it again, unless the page has
    /// unsaved edits; then only the default marker moves, and the page and its edits are left alone.
    /// </summary>
    public void RefreshList()
    {
        if (Page?.IsDirty == true) RefreshDefaultMarker();
        else Reload(null);
    }

    /// <summary>
    /// A page saved something right away (a folder added, sharing changed): the list, the header and the tab captions
    /// are read again. The page itself, and anything unsaved on it, stays (see <see cref="ShellServices.ProfilesChanged"/>).
    /// </summary>
    public void ProfilesChanged() => RefreshKeepingPage();

    /// <summary>Opens the window's view: <paramref name="page"/> is a profile tab or an app page key.</summary>
    public void Open(string? profile = null, string? page = null)
    {
        if (page != null && ShellPages.IsAppPage(page))
        {
            OpenPage(page);
            return;
        }
        if (page != null && !ShellPages.ProfileTabKeys.Contains(page))
            throw new ArgumentException($"No page '{page}'.", nameof(page));
        if (_infos.Count == 0) ReadProfiles();
        var name = profile ?? Current?.Name ?? (PageKey == null ? _infos.FirstOrDefault()?.Name : null);
        if (name == null)
        {
            if (Page == null) Reload(null);
            return;
        }
        if (!SelectProfile(name)) return;
        if (page != null) SelectTab(page);
    }

    // ---------- navigation (each asks first when the page has unsaved edits) ----------

    public bool SelectProfile(string name)
    {
        if (Current?.Name == name && PageKey == null && Page != null) return true;
        if (!ConfirmLeave()) return false;
        if (_infos.Count == 0) ReadProfiles();
        if (_infos.FirstOrDefault(p => p.Name == name) is not { } info) return false;
        if (_undoName == null) SetStatus(""); // a save made by the question reports below; Undo stays offered
        Show(info, TabFor(info, TabKey), null);
        return true;
    }

    public bool SelectTab(string key)
    {
        if (Current is not { } info || !Tabs.Any(t => t.Key == key)) return false;
        if (TabKey == key) return true;
        if (!ConfirmLeave()) return false;
        Show(info, key, null);
        return true;
    }

    public bool OpenPage(string key)
    {
        if (!ShellPages.IsAppPage(key)) throw new ArgumentException($"No app page '{key}'.", nameof(key));
        if (PageKey == key) return true;
        if (!ConfirmLeave()) return false;
        if (_infos.Count == 0) ReadProfiles();
        Show(null, null, key);
        return true;
    }

    /// <summary>Closing the window: asks first, as every other way out.</summary>
    public bool CanClose() => ConfirmLeave();

    /// <summary>Asks to save unsaved changes; false when the user cancelled (or the save failed).</summary>
    public bool ConfirmLeave()
    {
        if (Page is not { IsDirty: true } page) return true;
        switch (_ask(LeaveQuestion(Current?.Name ?? page.Title)))
        {
            case LeaveAnswer.Save:
                return Save();
            case LeaveAnswer.Discard:
                page.Revert();
                return true;
            default:
                return false;
        }
    }

    // ---------- the footer and the header's actions ----------

    /// <summary>Saves the page; false (the page has said why) when nothing was saved. The header follows the save.</summary>
    public bool Save()
    {
        if (Page is not { } page) return true;
        if (!page.Save()) return false;
        MarkSaved();
        RefreshKeepingPage();
        return true;
    }

    public void Revert() => Page?.Revert();

    // The profile shown was saved here (the footer, or a page's own save such as Save and check): once its sessions
    // are running, the restart note shows.
    private void MarkSaved()
    {
        _saved = Current != null;
        Raise(nameof(RestartNote));
    }

    /// <summary>Starts a session of the profile shown, after asking about unsaved edits. Its failure is thrown.</summary>
    public bool StartSession()
    {
        if (Current is not { } info || !ConfirmLeave()) return false;
        ClearStatus();
        _s.StartSession(info.Name);
        return true;
    }

    /// <summary>Starts a session of <paramref name="name"/>: through the question when it's the profile shown.</summary>
    public bool StartProfile(string name)
    {
        if (name == Current?.Name) return StartSession();
        _s.StartSession(name);
        return true;
    }

    /// <summary>
    /// A default chosen by hand: on a worker thread inside the tray's write gate (SetDefault syncs), and noted as a
    /// manual hold so auto-switch doesn't move straight off it. The page and its edits stay.
    /// </summary>
    public async Task SetDefaultAsync()
    {
        if (Current is not { } info || info.IsDefault || _settingDefault || !ConfirmLeave()) return;
        ClearStatus();
        var name = info.Name;
        _settingDefault = true; // no second click while the first one waits its turn in the gate
        Raise(nameof(CanSetDefault));
        try
        {
            var report = await _s.RunWriteAsync(() => _pm.SetDefaultByUser(name));
            RefreshKeepingPage();
            ShowResult(report, $"Default is now {name}. New terminals will use it.");
        }
        catch (Exception e) { ShowError(e.Message); }
        finally
        {
            _settingDefault = false;
            RaiseAll();
        }
    }

    /// <summary>
    /// New profile (Ctrl+N), as the old window's: asks about unsaved edits, then the New profile dialog; creates it
    /// inside the write gate, shows it, and says what to do next.
    /// </summary>
    public void NewProfile()
    {
        if (_prompts == null || !ConfirmLeave()) return;
        ClearStatus();
        if (_prompts.AskNewProfile(_infos.Select(i => i.Name).ToList()) is not { } made) return;
        var name = made.Name;
        var report = _s.Write(() => _pm.Add(name));
        ShowNewProfile(made, report);
    }

    /// <summary>
    /// Shows a profile just created (here, or by the tray's New profile…): it's selected; another sign-in opens its
    /// Account tab with that provider picked, to be filled in and saved (as the old window); the result line says what
    /// to do next. Asks first when the page shown has unsaved edits: Cancel keeps it (the list still gains the new
    /// profile) and returns false.
    /// </summary>
    public bool ShowNewProfile(NewProfileResult made, SyncReport report)
    {
        if (!ConfirmLeave())
        {
            ProfilesChanged(); // the sidebar gains it; the page and its edits stay
            return false;
        }
        ClearStatus();
        Reload(made.Name);
        if (made.Provider != Providers.Login && SelectTab("account")) (Page as IProviderChooser)?.ChooseProvider(made.Provider);
        ShowResult(report, NewProfileModel.FollowUp(made.Name, made.Provider, canOpenSettings: true));
        return true;
    }

    /// <summary>Rename… (F2), as the old window's: refused while sessions run; a --force refusal asks "Rename anyway?".</summary>
    public void Rename()
    {
        if (Current is not { } info || _prompts == null || !ConfirmLeave()) return;
        ClearStatus();
        var oldName = info.Name;
        if (BlockIfRunning(oldName, "renamed")) return;
        var newName = _prompts.AskName("Rename profile", $"New name for “{oldName}”", oldName,
            InputDialog.ProfileNameRule(_infos.Select(i => i.Name), oldName));
        if (string.IsNullOrEmpty(newName)) return;
        _s.BeforeProfileMoves?.Invoke(oldName);
        SyncReport report;
        try
        {
            report = _s.Write(() => _pm.Rename(oldName, newName));
        }
        catch (SessionsRunningException e)
        {
            ShowBlocked(e.Profile, e.Count, "renamed");
            return;
        }
        catch (ClauderooException e) when (e.Message.Contains("--force"))
        {
            if (!_prompts.Confirm("Rename anyway?", WithoutCli(e.Message), "_Rename")) return;
            if (BlockIfRunning(oldName, "renamed")) return; // force skips Core's session check: check again
            report = _s.Write(() => _pm.Rename(oldName, newName, force: true));
        }
        _s.AfterProfileRenamed?.Invoke(oldName, newName);
        Reload(newName);
        ShowResult(report, $"Profile '{oldName}' renamed to '{newName}'.");
    }

    /// <summary>
    /// Remove (Delete), as the old window's: not the home or the default profile; refused while sessions run; asks
    /// first, and offers Undo on the result line until the next action.
    /// </summary>
    public void Remove()
    {
        if (Current is not { IsHome: false, IsDefault: false } info || _prompts == null || !ConfirmLeave()) return;
        ClearStatus();
        var name = info.Name;
        if (BlockIfRunning(name, "removed")) return;
        if (!_prompts.Confirm($"Remove profile “{name}”?",
                              "You can undo this here until you do something else, or restore it later in Settings › Restore removed profiles.",
                              "_Remove")) return;
        _s.BeforeProfileMoves?.Invoke(name);
        try
        {
            _s.Write(() => _pm.Remove(name));
        }
        catch (SessionsRunningException e)
        {
            ShowBlocked(e.Profile, e.Count, "removed");
            return;
        }
        catch (ClauderooException e) when (e.Message.Contains("--force"))
        {
            if (!_prompts.Confirm("Remove anyway?", WithoutCli(e.Message), "_Remove")) return;
            if (BlockIfRunning(name, "removed")) return; // force skips Core's session check: check again
            _s.Write(() => _pm.Remove(name, force: true));
        }
        _s.AfterProfileRemoved?.Invoke(name);
        Current = null;
        Reload(null);
        SetStatus($"Removed {name}.", link: "Undo", run: UndoRemove);
        _undoName = name;
        RaiseAll();
    }

    /// <summary>
    /// Undo on the result line. The link stays until the restore is written: when the gate is busy (or the restore
    /// fails) this throws, the error is shown, and Undo can be clicked again.
    /// </summary>
    public void UndoRemove()
    {
        var name = _undoName;
        if (name == null || !ConfirmLeave()) return;
        var report = _s.Write(() => _pm.Restore(name));
        ClearStatus();
        Reload(name);
        ShowResult(report, $"Restored {name}.");
    }

    /// <summary>Duplicate…, as the old window's: a name for the copy, then what was and wasn't copied.</summary>
    public void Duplicate()
    {
        if (Current is not { } info || _prompts == null || !ConfirmLeave()) return;
        ClearStatus();
        var source = info.Name;
        var name = _prompts.AskName("Duplicate profile", $"Name for the copy of “{source}”", null,
            InputDialog.ProfileNameRule(_infos.Select(i => i.Name)));
        if (string.IsNullOrEmpty(name)) return;
        var r = _s.Write(() => _pm.Clone(source, name));
        Reload(name);
        ShowResult(r.Report, TrayText.Duplicated(source, name, r.SecretToSet));
    }

    /// <summary>The result line's link (Undo, Open Problems…).</summary>
    public void RunStatusLink() => _statusLink?.Invoke();

    /// <summary>Which profiles have clauderoo-started sessions running (the window re-reads it every few seconds).</summary>
    public void ApplyRunning(IReadOnlyList<RunningSession> sessions)
    {
        var now = sessions.GroupBy(s => s.Profile).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        if (now.Count == _running.Count && now.All(kv => _running.TryGetValue(kv.Key, out var v) && v == kv.Value)) return;
        _running = now;
        UpdateItems();
        Raise(nameof(HeaderSubline), nameof(RestartNote));
    }

    // ---------- the old window's checks before Rename and Remove ----------

    // True (after saying why) when clauderoo-started sessions of the profile are running, or when that can't be told.
    private bool BlockIfRunning(string name, string verb)
    {
        IReadOnlyList<RunningSession>? running;
        try { running = _s.TryRunning(name); }
        catch (Exception) { running = null; }
        if (running == null)
        {
            _prompts?.Inform("clauderoo couldn't check for running sessions — try again in a moment.");
            return true;
        }
        if (running.Count == 0) return false;
        ShowBlocked(name, running.Count, verb);
        return true;
    }

    private void ShowBlocked(string name, int count, string verb)
    {
        var sessions = count == 1 ? "a Claude session" : $"{count} Claude sessions";
        _prompts?.Inform(
            $"{name} can't be {verb} while {sessions} started from clauderoo {(count == 1 ? "is" : "are")} running in it." +
            $"{Environment.NewLine}{Environment.NewLine}Close {(count == 1 ? "it" : "them")}, then try again.");
        RefreshRunning(); // as the old window: the counts catch up at once
    }

    /// <summary>
    /// Reads the running sessions again now. Default: on this thread, through <see cref="ShellServices.TryRunning"/>;
    /// the window sets its own, which reads off the UI thread.
    /// </summary>
    public Action RefreshRunning { get; set; } = () => { };

    /// <summary>Core's refusals end with a CLI hint ("…, or run 'clauderoo remove x --force'."); the window asks instead.</summary>
    internal static string WithoutCli(string message)
    {
        var i = message.IndexOf(", or run '", StringComparison.Ordinal);
        return i < 0 ? message : message[..i] + ".";
    }

    // ---------- helpers ----------

    private bool ReadProfiles()
    {
        try { _infos = _pm.List(); }
        catch (Exception e)
        {
            ShowError(e.Message);
            return false;
        }
        try { _warnFrom = TrayText.WarnThreshold(_pm.Config.AutoSwitch); }
        catch (ClauderooException) { _warnFrom = TrayText.DefaultWarn; }
        UpdateItems();
        AppItems = BuildAppItems();
        return true;
    }

    // After a save, or a change elsewhere that leaves the page as it is: the list, header and tabs read again.
    private void RefreshKeepingPage()
    {
        if (!ReadProfiles()) return;
        if (Current != null) Current = _infos.FirstOrDefault(p => p.Name == Current.Name) ?? Current;
        Tabs = Current is { } info ? TabsFor(info) : [];
        RaiseAll();
    }

    /// <summary>Re-reads which profile is the default and updates just that; the page and any edits on it stay.</summary>
    private void RefreshDefaultMarker()
    {
        string? def;
        try { def = _pm.Config.DefaultProfile; }
        catch (Exception) { return; } // shown elsewhere; the marker catches up on the next reload
        _infos = _infos.Select(i => i.IsDefault == (i.Name == def) ? i : i with { IsDefault = i.Name == def }).ToList();
        UpdateItems();
        if (Current != null) Current = Current with { IsDefault = Current.Name == def };
        RaiseAll();
    }

    private void Show(ProfileInfo? info, string? tab, string? page)
    {
        if (info?.Name != Current?.Name) _saved = false;
        Current = info;
        TabKey = info != null ? tab : null;
        PageKey = info == null ? page : null;
        Tabs = info != null ? TabsFor(info) : [];
        SetPage(info != null && tab != null ? _tab(tab) : page != null ? _app(page) : null);
        try { Page?.Load(info?.Name); }
        catch (Exception e) { ShowError(e.Message); }
        RaiseAll();
    }

    private void SetPage(IShellPage? page)
    {
        // A page's result goes with it, as its own line did (B-21).
        if (_statusOwner != null && !ReferenceEquals(_statusOwner, page)) SetStatus("");
        if (Page != null) Page.DirtyChanged -= OnDirtyChanged;
        Page = page;
        if (Page != null) Page.DirtyChanged += OnDirtyChanged;
    }

    private void OnDirtyChanged() => Raise(nameof(SaveRevertVisible), nameof(SaveRevertShown), nameof(WindowTitle));

    private static string TabFor(ProfileInfo info, string? want) =>
        want != null && TabsFor(info, null).Any(t => t.Key == want) ? want : "account";

    private IReadOnlyList<ShellTab> TabsFor(ProfileInfo info) => TabsFor(info, _pm);

    // Home has no provider fields or environment of its own here, but still has folders and sharing. With no manager:
    // the keys only (no counts, no file read).
    private static IReadOnlyList<ShellTab> TabsFor(ProfileInfo info, ProfileManager? pm)
    {
        static string With(string name, int n) => n > 0 ? $"{name} ({n})" : name;
        int folders = 0, env = 0;
        if (pm != null)
        {
            try
            {
                folders = (pm.Config.Folders ?? new()).Count(kv => kv.Value == info.Name);
                if (!info.IsHome) env = pm.GetEnv(info.Name).Count;
            }
            catch (Exception) { /* the counts are a hint only */ }
        }
        var tabs = new List<ShellTab> { new("account", "Account"), new("folders", With("Folders", folders)) };
        if (!info.IsHome) tabs.Add(new("env", With("Environment", env)));
        tabs.Add(new("sharing", "Sharing"));
        return tabs;
    }

    // The rows follow _infos: a new list when profiles came, went or moved; otherwise each row is updated in place.
    private void UpdateItems()
    {
        if (Profiles.Count == _infos.Count && Profiles.Select(p => p.Name).SequenceEqual(_infos.Select(i => i.Name)))
        {
            for (var i = 0; i < _infos.Count; i++)
                Profiles[i].Update(_infos[i], _running.GetValueOrDefault(_infos[i].Name), Subline(_infos[i]), CheckOf(_infos[i]));
            return;
        }
        Profiles = _infos.Select(i => new ShellProfileItem(i, _running.GetValueOrDefault(i.Name), Subline(i), CheckOf(i))).ToList();
    }

    private ShellCheck? CheckOf(ProfileInfo info)
    {
        if (info.IsHome || _s.LastCheck == null) return null;
        try { return _s.LastCheck(info); }
        catch (Exception) { return null; }
    }

    // The sidebar's second line: the account (or provider), then usage, as the old list showed it.
    private string Subline(ProfileInfo info)
    {
        var line = TrayText.ShortDescribe(info);
        if (!TrayText.IsSignedOut(info) && TrayText.UsageNotTrackedFor(info) == null
            && _s.Usage?.Readings.GetValueOrDefault(info.Name) is { } reading)
        {
            var parts = TrayText.UsageSuffixParts(reading, _warnFrom).Where(x => x.Text != " · ").Select(x => x.Text).ToList();
            if (parts.Count > 0) line += " · " + string.Join(" · ", parts);
        }
        return line;
    }

    private IReadOnlyList<ShellAppItem> BuildAppItems()
    {
        int folders = 0;
        string auto = "";
        try
        {
            var cfg = _pm.Config;
            folders = (cfg.Folders ?? new()).Count(kv => cfg.Profiles.ContainsKey(kv.Value));
            auto = cfg.AutoSwitch is { Enabled: true } ? "on" : "off";
        }
        catch (Exception) { /* notes only */ }
        var next = new List<ShellAppItem>
        {
            new("folders-launcher", ShellPages.AppPageTitle("folders-launcher"), ShellPages.AppPageIcon("folders-launcher"), folders > 0 ? folders.ToString(CultureInfo.InvariantCulture) : ""),
            new("conversations", ShellPages.AppPageTitle("conversations"), ShellPages.AppPageIcon("conversations"), ""),
            new("auto-switch", ShellPages.AppPageTitle("auto-switch"), ShellPages.AppPageIcon("auto-switch"), auto),
            new("settings", ShellPages.AppPageTitle("settings"), ShellPages.AppPageIcon("settings"), ""),
        };
        return AppItems.SequenceEqual(next) ? AppItems : next; // the same list when nothing changed: no rebuild
    }

    // The result line: the message and notices, then each problem's plain title; Open Problems… when there are any.
    internal void ShowResult(SyncReport report, string message)
    {
        var titles = TrayText.ProblemTitles(report.Problems);
        var text = string.Join(Environment.NewLine, [message, .. report.Notices, .. titles]);
        if (titles.Count > 0 && _s.ShowProblems != null) SetStatus(text, problems: true, link: "Open Problems…", run: _s.ShowProblems);
        else SetStatus(text, problems: titles.Count > 0);
        RaiseAll();
    }

    // Every action starts by clearing the previous result, which also ends the offer to undo a remove.
    private void ClearStatus()
    {
        SetStatus("");
        _saved = false;
    }

    // A page's result (ShellServices.ShowStatus): shown as the shell's own; a page's clear only clears its own result.
    private void ShowPageStatus(object page, string text, bool problems, Action? link, string? linkText)
    {
        if (!ReferenceEquals(page, Page)) return; // a page that's no longer shown
        if (text.Length == 0)
        {
            if (ReferenceEquals(_statusOwner, page)) SetStatus("");
            return;
        }
        SetStatus(text, problems, link != null ? linkText ?? "Open Problems…" : "", link);
        _statusOwner = page;
    }

    private void SetStatus(string text, bool problems = false, string link = "", Action? run = null)
    {
        _statusOwner = null;
        Status = text;
        StatusHasProblems = problems;
        StatusLink = link;
        _statusLink = run;
        _undoName = null;
        Raise(nameof(Status), nameof(StatusHasProblems), nameof(StatusLink), nameof(RestartNote));
    }

    private void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));

    private void Raise(params string[] names)
    {
        foreach (var n in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}
