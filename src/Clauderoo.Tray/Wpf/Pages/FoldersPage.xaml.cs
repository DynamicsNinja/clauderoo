using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>A folder row: the path, when it was last opened from the launcher (or "(missing)"), and its profile.</summary>
internal sealed record FolderRow(string Dir, string Profile, string LastUsed, bool Missing)
{
    public string Spoken => string.Join(", ", new[] { Dir, Profile, LastUsed }.Where(p => p.Length > 0));
}

/// <summary>
/// The mapped folders, in two forms. As a profile's Folders tab it is the old Profiles window's Folders tab: the
/// folders that profile uses, Add folder, Remove folder and the desktop shortcut, each saved right away. As the app
/// page "Folders &amp; launcher" it lists every mapped folder grouped by profile (the launcher's data: last used and
/// whether the folder still exists, checked in the background) with the same actions, the launcher hotkey and Change….
/// Both can open the selected folder in a terminal or in VS Code the way the launcher does (the hidden CLI), which the
/// old tab couldn't. Never dirty: nothing here waits for Save.
/// </summary>
internal partial class FoldersPage : System.Windows.Controls.UserControl, IShellPage
{
    internal const string TabHint = "Running 'cr start' in one of these folders, or a folder inside it, uses this profile.";
    internal const string TabEmpty = "No folders yet. Add one, or run 'cr start' in a project folder to map it.";
    static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(1.5);

    private readonly ShellServices _s;
    private readonly bool _app;
    private string? _name;
    private LauncherState _state = new();
    private IReadOnlyList<FolderRow> _rows = [];
    private readonly Dictionary<string, bool> _exists = new(StringComparer.OrdinalIgnoreCase);
    private int _generation;
    private bool _busy;

    public FoldersPage(ShellServices services, bool appPage = false)
    {
        _s = services;
        _app = appPage;
        InitializeComponent();
        Confirm = text => ThemedMessage.Show(Window.GetWindow(this), text, "clauderoo", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        ShowError = text => ThemedMessage.Show(Window.GetWindow(this), text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);
        AskShortcut = DefaultAskShortcut;
        Unloaded += (_, _) => _generation++; // answers of checks that were still running are no longer wanted
        if (_app)
        {
            HotkeyRow.Visibility = Visibility.Visible;
            AddProfile.Visibility = Visibility.Visible;
            Heading.Text = "Every mapped folder";
            Hint.Text = "Grouped by profile. Open one in a terminal or VS Code the way the launcher does.";
        }
    }

    // ---------- test seams (tests replace them) ----------

    internal Action<string> ShowError { get; set; }

    /// <summary>Asks for a folder (title); null when cancelled.</summary>
    internal Func<string, string?> PickFolder { get; set; } = title =>
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    };

    /// <summary>A Yes/No question; true for Yes.</summary>
    internal Func<string, bool> Confirm { get; set; }

    /// <summary>The desktop shortcut dialog (profile, initial folder): the created .lnk, and the two notes for the message.</summary>
    internal Func<string, string?, (string? Created, bool TaskAdded, bool IconFellBack)> AskShortcut { get; set; }


    // ---------- IShellPage ----------

    public string Title => _app ? "Folders & launcher" : "Folders";
    public bool IsDirty => false;

    // The result line: the shell footer's when hosted (B-21).
    private string Result
    {
        set
        {
            ResultText.Text = value;
            PageResult.Show(_s, this, ResultText, value);
        }
    }
    public bool Save() => true;
    public void Revert() { }

    // Nothing here waits for Save, so it's never raised.
    public event Action? DirtyChanged { add { } remove { } }

    public void Load(string? profile)
    {
        _name = profile;
        Result = "";
        _generation++;
        try
        {
            _state = LauncherState.Load(_s.Pm.Paths);
            if (_app) FillProfiles();
            Rebuild(null);
            ShowHotkey();
        }
        catch (Exception e)
        {
            ShowError(e.Message);
        }
        _ = CheckAllAsync(_generation);
    }

    // ---------- the list ----------

    private void FillProfiles()
    {
        var names = _s.Pm.List().Select(p => p.Name).ToList();
        AddProfile.ItemsSource = names;
        AddProfile.SelectedItem = SelectedRow?.Profile ?? _s.Pm.Config.DefaultProfile ?? names.FirstOrDefault();
    }

    private bool Exists(string dir) => !_exists.TryGetValue(dir, out var known) || known;

    private FolderRow? SelectedRow => FolderList.SelectedItem as FolderRow;

    // The profile Add and the desktop shortcut act on: this tab's, or on the app page the chosen one.
    private string? TargetProfile => _app ? SelectedRow?.Profile : _name;

