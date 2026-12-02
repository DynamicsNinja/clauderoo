using System.ComponentModel;
using System.Globalization;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>The answer to "Save changes to x?": Yes, No or Cancel.</summary>
internal enum LeaveAnswer { Save, Discard, Cancel }

/// <summary>A profile in the sidebar.</summary>
internal sealed record ShellProfileItem(ProfileInfo Info, int Running, string Subline)
{
    public string Name => Info.Name;
    public bool IsDefault => Info.IsDefault;
    public bool IsHome => Info.IsHome;
    public bool IsRunning => Running > 0;

    /// <summary>The row's accessible name, as the old Profiles list's: "work, default — Claude login · someone@…".</summary>
    public string AccessibleName =>
        Name + (IsDefault ? ", default" : "") + (IsHome ? ", home" : "") + " — " + TrayText.Describe(Info);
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

/// <summary>
/// The main window, with no UI: the profiles and app pages in the sidebar, which one is shown (and its tab), the page
/// itself, the header and usage, and the guard that asks before unsaved edits on a page are left behind (another
/// profile, tab or page, Start session, Set as default, or closing the window) with today's question.
/// </summary>
internal sealed class MainShellModel : INotifyPropertyChanged
{
    /// <summary>The caption of the "Save changes to x?" message box, as today's ConfirmLeave.</summary>
    public const string LeaveCaption = "clauderoo";

    /// <summary>Today's ConfirmLeave question (Yes, No, Cancel).</summary>
    public static string LeaveQuestion(string name) => $"Save changes to {name}?";

    private readonly ProfileManager _pm;
    private readonly Func<string, LeaveAnswer> _ask;
    private readonly UsageView? _usage;
    private readonly Func<string, IShellPage> _tab;
    private readonly Func<string, IShellPage> _app;
    private readonly Action<string> _start;
    private readonly WriteGate? _gate;
    private IReadOnlyList<ProfileInfo> _infos = [];
    private Dictionary<string, int> _running = new(StringComparer.Ordinal);
    private bool _settingDefault;
    private bool _refreshingUsage;
    private bool _saved; // the profile shown was saved here: the restart note may apply

    /// <param name="ask">Asks "Save changes to x?" (the window shows a message box).</param>
    /// <param name="tab">Makes a profile tab by key; default <see cref="ShellPages.ProfileTab"/>.</param>
    /// <param name="app">Makes an app page by key; default <see cref="ShellPages.AppPage"/>.</param>
    public MainShellModel(ProfileManager pm, Func<string, LeaveAnswer> ask, UsageView? usage = null,
        Func<string, IShellPage>? tab = null, Func<string, IShellPage>? app = null,
        Action<string>? startSession = null, WriteGate? gate = null)
    {
        _pm = pm;
        _ask = ask;
        _usage = usage;
        _tab = tab ?? (k => ShellPages.ProfileTab(k)());
        _app = app ?? (k => ShellPages.AppPage(k)());
        _start = startSession ?? (_ => { });
        _gate = gate;
        if (_usage != null) _usage.Changed += OnUsageChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Shows a failure (a message box in the window).</summary>
    public Action<string> ShowError { get; set; } = _ => { };

    // ---------- state ----------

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

    /// <summary>The tabs of the profile shown, with their counts; empty on an app page.</summary>
    public IReadOnlyList<ShellTab> Tabs { get; private set; } = [];

    public bool IsProfileView => Current != null;

    public string HeaderName => Current?.Name ?? (PageKey != null ? ShellPages.AppPageTitle(PageKey) : "No profile selected");

    /// <summary>The line under the name: provider · account (· ● 1 running), from the saved settings.</summary>
    public string HeaderSubline
    {
        get
        {
            if (Current is not { } info) return "";
            var parts = new List<string> { TrayText.ProviderName(info.IsHome ? Providers.Login : info.Provider) };
            if (TrayText.Account(info) is { } a) parts.Add(a);
            if (_running.TryGetValue(info.Name, out var n) && n > 0) parts.Add($"● {n} running"); // as in the list
            return string.Join(" · ", parts);
        }
    }

    /// <summary>The pills after the name: "default", "home".</summary>
    public IReadOnlyList<string> Labels =>
        Current is not { } info ? [] : [.. info.IsDefault ? new[] { "default" } : [], .. info.IsHome ? new[] { "home" } : []];

    public bool IsDefault => Current?.IsDefault == true;

    /// <summary>The default button: "Default" (disabled) on the default profile, else "Set as _default" (as today).</summary>
    public string DefaultText => IsDefault ? "Default" : "Set as _default";
    public bool CanSetDefault => Current != null && !Current.IsDefault && !_settingDefault;
    public bool CanStart => Current != null;

    /// <summary>Save and Revert show while the page has unsaved edits.</summary>
    public bool SaveRevertVisible => Page?.IsDirty == true;

    /// <summary>The result line: what the last action did.</summary>
    public string Status { get; private set; } = "";

    /// <summary>The last result had problems: the line is an error, with Open Problems… when the tray has it.</summary>
    public bool StatusHasProblems { get; private set; }

    /// <summary>As the old window: after a save of a profile that has sessions running, they pick it up when restarted.</summary>
    public string RestartNote =>
        _saved && Current is { } i && _running.TryGetValue(i.Name, out var n) && n > 0 ? "Running sessions pick up changes when restarted." : "";

    // ---------- usage ----------

    private UsageReading? Reading => Current is { } i ? _usage?.Readings.GetValueOrDefault(i.Name) : null;
    private UsageResult? LastResult => Current is { } i ? _usage?.Results.GetValueOrDefault(i.Name) : null;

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
            var warn = WarnFrom();
            return r.Windows.Select(w => new UsageBarRow(TrayText.UsageWindowName(w.Name), Math.Clamp(w.Percent, 0, 100),
                TrayText.UsageValue(w, now), Pct(w.Percent), w.ResetsAt is { } at ? "resets " + TrayText.UsageTime(at, now) : "",
                TrayText.UsageLevelOf(w.Percent, warn))).ToList();
        }
    }

