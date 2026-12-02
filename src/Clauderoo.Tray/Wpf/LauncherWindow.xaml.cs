using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Clauderoo.Core;
using WpfCursors = System.Windows.Input.Cursors;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>A left-pane entry of the launcher; <see cref="Name"/> null is All profiles. What a screen reader says is <see cref="Spoken"/>.</summary>
internal sealed record LauncherProfileItem(string? Name, string Title, string Detail)
{
    public bool IsAll => Name == null;
    public string Spoken => LauncherWindow.Join(Title, Detail);
}

/// <summary>A folder row of the launcher.</summary>
internal sealed record LauncherRowItem(string Profile, string Name, string Detail, string LastUsed, bool Missing)
{
    public string Spoken => LauncherWindow.Join(Name, Detail, LastUsed);
}

/// <summary>
/// The folder launcher (Ctrl+Alt+C, or the tray's "Open a folder..."): a search box, the profiles on the left, their
/// mapped folders on the right, and Enter / Ctrl+Enter to open the selected folder in a terminal / VS Code through the
/// hidden CLI. It closes when it loses focus, on Esc and after a successful launch. The filter, the Previous choice,
/// the size and when each folder was last opened from here are kept in launcher.json. It opens at once: whether each
/// folder still exists is checked in the background (a dead network share can't freeze the tray), and a folder whose
/// check doesn't answer in time counts as present.
/// </summary>
internal sealed partial class LauncherWindow : ClauderooWindow
{
    internal const string MissingText = "This folder no longer exists.";
    internal const string EmptyText = "No mapped folders yet. Map one on a profile's Folders tab, or with 'cr map <profile> <dir>'.";
    const string NoMatchText = "No folders match your search.";
    const string FailedText = "Claude couldn't be started.";
    static readonly string[] PreviousIds = ["last", "ask", "new"];
    const double ProfilesWidth = 190, PreviousWidth = 176, HintSide = 24, MinimumWidth = 480, MinimumHeight = 300; // DIPs
    internal static readonly TimeSpan DefaultCheckTimeout = TimeSpan.FromSeconds(1.5);

    readonly ClauderooConfig _cfg;
    readonly ClauderooPaths _paths;
    readonly IReadOnlyDictionary<string, UsageReading> _usage;
    readonly Func<IReadOnlyList<string>, (int Code, string Err)> _runCli;
    readonly Func<DateTimeOffset> _now;
    readonly Func<string, bool> _dirExists;
    readonly Action<Window, string> _showError;
    readonly TimeSpan _checkTimeout;
    // Each folder checked once per opening, in the background; a folder not in here yet is shown as present.
    readonly Dictionary<string, bool> _exists = new(StringComparer.OrdinalIgnoreCase);
    readonly LauncherState _state;

    IReadOnlyList<LauncherProfile> _profileItems = [];
    IReadOnlyList<LauncherRow> _rows = [];
    bool _busy;          // a launch is running (its folder check, then the CLI)
    Task _checks = Task.CompletedTask;
    bool _modal;         // an error box is up: losing focus to it doesn't close the window
    bool _hintShown;
    bool _placed;
    bool _closed;

    public LauncherWindow(ClauderooConfig cfg, ClauderooPaths paths, IReadOnlyDictionary<string, UsageReading> usage,
        Func<IReadOnlyList<string>, (int Code, string Err)> runCli, Func<DateTimeOffset> now, Func<string, bool> dirExists,
        Action<Window, string>? showError = null, TimeSpan? checkTimeout = null)
    {
        _cfg = cfg;
        _paths = paths;
        _usage = usage;
        _runCli = runCli;
        _now = now;
        _dirExists = dirExists;
        _checkTimeout = checkTimeout ?? DefaultCheckTimeout;
        _showError = showError ?? ((owner, text) => ThemedMessage.Show(owner, text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning));
        _state = LauncherState.Load(paths);

        InitializeComponent();
        using (var icon = AppIcons.Load(AppIconState.Normal, SystemInformation.HighContrast))
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            Icon = source;
        }
        Hint.Margin = new Thickness(HintSide, 0, HintSide, 0);
        Previous.SelectedIndex = Math.Max(0, Array.IndexOf(PreviousIds, _state.Previous));
        Width = Math.Max(MinimumWidth, _state.Width ?? Width);
        Height = Math.Max(MinimumHeight, _state.Height ?? Height);

