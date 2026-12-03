using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using DrawingPoint = System.Drawing.Point;
using DrawingRectangle = System.Drawing.Rectangle;
using DrawingSize = System.Drawing.Size;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MenuItem = System.Windows.Controls.MenuItem;
using Separator = System.Windows.Controls.Separator;
using TextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using Visibility = System.Windows.Visibility;

namespace Clauderoo.Tray;

/// <summary>
/// The tray flyout. The tray builds it once, shortly after it starts (laid out off screen, then hidden), and a left
/// click only binds the current <see cref="TrayFlyoutModel"/> and shows it next to the icon (<see cref="ShowAt"/>).
/// Esc, or a click anywhere else (it loses activation), hides it again.
/// </summary>
internal sealed partial class TrayFlyout : ClauderooWindow
{
    private TrayFlyoutModel? _model;
    private IReadOnlyList<SearchHit> _hits = [];
    private readonly Stopwatch _sinceHidden = new();

    /// <summary>The gear: opens the Settings menu at this screen point (the gear's bottom-left, in pixels).</summary>
    public Action<DrawingPoint>? OpenSettings { get; set; }

    /// <summary>
    /// For tests: the flyout is shown off screen and doesn't take activation (no stolen focus while tests run).
    /// </summary>
    internal static bool OffScreenForTests { get; set; }

