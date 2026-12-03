using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>
/// The tray's part of the Settings page: what only the running tray holds (its update state, the registered launcher
/// hotkey) and the tray's own handlers for the old Settings submenu's items. TrayContext supplies them; the defaults
/// change nothing on this PC, so a page made in a test never touches the Run key, the update state or the hotkey.
/// </summary>
internal sealed class SettingsHooks
{
    /// <summary>Start at sign-in is on (<see cref="AutoStart.IsOn"/>).</summary>
    public Func<bool> AutoStartOn { get; init; } = () => false;

    /// <summary>Turns start at sign-in on or off (the tray's Start with Windows: <see cref="AutoStart.Set"/>).</summary>
    public Action<bool> SetAutoStart { get; init; } = _ => { };

    /// <summary>The launcher hotkey pressing works now (the registered one, not just the setting); null when off.</summary>
    public Func<string?> LauncherHotkey { get; init; } = () => null;

    /// <summary>Adds a line to the tray's Recent messages (an unexpected failure's own words), as the tray's errors do.</summary>
    public Action<string> AddRecent { get; init; } = _ => { };

    /// <summary>This build can update itself (made from a GitHub release); else the update rows are hidden, as the items were.</summary>
    public Func<bool> UpdateChecksAvailable { get; init; } = () => false;

    /// <summary>Checks for updates run automatically.</summary>
    public Func<bool> UpdateChecksOn { get; init; } = () => true;

    /// <summary>The tray's Check for updates automatically.</summary>
    public Action<bool> SetUpdateChecks { get; init; } = _ => { };

    /// <summary>The tray's Check for updates now… (the update window, which asks before it installs).</summary>
    public Action CheckUpdatesNow { get; init; } = () => { };

    /// <summary>Check this PC…; null: <see cref="UiWindows.ShowDoctor"/> with the page's profile manager.</summary>
    public Action? CheckThisPc { get; init; }

    /// <summary>Open profiles folder; null: Explorer on the profile manager's profiles folder.</summary>
    public Action? OpenProfilesFolder { get; init; }
}

/// <summary>
/// The Settings app page: the tray's old Settings submenu (theme, launcher hotkey, start at sign-in, where new sessions
/// open, update checks, Check this PC, the profiles folder, the version) and the old Profiles window's app-level
/// actions (Import from a file or a link, Export, Restore removed profiles, Connect Claude to clauderoo, About). Every
/// setting applies at once, as the tray's items did, so the page is never dirty.
/// </summary>
internal partial class SettingsPage : System.Windows.Controls.UserControl, IShellPage
{
    /// <summary>The old export options' warning, word for word.</summary>
    internal const string ExportEnvWarning =
        "Environment variables are saved as plain text in the file. Check it before sharing it.";

    /// <summary>The export choice for every profile but home.</summary>
    internal const string AllProfiles = "All profiles (except home)";

    internal static readonly IReadOnlyList<(string Value, string Name)> TerminalChoices =
        [(TerminalChoice.Wt, "Windows Terminal"), (TerminalChoice.Conhost, "Console window")];

    internal static readonly IReadOnlyList<(string Value, string Name)> ShellChoices =
        [.. TerminalChoice.Shells.Select(s => (s, TerminalChoice.ShellName(s)))];

    internal static readonly IReadOnlyList<AppTheme> Themes = [AppTheme.System, AppTheme.Light, AppTheme.Dark];

    private readonly ShellServices _s;
    private readonly SettingsHooks _h;
    private bool _filling; // the controls are being set from what's saved: their events aren't the user's
    private Action? _resultLink;