        Header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Search.TextChanged += (_, _) => FillRows();
        Profiles.SelectionChanged += (_, _) =>
        {
            if (Profiles.SelectedIndex < 0) return;
            var name = _profileItems[Profiles.SelectedIndex].Name;
            if (name == _state.Filter) return;
            _state.Filter = name;
            FillRows();
        };
        Folders.SelectionChanged += (_, _) =>
        {
            SetStatus("");
            if (Folders.SelectedItem != null) Folders.ScrollIntoView(Folders.SelectedItem);
        };
        Folders.MouseDoubleClick += (_, e) =>
        {
            if (ItemUnder(e.OriginalSource) != null) _ = LaunchAsync(vsCode: false);
        };
        Previous.SelectionChanged += (_, _) => _state.Previous = PreviousIds[Math.Max(0, Previous.SelectedIndex)];
        Terminal.Click += (_, _) => _ = LaunchAsync(vsCode: false);
        Code.Click += (_, _) => _ = LaunchAsync(vsCode: true);
        Deactivated += (_, _) =>
        {
            if (_modal || _busy) return;
            Dispatcher.BeginInvoke(() => { if (!_closed && !_modal && !_busy && !IsActive) Close(); });
        };
        Closing += (_, _) => SaveState();
        Closed += (_, _) => _closed = true;