    /// <summary>"Plan: Max · as of 15:40" (see <see cref="TrayText.UsageInfo"/>).</summary>
    public string UsageInfo
    {
        get
        {
            if (!UsageVisible || Current is not { } i) return "";
            DateTimeOffset? at = _usage?.CheckedAt.TryGetValue(i.Name, out var t) == true ? t : null;
            return TrayText.UsageInfo(Reading, at, signedIn: true, DateTimeOffset.Now);
        }
    }

    /// <summary>Why the last check didn't give a reading; empty when it did.</summary>
    public string UsageStatus => UsageVisible ? TrayText.UsageStatus(LastResult) ?? "" : "";

    public bool UsageRefreshVisible => UsageVisible && _usage != null && LastResult is not UsageResult.Expired;
    public bool UsageRefreshEnabled => !_refreshingUsage;

    /// <summary>An expired sign-in: Start session to renew it, instead of Refresh.</summary>
    public bool UsageRenewVisible => UsageVisible && LastResult is UsageResult.Expired;

    private static string Pct(double p) => Math.Round(p, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";

    // Where the bars turn amber: the same rule as the tray menu.
    private int WarnFrom()
    {
        try { return TrayText.WarnThreshold(_pm.Config.AutoSwitch); }
        catch (ClauderooException) { return TrayText.DefaultWarn; }
    }

    private void OnUsageChanged()
    {
        Profiles = _infos.Select(Item).ToList();
        Raise();
    }

    /// <summary>Fetches every profile's usage now; the readings arrive through the UsageView's Changed event.</summary>
    public async Task RefreshUsageAsync()
    {
        if (_usage == null || _refreshingUsage) return;
        _refreshingUsage = true;
        Raise(nameof(UsageRefreshEnabled));
        try { await _usage.Refresh(); }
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
        if (_usage != null) _usage.Changed -= OnUsageChanged;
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
            Raise();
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
        Show(info, TabFor(info, TabKey), null);
        return true;
    }

    public bool SelectTab(string key)
    {
        if (Current is not { } info || !TabsFor(info).Any(t => t.Key == key)) return false;
        if (TabKey == key) return true;
        if (!ConfirmLeave()) return false;
        Show(Current, key, null);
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
        _saved = Current != null;
        RefreshKeepingPage();
        return true;
    }

    public void Revert() => Page?.Revert();

    /// <summary>Starts a session of the profile shown, after asking about unsaved edits. Its failure is thrown.</summary>
    public bool StartSession()
    {
        if (Current is not { } info || !ConfirmLeave()) return false;
        SetStatus("", false);
        _start(info.Name);
        return true;
    }

    /// <summary>
    /// A default chosen by hand: on a worker thread inside the tray's write gate (SetDefault syncs), and noted as a
    /// manual hold so auto-switch doesn't move straight off it. The page and its edits stay.
    /// </summary>
    public async Task SetDefaultAsync()
    {
        if (Current is not { } info || info.IsDefault || _settingDefault || !ConfirmLeave()) return;
        SetStatus("", false);
        var name = info.Name;
        _settingDefault = true; // no second click while the first one waits its turn in the gate
        Raise(nameof(CanSetDefault));
        try
        {
            var report = await (_gate != null ? _gate.RunAsync(() => _pm.SetDefaultByUser(name)) : Task.Run(() => _pm.SetDefaultByUser(name)));
            RefreshKeepingPage();
            var titles = report.Problems.Select(p => ProblemTranslator.Translate(p).Title).Distinct().ToList();
            SetStatus(string.Join(Environment.NewLine,
                [$"Default is now {name}. New terminals will use it.", .. report.Notices, .. titles]), titles.Count > 0);
        }
        catch (Exception e) { ShowError(e.Message); }
        finally
        {
            _settingDefault = false;
            Raise();
        }
    }

    /// <summary>Which profiles have clauderoo-started sessions running (the window re-reads it every few seconds).</summary>
    public void ApplyRunning(IReadOnlyList<RunningSession> sessions)
    {
        var now = sessions.GroupBy(s => s.Profile).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        if (now.Count == _running.Count && now.All(kv => _running.TryGetValue(kv.Key, out var v) && v == kv.Value)) return;
        _running = now;
        Profiles = _infos.Select(Item).ToList();
        Raise();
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
        Profiles = _infos.Select(Item).ToList();
        AppItems = BuildAppItems();
        return true;
    }

    // After a save, or a change elsewhere that leaves the page as it is: the list and header read again.
    private void RefreshKeepingPage()
    {
        if (!ReadProfiles()) return;
        if (Current != null) Current = _infos.FirstOrDefault(p => p.Name == Current.Name) ?? Current;
        Raise();
    }

    /// <summary>Re-reads which profile is the default and updates just that; the page and any edits on it stay.</summary>
    private void RefreshDefaultMarker()
    {
        string? def;
        try { def = _pm.Config.DefaultProfile; }
        catch (Exception) { return; } // shown elsewhere; the marker catches up on the next reload
        _infos = _infos.Select(i => i.IsDefault == (i.Name == def) ? i : i with { IsDefault = i.Name == def }).ToList();
        Profiles = _infos.Select(Item).ToList();
        if (Current != null) Current = Current with { IsDefault = Current.Name == def };
        Raise();
    }

    private void Show(ProfileInfo? info, string? tab, string? page)
    {
        if (info?.Name != Current?.Name) _saved = false;
        Current = info;
        TabKey = info != null ? tab : null;
        PageKey = info == null ? page : null;
        SetPage(info != null && tab != null ? _tab(tab) : page != null ? _app(page) : null);
        try { Page?.Load(info?.Name); }
        catch (Exception e) { ShowError(e.Message); }
        Raise();
    }

    private void SetPage(IShellPage? page)
    {
        if (Page != null) Page.DirtyChanged -= OnDirtyChanged;
        Page = page;
        if (Page != null) Page.DirtyChanged += OnDirtyChanged;
    }

    private void OnDirtyChanged() => Raise(nameof(SaveRevertVisible));

    private static string TabFor(ProfileInfo info, string? want) =>
        want != null && TabsFor(info, captions: false).Any(t => t.Key == want) ? want : "account";

    private IReadOnlyList<ShellTab> TabsFor(ProfileInfo info) => TabsFor(info, captions: true, _pm);

    // Home has no provider fields or environment of its own here, but still has folders and sharing.
    private static IReadOnlyList<ShellTab> TabsFor(ProfileInfo info, bool captions, ProfileManager? pm = null)
    {
        static string With(string name, int n) => n > 0 ? $"{name} ({n})" : name;
        int folders = 0, env = 0;
        if (captions && pm != null)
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

    // The sidebar's second line: the account (or provider), then usage, as the old list showed it.
    private ShellProfileItem Item(ProfileInfo info)
    {
        var line = TrayText.ShortDescribe(info);
        if (!TrayText.IsSignedOut(info) && TrayText.UsageNotTrackedFor(info) == null
            && _usage?.Readings.GetValueOrDefault(info.Name) is { } reading)
        {
            var parts = TrayText.UsageSuffixParts(reading, WarnFrom()).Where(x => x.Text != " · ").Select(x => x.Text).ToList();
            if (parts.Count > 0) line += " · " + string.Join(" · ", parts);
        }
        return new ShellProfileItem(info, _running.GetValueOrDefault(info.Name), line);
    }

    private List<ShellAppItem> BuildAppItems()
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
        return
        [
            new("folders-launcher", ShellPages.AppPageTitle("folders-launcher"), "Folder24", folders > 0 ? folders.ToString(CultureInfo.InvariantCulture) : ""),
            new("conversations", ShellPages.AppPageTitle("conversations"), "History24", ""),
            new("auto-switch", ShellPages.AppPageTitle("auto-switch"), "ArrowSwap24", auto),
            new("settings", ShellPages.AppPageTitle("settings"), "Settings24", ""),
        ];
    }

    private void SetStatus(string text, bool problems)
    {
        Status = text;
        StatusHasProblems = problems;
    }

    // "" (everything): the tabs are worked out again first, so the window sees one list until the next change.
    private void Raise(string name = "")
    {
        if (name.Length == 0) Tabs = Current is { } info ? TabsFor(info) : [];
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
