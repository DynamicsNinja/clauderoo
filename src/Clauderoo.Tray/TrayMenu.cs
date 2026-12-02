using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>What the tray menu shows: profiles, the current problems and running sessions per profile.</summary>
internal sealed record TrayMenuState(
    IReadOnlyList<ProfileInfo> Profiles,
    IReadOnlyList<Problem> Problems,
    IReadOnlyDictionary<string, int> Running,
    bool AutoStartOn,
    int RecentCount = 0,
    string? UpdateVersion = null,
    bool UpdateChecksOn = true,
    bool UpdateChecksAvailable = false,
    IReadOnlyDictionary<string, UsageReading>? Usage = null,
    IReadOnlyDictionary<string, UsageResult>? UsageResults = null,
    DateTimeOffset Now = default,
    AutoSwitchSettings? AutoSwitch = null,
    string Terminal = TerminalChoice.Wt,
    string Shell = TerminalChoice.Cmd,
    string? LauncherHotkey = null,
    AppTheme Theme = AppTheme.System,
    TrayFallback? Fallback = null,
    ClauderooConfig? Config = null)
{
    /// <summary>Profiles whose usage is tracked: Claude login, home included.</summary>
    public static bool TracksUsage(ProfileInfo p) => p.IsHome || p.Provider == Providers.Login;

    public int RunningTotal => Running.Values.Sum();
    public ProfileInfo? Default => Profiles.FirstOrDefault(p => p.IsDefault) ?? Profiles.FirstOrDefault(p => p.IsHome);

    public static IReadOnlyDictionary<string, int> CountRunning(ProfileManager pm) =>
        pm.Sessions.Running().GroupBy(s => s.Profile).ToDictionary(g => g.Key, g => g.Count());
}

/// <summary>Why the settings can't be loaded: the fallback menu's and the flyout banner's headline and detail.</summary>
internal sealed record TrayFallback(ConfigIssue Issue, string Headline, string Detail);

/// <summary>The menu's actions, so the menu can be built (and rendered) without a running tray.</summary>
internal sealed class TrayMenuActions
{
    public Action<string> Start { get; init; } = _ => { };
    public Action<string> StartInFolder { get; init; } = _ => { };
    public Action<string> StartIsolated { get; init; } = _ => { };
    public Action<string> SetDefault { get; init; } = _ => { };
    public Action ShowProblems { get; init; } = () => { };
    public Action ShowProfiles { get; init; } = () => { };
    public Action NewProfile { get; init; } = () => { };
    public Action ContinueConversation { get; init; } = () => { };
    public Action CheckThisPc { get; init; } = () => { };
    public Action OpenProfilesFolder { get; init; } = () => { };
    public Action<bool> SetAutoStart { get; init; } = _ => { };
    public Action UpdateNow { get; init; } = () => { };
    public Action CheckUpdatesNow { get; init; } = () => { };
    public Action<bool> SetUpdateChecks { get; init; } = _ => { };
    public Action SetUp { get; init; } = () => { };
    public Action Retry { get; init; } = () => { };
    public Action CopyConfigDetails { get; init; } = () => { };
    public Action ShowConfigFile { get; init; } = () => { };
    public Action Exit { get; init; } = () => { };
    public Action RefreshUsage { get; init; } = () => { };
    public Action<bool> SetAutoSwitch { get; init; } = _ => { };
    public Action<string> OpenInCode { get; init; } = _ => { };
    public Action<string> SetTerminal { get; init; } = _ => { };
    public Action<string> SetShell { get; init; } = _ => { };
    public Action OpenLauncher { get; init; } = () => { };
    public Action ChooseLauncherHotkey { get; init; } = () => { };
    public Action<AppTheme> SetTheme { get; init; } = _ => { };
    /// <summary>A session in a mapped folder (profile, folder): the flyout's search.</summary>
    public Action<string, string> StartFolder { get; init; } = (_, _) => { };
    /// <summary>The tile menu's Profile settings…: the profile manager (on that profile, once it can open on one).</summary>
    public Action<string> ProfileSettings { get; init; } = _ => { };
}