    public SettingsPage(ShellServices services)
    {
        _s = services;
        _h = services.Settings;
        InitializeComponent();
        foreach (var (_, name) in TerminalChoices) TerminalBox.Items.Add(name);
        foreach (var (_, name) in ShellChoices) ShellBox.Items.Add(name);
        ExportEnvNote.Text = ExportEnvWarning;
        UseRealDialogs();
        // The tray changed the config on its own (a hand edit, the auto-switch toggle): show it. Only while shown, so
        // a page the shell has let go of isn't kept alive by the services.
        Loaded += (_, _) => { _s.ConfigChanged -= OnConfigChanged; _s.ConfigChanged += OnConfigChanged; };
        Unloaded += (_, _) => _s.ConfigChanged -= OnConfigChanged;
    }

    // ---------- seams: the dialogs, which tests replace ----------

    /// <summary>An information message (text, caption).</summary>
    internal Action<string, string> ShowInfo { get; set; } = null!;

    /// <summary>A failure.</summary>
    internal Action<string> ShowError { get; set; } = null!;

    /// <summary>Import's question (heading, text): update the profiles that already exist? True to update them.</summary>
    internal Func<string, string, bool> AskUpdateExisting { get; set; } = null!;

    /// <summary>The file to import; null when cancelled.</summary>
    internal Func<string?> PickImportFile { get; set; } = null!;

    /// <summary>Where to export (title, file name); null when cancelled. The dialog confirms an overwrite.</summary>
    internal Func<string, string, string?> PickExportFile { get; set; } = null!;

    /// <summary>Import from a link: the dialog (it imports through the given write); null when it imported nothing.</summary>
    internal Func<Func<string, bool, ImportResult>, ImportResult?> ImportFromLinkDialog { get; set; } = null!;

    /// <summary>Restore removed profiles: the dialog (it purges through the given write); the copy to restore, or null.</summary>
    internal Func<Func<IReadOnlyList<RemovedCopy>, Task<PurgeResult>>, RemovedCopy?> PickRemovedCopy { get; set; } = null!;

    /// <summary>
    /// A restored profile (name, report, message): selected in the main window, which says what happened, as the old
    /// window did (Reload on the name). Outside the window the page's own result line says it.
    /// </summary>
    internal Action<string, SyncReport, string> ShowRestored { get; set; } = null!;

    /// <summary>Connect Claude to clauderoo: the MCP command's dialog.</summary>
    internal Action ShowConnectClaude { get; set; } = null!;

