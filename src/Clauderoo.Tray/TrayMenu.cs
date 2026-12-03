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
    public Action UpdateNow { get; init; } = () => { };
    public Action SetUp { get; init; } = () => { };
    public Action Retry { get; init; } = () => { };
    public Action CopyConfigDetails { get; init; } = () => { };
    public Action ShowConfigFile { get; init; } = () => { };
    public Action Exit { get; init; } = () => { };
    public Action RefreshUsage { get; init; } = () => { };
    public Action<string> OpenInCode { get; init; } = _ => { };
    public Action OpenLauncher { get; init; } = () => { };
    /// <summary>A session in a mapped folder (profile, folder): the flyout's search.</summary>
    public Action<string, string> StartFolder { get; init; } = (_, _) => { };
    /// <summary>The tile menu's Profile settings…: the main window on that profile's Account tab.</summary>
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
        items.Add(new ToolStripMenuItem(detail.Replace("&", "&&")) { Enabled = false, AccessibleRole = AccessibleRole.StaticText });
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

    // The glyphs take the theme's text colour (they were MenuText: black on the dark menu).
    static Bitmap Neutral(Glyph g, int dpi) => Glyphs.Get(g, GlyphSize, dpi, _palette.Text);

    /// <summary>The colours of the menu being built: the WPF theme's tokens, read when it is built (A-16).</summary>
    static MenuPalette _palette = MenuPalette.Fallback;

    static Size ImageSize(int dpi)
    {
        var px = (int)Math.Round(GlyphSize * dpi / 96.0);
        return new Size(px, px);
    }

    static void PrepareDropDown(ToolStripMenuItem item, int dpi)
    {
        item.DropDown.ImageScalingSize = ImageSize(dpi);
        item.DropDown.ShowItemToolTips = true;
        RoundCorners(item.DropDown); // as the top menu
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
        // Rebuilt on every open, so a theme change shows the next time the menu opens.
        _palette = MenuPalette.Current();
        if (menu.Renderer is not TrayRenderer r || r.Palette != _palette) menu.Renderer = new TrayRenderer(_palette);
        menu.BackColor = _palette.Bg;
        menu.ForeColor = _palette.Text;
        RoundCorners(menu);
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
    /// Windows 11's rounded popup corners and a border in the theme's Bd2 (DWM; ignored before Windows 11). Set when the
    /// menu's window exists, and again whenever it is created.
    /// </summary>
    static void RoundCorners(ToolStripDropDown menu)
    {
        void Apply()
        {
            if (!menu.IsHandleCreated) return;
            var round = DwmwcpRoundSmall;
            DwmSetWindowAttribute(menu.Handle, DwmwaWindowCornerPreference, ref round, sizeof(int));
            var border = ColorTranslator.ToWin32(_palette.Border);
            DwmSetWindowAttribute(menu.Handle, DwmwaBorderColor, ref border, sizeof(int));
        }
        if (!RoundedMenus.TryGetValue(menu, out _))
        {
            RoundedMenus.AddOrUpdate(menu, true);
            menu.HandleCreated += (_, _) => Apply();
        }
        Apply();
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripDropDown, object> RoundedMenus = new();

    const int DwmwaWindowCornerPreference = 33, DwmwaBorderColor = 34, DwmwcpRoundSmall = 3;

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>
    /// The menu in the theme's colours (A-16), as the mockup's .menu: the Bg surface, no image-margin gradient, a
    /// rounded Sel pill under the hovered item, Bd separators, Tx text, Sub for headers and detail lines (static text),
    /// Mute for a disabled item. Header glyphs keep their colour although the header is disabled.
    /// </summary>
    /// <summary>An item's text colour (see <see cref="TrayRenderer"/>): on the Sel pill, SelItemTx.</summary>
    internal static Color TextColorFor(MenuPalette p, bool enabled, bool selected, AccessibleRole role) =>
        enabled && selected ? p.SelText
        : enabled ? p.Text
        : role == AccessibleRole.StaticText ? p.Sub : p.Mute;

    sealed class TrayRenderer(MenuPalette palette) : ToolStripProfessionalRenderer(new PaletteTable(palette))
    {
        public MenuPalette Palette { get; } = palette;

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var bg = new SolidBrush(Palette.Bg);
            e.Graphics.FillRectangle(bg, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Palette.Border);
            var r = e.AffectedBounds;
            e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using var bg = new SolidBrush(Palette.Bg);
            e.Graphics.FillRectangle(bg, e.AffectedBounds);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var scale = e.Item.Owner?.DeviceDpi / 96f ?? 1f;
            var r = new RectangleF(4 * scale, 1 * scale, e.Item.Width - 8 * scale, e.Item.Height - 2 * scale);
            var radius = 4 * scale;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(r.X, r.Y, radius * 2, radius * 2, 180, 90);
            path.AddArc(r.Right - radius * 2, r.Y, radius * 2, radius * 2, 270, 90);
            path.AddArc(r.Right - radius * 2, r.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
            path.AddArc(r.X, r.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
            path.CloseFigure();
            var mode = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(Palette.Sel);
            e.Graphics.FillPath(fill, path);
            e.Graphics.SmoothingMode = mode;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = TextColor(e.Item);
            base.OnRenderItemText(e);
        }

        /// <summary>
        /// SelItemTx on the Sel pill (hovered or selected: in high contrast that's the highlight text on the highlight);
        /// Tx otherwise; Sub for a header or detail line (static text); Mute for a disabled action.
        /// </summary>
        internal Color TextColor(ToolStripItem item) => TextColorFor(Palette, item.Enabled, item.Selected, item.AccessibleRole);

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Palette.Text;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var scale = e.Item.Owner?.DeviceDpi / 96f ?? 1f;
            var y = e.Item.Height / 2;
            using var pen = new Pen(Palette.Separator);
            e.Graphics.DrawLine(pen, 8 * scale, y, e.Item.Width - 8 * scale, y);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Item.Tag is ColourGlyph && e.Item.Image is { } img)
                e.Graphics.DrawImage(img, e.ImageRectangle); // base would grey it out (the item is disabled)
            else
                base.OnRenderItemImage(e);
        }
    }

    /// <summary>The colour table behind the renderer: every gradient and edge it still draws is a theme token.</summary>
    sealed class PaletteTable(MenuPalette p) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => p.Bg;
        public override Color ImageMarginGradientBegin => p.Bg;
        public override Color ImageMarginGradientMiddle => p.Bg;
        public override Color ImageMarginGradientEnd => p.Bg;
        public override Color MenuBorder => p.Border;
        public override Color MenuItemBorder => p.Sel;
        public override Color MenuItemSelected => p.Sel;
        public override Color MenuItemSelectedGradientBegin => p.Sel;
        public override Color MenuItemSelectedGradientEnd => p.Sel;
        public override Color SeparatorDark => p.Separator;
        public override Color SeparatorLight => p.Bg;
        public override Color CheckBackground => p.Sel;
        public override Color CheckSelectedBackground => p.Sel;
        public override Color CheckPressedBackground => p.Sel;
    }
}