    public TrayFlyout()
    {
        InitializeComponent();
        Deactivated += (_, _) => HideFlyout();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            HideFlyout();
        };
        // Placed again when its size changes while it shows (another monitor's DPI, a bind with more or fewer tiles).
        SizeChanged += (_, _) => PlaceAgain();
        Bind(TrayFlyoutModel.From(new TrayMenuState([], [], new Dictionary<string, int>(), false)));
    }

    /// <summary>A tile's ⋯ menu is open: the tray doesn't bind the flyout again under it.</summary>
    public bool IsTileMenuOpen { get; private set; }

    /// <summary>A tile's ⋯ menu closed: the tray binds again if the state changed meanwhile.</summary>
    public event Action? TileMenuClosed;

    internal void OnTileMenuClosed()
    {
        IsTileMenuOpen = false;
        TileMenuClosed?.Invoke();
    }

    /// <summary>The model on show; null before the first bind.</summary>
    internal TrayFlyoutModel? Model => _model;

    /// <summary>
    /// True for a short moment after the flyout hid itself: the click on the tray icon that took its activation away
    /// shouldn't open it again straight after (a second click on the icon closes it, as in Windows' own flyouts).
    /// </summary>
    public bool JustHidden => _sinceHidden.IsRunning && _sinceHidden.ElapsedMilliseconds < 400;

    /// <summary>Shows <paramref name="m"/>: status, banner, tiles or setup card, footer. Keeps what's typed in the search box.</summary>
    public void Bind(TrayFlyoutModel m)
    {
        _model = m;
        StatusText.Text = m.Status;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, m.StatusLevel switch
        {
            UsageLevel.High => "Bad",
            UsageLevel.Warn => "Warn",
            _ => "Ok",
        });
        RefreshButton.Visibility = Show(m.CanRefreshUsage);
        RefreshButton.IsEnabled = true;
        ShowUsageAsOf(m.UsageAsOf);
        RecentButton.Visibility = Show(m.ShowsRecentMessages);
        UpdateButton.Visibility = Show(m.UpdateText != null);
        UpdateText.Text = m.UpdateText is { } u ? ToWpf(u) : "";

        BannerCard.Visibility = Show(m.Banner != null);
        BannerActions.Children.Clear();
        if (m.Banner is { } b)
        {
            BannerHeadline.Text = b.Headline;
            BannerDetail.Text = b.Detail;
            BannerDetail.Visibility = Show(b.Detail.Length > 0);
            var level = m.StatusLevel == UsageLevel.High ? "Bad" : "Warn";
            BannerIcon.SetResourceReference(ForegroundProperty, level);
            BannerTint.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, level);
            BannerBar.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, level);
            var first = true;
            foreach (var (text, run) in b.Actions)
            {
                var button = new Button
                {
                    Content = new AccessText { Text = ToWpf(text) },
                    Margin = new Thickness(0, 0, 6, 6),
                    Tag = run,
                };
                AutomationPropertiesHelper.SetName(button, text.Replace("&", ""));
                button.SetResourceReference(StyleProperty, first ? "PrimaryButton" : "SubtleButton");
                button.Click += (_, _) => Run(run);
                BannerActions.Children.Add(button);
                first = false;
            }
        }
        SetupCard.Visibility = Show(m.ShowsSetupCard);
        // With no profiles, search and the footer have nothing to act on: the setup card is the way on (A-13).
        SearchBox.Visibility = Show(m.Ready && !m.ShowsSetupCard);
        GearButton.Visibility = Show(m.Ready); // the Settings menu needs the settings
        Footer.Visibility = Show(m.Ready && !m.ShowsSetupCard);
        HotkeyText.Text = m.LauncherHotkey ?? "";
        HotkeyChip.Visibility = Show(!string.IsNullOrEmpty(m.LauncherHotkey));
        FoldersButton.ToolTip = string.IsNullOrEmpty(m.LauncherHotkey) ? null : $"Open a folder ({m.LauncherHotkey})";
        FitFooter();
        TileList.ItemsSource = m.Tiles.Select(t => new TileView(t, m.WarnFrom)).ToList();
        UpdateSearch();
    }

    /// <summary>
    /// The footer's three buttons stay on one row and whole: a long hotkey (or the dark theme's wider mono key cap)
    /// would squeeze Manage off the edge, so then the key cap goes and the hotkey stays in Folders' tooltip.
    /// </summary>
    internal (double Needed, double Available) LastFooterFit { get; private set; }

    private void FitFooter()
    {
        if (HotkeyChip.Visibility != Visibility.Visible) return;
        var available = Width - Padding.Left - Padding.Right - ((System.Windows.Controls.Border)Content).Padding.Left
                        - ((System.Windows.Controls.Border)Content).Padding.Right;
        Footer.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var needed = Footer.Children.OfType<FrameworkElement>().Sum(c => c.DesiredSize.Width);
        if (needed > available) HotkeyChip.Visibility = Visibility.Collapsed;
        LastFooterFit = (needed, available);
    }

    /// <summary>The newest reading's time next to Refresh usage; updated in place when nothing else changed.</summary>
    public void ShowUsageAsOf(string? asOf)
    {
        AsOfText.Text = asOf ?? "";
        AsOfText.Visibility = Show(asOf != null);
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Menu text to WPF: a literal _ is doubled, &amp;&amp; is a literal &amp;, and &amp; marks the access key.</summary>
    internal static string ToWpf(string menuText) =>
        menuText.Replace("_", "__").Replace("&&", "\u0001").Replace("&", "_").Replace("\u0001", "&");

    // ---------- show and hide ----------

    /// <summary>
    /// Lays the flyout out and shows it next to the tray icon at <paramref name="iconRect"/> (screen pixels) inside
    /// <paramref name="workArea"/>, then activates it with the search box focused. The caller took the foreground at
    /// the click, so the activation is allowed.
    /// </summary>
    public void ShowAt(DrawingRectangle iconRect, DrawingRectangle workArea) =>
        ShowCore(iconRect, workArea, offScreen: OffScreenForTests);

    private void ShowCore(DrawingRectangle iconRect, DrawingRectangle workArea, bool offScreen)
    {
        _prebuilding = false;
        _sinceHidden.Reset();
        ShowActivated = !offScreen;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Measure(new System.Windows.Size(Width, double.PositiveInfinity));
        var size = new DrawingSize((int)Math.Ceiling(Width * scale), (int)Math.Ceiling(DesiredSize.Height * scale));
        var at = offScreen ? new DrawingPoint(-32000, -32000) : TrayAnchor.Place(iconRect, workArea, size);
        _anchor = offScreen ? null : (iconRect, workArea);
        MoveTo(hwnd, at);
        WpfHost.ShowModeless(this, Backdrop.Acrylic);
        var first = FirstFocus;
        first.Focus();
        if (offScreen) return;
        PlaceAgain(); // the size after showing (another monitor's DPI, the final layout) can differ
        Activate();
        Keyboard.Focus(first);
    }

    /// <summary>
    /// What has the focus on show: the search box; New profile in the setup state; the banner's first action when the
    /// settings can't be read (neither has a search box then).
    /// </summary>
    internal IInputElement FirstFocus =>
        SearchBox.Visibility == Visibility.Visible ? SearchBox
        : SetupCard.Visibility == Visibility.Visible ? SetupNewButton
        : BannerActions.Children.OfType<Button>().FirstOrDefault() ?? (IInputElement)SearchBox;

    private bool _prebuilding;
    private (DrawingRectangle Icon, DrawingRectangle WorkArea)? _anchor;

    /// <summary>While it shows next to the icon: placed again from its actual size on screen, if that moved it.</summary>
    private void PlaceAgain()
    {
        if (!IsVisible || _anchor is not var (icon, work)) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return;
        var at = TrayAnchor.Place(icon, work, new DrawingSize(r.Right - r.Left, r.Bottom - r.Top));
        if (at.X != r.Left || at.Y != r.Top) MoveTo(hwnd, at);
    }

    /// <summary>
    /// The warm-up: shows the flyout once off screen without activating it, through the same steps as a click, so its
    /// templates, WPF-UI's styles, the first layout and the first render are done before the first click; it hides
    /// once that render is done (unless a click showed it meanwhile).
    /// </summary>
    public void Prebuild()
    {
        ShowCore(new DrawingRectangle(0, 0, 1, 1), new DrawingRectangle(0, 0, 1, 1), offScreen: true);
        UpdateLayout();
        _prebuilding = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            if (!_prebuilding) return;
            _prebuilding = false;
            Hide();
            _sinceHidden.Reset();
        });
    }

    private static void MoveTo(IntPtr hwnd, DrawingPoint at) =>
        SetWindowPos(hwnd, IntPtr.Zero, at.X, at.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);

    /// <summary>Hides the flyout and clears the search, ready for the next click.</summary>
    public void HideFlyout()
    {
        if (!IsVisible) return;
        _anchor = null;
        Hide();
        _sinceHidden.Restart();
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
    }

    /// <summary>Hides the flyout, then runs an action that opens a window or starts a session.</summary>
    private void Run(Action action)
    {
        HideFlyout();
        action();
    }

    // ---------- search ----------

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => UpdateSearch();

    private void UpdateSearch()
    {
        var query = SearchBox.Text ?? "";
        var searching = query.Trim().Length > 0 && _model is { Ready: true };
        _hits = searching ? _model!.Search(query) : [];
        HitList.ItemsSource = _hits.Select((h, i) => new HitView(h, i == 0)).ToList();
        HitScroller.Visibility = Show(searching);
        NoHits.Visibility = Show(searching && _hits.Count == 0);
        TileScroller.Visibility = Show(!searching);
    }

    private void Search_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                if (_model?.TopMatch(SearchBox.Text) is { } top) Run(() => _model.Run(top));
                break;
            case Key.Down:
                e.Handled = true;
                SearchBox.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                break;
        }
    }

    private void Hit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HitView h } && _model is { } m) Run(() => m.Run(h.Hit));
    }

    // ---------- tiles ----------

    private void Go_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TileView t } && _model is { } m) Run(() => m.Actions.Start(t.Tile.Name));
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TileView t } button || _model is not { } m) return;
        var menu = BuildTileMenu(m, t.Tile);
        menu.Opened += (_, _) => IsTileMenuOpen = true;
        menu.Closed += (_, _) => OnTileMenuClosed();
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>The ⋯ menu of <paramref name="tile"/> (<see cref="TrayFlyoutModel.TileMenu"/>), as a WPF context menu.</summary>
    internal ContextMenu BuildTileMenu(TrayFlyoutModel m, Tile tile)
    {
        var menu = new ContextMenu();
        foreach (var item in m.TileMenu(tile))
        {
            if (item.IsSeparator) { menu.Items.Add(new Separator()); continue; }
            var mi = new MenuItem { Header = ToWpf(item.Text), IsEnabled = item.Enabled };
            var run = item.Run!;
            // Set as default keeps the flyout open: the tray redraws it when the change is saved.
            mi.Click += (_, _) => { if (item.KeepsOpen) run(); else Run(run); };
            menu.Items.Add(mi);
        }
        return menu;
    }

    // ---------- buttons ----------

    private void Gear_Click(object sender, RoutedEventArgs e)
    {
        var corner = GearButton.PointToScreen(new System.Windows.Point(0, GearButton.ActualHeight));
        var open = OpenSettings;
        HideFlyout();
        open?.Invoke(new DrawingPoint((int)corner.X, (int)corner.Y));
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        // Stays open: the tray binds the flyout again when the readings arrive.
        RefreshButton.IsEnabled = false;
        _model?.Actions.RefreshUsage();
    }

    private void Recent_Click(object sender, RoutedEventArgs e) { if (_model is { } m) Run(m.Actions.ShowProblems); }
    private void Update_Click(object sender, RoutedEventArgs e) { if (_model is { } m) Run(m.Actions.UpdateNow); }
    private void NewProfile_Click(object sender, RoutedEventArgs e) { if (_model is { } m) Run(m.Actions.NewProfile); }
    private void Manage_Click(object sender, RoutedEventArgs e) { if (_model is { } m) Run(m.Actions.ShowProfiles); }
    private void Folders_Click(object sender, RoutedEventArgs e) { if (_model is { } m) Run(m.Actions.OpenLauncher); }
    private void Conversations_Click(object sender, RoutedEventArgs e) { if (_model is { } m) Run(m.Actions.ContinueConversation); }

    // ---------- view rows ----------

    /// <summary>A tile as the template binds it.</summary>
    internal sealed class TileView(Tile tile, int warnFrom)
    {
        private const double BarWidth = 44;
        public Tile Tile { get; } = tile;
        public string Name => Tile.Name;
        public string Subline => Tile.Subline;
        public bool IsDefault => Tile.IsDefault;
        public string? Details => Tile.Details;
        public Brush Colour => ProfileColors.Brush(Tile.Name);
        public Visibility DefaultVisibility => Show(Tile.IsDefault);
        public Visibility BarsVisibility => Show(Tile.FiveHour != null || Tile.SevenDay != null);
        public double FiveWidth => Width(Tile.FiveHour);
        public double SevenWidth => Width(Tile.SevenDay);
        public UsageLevel FiveLevel => TrayText.UsageLevelOf(Tile.FiveHour ?? 0, warnFrom);
        public UsageLevel SevenLevel => TrayText.UsageLevelOf(Tile.SevenDay ?? 0, warnFrom);
        public string StartName => $"Start {Tile.Name}";
        public string MoreName => $"More for {Tile.Name}";

        private static double Width(double? pct) => pct is { } p ? Math.Clamp(p, 0, 100) / 100 * BarWidth : 0;
    }

    /// <summary>A search result as the template binds it; <see cref="IsTop"/> is what Enter starts.</summary>
    internal sealed class HitView(SearchHit hit, bool isTop)
    {
        public SearchHit Hit { get; } = hit;
        public bool IsTop { get; } = isTop;
        public string Title => Hit.Title;
        public string Detail => Hit.Detail;
        public bool IsFolder => Hit.Kind == SearchHitKind.Folder;
        public string Profile => Hit.Profile;
        public Brush Colour => ProfileColors.Brush(Hit.Profile);
        /// <summary>A profile hit shows its avatar, as its tile does; a folder hit a folder glyph in the same slot.</summary>
        public Visibility AvatarVisibility => IsFolder ? Visibility.Hidden : Visibility.Visible;
        public Visibility GlyphVisibility => Show(IsFolder);
        /// <summary>The ↵ key cap on the hit Enter starts.</summary>
        public Visibility TopVisibility => Show(IsTop);
        public string AccessibleName => Hit.Kind == SearchHitKind.Folder ? $"Start in {Hit.Title}, {Hit.Profile}" : $"Start {Hit.Title}";
    }

    // ---------- native ----------

    private const uint SwpNoSize = 0x0001, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
}

/// <summary>AutomationProperties.Name, set from code.</summary>
file static class AutomationPropertiesHelper
{
    public static void SetName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);
}