    // The defaults: themed message boxes and the existing dialogs, owned by the main window when the page is in one.
    private void UseRealDialogs()
    {
        ShowInfo = (text, caption) => ThemedMessage.Show(OwnerWindow(), text, caption, MessageBoxButton.OK, MessageBoxImage.Information);
        ShowError = text => ThemedMessage.Show(OwnerWindow(), text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);
        // Overwriting profiles: Update is the verb, Skip (Cancel's place, and Enter) keeps them; either way the import runs.
        AskUpdateExisting = (heading, text) => ThemedMessage.Confirm(OwnerWindow(), heading, text, "_Update them", destructive: true,
                                                                       cancel: "_Skip them");
        PickImportFile = () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import profiles", Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*", CheckFileExists = true,
            };
            return dlg.ShowDialog(Window.GetWindow(this)) == true ? dlg.FileName : null;
        };
        PickExportFile = (title, fileName) =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = title, FileName = fileName, DefaultExt = "json",
                Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*", OverwritePrompt = true,
            };
            return dlg.ShowDialog(Window.GetWindow(this)) == true ? dlg.FileName : null;
        };
        ImportFromLinkDialog = import =>
        {
            var dialog = new ImportLinkWindow(
                (uri, header, ct) => ImportSource.FetchAsync(uri, header, ct: ct),
                (json, force) => _s.Pm.PreviewImport(json, force),
                import);
            return dialog.ShowAsDialog(OwnerHandle()) == true ? dialog.Result : null;
        };
        PickRemovedCopy = purge => RemovedProfilesDialog.Pick(new Owner(OwnerHandle()), () => _s.Pm.ListRemoved(), purge);
        ShowConnectClaude = () => UseFromClaudeDialog.ShowFor(new Owner(OwnerHandle()));
        ShowRestored = (name, report, message) =>
        {
            if (Window.GetWindow(this) is MainWindow w && w.Model.SelectProfile(name)) w.Model.ShowResult(report, message);
            else ShowResult(report, message);
        };
    }

    private object? OwnerWindow() => Window.GetWindow(this) is { IsVisible: true } w ? w : null;

    private IntPtr OwnerHandle() => Window.GetWindow(this) is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero;

    private sealed class Owner(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    // ---------- IShellPage ----------

    public string Title => "Settings";
    public bool IsDirty => false;
    public bool Save() => true;
    public void Revert() { }

    // Everything applies at once (see the class comment), so it's never raised.
    public event Action? DirtyChanged { add { } remove { } }

    public void Load(string? profile)
    {
        ClearResult();
        VersionText.Text = TrayText.VersionLine(AppVersion.Current);
        Fill();
    }

    /// <summary>The tray's config changed: on the UI thread, the controls show it (the page is never dirty).</summary>
    private void OnConfigChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnConfigChanged);
            return;
        }
        Fill();
    }

    /// <summary>Sets every control from what's saved now, without acting on it.</summary>
    private void Fill()
    {
        _filling = true;
        try
        {
            ThemeList.SelectedIndex = IndexOf(Themes, ThemeService.Setting);
            HotkeyText.Text = _h.LauncherHotkey() is { Length: > 0 } key ? key : "Off";
            AutoStartToggle.IsChecked = Safe(_h.AutoStartOn);
            var available = _h.UpdateChecksAvailable();
            UpdateChecksToggle.Visibility = CheckNowRow.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            UpdateChecksToggle.IsChecked = _h.UpdateChecksOn();

            ClauderooConfig? cfg = null;
            try { cfg = _s.Pm.Config; }
            catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { }
            TerminalBox.SelectedIndex = IndexOf(TerminalChoices.Select(c => c.Value).ToList(),
                cfg is null ? TerminalChoice.Wt : TerminalChoice.TerminalOf(cfg));
            ShellBox.SelectedIndex = IndexOf(ShellChoices.Select(c => c.Value).ToList(),
                cfg is null ? TerminalChoice.Cmd : TerminalChoice.ShellOf(cfg));
            FillExportChoices();
        }
        finally { _filling = false; }
    }

    private void FillExportChoices()
    {
        var keep = ExportWhichBox.SelectedItem as string;
        ExportWhichBox.Items.Clear();
        ExportWhichBox.Items.Add(AllProfiles);
        try
        {
            foreach (var p in _s.Pm.List().Where(p => !p.IsHome)) ExportWhichBox.Items.Add(p.Name);
        }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { }
        ExportWhichBox.SelectedItem = keep != null && ExportWhichBox.Items.Contains(keep) ? keep : AllProfiles;
    }

    private static int IndexOf<T>(IReadOnlyList<T> list, T value)
    {
        for (var i = 0; i < list.Count; i++) if (EqualityComparer<T>.Default.Equals(list[i], value)) return i;
        return 0;
    }

    private static bool Safe(Func<bool> read)
    {
        try { return read(); }
        catch (Exception) { return false; }
    }

    // ---------- the settings: each applies at once ----------

    /// <summary>Theme: saved (inside the write gate), then applied to every open window, as the tray's Theme menu did.</summary>
    private void OnThemePicked(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ThemeList.SelectedIndex < 0) return;
        var theme = Themes[ThemeList.SelectedIndex];
        if (theme == ThemeService.Setting) return; // already chosen: nothing to do
        Guard(() =>
        {
            ClearResult();
            _s.Write(() => _s.Pm.SetTheme(ThemeService.ToConfig(theme)));
            ThemeService.Apply(theme);
        }, Fill);
    }

    private void OnChangeHotkey(object sender, RoutedEventArgs e) => _ = ChangeHotkeyAsync();

    private async Task ChangeHotkeyAsync()
    {
        try
        {
            ClearResult();
            await _s.ChangeLauncherHotkey(OwnerHandle()); // the shared seam (the Folders page uses it too)
        }
        catch (Exception ex) { ShowFailure(ex); }
        Fill(); // what's registered now
    }

    private void OnAutoStartToggled(object sender, RoutedEventArgs e)
    {
        // The row's template has its own switch, bound to the row: its Checked bubbles up here too.
        if (_filling || !ReferenceEquals(e.OriginalSource, sender)) return;
        var on = AutoStartToggle.IsChecked == true;
        Guard(() =>
        {
            ClearResult();
            _h.SetAutoStart(on);
        }, Fill);
    }

    private void OnTerminalPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || TerminalBox.SelectedIndex < 0) return;
        SetLaunch(TerminalChoices[TerminalBox.SelectedIndex].Value, null);
    }

    private void OnShellPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ShellBox.SelectedIndex < 0) return;
        SetLaunch(null, ShellChoices[ShellBox.SelectedIndex].Value);
    }

    /// <summary>Where new sessions open: the same config call and the same words as the tray's New sessions open in.</summary>
    private void SetLaunch(string? terminal, string? shell) => Guard(() =>
    {
        ClearResult();
        _s.Write(() => _s.Pm.SetLaunchSettings(terminal, shell));
        var cfg = _s.Pm.Config;
        ShowResult($"New sessions open in {TerminalChoice.TerminalName(TerminalChoice.TerminalOf(cfg))} with "
                   + $"{TerminalChoice.ShellName(TerminalChoice.ShellOf(cfg))}.");
    }, Fill);

    private void OnUpdateChecksToggled(object sender, RoutedEventArgs e)
    {
        // The row's template has its own switch, bound to the row: its Checked bubbles up here too.
        if (_filling || !ReferenceEquals(e.OriginalSource, sender)) return;
        var on = UpdateChecksToggle.IsChecked == true;
        Guard(() =>
        {
            ClearResult();
            _h.SetUpdateChecks(on);
        }, Fill);
    }

    private void OnCheckNow(object sender, RoutedEventArgs e) => Guard(() => { ClearResult(); _h.CheckUpdatesNow(); });

    // ---------- troubleshoot ----------

    private void OnCheckThisPc(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ClearResult();
        if (_h.CheckThisPc is { } run) run();
        else UiWindows.ShowDoctor(_s.Pm.Paths, _s.Pm.Env);
    });

    private void OnOpenProfilesFolder(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ClearResult();
        if (_h.OpenProfilesFolder is { } run)
        {
            run();
            return;
        }
        var dir = _s.Pm.Paths.ProfilesDir;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true })?.Dispose();
    });

    private void OnAbout(object sender, RoutedEventArgs e) =>
        ShowInfo(TrayText.About(AppVersion.Current, AppVersion.Repo), "About clauderoo");

    // ---------- profiles: import, export, removed copies, MCP ----------

    /// <summary>Import from a file: the old File › Import › From a file…, through the write gate.</summary>
    private void OnImportFile(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ClearResult();
        if (PickImportFile() is not { } file) return;
        var force = AskUpdateExisting("Update profiles that already exist?", "Choose Skip to leave them as they are.");
        var result = _s.Write(() => _s.Pm.ImportFile(file, force)); // changes the config: inside the write gate
        ShowImported(result);
    });

    /// <summary>Import from a link: the dialog downloads and previews; its import runs inside the write gate like the file one.</summary>
    private void OnImportLink(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ClearResult();
        var result = ImportFromLinkDialog((json, force) => _s.Write(() => _s.Pm.Import(json, force)));
        if (result == null)
        {
            Changed(); // a write that failed half-way may still have changed the config
            return;
        }
        ShowImported(result);
    });

    private void ShowImported(ImportResult result)
    {
        Changed();
        ShowInfo(TrayText.ImportSummary(result), "Import profiles");
    }

    /// <summary>Export every profile but home, or only the one picked; the save dialog confirms an overwrite.</summary>
    private void OnExport(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ClearResult();
        var only = ExportWhichBox.SelectedItem is string s && s != AllProfiles ? s : null;
        var includeEnv = ExportEnvBox.IsChecked == true;
        if (PickExportFile(only == null ? "Export profiles" : $"Export {only}",
                only == null ? "clauderoo-profiles.json" : $"clauderoo-{only}.json") is not { } file) return;
        // Gated too, so the export reads a config no tray write is halfway through.
        _s.Write(() => _s.Pm.ExportToFile(file, only == null ? null : [only], includeEnv, force: true));
        ShowResult($"Exported to {file}." + (includeEnv ? " " + ExportEnvWarning : ""));
    });

    /// <summary>The removed copies: restore one, or delete some permanently (in the dialog).</summary>
    private void OnRestoreRemoved(object sender, RoutedEventArgs e) => Guard(() =>
    {
        ClearResult();
        var copy = PickRemovedCopy(sel => _s.RunWriteAsync(() => _s.Pm.Purge(sel)));
        if (copy == null) return;
        var report = _s.Write(() => _s.Pm.Restore(copy.Name, copy.Id));
        Changed();
        ShowRestored(copy.Name, report, $"Restored {copy.Name} (removed {RemovedText.When(copy)}).");
    });

    /// <summary>Only shows and copies the command; never runs it or writes ~/.claude.json, so it needs no write gate.</summary>
    private void OnConnectClaude(object sender, RoutedEventArgs e) => Guard(() => { ClearResult(); ShowConnectClaude(); });

    /// <summary>Profiles were added or changed here: the sidebar follows, and so does the export list.</summary>
    private void Changed()
    {
        _s.ProfilesChanged();
        _filling = true;
        try { FillExportChoices(); }
        finally { _filling = false; }
    }

    // ---------- the result line ----------

    private void ShowResult(SyncReport report, string message)
    {
        var titles = TrayText.ProblemTitles(report.Problems);
        var text = string.Join(Environment.NewLine, [message, .. report.Notices, .. titles]);
        ShowResult(text, problems: titles.Count > 0, link: titles.Count > 0 ? _s.ShowProblems : null);
    }

    private void ShowResult(string text, bool problems = false, Action? link = null)
    {
        ResultText.Text = text;
        ResultText.SetResourceReference(TextBlock.ForegroundProperty, problems ? "Bad" : "Tx");
        _resultLink = link;
        ResultLink.Visibility = link != null ? Visibility.Visible : Visibility.Collapsed;
        // Hosted, the result is the shell footer's, always in view (B-21): the page no longer scrolls to it.
        if (PageResult.Show(_s, this, ResultBlock, text, problems, link)) return;
        if (text.Length > 0) ResultText.BringIntoView(); // on its own, the page scrolls: the result stays in view
    }

    private void ClearResult() => ShowResult("");

    private void OnResultLink(object sender, RoutedEventArgs e) => Guard(() => _resultLink?.Invoke());

    /// <summary>Runs <paramref name="action"/>; a failure is shown, then <paramref name="after"/> puts the controls back.</summary>
    private void Guard(Action action, Action? after = null)
    {
        try { action(); }
        catch (Exception e)
        {
            ShowFailure(e);
            after?.Invoke();
        }
    }

    /// <summary>A failure in plain words, as the tray says it; an unexpected one also goes to Recent messages.</summary>
    private void ShowFailure(Exception e)
    {
        var (text, unknown) = TrayText.PlainError(e);
        if (unknown)
        {
            AppLog.Warn($"Settings: {e.GetType().Name}: {e.Message}");
            _h.AddRecent(TrayText.RecentError(e.Message));
        }
        ShowError(text);
    }

}