/// <summary>
/// The tray menu's colours, from the WPF theme's tokens (Bg, Bd2, Bd, Sel, Tx, Sub, Mute, SelItemTx) as they are when the menu is
/// built; the system menu colours before WPF has started.
/// </summary>
internal sealed record MenuPalette(Color Bg, Color Border, Color Separator, Color Sel, Color Text, Color Sub, Color Mute,
    Color SelText)
{
    public static readonly MenuPalette Fallback = new(SystemColors.Menu, SystemColors.ControlDark, SystemColors.ControlLight,
        SystemColors.MenuHighlight, SystemColors.MenuText, SystemColors.GrayText, SystemColors.GrayText, SystemColors.HighlightText);

    public static MenuPalette Current()
    {
        if (System.Windows.Application.Current is not { } app || !app.Dispatcher.CheckAccess()) return Fallback;
        Color Token(string key, Color fallback) =>
            app.TryFindResource(key) is System.Windows.Media.SolidColorBrush b
                ? Color.FromArgb(b.Color.A, b.Color.R, b.Color.G, b.Color.B)
                : fallback;
        var f = Fallback;
        return new MenuPalette(Token("Bg", f.Bg), Token("Bd2", f.Border), Token("Bd", f.Separator), Token("Sel", f.Sel),
            Token("Tx", f.Text), Token("Sub", f.Sub), Token("Mute", f.Mute), Token("SelItemTx", f.SelText));
    }
}
