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
    /// <summary>The flyout's gear and the short menu's Settings…: the main window's Settings page.</summary>
    public Action OpenSettings { get; init; } = () => { };
}

/// <summary>
/// Builds the tray's menus: the short right-click menu (<see cref="BuildShort"/>) and the menu when the settings can't
/// be loaded (<see cref="BuildFallback"/>). The profiles are the flyout's; the settings are the main window's Settings
/// page.
/// </summary>
internal static class TrayMenu
{
    const int GlyphSize = 16;

    /// <summary>Tag on a disabled header whose glyph keeps its colour.</summary>
    sealed class ColourGlyph;

    /// <summary>
    /// The short right-click menu. With problems, their header comes first (it opens the Problems window), and a new
    /// version is offered with it, as in the full menu. Then: Start the default, Start isolated session, Open a folder…
    /// (with its hotkey), Continue a conversation…, Manage profiles…, New profile…, Refresh usage, Settings…, Exit. When the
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
        var settings = Item(SettingsItem, Neutral(Glyph.Settings, dpi), a.OpenSettings);
        settings.ToolTipText = "Theme, hotkey, start at sign-in, updates, import and export.";
        items.Add(settings);
        items.Add(ExitItem(a, dpi));
    }

    /// <summary>The short menu's way to the main window's Settings page.</summary>
    public const string SettingsItem = "Se&ttings…";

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

    static ToolStripMenuItem ExitItem(TrayMenuActions a, int dpi)
    {
        var exit = Item("E&xit clauderoo", Neutral(Glyph.Exit, dpi), a.Exit);
        exit.ToolTipText = "Shared settings stop syncing until clauderoo starts again.";
        return exit;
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
        menu.ShowCheckMargin = true; // the indent the menus have always had (the old full menu's star column)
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

    /// <summary>The professional renderer plus header glyphs that keep their colour although the header is disabled.</summary>
    sealed class TrayRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Item.Tag is ColourGlyph && e.Item.Image is { } img)
                e.Graphics.DrawImage(img, e.ImageRectangle); // base would grey it out (the item is disabled)
            else
                base.OnRenderItemImage(e);
        }
    }
}