        _state.Filter = LauncherModel.ResolveFilter(cfg, _state.Filter);
        FillProfiles();
        FillRows();
        _checks = CheckAllAsync();
    }

    internal static string Join(params string[] parts) => string.Join(", ", parts.Where(p => p.Length > 0));

    /// <summary>Whether the window has been closed (UiWindows then opens a new one).</summary>
    internal bool IsClosed => _closed;

    LauncherRow? SelectedRow => Folders.SelectedIndex >= 0 && Folders.SelectedIndex < _rows.Count ? _rows[Folders.SelectedIndex] : null;

    static System.Windows.Controls.ListBoxItem? ItemUnder(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is System.Windows.Controls.ListBoxItem item) return item;
        return null;
    }

    // ---------- showing ----------

    /// <summary>Shows the window on Acrylic, the first time centred on the monitor under the mouse, and brings it to the front.</summary>
    public void ShowAndActivate()
    {
        if (!_placed) CenterUnderCursor();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        WpfHost.ShowModeless(this, Backdrop.Acrylic);
        if (!_placed)
        {
            _placed = true;
            CenterUnderCursor(); // again: moving to a monitor with another scale may have resized it
        }
        Activate();
        Search.Focus();
    }

    /// <summary>
    /// Where (top-left, in pixels) a window of <paramref name="widthDip"/> x <paramref name="heightDip"/> goes to be
    /// centred in <paramref name="workArea"/> (pixels) on a monitor of <paramref name="monitorDpi"/>.
    /// </summary>
    internal static (int X, int Y) CenterIn(System.Drawing.Rectangle workArea, double widthDip, double heightDip, uint monitorDpi)
    {
        var scale = monitorDpi / 96.0;
        var x = workArea.Left + Math.Max(0, (int)((workArea.Width - widthDip * scale) / 2));
        var y = workArea.Top + Math.Max(0, (int)((workArea.Height - heightDip * scale) / 2));
        return (x, y);
    }

    /// <summary>Test seam: the work area and DPI of the monitor under the cursor.</summary>
    internal static Func<(System.Drawing.Rectangle WorkArea, uint Dpi)> MonitorUnderCursor { get; set; } = RealMonitorUnderCursor;

    static (System.Drawing.Rectangle, uint) RealMonitorUnderCursor()
    {
        var at = System.Windows.Forms.Cursor.Position;
        var area = Screen.FromPoint(at).WorkingArea;
        uint dpi = 96;
        var monitor = MonitorFromPoint(new NativePoint { X = at.X, Y = at.Y }, 2 /* nearest */);
        if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0 /* effective */, out var x, out _) == 0 && x > 0) dpi = x;
        return (area, dpi);
    }

    // The window is placed in pixels by the target monitor's DPI (not the system's, which is what WPF reports before
    // the window exists there); the handle is made first so SetWindowPos does it once, and WPF then rescales on
    // WM_DPICHANGED. Run again after Show to centre it for the size it ended up with.
    void CenterUnderCursor()
    {
        var (area, dpi) = MonitorUnderCursor();
        var (x, y) = CenterIn(area, IsLoaded ? ActualWidth : Width, IsLoaded ? ActualHeight : Height, dpi);
        var handle = new WindowInteropHelper(this).EnsureHandle();
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromPoint(NativePoint pt, uint flags);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    const uint SwpNoSize = 0x1, SwpNoZOrder = 0x4, SwpNoActivate = 0x10;

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // ---------- lists ----------

    void FillProfiles()
    {
        _profileItems = LauncherModel.Profiles(_cfg, _usage);
        Profiles.ItemsSource = _profileItems.Select(p => new LauncherProfileItem(p.Name, p.Title, p.Detail)).ToList();
        var index = _profileItems.ToList().FindIndex(p => p.Name == _state.Filter);
        Profiles.SelectedIndex = Math.Max(0, index);
    }

    void FillRows(bool keepStatus = false)
    {
        var keep = SelectedRow?.Dir;
        _rows = LauncherModel.Rows(_cfg, _state, _state.Filter, Search.Text, _now(), Exists);
        Folders.ItemsSource = _rows.Select(r => new LauncherRowItem(r.Profile, r.Name, r.Detail, r.LastUsedLabel, r.Missing)).ToList();
        if (_rows.Count > 0)
        {
            var index = keep == null ? -1 : _rows.ToList().FindIndex(r => r.Dir == keep);
            Folders.SelectedIndex = Math.Max(0, index);
        }
        var noneMapped = _profileItems.Count <= 1;
        ShowHint(noneMapped ? EmptyText : _rows.Count == 0 ? NoMatchText : null);
        Terminal.IsEnabled = Code.IsEnabled = _rows.Count > 0 && !_busy;
        if (!keepStatus) SetStatus("");
    }

    // Not checked yet, or its check timed out: present.
    bool Exists(string dir) => !_exists.TryGetValue(dir, out var known) || known;

    /// <summary>Checks every mapped folder off the UI thread (all at once), then marks the missing ones.</summary>
    async Task CheckAllAsync()
    {
        var dirs = (_cfg.Folders ?? new()).Keys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var found = await Task.WhenAll(dirs.Select(CheckAsync));
        if (_closed) return;
        var missing = false;
        for (var i = 0; i < dirs.Count; i++)
        {
            if (!_exists.TryAdd(dirs[i], found[i])) continue; // a launch checked it meanwhile
            missing |= !found[i];
        }
        if (missing) FillRows(keepStatus: true);
    }

    /// <summary>Whether <paramref name="dir"/> exists, asked on a worker thread; no answer within the timeout counts as present.</summary>
    async Task<bool> CheckAsync(string dir)
    {
        var check = Task.Run(() =>
        {
            try { return _dirExists(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
            // Anything else is "don't know", like a timeout: count it as present so one odd folder can't stop the rest.
            catch (Exception) { return true; }
        });
        // A blocked check (a dead share) is left on its worker thread; nothing waits for it.
        return await Task.WhenAny(check, Task.Delay(_checkTimeout)) != check || await check;
    }

    void ShowHint(string? text)
    {
        _hintShown = text != null;
        Hint.Text = text ?? "";
        Hint.Visibility = _hintShown ? Visibility.Visible : Visibility.Collapsed;
    }

    void MoveFolder(int delta)
    {
        if (_rows.Count == 0) return;
        var rowHeight = Folders.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement first && first.ActualHeight > 0
            ? first.ActualHeight : 46; // not realised yet (never shown): the design's row
        var page = Math.Max(1, (int)(Folders.ActualHeight / rowHeight) - 1);
        var step = delta switch { 2 => page, -2 => -page, _ => delta };
        Folders.SelectedIndex = Math.Clamp(Math.Max(0, Folders.SelectedIndex) + step, 0, _rows.Count - 1);
    }

    // ---------- launching ----------

    /// <summary>
    /// Opens the selected folder: checks it first when its background check hasn't answered, then runs the CLI on a
    /// worker thread. The window stays busy (nothing to click) until that is done, closes on success and shows the
    /// error otherwise.
    /// </summary>
    async Task LaunchAsync(bool vsCode)
    {
        if (_busy || SelectedRow is not { } row) return;
        var previous = PreviousIds[Math.Max(0, Previous.SelectedIndex)];
        SetBusy(true);
        try
        {
            if (!_exists.ContainsKey(row.Dir))
            {
                var found = await CheckAsync(row.Dir); // this one folder, with the same timeout
                if (_closed) return;
                if (_exists.TryAdd(row.Dir, found) && !found) FillRows();
            }
            if (!Exists(row.Dir))
            {
                SetStatus(MissingText, error: true);
                return;
            }
            List<string> args = vsCode
                ? ["code", row.Profile, row.Dir, DesktopShortcut.StartClaudeArgument, DesktopShortcut.PreviousArgument, previous]
                : ["run", row.Profile, row.Dir, "--tab", DesktopShortcut.PreviousArgument, previous];
            LastCliForTest = string.Join(" ", args);

            var result = await Task.Run(() => _runCli(args));
            if (result.Code != 0)
            {
                if (_closed) return;
                var text = result.Err.Trim();
                _modal = true;
                try { _showError(this, text.Length > 0 ? text : FailedText); }
                finally { _modal = false; }
                return;
            }
            _state.MarkUsed(row.Dir, _now());
            if (_closed) SaveState(); // closed while it ran: the Closing save came before this launch
            else Close();             // Closing saves the state
        }
        finally { SetBusy(false); }
    }

    // While a launch runs: the wait cursor, and nothing to click or pick that could start another or change the row.
    void SetBusy(bool busy)
    {
        _busy = busy;
        if (_closed) return;
        Cursor = busy ? WpfCursors.Wait : null;
        Profiles.IsEnabled = Folders.IsEnabled = Previous.IsEnabled = !busy;
        Terminal.IsEnabled = Code.IsEnabled = !busy && _rows.Count > 0;
    }

    void SaveState()
    {
        if (IsLoaded && WindowState == WindowState.Normal)
        {
            _state.Width = (int)Math.Round(ActualWidth);
            _state.Height = (int)Math.Round(ActualHeight);
        }
        try { _state.Save(_paths); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Launcher: couldn't save {_paths.LauncherFile}: {e.Message}");
        }
    }

    // The line above the bottom row; it takes no room while empty.
    void SetStatus(string text, bool error = false)
    {
        Status.Text = text;
        Status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Status.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, error ? "Bad" : "Tx");
    }

    // ---------- keyboard ----------

    protected override void OnPreviewKeyDown(WpfKeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        var mods = ModifiersSource();
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var searching = ReferenceEquals(e.OriginalSource, Search); // keys go to the focused element
        if (key == Key.Escape && mods == ModifierKeys.None && !Previous.IsDropDownOpen)
        {
            if (!_busy) Close(); // a launch that is running finishes first
            e.Handled = true;
        }
        else if (key == Key.Enter && (mods is ModifierKeys.None or ModifierKeys.Control) && !Previous.IsDropDownOpen)
        {
            // A focused button presses itself on Enter.
            if (mods == ModifierKeys.None && e.OriginalSource is System.Windows.Controls.Button) return;
            _ = LaunchAsync(vsCode: mods == ModifierKeys.Control);
            e.Handled = true;
        }
        // Up and Down move through the folders while typing in the search box.
        else if (searching && mods == ModifierKeys.None && (key is Key.Up or Key.Down or Key.PageUp or Key.PageDown))
        {
            MoveFolder(key switch { Key.Up => -1, Key.Down => 1, Key.PageUp => -2, _ => 2 });
            e.Handled = true;
        }
    }

    // ---------- test hooks ----------

    internal IReadOnlyList<string> ProfilesForTest => _profileItems.Select(p => $"{p.Title} | {p.Detail}").ToList();
    internal IReadOnlyList<string> RowsForTest => _rows.Select(r => $"{r.Name} | {r.Detail} | {r.LastUsedLabel}").ToList();

    internal string? FilterForTest
    {
        get => _state.Filter;
        set => Profiles.SelectedIndex = _profileItems.ToList().FindIndex(p => p.Name == value);
    }

    internal string SearchForTest
    {
        get => Search.Text;
        set => Search.Text = value;
    }

    internal void SelectRowForTest(int index) => Folders.SelectedIndex = index;

    internal string PreviousForTest
    {
        get => PreviousIds[Math.Max(0, Previous.SelectedIndex)];
        set => Previous.SelectedIndex = Array.IndexOf(PreviousIds, value) is >= 0 and var i ? i : throw new ArgumentException(value);
    }

    internal void MoveFolderForTest(int delta) => MoveFolder(delta);
    internal Func<ModifierKeys> ModifiersSource { get; set; } = () => Keyboard.Modifiers; // tests press Ctrl without the keyboard
    internal void CenterUnderCursorForTest() => CenterUnderCursor();
    internal Task EnterForTest(bool ctrl) => LaunchAsync(vsCode: ctrl);
    internal bool ChecksDoneForTest => _checks.IsCompleted;
    internal bool BusyForTest => _busy;
    internal bool ControlsEnabledForTest => Profiles.IsEnabled && Folders.IsEnabled && Previous.IsEnabled && Terminal.IsEnabled && Code.IsEnabled;
    internal IReadOnlyList<string> ProfileItemsForTest => Profiles.Items.Cast<LauncherProfileItem>().Select(i => i.Spoken).ToList();
    internal IReadOnlyList<string> RowItemsForTest => Folders.Items.Cast<LauncherRowItem>().Select(i => i.Spoken).ToList();
    internal (double Profiles, double Previous, double HintSide, double MinWidth, double MinHeight) MetricsForTest =>
        (ProfilesColumn.Width.Value, Previous.Width, Hint.Margin.Left, MinWidth, MinHeight);
    internal static (double Profiles, double Previous, double HintSide, double MinWidth, double MinHeight) ExpectedMetricsForTest =>
        (ProfilesWidth, PreviousWidth, HintSide, MinimumWidth, MinimumHeight);
    internal string? LastCliForTest { get; private set; }
    internal string StatusForTest => Status.Text;
    internal string? HintForTest => _hintShown ? Hint.Text : null;
    internal (string Search, string Profiles, string Folders, string Previous) AccessibleNamesForTest =>
        (System.Windows.Automation.AutomationProperties.GetName(Search), System.Windows.Automation.AutomationProperties.GetName(Profiles),
            System.Windows.Automation.AutomationProperties.GetName(Folders), System.Windows.Automation.AutomationProperties.GetName(Previous));
    internal bool IsDefaultTerminalForTest => Terminal.IsDefault;
}
