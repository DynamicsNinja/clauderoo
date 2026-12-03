using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Clauderoo.Tray;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfListBoxItem = System.Windows.Controls.ListBoxItem;
using WpfToggle = Wpf.Ui.Controls.ToggleSwitch;

namespace Clauderoo.Core.Tests;

/// <summary>
/// The Settings app page: the tray's old Settings submenu and the old Profiles window's app-level actions. Ported from
/// the tray-menu tests of the old full menu's Settings submenu (TrayTerminalMenuTests, TrayMenuKeepOpenTests,
/// WpfFoundationTests.TrayMenu_HasThemeSubmenu_WithCurrentChecked, HotkeyTests.Menu_Settings_HasFolderLauncherHotkey,
/// TrayShortMenuTests.SettingsMenu_*).
/// </summary>
[Collection(WpfCollection.Name)]
public class SettingsPageTests
{
    static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    static (ProfileManager, TempHome) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        return (pm, home);
    }

    /// <summary>What the page did through its hooks and dialogs.</summary>
    sealed class Rig
    {
        public readonly List<string> Ran = [];
        public readonly List<string> Errors = [];
        public readonly List<string> Recent = [];
        public readonly List<(string Text, string Caption)> Infos = [];
        public bool AutoStartOn;
        public bool UpdatesOn = true;
        public bool UpdatesAvailable = true;
        public string? Hotkey = "Ctrl+Alt+C";
        public int ProfilesChanged;
        public Exception? AutoStartFails;
        public SettingsPage Page = null!;
        public ShellServices Services = null!;

        public SettingsHooks Hooks() => new()
        {
            AutoStartOn = () => AutoStartOn,
            SetAutoStart = on =>
            {
                if (AutoStartFails is { } e) throw e;
                AutoStartOn = on;
                Ran.Add("autostart " + on);
            },
            LauncherHotkey = () => Hotkey,
            AddRecent = Recent.Add,
            UpdateChecksAvailable = () => UpdatesAvailable,
            UpdateChecksOn = () => UpdatesOn,
            SetUpdateChecks = on => { UpdatesOn = on; Ran.Add("updates " + on); },
            CheckUpdatesNow = () => Ran.Add("check now"),
            CheckThisPc = () => Ran.Add("doctor"),
            OpenProfilesFolder = () => Ran.Add("profiles folder"),
        };

        public SettingsPage Make(ProfileManager pm, WriteGate? gate = null)
        {
            Services = new ShellServices(pm)
            {
                TryRunning = _ => [], Gate = gate, Settings = Hooks(), ShowProblems = () => Ran.Add("problems"),
                // The shared hotkey seam (the Folders page's too): the dialog, then what's registered.
                ChangeLauncherHotkey = _ => { Ran.Add("hotkey"); Hotkey = "Ctrl+Alt+K"; return Task.FromResult(true); },
            };
            Services.ProfilesChanged = () => ProfilesChanged++;
            Page = new SettingsPage(Services)
            {
                ShowInfo = (t, c) => Infos.Add((t, c)),
                ShowError = Errors.Add,
                AskUpdateExisting = (_, _) => throw new InvalidOperationException("not expected"),
                PickImportFile = () => throw new InvalidOperationException("not expected"),
                PickExportFile = (_, _) => throw new InvalidOperationException("not expected"),
                ImportFromLinkDialog = _ => throw new InvalidOperationException("not expected"),
                PickRemovedCopy = _ => throw new InvalidOperationException("not expected"),
                ShowConnectClaude = () => Ran.Add("connect"),
            };
            Page.Load(null);
            return Page;
        }
    }

    static void Invoke(WpfButton b) => MainShellTests.Invoke(b);

    static void Toggle(WpfToggle t)
    {
        ((IToggleProvider)new ToggleButtonAutomationPeer(t).GetPattern(PatternInterface.Toggle)!).Toggle();
        Sta.DoEvents();
    }

    /// <summary>A plain window around the page, off screen, so it lays out and takes focus.</summary>
    static Window Host(SettingsPage page)
    {
        var w = new Window { Content = page, Width = 900, Height = 1300 };
        MainShellTests.Show(w);
        return w;
    }

    // ---------- every old item has a home ----------

    [Fact]
    public void Settings_HasEveryItemTheOldSubmenuHad() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig();
        var page = rig.Make(pm);
        var w = Host(page);
        try
        {
            // Each old item (TrayMenu.AddSettingsItems, also the old full menu's Settings submenu) and where it is now.
            (string OldItem, FrameworkElement Home)[] onThisPage =
            [
                ("Start with &Windows", page.AutoStartToggle),
                ("New &sessions open in › Windows Terminal / Console window", page.TerminalBox),
                ("New &sessions open in › Command Prompt / PowerShell 7 / Windows PowerShell", page.ShellBox),
                ("&Theme › System / Light / Dark", page.ThemeList),
                ("Folder launcher &hotkey…", page.HotkeyButton),
                ("Check for &updates automatically", page.UpdateChecksToggle),
                ("Check for updates &now…", page.CheckNowButton),
                ("&Check this PC…", page.DoctorButton),
                ("&Open profiles folder", page.ProfilesFolderButton),
                ("clauderoo <version> (the last line)", page.VersionText),
                // The old Profiles window's app-level actions (File and Tools menus).
                ("File › Import › From a &file…", page.ImportFileButton),
                ("File › Import › From a &link…", page.ImportLinkButton),
                ("File › E&xport…", page.ExportButton),
                ("File › &Restore removed profiles…", page.RemovedButton),
                ("Tools › &Connect Claude to clauderoo (MCP)…", page.ConnectButton),
                ("Tools › A&bout clauderoo", page.AboutButton),
            ];
            foreach (var (old, at) in onThisPage)
            {
                Assert.True(at.IsVisible, $"'{old}' isn't shown on the Settings page.");
                if (at is not TextBlock)
                    Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(at)), $"'{old}' has no accessible name.");
            }
            Assert.Equal("clauderoo " + AppVersion.Current, page.VersionText.Text);
            // "Troubleshoot" was the group's header; it still heads Check this PC and the profiles folder.
            Assert.Contains(MainShellTests.Visible<TextBlock>(page), t => t.Text == "Troubleshoot");

            // Not on this page: auto-switch's on/off is the Auto-switch app page's (T15), as is its threshold and order.
            Assert.Contains("auto-switch", ShellPages.AppPageKeys);
            Assert.Equal("Auto-switch", ShellPages.AppPageTitle("auto-switch"));

            // And each runs what the tray's item ran.
            Invoke(page.HotkeyButton);
            Invoke(page.CheckNowButton);
            Invoke(page.DoctorButton);
            Invoke(page.ProfilesFolderButton);
            Invoke(page.ConnectButton);
            Toggle(page.AutoStartToggle);
            Toggle(page.UpdateChecksToggle);
            Assert.Equal(["hotkey", "check now", "doctor", "profiles folder", "connect", "autostart True", "updates False"], rig.Ran);
            Invoke(page.AboutButton);
            Assert.Equal((TrayText.About(AppVersion.Current, AppVersion.Repo), "About clauderoo"), Assert.Single(rig.Infos));
            Assert.Empty(rig.Errors);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Settings_IsRegistered_AndOpensFromTheMainWindow() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        ThemeService.Apply(AppTheme.Light);
        var w = MainShellTests.NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open(page: "settings");
            Sta.DoEvents();
            var page = Assert.IsType<SettingsPage>(w.Model.Page);
            Assert.Equal("Settings", page.Title);
            Assert.True(page.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Settings_IsNeverDirty_EverythingAppliesAtOnce() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig();
        var page = rig.Make(pm);
        var raised = 0;
        page.DirtyChanged += () => raised++;
        page.TerminalBox.SelectedIndex = 1;
        Toggle(page.AutoStartToggle);
        Assert.False(page.IsDirty);
        Assert.True(page.Save());
        page.Revert();
        Assert.Equal(0, raised);
        Assert.Equal(TerminalChoice.Conhost, pm.Config.Terminal); // saved without Save
    });

    // ---------- theme ----------

    [Fact]
    public void Settings_Theme_AppliesLive_AndPersists() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        ThemeService.Apply(AppTheme.Light);
        var rig = new Rig();
        var page = rig.Make(pm);
        var w = Host(page);
        // A second, unrelated WPF window open at the same time.
        var otherBorder = new Border();
        otherBorder.SetResourceReference(Border.BackgroundProperty, "Bg");
        var other = new Window
        {
            Content = otherBorder, Width = 200, Height = 100, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, WindowStyle = WindowStyle.None,
        };
        other.Show();
        var changed = 0;
        void OnChanged() => changed++;
        ThemeService.Changed += OnChanged;
        try
        {
            Assert.Equal(["System", "Light", "Dark"], page.ThemeList.Items.Cast<WpfListBoxItem>().Select(i => (string)i.Content));
            Assert.Equal(1, page.ThemeList.SelectedIndex); // Light, as applied

            var bg = (SolidColorBrush)page.ThemeRow.Background;
            page.ThemeList.SelectedIndex = 2; // Dark
            Sta.DoEvents();
            Assert.Equal(AppTheme.Dark, ThemeService.Setting);
            Assert.True(ThemeService.IsDark);
            Assert.Equal(1, changed);
            Assert.NotEqual(bg.Color, ((SolidColorBrush)page.ThemeRow.Background).Color); // the open window recoloured
            Assert.Equal(System.Windows.Media.Color.FromRgb(0x0f, 0x11, 0x15), ((SolidColorBrush)otherBorder.Background).Color); // and the other one: dark Bg
            Assert.Equal("dark", ConfigStore.Load(home.Paths)!.Theme); // and it's saved

            page.ThemeList.SelectedIndex = 0; // System: saved as no setting
            Sta.DoEvents();
            Assert.Equal(AppTheme.System, ThemeService.Setting);
            Assert.Null(ConfigStore.Load(home.Paths)!.Theme);

            // Busy: said, nothing saved, and the choice goes back to what is applied.
            var gate = new WriteGate();
            var busy = rig.Make(pm, gate);
            using (gate.TryEnter())
            {
                busy.ThemeList.SelectedIndex = 2;
                Sta.DoEvents();
            }
            Assert.Equal(TrayText.Busy, Assert.Single(rig.Errors));
            Assert.Equal(AppTheme.System, ThemeService.Setting);
            Assert.Null(ConfigStore.Load(home.Paths)!.Theme);
            Assert.Equal(0, busy.ThemeList.SelectedIndex);
        }
        finally
        {
            ThemeService.Changed -= OnChanged;
            w.Close();
            other.Close();
            ThemeService.Apply(AppTheme.Light);
        }
    });

    // ---------- where new sessions open ----------

    [Fact]
    public void Settings_SessionsOpenIn_ShowsAndSetsTheChoice() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.SetLaunchSettings(TerminalChoice.Conhost, TerminalChoice.Pwsh);
        var rig = new Rig();
        var page = rig.Make(pm);
        Assert.Equal(["Windows Terminal", "Console window"], page.TerminalBox.Items.Cast<string>());
        Assert.Equal(["Command Prompt", "PowerShell 7", "Windows PowerShell"], page.ShellBox.Items.Cast<string>());
        Assert.Equal("Console window", page.TerminalBox.SelectedItem);
        Assert.Equal("PowerShell 7", page.ShellBox.SelectedItem);

        page.TerminalBox.SelectedIndex = 0;
        Assert.Equal(TerminalChoice.Wt, pm.Config.Terminal);
        Assert.Equal("New sessions open in Windows Terminal with PowerShell 7.", page.ResultText.Text);
        page.ShellBox.SelectedIndex = 2;
        Assert.Equal(TerminalChoice.PowerShell, pm.Config.Shell);
        Assert.Equal("New sessions open in Windows Terminal with Windows PowerShell.", page.ResultText.Text);
        // The choice shows in place (the old menu's tick moving).
        Assert.Equal("Windows Terminal", page.TerminalBox.SelectedItem);
        Assert.Equal("Windows PowerShell", page.ShellBox.SelectedItem);

        // Busy: said, nothing saved, the choice goes back.
        var gate = new WriteGate();
        var busy = rig.Make(pm, gate);
        using (gate.TryEnter()) busy.TerminalBox.SelectedIndex = 1;
        Assert.Equal(TrayText.Busy, Assert.Single(rig.Errors));
        Assert.Equal(TerminalChoice.Wt, pm.Config.Terminal);
        Assert.Equal("Windows Terminal", busy.TerminalBox.SelectedItem);
    });

    // ---------- start at sign-in, updates, hotkey ----------

    [Fact]
    public void Settings_AutoStart_ShowsAndTogglesInPlace() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig();
        var page = rig.Make(pm);
        Assert.False(page.AutoStartToggle.IsChecked);
        Toggle(page.AutoStartToggle);
        Assert.True(page.AutoStartToggle.IsChecked);
        Assert.True(rig.AutoStartOn);
        Toggle(page.AutoStartToggle);
        Assert.False(page.AutoStartToggle.IsChecked);
        Assert.False(rig.AutoStartOn);
        Assert.Equal(["autostart True", "autostart False"], rig.Ran);

        // A failure is said, and the switch shows what is set.
        // An unexpected one in the tray's plain words, its own words in Recent messages, as the tray's errors were.
        rig.AutoStartFails = new UnauthorizedAccessException("Access is denied.");
        Toggle(page.AutoStartToggle);
        Assert.Equal(TrayText.PlainError(rig.AutoStartFails).Text, Assert.Single(rig.Errors));
        Assert.True(TrayText.PlainError(rig.AutoStartFails).Unknown);
        Assert.Equal(TrayText.RecentError("Access is denied."), Assert.Single(rig.Recent));
        Assert.False(page.AutoStartToggle.IsChecked);

        rig.AutoStartFails = null;
        rig.AutoStartOn = true;
        Assert.True(rig.Make(pm).AutoStartToggle.IsChecked); // shown as it is
    });

    [Fact]
    public void Settings_Updates_OnlyInReleaseBuilds() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig { UpdatesAvailable = true, UpdatesOn = true };
        var page = rig.Make(pm);
        Assert.Equal(Visibility.Visible, page.UpdateChecksToggle.Visibility);
        Assert.Equal(Visibility.Visible, page.CheckNowRow.Visibility);
        Assert.True(page.UpdateChecksToggle.IsChecked);
        Toggle(page.UpdateChecksToggle);
        Assert.False(page.UpdateChecksToggle.IsChecked);
        Assert.False(rig.UpdatesOn);
        Invoke(page.CheckNowButton);
        Assert.Equal(["updates False", "check now"], rig.Ran);

        var dev = new Rig { UpdatesAvailable = false }.Make(pm);
        Assert.Equal(Visibility.Collapsed, dev.UpdateChecksToggle.Visibility);
        Assert.Equal(Visibility.Collapsed, dev.CheckNowRow.Visibility);
    });

    [Fact]
    public void Settings_Hotkey_ShowsTheRegisteredOne_AndChangeOpensTheDialog() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig { Hotkey = "Ctrl+Alt+C" };
        var page = rig.Make(pm);
        Assert.Equal("Ctrl+Alt+C", page.HotkeyText.Text);
        Invoke(page.HotkeyButton);
        Assert.Equal(["hotkey"], rig.Ran);
        Assert.Equal("Ctrl+Alt+K", page.HotkeyText.Text); // what's registered after the dialog

        Assert.Equal("Off", new Rig { Hotkey = null }.Make(pm).HotkeyText.Text);
    });

    [Fact]
    public void Settings_CheckThisPc_AndProfilesFolder_DefaultToTheirWindows()
    {
        // Without the tray's hooks the page still has a way to each (UiWindows.ShowDoctor, Explorer): the hooks are optional.
        var hooks = new SettingsHooks();
        Assert.Null(hooks.CheckThisPc);
        Assert.Null(hooks.OpenProfilesFolder);
        Assert.False(hooks.UpdateChecksAvailable()); // the defaults touch nothing on this PC
        Assert.False(hooks.AutoStartOn());
        Assert.Null(hooks.LauncherHotkey());
    }

    // ---------- import, export, removed copies ----------

    [Fact]
    public void Settings_ImportFromFile_AsksAboutExisting_ThenImports() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var (other, otherHome) = Make();
        using var _o = otherHome;
        other.Add("client");
        var file = Path.Combine(otherHome.Dir, "export.json");
        other.ExportToFile(file, ["client"], includeEnv: false, force: true);

        var rig = new Rig();
        var page = rig.Make(pm);
        string? asked = null;
        page.PickImportFile = () => null; // cancelled: nothing
        Invoke(page.ImportFileButton);
        Assert.Empty(rig.Infos);
        Assert.Equal(0, rig.ProfilesChanged);

        page.PickImportFile = () => file;
        page.AskUpdateExisting = (heading, text) => { asked = heading + " " + text; return false; };
        Invoke(page.ImportFileButton);
        Assert.Equal("Update profiles that already exist? Choose Skip to leave them as they are.", asked);
        Assert.Contains(pm.List(), p => p.Name == "client");
        Assert.Equal(1, rig.ProfilesChanged);
        var (text, caption) = Assert.Single(rig.Infos);
        Assert.Equal("Import profiles", caption);
        Assert.Contains("client", text);
        Assert.Contains("client", page.ExportWhichBox.Items.Cast<string>()); // the export list follows
        Assert.Empty(rig.Errors);
    });

    [Fact]
    public void Settings_ImportFromLink_ImportsThroughTheGate_AndReloadsEvenWhenCancelled() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var (other, otherHome) = Make();
        using var _o = otherHome;
        other.Add("client");
        var file = Path.Combine(otherHome.Dir, "export.json");
        other.ExportToFile(file, ["client"], includeEnv: false, force: true);
        var json = File.ReadAllText(file);

        var gate = new WriteGate();
        var rig = new Rig();
        var page = rig.Make(pm, gate);
        page.ImportFromLinkDialog = _ => null; // cancelled
        Invoke(page.ImportLinkButton);
        Assert.Equal(1, rig.ProfilesChanged); // a half-done import may have changed the config
        Assert.Empty(rig.Infos);

        // The dialog's import goes through the write gate: busy says so.
        page.ImportFromLinkDialog = import =>
        {
            using (gate.TryEnter()) Assert.Throws<ClauderooException>(() => import(json, false));
            return import(json, false);
        };
        Invoke(page.ImportLinkButton);
        Assert.Contains(pm.List(), p => p.Name == "client");
        Assert.Equal(2, rig.ProfilesChanged);
        Assert.Equal("Import profiles", Assert.Single(rig.Infos).Caption);
    });

    [Fact]
    public void Settings_Export_AllOrOne_WithOrWithoutEnvironment() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig();
        var page = rig.Make(pm);
        Assert.Equal([SettingsPage.AllProfiles, "work"], page.ExportWhichBox.Items.Cast<string>()); // never home
        Assert.Equal(SettingsPage.AllProfiles, page.ExportWhichBox.SelectedItem);
        Assert.Equal(SettingsPage.ExportEnvWarning, page.ExportEnvNote.Text);

        (string Title, string Name)? asked = null;
        page.PickExportFile = (t, n) => { asked = (t, n); return null; };
        Invoke(page.ExportButton);
        Assert.Equal(("Export profiles", "clauderoo-profiles.json"), asked);
        Assert.Equal("", page.ResultText.Text); // cancelled

        var all = Path.Combine(home.Dir, "all.json");
        page.PickExportFile = (_, _) => all;
        Invoke(page.ExportButton);
        Assert.True(File.Exists(all));
        Assert.Equal($"Exported to {all}.", page.ResultText.Text);

        var one = Path.Combine(home.Dir, "one.json");
        page.ExportWhichBox.SelectedItem = "work";
        page.ExportEnvBox.IsChecked = true;
        page.PickExportFile = (t, n) => { asked = (t, n); return one; };
        Invoke(page.ExportButton);
        Assert.Equal(("Export work", "clauderoo-work.json"), asked);
        Assert.Contains("\"work\"", File.ReadAllText(one));
        Assert.Equal($"Exported to {one}. {SettingsPage.ExportEnvWarning}", page.ResultText.Text);
        Assert.Empty(rig.Errors);
    });

    [Fact]
    public void Settings_RestoreRemoved_RestoresThePickedCopy() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.Remove("work");
        var rig = new Rig();
        var page = rig.Make(pm);
        page.PickRemovedCopy = _ => null; // closed without restoring
        Invoke(page.RemovedButton);
        Assert.Equal(0, rig.ProfilesChanged);

        Func<IReadOnlyList<RemovedCopy>, Task<PurgeResult>>? purge = null;
        page.PickRemovedCopy = p => { purge = p; return pm.ListRemoved().Single(c => c.Name == "work"); };
        var copy = pm.ListRemoved().Single(c => c.Name == "work");
        Invoke(page.RemovedButton);
        Assert.NotNull(purge);
        Assert.Contains(pm.List(), p => p.Name == "work");
        Assert.Equal(1, rig.ProfilesChanged);
        Assert.StartsWith($"Restored work (removed {RemovedText.When(copy)}).", page.ResultText.Text);
        Assert.Empty(rig.Errors);
    });

    // ---------- keys ----------

    [Fact]
    public void Settings_AccessKeys_AreUnique_AndClearOfTheWindows() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var page = new Rig().Make(pm);
        var w = Host(page);
        try
        {
            var keys = MainShellTests.Visible<AccessText>(page).Select(a => char.ToUpperInvariant(a.AccessKey)).ToList();
            Assert.Equal(16, keys.Count);
            Assert.Equal(keys.Count, keys.Distinct().Count());
            // The main window's own: New profile (always), and Start, Refresh, Default and Save on a profile.
            foreach (var taken in "NTFDS") Assert.DoesNotContain(taken, keys);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Settings_TabOrder_FollowsTheRows() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var page = new Rig().Make(pm);
        var w = Host(page);
        try
        {
            var first = (IInputElement)page.ThemeList.ItemContainerGenerator.ContainerFromIndex(page.ThemeList.SelectedIndex);
            // The off-screen window must be the active one, or another test's window keeps the keyboard focus (the
            // flake in a full run); the walk follows the window's own focused element, not the global keyboard focus.
            for (var tries = 0; tries < 20 && !w.IsActive; tries++)
            {
                w.Activate();
                Sta.DoEvents();
            }
            Assert.True(w.IsActive);
            MainShellTests.FocusIn(w, first);
            var order = new List<string> { "ThemeList" };
            for (var i = 0; i < 16; i++)
            {
                var focused = (UIElement)FocusManager.GetFocusedElement(w)!;
                focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                Sta.DoEvents();
                order.Add(NameOf((DependencyObject)FocusManager.GetFocusedElement(w)!));
            }
            Assert.Equal(["ThemeList", "HotkeyButton", "AutoStartToggle", "TerminalBox", "ShellBox", "UpdateChecksToggle",
                "CheckNowButton", "ImportFileButton", "ImportLinkButton", "ExportEnvBox", "ExportWhichBox", "ExportButton",
                "RemovedButton", "ConnectButton", "DoctorButton", "ProfilesFolderButton", "AboutButton"], order);
        }
        finally { w.Close(); }
    });

    /// <summary>The nearest named element (a ComboBox's or ListBox's part is named by its control).</summary>
    static string NameOf(DependencyObject d)
    {
        for (var e = d; e != null; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
            if (e is FrameworkElement { Name.Length: > 0 } fe) return fe.Name;
        return d.GetType().Name;
    }

    // ---------- looks ----------

    [Fact]
    public void Settings_BothThemes_Render() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        try
        {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                ThemeService.Apply(theme);
                var page = new Rig().Make(pm);
                var w = Host(page);
                try
                {
                    Assert.True(page.ActualHeight > 0);
                    Assert.Equal(theme == AppTheme.Dark ? 2 : 1, page.ThemeList.SelectedIndex);
                    // Light: the row is its own card; Dark: its group is one block (B-35), the row has no fill.
                    var face = theme == AppTheme.Dark ? (Border)((FrameworkElement)page.ThemeRow.Parent).Parent : page.ThemeRow;
                    var bg = ((SolidColorBrush)face.Background).Color;
                    Assert.Equal(((SolidColorBrush)System.Windows.Application.Current.Resources["Surf"]).Color, bg);
                }
                finally { w.Close(); }
            }
        }
        finally { ThemeService.Apply(AppTheme.Light); }
    });

    // ---------- fix round 1 ----------

    [Fact]
    public void ShowMain_AndTheOtherPages_ShareOneMainWindow() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var closed = 0;
        var services = new ShellServices(pm) { TryRunning = _ => [] };
        UiWindows.Init(services, closed: () => closed++);
        Assert.Same(services, ShellPages.Services); // one place sets both
        try
        {
            var ready = 0;
            bool Ready() { ready++; return true; }
            UiWindows.ShowMain(null, "settings", Ready);
            Sta.DoEvents();
            var w = Assert.IsType<MainWindow>(UiWindows.Main);
            Assert.IsType<SettingsPage>(w.Model.Page);
            UiWindows.ShowMain(null, "auto-switch", Ready);
            Sta.DoEvents();
            Assert.Same(w, UiWindows.Main);
            Assert.Equal("auto-switch", w.Model.PageKey);
            UiWindows.ShowConversations(Ready);
            Sta.DoEvents();
            Assert.Same(w, UiWindows.Main);
            Assert.Equal("conversations", w.Model.PageKey);
            UiWindows.ShowProfiles(null, Ready);
            Sta.DoEvents();
            Assert.Same(w, UiWindows.Main);
            Assert.Equal("personal", w.Model.SelectedProfile); // the default, as no profile was shown
            UiWindows.ShowMain(null, "settings", Ready);
            Sta.DoEvents();
            Assert.Same(w, UiWindows.Main);
            Assert.Equal("settings", w.Model.PageKey);
            Assert.Equal(1, ready); // while open, no config check
            // Closed: forgotten, so the next one is new; the tray hears of it.
            w.Close();
            Assert.Null(UiWindows.Main);
            Assert.Equal(1, closed);
        }
        finally
        {
            UiWindows.Main?.Close();
            UiWindows.Main = null;
        }
    });

    [Fact]
    public void ShowMain_ConfigNotReady_OpensNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        UiWindows.ShowMain(null, "settings", () => false);
        Assert.Null(UiWindows.Main);
    });

    [Fact]
    public void Settings_Result_IsTheFootersLine_AfterAnActionAtTheBottom() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        ThemeService.Apply(AppTheme.Light);
        var w = MainShellTests.NewWindow(pm); // the default window size
        try
        {
            MainShellTests.Show(w);
            w.Open(page: "settings");
            Sta.DoEvents();
            var page = Assert.IsType<SettingsPage>(w.Model.Page);
            var file = Path.Combine(home.Dir, "all.json");
            page.PickExportFile = (_, _) => file;
            page.ShowError = e => throw new Xunit.Sdk.XunitException(e);
            var scroller = FindAncestor<ScrollViewer>(page);
            Invoke(page.ExportButton);
            Sta.DoEvents();
            Assert.StartsWith("Exported to ", page.ResultText.Text);
            // B-21: in the window the result is the footer's line, always in view; the page doesn't jump to it.
            Assert.StartsWith("Exported to ", w.Model.Status);
            Assert.True(w.StatusText.IsVisible);
            Assert.False(page.ResultText.IsVisible);
            Assert.Equal(0, scroller.VerticalOffset);
        }
        finally { w.Close(); }
    });

    static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
    {
        for (var e = VisualTreeHelper.GetParent(d); e != null; e = VisualTreeHelper.GetParent(e))
            if (e is T t) return t;
        throw new InvalidOperationException($"No {typeof(T).Name} above.");
    }

    static bool InView(FrameworkElement e, ScrollViewer s)
    {
        s.UpdateLayout();
        var top = e.TranslatePoint(new System.Windows.Point(0, 0), s).Y;
        return top >= 0 && top + e.ActualHeight <= s.ViewportHeight + 0.5;
    }

    [Fact]
    public void Settings_FollowsTheTraysConfigChanges_WhileShown() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig();
        var page = rig.Make(pm);
        var w = Host(page);
        try
        {
            Assert.Equal("Windows Terminal", page.TerminalBox.SelectedItem);
            pm.SetLaunchSettings(TerminalChoice.Conhost, null); // the tray (or a hand edit) changed it
            rig.Services.RaiseConfigChanged();
            Sta.DoEvents();
            Assert.Equal("Console window", page.TerminalBox.SelectedItem);
            Assert.Equal("", page.ResultText.Text); // shown, not acted on: nothing saved, nothing said
            // From another thread too.
            pm.SetLaunchSettings(TerminalChoice.Wt, null);
            Task.Run(rig.Services.RaiseConfigChanged).Wait();
            Sta.DoEvents();
            Assert.Equal("Windows Terminal", page.TerminalBox.SelectedItem);
        }
        finally { w.Close(); }
        // Unloaded: no longer listening.
        Sta.DoEvents();
        pm.SetLaunchSettings(TerminalChoice.Conhost, null);
        rig.Services.RaiseConfigChanged();
        Sta.DoEvents();
        Assert.Equal("Windows Terminal", page.TerminalBox.SelectedItem);
    });

    [Fact]
    public void Settings_RestoreRemoved_InTheWindow_SelectsTheRestoredProfile() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.Remove("work");
        ThemeService.Apply(AppTheme.Light);
        var w = MainShellTests.NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open(page: "settings");
            Sta.DoEvents();
            var page = Assert.IsType<SettingsPage>(w.Model.Page);
            var copy = pm.ListRemoved().Single(c => c.Name == "work");
            page.PickRemovedCopy = _ => copy;
            page.ShowError = e => throw new Xunit.Sdk.XunitException(e);
            Invoke(page.RemovedButton);
            Sta.DoEvents();
            Assert.Equal("work", w.Model.SelectedProfile);
            Assert.StartsWith($"Restored work (removed {RemovedText.When(copy)}).", w.Model.Status);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Settings_ShowsTheVersionOnce_InTheAboutRow_UnderAGeneralHeading() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var page = new Rig().Make(pm);
        var panel = (StackPanel)page.Content;
        // B-33: the first group has a heading; the version shows once, in the About row.
        Assert.Equal("General", Assert.IsType<TextBlock>(panel.Children[0]).Text);
        Assert.Null(page.FindName("HeaderVersionText"));
        Assert.Equal("clauderoo " + AppVersion.Current, page.VersionText.Text);
        Assert.True(page.AboutButton.Visibility == Visibility.Visible);
    });

    // ---------- fix round 2: the tray's hotkey seam ----------

    /// <summary>The tray's ChangeLauncherHotkey, as TrayContext wires it: the controller's ChooseAsync with the given dialog.</summary>
    static Func<IntPtr, Task<bool>> TraySeam(ProfileManager pm, LauncherHotkeyController c, Func<string?, IntPtr, string?> ask) =>
        owner => c.ChooseAsync(Hotkey.FromConfig(pm.Config.LauncherHotkey), owner,
            stored => { pm.SetLauncherHotkey(stored); return Task.CompletedTask; }, ask);

    [Fact]
    public void TrayHotkeySeam_Cancel_FoldersPageSaysNothing_ChangeSaysTheNewOne() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        using var listener = new HotkeyListener((_, _, _, _) => true, (_, _) => true);
        var c = new LauncherHotkeyController(listener, _ => { }, _ => { }, _ => null);
        c.Apply(Hotkey.FromConfig(null));
        string? answer = null; // cancelled
        var services = new ShellServices(pm) { TryRunning = _ => [], ChangeLauncherHotkey = TraySeam(pm, c, (_, _) => answer) };
        var errors = new List<string>();
        var page = new FoldersPage(services, appPage: true) { ShowError = errors.Add };
        page.Load(null);
        var before = page.HotkeyText.Text;

        Assert.False(services.ChangeLauncherHotkey(IntPtr.Zero).Result);
        page.ChangeHotkeyAsync().GetAwaiter().GetResult();
        Assert.Equal("", page.ResultText.Text); // no "now X" after a cancel
        Assert.Equal(before, page.HotkeyText.Text);
        Assert.Null(pm.Config.LauncherHotkey);

        answer = "Ctrl+Alt+K";
        page.ChangeHotkeyAsync().GetAwaiter().GetResult();
        Assert.Equal("The launcher hotkey is now Ctrl+Alt+K.", page.ResultText.Text);
        Assert.Equal("Ctrl+Alt+K", pm.Config.LauncherHotkey);
        Assert.Empty(errors);
    });

    [Fact]
    public void TrayHotkeySeam_SettingsPage_PassesItsWindowAsOwner() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        using var listener = new HotkeyListener((_, _, _, _) => true, (_, _) => true);
        var c = new LauncherHotkeyController(listener, _ => { }, _ => { }, _ => null);
        var owners = new List<IntPtr>();
        var rig = new Rig();
        rig.Make(pm);
        var services = new ShellServices(pm)
        {
            TryRunning = _ => [], Settings = rig.Hooks(),
            ChangeLauncherHotkey = TraySeam(pm, c, (_, owner) => { owners.Add(owner); return null; }),
        };
        var page = new SettingsPage(services) { ShowError = rig.Errors.Add };
        page.Load(null);
        var w = Host(page);
        try
        {
            Invoke(page.HotkeyButton);
            Sta.DoEvents();
            var handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            Assert.NotEqual(IntPtr.Zero, handle);
            Assert.Equal([handle], owners); // the dialog is modal to, and centred on, the page's window
            Assert.Empty(rig.Errors);
        }
        finally { w.Close(); }
    });
}