/// <summary>
/// Builds the tray's menus: the short right-click menu (<see cref="BuildShort"/>), the menu when the settings can't be
/// loaded (<see cref="BuildFallback"/>), the Settings menu the flyout's gear opens (<see cref="BuildSettings"/>), and
/// the full menu (<see cref="Build"/>, whose content now lives in the flyout and those menus). The default profile is
/// bold and marked with a star.
/// </summary>
internal static class TrayMenu
{
    const int GlyphSize = 16;
    const int StarSize = 12;

    /// <summary>Tag on the default profile's item: the renderer draws the star in the check column.</summary>
    sealed class DefaultMark;

    /// <summary>
    /// Tag on a profile item. <see cref="Runs"/>, when set, is the item's text (already &amp;-escaped) in pieces with
    /// their own colour (null = the normal text colour): "not signed in" in grey, a usage window near its limit in
    /// amber or red.
    /// </summary>
    sealed record ProfileMark(bool IsDefault, IReadOnlyList<(string Text, Color? Color)>? Runs);

    /// <summary>Tag on a disabled header whose glyph keeps its colour.</summary>
    sealed class ColourGlyph;

    public static void Build(ContextMenuStrip menu, TrayMenuState s, TrayMenuActions a)
    {
        Reset(menu);
        var dpi = menu.DeviceDpi;
        var items = menu.Items;

        if (s.Problems.Count > 0)
        {
            // The header itself is the way into the problems.
            var severe = s.Problems.Any(TrayText.IsSevere);
            var header = Item(TrayText.Header(s.Problems.Count),
                Glyphs.Get(severe ? Glyph.Error : Glyph.Warning, GlyphSize, dpi, severe ? StatusColors.Fail : StatusColors.Warn),
                a.ShowProblems);
            header.Font = Bold(menu.Font);
            header.AccessibleName = $"{TrayText.Problems(s.Problems.Count)}, show them";
            items.Add(header);
        }
        else
        {
            var header = Header(TrayText.Header(0), menu.Font);
            header.Image = Glyphs.Get(Glyph.Ok, GlyphSize, dpi, StatusColors.Ok);
            header.Tag = new ColourGlyph();
            items.Add(header);
            // Without problems the Problems window is reached here, for what changed without a balloon.
            if (s.RecentCount > 0) items.Add(Item("Recent &messages…", null, a.ShowProblems));
        }
        // A new version is status: it goes with the header, not at the bottom.
        if (s.UpdateVersion is { } newer)
        {
            var upd = Item(TrayText.UpdateItem(newer), Neutral(Glyph.Download, dpi), a.UpdateNow);
            upd.Font = Bold(menu.Font);
            items.Add(upd);
        }
        items.Add(new ToolStripSeparator());

        // The most common job first: a session under the default profile.
        if (s.Profiles.FirstOrDefault(p => p.IsDefault) is { } def)
        {
            var go = Item(TrayText.StartDefault(Esc(def.Name)), Neutral(Glyph.Play, dpi), () => a.Start(def.Name));
            go.Font = Bold(menu.Font);
            go.ToolTipText = "Opens a terminal with Claude under the default profile.";
            items.Add(go);
        }

        var troubled = s.Problems.Select(p => p.Profile).ToHashSet();
        foreach (var p in s.Profiles)
            items.Add(ProfileItem(p, s.Running.GetValueOrDefault(p.Name), troubled.Contains(p.Name), s, menu, a, dpi));
        items.Add(new ToolStripSeparator());
        if (s.Profiles.Any(TrayMenuState.TracksUsage))
        {
            DateTimeOffset? newest = s.Usage is { Count: > 0 } u ? u.Values.Max(r => r.FetchedAt) : null;
            var refresh = Item(TrayText.RefreshUsage(newest), Neutral(Glyph.Refresh, dpi), a.RefreshUsage);
            // Stays open: the menu is redrawn with the new numbers when they arrive.
            KeepOpen(refresh, () => { refresh.Text = "Refreshing usage…"; refresh.Enabled = false; });
            refresh.ToolTipText = "Check the usage limits of your Claude-login profiles now.";
            items.Add(refresh);
        }
        items.Add(Item("&Manage profiles…", Neutral(Glyph.Settings, dpi), a.ShowProfiles));
        items.Add(Item("&New profile…", Neutral(Glyph.Add, dpi), a.NewProfile));
        var resume = Item("Continue a &conversation…", Neutral(Glyph.History, dpi), a.ContinueConversation);
        resume.ToolTipText = "Pick a past conversation and carry on with it under another profile.";
        items.Add(resume);
        var openFolder = Item("Open a &folder…", Neutral(Glyph.FolderOpen, dpi), a.OpenLauncher);
        openFolder.ShortcutKeyDisplayString = s.LauncherHotkey ?? "";
        openFolder.ToolTipText = "Pick a folder and a profile, then start a session there.";
        items.Add(openFolder);

        // Settings first, then a Troubleshoot group.
        var advanced = new ToolStripMenuItem(SettingsMenu) { Image = Neutral(Glyph.Settings, dpi) };
        PrepareDropDown(advanced, dpi);
        AddSettingsItems(advanced.DropDownItems, s, a, dpi);
        items.Add(advanced);

        items.Add(new ToolStripSeparator());
        items.Add(ExitItem(a, dpi));
    }

