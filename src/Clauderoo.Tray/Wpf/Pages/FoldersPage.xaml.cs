using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>
/// A folder row: the path, when it was last opened from the launcher (or "(missing)"), its profile, and its shortcuts
/// ("Terminal, taskbar · VS Code, desktop"; empty when it has none).
/// </summary>
internal sealed record FolderRow(string Dir, string Profile, string LastUsed, bool Missing, string Shortcuts = "")
{
    public string Spoken => string.Join(", ", new[] { Dir, Profile, LastUsed, Shortcuts.Length > 0 ? "shortcut: " + Shortcuts : "" }
        .Where(p => p.Length > 0));
    public bool HasShortcut => Shortcuts.Length > 0;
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
    private IReadOnlyList<ShortcutEntry> _shortcuts = [];
    private readonly Dictionary<string, bool> _exists = new(StringComparer.OrdinalIgnoreCase);
    private int _generation;
    private bool _busy;

    public FoldersPage(ShellServices services, bool appPage = false)
    {
        _s = services;
        _app = appPage;
        InitializeComponent();
        // Taking a folder from another profile: the verb's button. Reversible (map it back), so a question, not a warning.
        Confirm = (heading, text) => ThemedMessage.Confirm(Window.GetWindow(this), heading, text, "_Use instead", destructive: false,
            icon: MessageBoxImage.Question);
        ShowError = text => ThemedMessage.Show(Window.GetWindow(this), text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);
        AskShortcut = DefaultAskShortcut;
        // Hosted by the shell (it takes the page's results), the page sits inside the shell's scroll gutter (B-14), which
        // already keeps the scrollbar clear of Add: no second clearance of its own.
        if (_s.ShowStatus is not null) AddGroup.Margin = AddGroup.Margin with { Right = 0 };
        Unloaded += (_, _) =>
        {
            _generation++; // answers of checks that were still running are no longer wanted
            _undoTimer?.Stop(); // and Undo goes with the page
            _undo = null;
            UndoButton.Visibility = Visibility.Collapsed;
        };
        if (_app)
        {
            HotkeyRow.Visibility = Visibility.Visible;
            AddProfile.Visibility = Visibility.Visible;
            AddProfileLabel.Visibility = Visibility.Visible;
            HeadingRow.Margin = new Thickness(0, 16, 0, 4); // a section's gap under the hotkey row (A-30)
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

    /// <summary>A question (heading, text) answered with a verb; true for the verb.</summary>
    internal Func<string, string, bool> Confirm { get; set; }

    /// <summary>The shortcut dialog (profile, initial folder, the shortcut to edit or null): what it saved, or null.</summary>
    internal Func<string, string?, ShortcutEntry?, ShortcutDialogResult?> AskShortcut { get; set; }

    /// <summary>The clauderoo shortcuts on the desktop and the taskbar.</summary>
    internal Func<IReadOnlyList<ShortcutEntry>> ScanShortcuts { get; set; } =
        () => ShortcutCatalog.Scan(ShortcutLocations.ForCurrentUser());

    /// <summary>Asks Windows to pin a saved shortcut to the taskbar (its own prompt).</summary>
    internal Func<ShortcutEntry, Task<PinOutcome>> PinShortcut { get; set; } = e =>
        TaskbarPin.PinAsync(ShortcutLocations.ForCurrentUser(), e.Name, e.Spec, e.IconPath, e.AppId, DesktopShortcut.TrayExe());


    // ---------- IShellPage ----------

    public string Title => _app ? "Folders & launcher" : "Folders";
    public bool IsDirty => false;

    // The result line: the shell footer's when hosted (B-21), else the page's own. See ShowResult.
    private string Result { set => ShowResult(value); }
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
            // The app page opens with its first folder selected, so its actions work at once, as the launcher's (A-08).
            if (_app && SelectedRow == null && _rows.Count > 0) FolderList.SelectedItem = _rows[0];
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
        try { _shortcuts = ScanShortcuts(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _shortcuts = []; }
        var rows = LauncherModel.Rows(cfg, _state, _app ? null : _name, "", _s.Now(), Exists)
            .Select(r => new FolderRow(r.Dir, r.Profile, r.LastUsedLabel, r.Missing,
                string.Join(" · ", ShortcutCatalog.For(_shortcuts, r.Profile, r.Dir).Select(s => s.Summary))));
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
        EditShortcutButton.IsEnabled = row?.HasShortcut == true && !_pinning;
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
        if (other != null && !Confirm($"Use {name} for this folder instead?", $"{dir} uses {other} now.")) return;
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
        // Remove takes effect at once, so it can be undone for a while (A-32).
        ShowResult($"{row.Dir} no longer uses {row.Profile}.", undo: (row.Dir, row.Profile));
        _s.ProfilesChanged();
    });

    /// <summary>How long Undo stays after a Remove.</summary>
    internal static TimeSpan UndoFor { get; set; } = TimeSpan.FromSeconds(10);

    private (string Dir, string Profile)? _undo;
    private System.Windows.Threading.DispatcherTimer? _undoTimer;

    /// <summary>
    /// The result line; with <paramref name="undo"/>, an Undo that maps that folder back. Hosted, both go to the shell's
    /// footer (B-21), where Undo is the line's link and stays until the next result, as the shell's own Undo of a
    /// removed profile. On its own, the page's line, with its Undo button until it times out.
    /// </summary>
    private void ShowResult(string text, (string Dir, string Profile)? undo = null)
    {
        ResultText.Text = text;
        _undo = undo;
        _undoTimer?.Stop();
        if (PageResult.Show(_s, this, ResultText, text, link: undo != null ? UndoFromFooter : null, linkText: "Undo"))
        {
            UndoButton.Visibility = Visibility.Collapsed;
            return;
        }
        UndoButton.Visibility = undo != null ? Visibility.Visible : Visibility.Collapsed;
        if (undo == null) return;
        _undoTimer ??= new System.Windows.Threading.DispatcherTimer();
        _undoTimer.Interval = UndoFor;
        _undoTimer.Tick -= OnUndoExpired;
        _undoTimer.Tick += OnUndoExpired;
        _undoTimer.Start();
    }

    private void OnUndoExpired(object? sender, EventArgs e)
    {
        _undoTimer?.Stop();
        _undo = null;
        UndoButton.Visibility = Visibility.Collapsed;
    }

    private void UndoFromFooter() => OnUndo(this, new RoutedEventArgs());

    private void OnUndo(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (_undo is not var (dir, profile)) return;
        // Mapped again meanwhile (elsewhere, or by Add here): Undo would take it from that profile, so it doesn't.
        var now = _s.Pm.Maps().Where(m => string.Equals(m.Dir, dir, StringComparison.OrdinalIgnoreCase)).Select(m => m.Profile).FirstOrDefault();
        if (now != null)
        {
            ShowResult(string.Equals(now, profile, StringComparison.OrdinalIgnoreCase)
                ? $"{dir} already uses {profile}." : $"{dir} uses {now} now, so it wasn't changed back.");
            return;
        }
        _s.Write(() => _s.Pm.Map(profile, dir));
        Rebuild(dir);
        ShowResult($"{dir} uses {profile} again.");
        FolderList.Focus();
        _s.ProfilesChanged();
        _ = CheckAllAsync(_generation);
    });