    private void Rebuild(string? select)
    {
        var keep = select ?? SelectedRow?.Dir;
        var cfg = _s.Pm.Config;
        var rows = LauncherModel.Rows(cfg, _state, _app ? null : _name, "", _s.Now(), Exists)
            .Select(r => new FolderRow(r.Dir, r.Profile, r.LastUsedLabel, r.Missing));
        if (_app)
        {
            var order = cfg.Profiles.Keys.ToList();
            rows = rows.OrderBy(r => order.IndexOf(r.Profile)); // stable: the launcher's order inside a profile
        }
        else rows = rows.OrderBy(r => r.Dir, StringComparer.OrdinalIgnoreCase); // as the old list
        _rows = rows.ToList();

        if (_app)
        {
            var view = new ListCollectionView(_rows.ToList());
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FolderRow.Profile)));
            FolderList.ItemsSource = view;
        }
        else FolderList.ItemsSource = _rows.ToList();

        FolderList.SelectedItem = keep == null ? null : _rows.FirstOrDefault(r => string.Equals(r.Dir, keep, StringComparison.OrdinalIgnoreCase));
        EmptyText.Text = _app ? LauncherWindow.EmptyText : TabEmpty;
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var row = SelectedRow;
        RemoveButton.IsEnabled = row != null;
        TerminalButton.IsEnabled = CodeButton.IsEnabled = row != null && !_busy;
        ShortcutButton.IsEnabled = _app ? row != null : _name != null;
        AddButton.IsEnabled = _app ? AddProfile.Items.Count > 0 : _name != null;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_app && SelectedRow is { } row && AddProfile.Items.Contains(row.Profile)) AddProfile.SelectedItem = row.Profile;
        UpdateButtons();
    }

    /// <summary>Checks every mapped folder off the UI thread (all at once); the missing ones are then marked.</summary>
    internal async Task CheckAllAsync(int generation)
    {
        List<string> dirs;
        try { dirs = (_s.Pm.Config.Folders ?? new()).Keys.Where(d => !_exists.ContainsKey(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception) { return; }
        if (dirs.Count == 0) return;
        var found = await Task.WhenAll(dirs.Select(CheckAsync));
        if (generation != _generation) return;
        var missing = false;
        for (var i = 0; i < dirs.Count; i++)
        {
            if (!_exists.TryAdd(dirs[i], found[i])) continue;
            missing |= !found[i];
        }
        if (missing) Rebuild(null);
    }

    // No answer within the timeout counts as present (a dead share can't hold the page up).
    private async Task<bool> CheckAsync(string dir)
    {
        var check = Task.Run(() =>
        {
            try { return _s.DirExists(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
            catch (Exception) { return true; }
        });
        return await Task.WhenAny(check, Task.Delay(CheckTimeout)) != check || await check;
    }

    // ---------- add and remove: take effect right away; the mapping only tells `cr start` which profile a folder uses ----------

    private void OnAdd(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var name = _app ? AddProfile.SelectedItem as string : _name;
        if (name == null) return;
        var picked = PickFolder($"Choose a folder for {name}");
        if (picked == null) return;
        Result = "";
        var dir = FolderMap.Normalize(picked);
        var other = _s.Pm.Maps().Where(m => string.Equals(m.Dir, dir, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Profile).FirstOrDefault();
        if (string.Equals(other, name, StringComparison.OrdinalIgnoreCase))
        {
            Rebuild(dir);
            Result = $"{dir} already uses {name}.";
            return;
        }
        if (other != null && !Confirm($"{dir} uses {other} now.{Environment.NewLine}{Environment.NewLine}Use {name} for it instead?")) return;
        _s.Write(() => _s.Pm.Map(name, dir));
        Rebuild(dir);
        Result = $"{dir} now uses {name}.";
        _s.ProfilesChanged();
        _ = CheckAllAsync(_generation);
    });

    private void OnRemove(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (SelectedRow is not { } row) return;
        Result = "";
        _s.Write(() => _s.Pm.Unmap(row.Dir));
        Rebuild(null);
        Result = $"{row.Dir} no longer uses {row.Profile}.";
        _s.ProfilesChanged();
    });

    // ---------- desktop shortcut ----------

    // The selected folder, else where Start session opens, else nothing: the shortcut dialog asks for the rest.
    private void OnShortcut(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (TargetProfile is not { } name) return;
        Result = "";
        var initial = SelectedRow?.Dir ?? _s.Pm.Get(name).StartDir;
        var (created, taskAdded, iconFellBack) = AskShortcut(name, initial);
        if (created != null)
            Result = $"Made a desktop shortcut: {Path.GetFileName(created)}" +
                              (iconFellBack ? " (with the clauderoo icon: couldn't save the chosen one)." : ".") +
                              (taskAdded ? " VS Code will ask once to allow automatic tasks; choose Allow." : "");
    });

    private (string?, bool, bool) DefaultAskShortcut(string profile, string? initial)
    {
        var created = ShortcutDialog.Ask(Owner(), profile, initial,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), _s.Pm.Paths,
            (owner, path) => ThemedMessage.Show(owner, $"{Path.GetFileName(path)} is already on your desktop. Replace it?", "clauderoo",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes,
            DesktopShortcut.TrayExe, () => EditorLaunch.Resolve(EditorLaunch.VsCode),
            dir => Launcher.TerminalFolderProblem(_s.Pm.Config, dir),
            VsCodeTasks.Ensure,
            (owner, message) => ThemedMessage.Show(owner, message, "clauderoo", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes,
            out var taskAdded, out var iconFellBack);
        return (created, taskAdded, iconFellBack);
    }

    private sealed class OwnerHandle(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private System.Windows.Forms.IWin32Window Owner() =>
        new OwnerHandle(Window.GetWindow(this) is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero);

    // ---------- open: the launcher's way ----------

    private void OnTerminal(object sender, RoutedEventArgs e) => _ = LaunchAsync(vsCode: false);
    private void OnCode(object sender, RoutedEventArgs e) => _ = LaunchAsync(vsCode: true);

    /// <summary>The CLI arguments the launcher uses to open <paramref name="dir"/> of <paramref name="profile"/>.</summary>
    internal static List<string> LaunchArguments(bool vsCode, string profile, string dir, string previous) => vsCode
        ? ["code", profile, dir, DesktopShortcut.StartClaudeArgument, DesktopShortcut.PreviousArgument, previous]
        : ["run", profile, dir, "--tab", DesktopShortcut.PreviousArgument, previous];

    /// <summary>
    /// Opens the selected folder: checks it first when its background check hasn't answered, then runs the CLI on a
    /// worker thread. A missing folder, and a failure, are said in words; a launch is recorded as last used.
    /// </summary>
    internal async Task LaunchAsync(bool vsCode)
    {
        if (_busy || SelectedRow is not { } row) return;
        _busy = true;
        UpdateButtons();
        var generation = _generation;
        try
        {
            Result = "";
            if (!_exists.ContainsKey(row.Dir))
            {
                var found = await CheckAsync(row.Dir);
                if (generation != _generation) return;
                if (_exists.TryAdd(row.Dir, found) && !found) Rebuild(row.Dir);
            }
            if (!Exists(row.Dir))
            {
                Result = LauncherWindow.MissingText;
                return;
            }
            _state = LauncherState.Load(_s.Pm.Paths); // read now, as the flyout does: Previous may have changed on disk since the page opened
            var args = LaunchArguments(vsCode, row.Profile, row.Dir, _state.Previous);
            LastCli = string.Join(" ", args);
            var result = await Task.Run(() => _s.RunCli(args));
            if (generation != _generation) return;
            if (result.Code != 0)
            {
                var text = result.Err.Trim();
                ShowError(text.Length > 0 ? text : "Claude couldn't be started.");
                return;
            }
            _state = LauncherState.Load(_s.Pm.Paths); // the launcher may have changed it while this ran: keep its Previous and times
            _state.MarkUsed(row.Dir, _s.Now());
            try { _state.Save(_s.Pm.Paths); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Warn($"Folders: couldn't save the launcher state: {e.Message}"); }
            Rebuild(row.Dir);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    // ---------- launcher hotkey (app page) ----------

    private void ShowHotkey()
    {
        if (!_app) return;
        HotkeyText.Text = Hotkey.FromConfig(_s.Pm.Config.LauncherHotkey)?.ToString() ?? "Off";
    }

    // Through ShellServices.ChangeLauncherHotkey: the dialog, and applying (saving, and in the tray registering) the hotkey.
    private async void OnChangeHotkey(object sender, RoutedEventArgs e) => await ChangeHotkeyAsync();

    internal async Task ChangeHotkeyAsync()
    {
        try
        {
            var owner = Window.GetWindow(this) is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero;
            if (!await _s.ChangeLauncherHotkey(owner)) return;
            Result = "";
            ShowHotkey();
            Result = Hotkey.FromConfig(_s.Pm.Config.LauncherHotkey) == null
                ? "The launcher hotkey is off." : $"The launcher hotkey is now {HotkeyText.Text}.";
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { ShowError(e.Message); }
    }

    // ---------- the action bar ----------

    // Both groups on one line when they fit (the open group on the right); else the open group under the edit group,
    // on the left, so no button is ever cut off (B-03).
    private void OnActionsSize(object sender, SizeChangedEventArgs e) => FitActions();

    internal bool ActionsWrapped { get; private set; }

    private void FitActions()
    {
        var gap = (double)FindResource("SpaceS");
        EditActions.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        OpenActions.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var wrap = EditActions.DesiredSize.Width + gap + OpenActions.DesiredSize.Width > Actions.ActualWidth;
        if (wrap == ActionsWrapped && Grid.GetRow(OpenActions) == (wrap ? 1 : 0)) return;
        ActionsWrapped = wrap;
        Grid.SetRow(OpenActions, wrap ? 1 : 0);
        Grid.SetColumn(OpenActions, wrap ? 0 : 1);
        Grid.SetColumnSpan(OpenActions, wrap ? 2 : 1);
        OpenActions.HorizontalAlignment = wrap ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Right;
        OpenActions.Margin = wrap ? new Thickness(0, gap, 0, 0) : new Thickness(gap, 0, 0, 0);
    }

    // ---------- test hooks ----------

    internal string? LastCli { get; private set; }
    internal IReadOnlyList<FolderRow> RowsForTest => _rows;
    internal void SelectForTest(int index) => FolderList.SelectedItem = _rows[index];
    internal Task ChecksForTest() => CheckAllAsync(_generation);
}