    /// <summary>
    /// The Settings menu on its own, as the flyout's gear opens it: the same items as the full menu's Settings submenu
    /// (until the Settings page replaces it).
    /// </summary>
    public static void BuildSettings(ContextMenuStrip menu, TrayMenuState s, TrayMenuActions a)
    {
        Reset(menu);
        AddSettingsItems(menu.Items, s, a, menu.DeviceDpi);
    }

    /// <summary>Settings: the toggles and choices first, then a Troubleshoot group, then the version.</summary>
    static void AddSettingsItems(ToolStripItemCollection items, TrayMenuState s, TrayMenuActions a, int dpi)
    {
        var auto = Toggle("Start with &Windows", s.AutoStartOn, a.SetAutoStart);
        items.Add(auto);
        var autoSwitch = Toggle(TrayText.AutoSwitchMenu(s.AutoSwitch), s.AutoSwitch is { Enabled: true }, a.SetAutoSwitch);
        autoSwitch.ToolTipText = "When the default profile nears a usage limit, new terminals use another profile with room. "
                                 + "Change the threshold and order in Manage profiles.";
        items.Add(autoSwitch);
        items.Add(SessionsOpenIn(s, a, dpi));
        items.Add(ThemeMenu(s, a, dpi));
        var hotkey = Item("Folder launcher &hotkey…", Neutral(Glyph.Settings, dpi), a.ChooseLauncherHotkey);
        hotkey.ToolTipText = "The shortcut that opens Open a folder… from anywhere.";
        items.Add(hotkey);
        if (s.UpdateChecksAvailable)
        {
            var checks = Toggle("Check for &updates automatically", s.UpdateChecksOn, a.SetUpdateChecks);
            checks.ToolTipText = "Every few hours; a new version shows as Update to vX in the flyout and the right-click menu.";
            items.Add(checks);
            items.Add(Item("Check for updates &now…", Neutral(Glyph.Download, dpi), a.CheckUpdatesNow));
        }
        items.Add(new ToolStripSeparator());
        var trouble = new ToolStripMenuItem("Troubleshoot") { Enabled = false, Image = Neutral(Glyph.Repair, dpi), AccessibleRole = AccessibleRole.StaticText };
        items.Add(trouble);
        var doctor = Item("&Check this PC…", Neutral(Glyph.Diagnostic, dpi), a.CheckThisPc);
        doctor.ToolTipText = "Checks Claude Code, PATH, the MCP server and every profile's links (like 'cr doctor'). Changes nothing.";
        items.Add(doctor);
        var folder = Item("&Open profiles folder", Neutral(Glyph.Folder, dpi), a.OpenProfilesFolder);
        folder.ToolTipText = "Changes made in these folders may be overwritten by sync.";
        items.Add(folder);
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem(TrayText.VersionLine(AppVersion.Current))
        {
            Enabled = false, AccessibleRole = AccessibleRole.StaticText,
        });
    }

    /// <summary>
    /// The short right-click menu. With problems, their header comes first (it opens the Problems window), and a new
    /// version is offered with it, as in the full menu. Then: Start the default, Start isolated session, Open a folder…
    /// (with its hotkey), Continue a conversation…, Manage profiles…, New profile…, Refresh usage, Exit. When the
    /// settings can't be loaded, the tray uses <see cref="BuildFallback"/> instead.
    /// </summary>
    public static void BuildShort(ContextMenuStrip menu, TrayMenuState s, TrayMenuActions a)
    {
        Reset(menu);
        var dpi = menu.DeviceDpi;
        var items = menu.Items;

        var status = false;
        if (s.Problems.Count > 0)
        {
            var severe = s.Problems.Any(TrayText.IsSevere);
            var header = Item(TrayText.Header(s.Problems.Count),
                Glyphs.Get(severe ? Glyph.Error : Glyph.Warning, GlyphSize, dpi, severe ? StatusColors.Fail : StatusColors.Warn),
                a.ShowProblems);
            header.Font = Bold(menu.Font);
            header.AccessibleName = $"{TrayText.Problems(s.Problems.Count)}, show them";
            items.Add(header);
            status = true;
        }
        if (s.UpdateVersion is { } newer)
        {
            var upd = Item(TrayText.UpdateItem(newer), Neutral(Glyph.Download, dpi), a.UpdateNow);
            upd.Font = Bold(menu.Font);
            items.Add(upd);
            status = true;
        }
        if (status) items.Add(new ToolStripSeparator());

        if (s.Profiles.FirstOrDefault(p => p.IsDefault) is { } def)
        {
            var go = Item(TrayText.StartDefault(Esc(def.Name)), Neutral(Glyph.Play, dpi), () => a.Start(def.Name));
            go.Font = Bold(menu.Font);
            go.ToolTipText = "Opens a terminal with Claude under the default profile.";
            items.Add(go);
            var isolated = Item("Start &isolated session", Neutral(Glyph.Play, dpi), () => a.StartIsolated(def.Name));
            isolated.ToolTipText = "Uses a separate settings folder: no shared plugins, skills, hooks or MCP servers.";
            items.Add(isolated);
        }
        var openFolder = Item("Open a &folder…", Neutral(Glyph.FolderOpen, dpi), a.OpenLauncher);
        openFolder.ShortcutKeyDisplayString = s.LauncherHotkey ?? "";
        openFolder.ToolTipText = "Pick a folder and a profile, then start a session there.";
        items.Add(openFolder);
        var resume = Item("Continue a &conversation…", Neutral(Glyph.History, dpi), a.ContinueConversation);
        resume.ToolTipText = "Pick a past conversation and carry on with it under another profile.";
        items.Add(resume);
        items.Add(new ToolStripSeparator());

        items.Add(Item("&Manage profiles…", Neutral(Glyph.Settings, dpi), a.ShowProfiles));
        items.Add(Item("&New profile…", Neutral(Glyph.Add, dpi), a.NewProfile));
        if (s.Profiles.Any(TrayMenuState.TracksUsage))
        {
            DateTimeOffset? newest = s.Usage is { Count: > 0 } u ? u.Values.Max(r => r.FetchedAt) : null;
            var refresh = Item(TrayText.RefreshUsage(newest), Neutral(Glyph.Refresh, dpi), a.RefreshUsage);
            // Stays open: the menu is redrawn with the new numbers when they arrive.
            KeepOpen(refresh, () => { refresh.Text = "Refreshing usage…"; refresh.Enabled = false; });
            refresh.ToolTipText = "Check the usage limits of your Claude-login profiles now.";
            items.Add(refresh);
        }
        items.Add(new ToolStripSeparator());
        items.Add(ExitItem(a, dpi));
    }

    /// <summary>The menu when the settings can't be loaded: what's wrong in plain words, and what can be done.</summary>
    public static void BuildFallback(ContextMenuStrip menu, ConfigIssue issue, string headline, string detail, TrayMenuActions a)
    {
        Reset(menu);
        var dpi = menu.DeviceDpi;
        var items = menu.Items;
        var head = Header(headline, menu.Font);
        head.Image = Glyphs.Get(Glyph.Error, GlyphSize, dpi, StatusColors.Fail);
        head.Tag = new ColourGlyph();
        items.Add(head);
        items.Add(new ToolStripMenuItem(detail.Replace("&", "&&")) { Enabled = false });
        items.Add(new ToolStripSeparator());
        foreach (var (text, glyph, run) in FallbackActions(issue, a))
            items.Add(Item(text, Neutral(glyph, dpi), run));
        items.Add(new ToolStripSeparator());
        items.Add(ExitItem(a, dpi));
    }

    /// <summary>
    /// What can be done when the settings can't be loaded, in menu order (Exit aside): the fallback menu's items and
    /// the flyout banner's buttons.
    /// </summary>
    internal static IReadOnlyList<(string Text, Glyph Glyph, Action Run)> FallbackActions(ConfigIssue issue, TrayMenuActions a)
    {
        var list = new List<(string, Glyph, Action)>();
        switch (issue)
        {
            case ConfigIssue.Missing:
                list.Add(("&Set up clauderoo", Glyph.Play, a.SetUp));
                break;
            case ConfigIssue.Damaged:
                list.Add(("&Copy details", Glyph.Info, a.CopyConfigDetails));
                list.Add(("Show the settings &file", Glyph.FolderOpen, a.ShowConfigFile));
                break;
        }
        list.Add(("&Retry", Glyph.Refresh, a.Retry));
        return list;
    }

    /// <summary>The submenu with the tray's settings and the troubleshooting tools.</summary>
    public const string SettingsMenu = "Se&ttings";

    static ToolStripMenuItem ExitItem(TrayMenuActions a, int dpi)
    {
        var exit = Item("E&xit clauderoo", Neutral(Glyph.Exit, dpi), a.Exit);
        exit.ToolTipText = "Shared settings stop syncing until clauderoo starts again.";
        return exit;
    }

    static ToolStripMenuItem ProfileItem(ProfileInfo p, int running, bool hasProblems, TrayMenuState s,
        ContextMenuStrip menu, TrayMenuActions a, int dpi)
    {
        var name = p.Name;
        var tracked = TrayMenuState.TracksUsage(p);
        var reading = tracked ? s.Usage?.GetValueOrDefault(name) : null;
        var lastFetch = tracked ? s.UsageResults?.GetValueOrDefault(name) : null;
        // "not signed in" stays the muted end of the line: no usage after it.
        var signedOut = TrayText.IsSignedOut(p);
        var head = TrayText.ProfileLabel(p);
        IReadOnlyList<(string Text, UsageLevel Level)> parts = signedOut ? [] : TrayText.UsageSuffixParts(reading, TrayText.WarnThreshold(s.AutoSwitch));
        var label = head + string.Concat(parts.Select(x => x.Text));
        var nearLimit = parts.Any(x => x.Level != UsageLevel.Ok);
        List<(string Text, Color? Color)>? runs = null;
        if (signedOut && head.EndsWith(TrayText.NotSignedIn, StringComparison.Ordinal))
            runs = [(Esc(head[..^TrayText.NotSignedIn.Length]), null), (Esc(TrayText.NotSignedIn), StatusColors.Muted)];
        else if (nearLimit)
            runs = [(Esc(head), null), .. parts.Select(x => (Esc(x.Text), x.Level switch
            {
                UsageLevel.High => StatusColors.Fail,
                UsageLevel.Warn => StatusColors.Warn,
                _ => (Color?)null,
            }))];
        var glyph = p.Provider switch
        {
            Providers.Vertex => Glyph.Cloud,
            Providers.ApiKey or Providers.Token => Glyph.Key,
            _ => Glyph.Person,
        };
        var item = new ToolStripMenuItem(Esc(label))
        {
            // A profile with problems: its provider glyph turns amber.
            Image = Glyphs.Get(glyph, GlyphSize, dpi, hasProblems ? StatusColors.Warn : SystemColors.MenuText),
            AccessibleName = label + (p.IsDefault ? ", default" : "") + (nearLimit ? ", near its usage limit" : "")
                             + (hasProblems ? ", has problems" : "") + (running > 0 ? ", " + TrayText.Running(running) : ""),
            ToolTipText = p.IsDefault ? "Default profile: new terminals use it."
                : hasProblems ? "This profile has problems: see the first menu item." : null,
            Tag = new ProfileMark(p.IsDefault, runs),
        };
        if (p.IsDefault) item.Font = Bold(menu.Font);
        item.Click += (_, _) =>
        {
            menu.Close(ToolStripDropDownCloseReason.ItemClicked); // a cascading item doesn't close the menu itself
            a.Start(name);
        };

        PrepareDropDown(item, dpi);
        item.DropDown.Font = menu.Font; // the submenu would inherit the bold font otherwise
        var start = Item("&Start session", Neutral(Glyph.Play, dpi), () => a.Start(name));
        if (p.IsDefault) start.Font = Bold(menu.Font);
        item.DropDownItems.Add(start);
        var isolated = Item("Start &isolated session", Neutral(Glyph.Play, dpi), () => a.StartIsolated(name));
        isolated.ToolTipText = "Uses a separate settings folder: no shared plugins, skills, hooks or MCP servers.";
        item.DropDownItems.Add(isolated);
        item.DropDownItems.Add(Item("Start in &folder…", Neutral(Glyph.FolderOpen, dpi), () => a.StartInFolder(name)));
        var code = Item("Open in &VS Code…", Neutral(Glyph.Code, dpi), () => a.OpenInCode(name));
        code.ToolTipText = "Opens a new VS Code window whose Claude Code extension uses this profile.";
        item.DropDownItems.Add(code);
        var setDefault = Item(p.IsDefault ? "Already the default" : "Set as &default",
            p.IsDefault ? Glyphs.Get(Glyph.Star, GlyphSize, dpi, StatusColors.Accent) : Neutral(Glyph.StarOutline, dpi),
            () => a.SetDefault(name));
        setDefault.Enabled = !p.IsDefault;
        // Stays open: the star moves to this profile when the change is saved (the tray redraws the open menu).
        KeepOpen(setDefault, () => { setDefault.Text = "Setting as default…"; setDefault.Enabled = false; });
        item.DropDownItems.Add(setDefault);
        if (running > 0)
        {
            item.DropDownItems.Add(new ToolStripSeparator());
            item.DropDownItems.Add(new ToolStripMenuItem("● " + TrayText.Running(running)) { Enabled = false });
        }
        IReadOnlyList<string> usageRows = TrayText.UsageNotTrackedFor(p) is { } notTracked ? [notTracked]
            : signedOut ? [] : TrayText.UsageRows(reading, lastFetch, s.Now);
        if (usageRows.Count > 0)
        {
            item.DropDownItems.Add(new ToolStripSeparator());
            foreach (var row in usageRows)
                item.DropDownItems.Add(new ToolStripMenuItem(row.Replace("&", "&&")) { Enabled = false });
        }
        return item;
    }

    /// <summary>Advanced › New sessions open in: the terminal, then the shell, each a radio-style choice.</summary>
    static ToolStripMenuItem SessionsOpenIn(TrayMenuState s, TrayMenuActions a, int dpi)
    {
        var menu = new ToolStripMenuItem("New &sessions open in")
        {
            ToolTipText = "Where Start session opens Claude. Same as 'cr config terminal' and 'cr config shell'.",
        };
        PrepareDropDown(menu, dpi);
        // Radio groups that stay open: the tick moves to the picked choice right away.
        ToolStripMenuItem Choice(List<ToolStripMenuItem> group, string text, bool on, Action pick)
        {
            var i = new ToolStripMenuItem(text) { Checked = on };
            group.Add(i);
            KeepOpen(i, () =>
            {
                if (i.Checked) return;
                foreach (var other in group) other.Checked = other == i;
                pick();
            });
            return i;
        }
        var terminals = new List<ToolStripMenuItem>();
        menu.DropDownItems.Add(Choice(terminals, "&Windows Terminal", s.Terminal != TerminalChoice.Conhost, () => a.SetTerminal(TerminalChoice.Wt)));
        menu.DropDownItems.Add(Choice(terminals, "Console wi&ndow", s.Terminal == TerminalChoice.Conhost, () => a.SetTerminal(TerminalChoice.Conhost)));
        menu.DropDownItems.Add(new ToolStripSeparator());
        var shells = new List<ToolStripMenuItem>();
        foreach (var shell in TerminalChoice.Shells)
        {
            var key = shell switch { TerminalChoice.Pwsh => "PowerShell &7", TerminalChoice.PowerShell => "Windows &PowerShell", _ => "&Command Prompt" };
            menu.DropDownItems.Add(Choice(shells, key, s.Shell == shell, () => a.SetShell(shell)));
        }
        return menu;
    }

    /// <summary>Settings › Theme: the look of the new windows, a radio-style choice that stays open.</summary>
    static ToolStripMenuItem ThemeMenu(TrayMenuState s, TrayMenuActions a, int dpi)
    {
        var menu = new ToolStripMenuItem("&Theme")
        {
            ToolTipText = "Light or dark windows. System follows Windows' app mode.",
        };
        PrepareDropDown(menu, dpi);
        var group = new List<ToolStripMenuItem>();
        foreach (var (theme, text) in new[] { (AppTheme.System, "&System"), (AppTheme.Light, "&Light"), (AppTheme.Dark, "&Dark") })
        {
            var i = new ToolStripMenuItem(text) { Checked = s.Theme == theme };
            group.Add(i);
            KeepOpen(i, () =>
            {
                if (i.Checked) return;
                foreach (var other in group) other.Checked = other == i;
                a.SetTheme(theme);
            });
            menu.DropDownItems.Add(i);
        }
        return menu;
    }

    /// <summary>Menu text: a literal &amp; is doubled so it isn't taken as a mnemonic.</summary>
    static string Esc(string text) => text.Replace("&", "&&");

    static ToolStripMenuItem Header(string text, Font font) =>
        new(text.Replace("&", "&&")) { Enabled = false, Font = Bold(font), AccessibleRole = AccessibleRole.StaticText };

    /// <summary>
    /// Set while a click on a <see cref="KeepOpen"/> item is being handled: every menu in the chain refuses to close
    /// for it. WinForms raises ItemClicked, then closes the menus, then runs the item's Click, so it is set in
    /// ItemClicked and cleared at the end of Click.
    /// </summary>
    static bool _keepOpen;

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripItem, object> KeepOpenItems = new();

    /// <summary>
    /// An item that changes a setting in place: clicking it runs <paramref name="onClick"/> (which updates the item, so
    /// the change shows) and leaves the menu open. Items that open a window or start a session still close it.
    /// </summary>
    internal static void KeepOpen(ToolStripMenuItem item, Action onClick)
    {
        KeepOpenItems.AddOrUpdate(item, true);
        item.Click += (_, _) =>
        {
            try { onClick(); }
            finally { _keepOpen = false; }
        };
    }

    /// <summary>True when a menu closing for <paramref name="reason"/> should stay open (a KeepOpen item was clicked).</summary>
    internal static bool StaysOpen(ToolStripDropDownCloseReason reason) =>
        _keepOpen && reason == ToolStripDropDownCloseReason.ItemClicked;

    static void HookKeepOpen(ToolStripDropDown dropDown)
    {
        dropDown.ItemClicked -= OnItemClicked;
        dropDown.ItemClicked += OnItemClicked;
        dropDown.Closing -= OnClosing;
        dropDown.Closing += OnClosing;
    }

    static void OnItemClicked(object? sender, ToolStripItemClickedEventArgs e)
    {
        if (e.ClickedItem is { } item && KeepOpenItems.TryGetValue(item, out _)) _keepOpen = true;
    }

    static void OnClosing(object? sender, ToolStripDropDownClosingEventArgs e)
    {
        if (StaysOpen(e.CloseReason)) e.Cancel = true;
    }

    /// <summary>A checkbox item that stays open and flips its tick on click.</summary>
    static ToolStripMenuItem Toggle(string text, bool on, Action<bool> set)
    {
        var item = new ToolStripMenuItem(text) { Checked = on };
        KeepOpen(item, () =>
        {
            item.Checked = !item.Checked;
            set(item.Checked);
        });
        return item;
    }

    static ToolStripMenuItem Item(string text, Image? image, Action onClick)
    {
        var item = new ToolStripMenuItem(text) { Image = image };
        item.Click += (_, _) => onClick();
        return item;
    }

    static Bitmap Neutral(Glyph g, int dpi) => Glyphs.Get(g, GlyphSize, dpi, SystemColors.MenuText);

    static Size ImageSize(int dpi)
    {
        var px = (int)Math.Round(GlyphSize * dpi / 96.0);
        return new Size(px, px);
    }

    static void PrepareDropDown(ToolStripMenuItem item, int dpi)
    {
        item.DropDown.ImageScalingSize = ImageSize(dpi);
        item.DropDown.ShowItemToolTips = true;
        HookKeepOpen(item.DropDown);
    }

    /// <summary>Disposes the previous items (and their submenus) and sets up images, margins and the renderer.</summary>
    static void Reset(ContextMenuStrip menu)
    {
        var old = menu.Items.Cast<ToolStripItem>().ToList();
        menu.Items.Clear();
        foreach (var i in old) i.Dispose();
        menu.ImageScalingSize = ImageSize(menu.DeviceDpi);
        menu.ShowImageMargin = true;
        menu.ShowCheckMargin = true; // the star column for the default profile
        menu.ShowItemToolTips = true;
        if (menu.Renderer is not TrayRenderer) menu.Renderer = new TrayRenderer();
        HookKeepOpen(menu);
    }

    static Font? _bold;

    // One bold font for the life of the app (menus never dispose fonts they're given).
    static Font Bold(Font baseFont)
    {
        if (_bold == null || _bold.Size != baseFont.Size || _bold.FontFamily.Name != baseFont.FontFamily.Name)
            _bold = new Font(baseFont, FontStyle.Bold);
        return _bold;
    }

    /// <summary>
    /// The professional renderer plus: the default profile's star in the check column, "not signed in" in grey, a
    /// usage window near its limit in amber or red, and
    /// header glyphs that keep their colour although the header is disabled.
    /// </summary>
    sealed class TrayRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Item.Tag is ColourGlyph && e.Item.Image is { } img)
                e.Graphics.DrawImage(img, e.ImageRectangle); // base would grey it out (the item is disabled)
            else
                base.OnRenderItemImage(e);

            if (e.Item.Tag is not ProfileMark { IsDefault: true }) return;
            var r = e.ImageRectangle;
            var dpi = e.Item.Owner?.DeviceDpi ?? 96;
            // The check column ends where the image column starts; a slightly smaller star fits it with a gap.
            var star = Glyphs.Get(Glyph.Star, StarSize, dpi, e.Item.Enabled ? StatusColors.Accent : SystemColors.GrayText);
            var gap = Math.Max(1, (int)Math.Round(2 * dpi / 96.0));
            var left = Math.Max(0, (int)Math.Round(3 * dpi / 96.0)); // clear of the selection border
            var x = left + Math.Max(0, (r.X - gap - left - star.Width) / 2);
            e.Graphics.DrawImage(star, new Rectangle(x, r.Y + (r.Height - star.Height) / 2, star.Width, star.Height));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item.Tag is not ProfileMark { Runs: { Count: > 0 } runs } || !e.Item.Enabled
                || e.Text is not { } text || text != string.Concat(runs.Select(run => run.Text)))
            {
                base.OnRenderItemText(e);
                return;
            }
            // Draw the text in runs, each in its own colour (null: the normal one), one after the other.
            var flags = e.TextFormat | TextFormatFlags.NoPadding;
            var pad = TextRenderer.MeasureText(e.Graphics, "x", e.TextFont, e.TextRectangle.Size, e.TextFormat).Width
                      - TextRenderer.MeasureText(e.Graphics, "x", e.TextFont, e.TextRectangle.Size, flags).Width;
            var r = e.TextRectangle;
            var x = r.X + pad / 2;
            foreach (var (part, color) in runs)
            {
                if (part.Length == 0) continue;
                // On the highlight (hovered, or its submenu open) every run uses the highlight text colour: grey or amber
                // on the selection blue is hard to read.
                TextRenderer.DrawText(e.Graphics, part, e.TextFont, new Rectangle(x, r.Y, Math.Max(0, r.Right - x), r.Height),
                    e.Item.Selected ? e.TextColor : color ?? e.TextColor, flags);
                x += TextRenderer.MeasureText(e.Graphics, part, e.TextFont, r.Size, flags).Width;
            }
        }
    }
}