    // ---------- desktop shortcut ----------

    private bool _pinning;

    // The selected folder, else where Start session opens, else nothing: the shortcut dialog asks for the rest.
    private void OnShortcut(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (TargetProfile is not { } name) return;
        Result = "";
        var initial = SelectedRow?.Dir ?? _s.Pm.Get(name).StartDir;
        _ = AfterDialogAsync(AskShortcut(name, initial, null), editing: false);
    });

    // Edit: the selected folder's shortcut; with more than one (a Terminal and a VS Code one), a menu says which.
    private void OnEditShortcut(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (SelectedRow is not { } row) return;
        var mine = ShortcutCatalog.For(_shortcuts, row.Profile, row.Dir).ToList();
        if (mine.Count == 0) return;
        if (mine.Count == 1) { Edit(mine[0]); return; }
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = EditShortcutButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var entry in mine)
        {
            var item = new System.Windows.Controls.MenuItem { Header = $"{entry.Name} ({entry.Summary})" };
            item.Click += (_, _) => Guard(() => Edit(entry));
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    });

    internal void Edit(ShortcutEntry entry)
    {
        Result = "";
        _ = AfterDialogAsync(AskShortcut(entry.Spec.Profile, entry.Spec.Dir, entry), editing: true);
    }

    // What the dialog did, then (Pin to taskbar ticked) Windows' pin prompt; the list shows the shortcut either way.
    internal async Task AfterDialogAsync(ShortcutDialogResult? r, bool editing)
    {
        if (r is null) return;
        var what = editing ? $"Saved {r.Saved.Name}" : $"Made {r.Saved.Name}";
        var notes = (r.IconFellBack ? " (with the clauderoo icon: couldn't save the chosen one)" : "") + "." +
                    (r.PinnedNameKept ? " The taskbar keeps the name it was pinned with; pin it again to show the new one." : "") +
                    (r.TaskAdded ? " VS Code will ask once to allow automatic tasks; choose Allow." : "");
        Rebuild(r.Saved.Spec.Dir);
        Result = what + notes;
        if (!r.PinRequested) return;
        _pinning = true;
        UpdateButtons();
        try
        {
            Result = what + notes + " Asking Windows to pin it to the taskbar…";
            var outcome = await PinShortcut(r.Saved);
            Rebuild(r.Saved.Spec.Dir);
            Result = what + notes + " " + TaskbarPin.Describe(outcome, r.Saved.Name);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally
        {
            _pinning = false;
            UpdateButtons();
        }
    }

    private ShortcutDialogResult? DefaultAskShortcut(string profile, string? initial, ShortcutEntry? editing)
    {
        var terminals = TerminalChoice.Available(Launcher.WtAvailable());
        return ShortcutDialog.Ask(Owner(), profile, initial,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), _s.Pm.Paths,
            (owner, path) => ThemedMessage.Confirm(owner, "Replace the shortcut?", $"{Path.GetFileName(path)} is already on your desktop.",
                "_Replace", destructive: true),
            DesktopShortcut.TrayExe, () => EditorLaunch.Resolve(EditorLaunch.VsCode),
            dir => Launcher.TerminalFolderProblem(_s.Pm.Config, dir),
            VsCodeTasks.Ensure,
            (owner, message) => ThemedMessage.Show(owner, message, "clauderoo", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes,
            terminals, TerminalChoice.Preferred(_s.Pm.Config, terminals), editing);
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
        var key = Hotkey.FromConfig(_s.Pm.Config.LauncherHotkey)?.ToString();
        HotkeyText.Text = key ?? "Off";
        // A key cap only for a key; off, the note says so (A-30).
        HotkeyChip.Visibility = key != null ? Visibility.Visible : Visibility.Collapsed;
        HotkeyNote.Text = key != null ? "Open a mapped folder from anywhere." : "Off. Open the launcher from the tray instead.";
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

    // ---------- test hooks ----------

    internal bool UndoOffered => _undo != null; // the page's Undo button, or the footer's link when hosted
    /// <summary>The open pair sits under the edit pair (the card is too narrow for one row, FooterSplit).</summary>
    internal bool ActionsWrapped => OpenActions.TranslatePoint(new System.Windows.Point(0, 0), Footer).Y > 0.5;
    internal void UndoForTest() => OnUndo(UndoButton, new RoutedEventArgs());

    internal string? LastCli { get; private set; }
    internal IReadOnlyList<FolderRow> RowsForTest => _rows;
    internal void EditShortcutForTest() => OnEditShortcut(EditShortcutButton, new RoutedEventArgs());
    internal void SelectForTest(int index) => FolderList.SelectedItem = _rows[index];
    internal Task ChecksForTest() => CheckAllAsync(_generation);
}
