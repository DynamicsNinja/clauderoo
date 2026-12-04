using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Tray;
using WpfButton = System.Windows.Controls.Button;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace Clauderoo.Core.Tests;

// The Folders tab and the "Folders & launcher" app page. Replace the old Profiles window's Folders tab (add, remove,
// the already-mapped rules and messages, the desktop shortcut) and add the launcher's actions on them.
[Collection(WpfCollection.Name)]
public class FoldersPageTests
{
    static readonly DateTime Now = new(2026, 11, 19, 10, 0, 0);
    const string App = @"C:\src\app", Api = @"C:\src\api", Lib = @"C:\src\lib", Gone = @"C:\src\gone";

    static (ProfileManager, TempHome) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.Add("ci");
        pm.SetDefault("personal");
        pm.Map("work", App);
        pm.Map("work", Api);
        pm.Map("ci", Lib);
        pm.Map("personal", Gone);
        return (pm, home);
    }

    sealed class Rig
    {
        public readonly FoldersPage Page;
        public readonly List<string> Errors = [], Asked = [];
        public readonly List<IReadOnlyList<string>> Cli = [];
        public int Changed;
        public bool Answer = true;
        public string? Picked;
        public (int, string) CliResult = (0, "");
        public Func<IntPtr, Task<bool>> HotkeyHook = _ => Task.FromResult(false);
        public int HotkeyAsks;

        public Rig(ProfileManager pm, bool app, string? profile)
        {
            var services = new ShellServices(pm)
            {
                TryRunning = _ => [],
                Now = () => new DateTimeOffset(Now),
                DirExists = d => !string.Equals(d, Gone, StringComparison.OrdinalIgnoreCase),
                RunCli = args => { Cli.Add(args); return CliResult; },
                ChangeLauncherHotkey = o => { HotkeyAsks++; return HotkeyHook(o); },
            };
            services.ProfilesChanged = () => Changed++;
            Page = new FoldersPage(services, app)
            {
                ShowError = Errors.Add,
                PickFolder = title => { Asked.Add(title); return Picked; },
                Confirm = (heading, text) => { Asked.Add(heading + Environment.NewLine + Environment.NewLine + text); return Answer; },
            };
            Page.Load(app ? null : profile);
        }
    }

    static void Click(WpfButton b)
    {
        Assert.True(b.IsEnabled, b.Content + " is disabled");
        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Sta.DoEvents();
    }

    // ---------- the tab ----------

    [Fact]
    public void Folders_Tab_ListsThisProfilesFolders_InOrder_WithTheHint() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");

        Assert.Equal("Folders", r.Page.Title);
        Assert.False(r.Page.IsDirty);
        Assert.Equal([Api, App], r.Page.RowsForTest.Select(x => x.Dir));
        Assert.Equal("Running 'cr start' in one of these folders, or a folder inside it, uses this profile.", r.Page.Hint.Text);
        Assert.Equal("Folders that use this profile", r.Page.Heading.Text);
        Assert.Equal("Folders", System.Windows.Automation.AutomationProperties.GetName(r.Page.FolderList));
        Assert.Equal(Visibility.Collapsed, r.Page.HotkeyRow.Visibility);
        // Home maps folders too.
        Assert.Equal([Gone], new Rig(pm, false, "personal").Page.RowsForTest.Select(x => x.Dir));
        // None: says so.
        pm.Unmap(Lib);
        var empty = new Rig(pm, false, "ci");
        Assert.Empty(empty.Page.RowsForTest);
        Assert.Equal(Visibility.Visible, empty.Page.EmptyText.Visibility);
    });

    [Fact]
    public void Folders_Buttons_FollowTheSelection() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var p = new Rig(pm, false, "work").Page;

        Assert.False(p.RemoveButton.IsEnabled);
        Assert.False(p.TerminalButton.IsEnabled);
        Assert.False(p.CodeButton.IsEnabled);
        Assert.True(p.AddButton.IsEnabled);
        Assert.True(p.ShortcutButton.IsEnabled); // the shortcut dialog asks for the rest
        p.SelectForTest(0);
        Assert.True(p.RemoveButton.IsEnabled);
        Assert.True(p.TerminalButton.IsEnabled);
        Assert.True(p.CodeButton.IsEnabled);
    });

    [Fact]
    public void Add_MapsTheFolder_SaysSo_AndTellsTheWindow() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "ci");
        r.Picked = @"C:\src\new\";

        Click(r.Page.AddButton);

        Assert.Equal(["Choose a folder for ci"], r.Asked);
        Assert.Equal("ci", pm.Config.Folders[@"C:\src\new"]);
        Assert.Equal(@"C:\src\new now uses ci.", r.Page.ResultText.Text);
        Assert.Equal(1, r.Changed);
        Assert.Equal(@"C:\src\new", ((FolderRow)r.Page.FolderList.SelectedItem).Dir); // the new folder is selected
        Assert.Equal([Lib, @"C:\src\new"], r.Page.RowsForTest.Select(x => x.Dir));
    });

    [Fact]
    public void Add_Cancelled_ChangesNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "ci");
        r.Picked = null;
        Click(r.Page.AddButton);
        Assert.Equal(0, r.Changed);
        Assert.Equal("", r.Page.ResultText.Text);
        Assert.Single(r.Page.RowsForTest);
    });

    [Fact]
    public void Add_AlreadyThisProfiles_SaysSo_WritesNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        r.Picked = App.ToUpperInvariant();

        Click(r.Page.AddButton);

        Assert.Equal($@"{FolderMap.Normalize(App.ToUpperInvariant())} already uses work.", r.Page.ResultText.Text);
        Assert.Equal(0, r.Changed);
        Assert.Equal(2, r.Page.RowsForTest.Count);
        Assert.Equal(App, ((FolderRow)r.Page.FolderList.SelectedItem).Dir, ignoreCase: true);
    });

    [Fact]
    public void Add_UsedByAnotherProfile_AsksBeforeMovingIt() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "ci");
        r.Picked = App;

        r.Answer = false;
        Click(r.Page.AddButton);
        var q = r.Asked.Last();
        Assert.Equal($@"Use ci for this folder instead?{Environment.NewLine}{Environment.NewLine}{App} uses work now.", q);
        Assert.Equal("work", pm.Config.Folders[App]); // No: nothing moved
        Assert.Equal(0, r.Changed);
        Assert.Equal("", r.Page.ResultText.Text);

        r.Answer = true;
        Click(r.Page.AddButton);
        Assert.Equal("ci", pm.Config.Folders[App]);
        Assert.Equal($"{App} now uses ci.", r.Page.ResultText.Text);
        Assert.Equal(1, r.Changed);
    });

    [Fact]
    public void Add_WhenTheWriteFails_ShowsWhy() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var gate = new WriteGate();
        var services = new ShellServices(pm) { TryRunning = _ => [], Gate = gate };
        var errors = new List<string>();
        var page = new FoldersPage(services) { ShowError = errors.Add, PickFolder = _ => @"C:\src\x" };
        page.Load("ci");
        using (gate.TryEnter()) // a sync is running
            page.AddButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal([TrayText.Busy], errors);
        Assert.False(pm.Config.Folders.ContainsKey(@"C:\src\x"));
    });

    [Fact]
    public void Remove_UnmapsTheSelected_SaysSo_AndTellsTheWindow() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        r.Page.SelectForTest(0); // api

        Click(r.Page.RemoveButton);

        Assert.False(pm.Config.Folders.ContainsKey(Api));
        Assert.True(pm.Config.Folders.ContainsKey(App));
        Assert.Equal($"{Api} no longer uses work.", r.Page.ResultText.Text);
        Assert.Equal(1, r.Changed);
        Assert.Equal([App], r.Page.RowsForTest.Select(x => x.Dir));
        Assert.False(r.Page.RemoveButton.IsEnabled); // nothing selected now
    });

    // ---------- the desktop shortcut ----------

    [Fact]
    public void Shortcut_StartsFromTheSelectedFolder_ElseTheStartFolder_AndReportsNotes() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var start = Path.Combine(home.Dir, "start"); Directory.CreateDirectory(start);
        pm.SetStartDir("work", start);
        var r = new Rig(pm, false, "work");
        var asks = new List<(string, string?)>();
        var saved = new ShortcutEntry("id", new ShortcutSpec(ShortcutKind.Terminal, "work", start), "Terminal · work · start", "x.ico",
            @"C:\Users\x\Desktop\Terminal · work · start.lnk", null);
        ShortcutDialogResult? answer = new(saved, saved.DesktopPath, false, false, false, false);
        r.Page.AskShortcut = (p, d, _) => { asks.Add((p, d)); return answer; };

        Click(r.Page.ShortcutButton);
        Assert.Equal(("work", start), asks[^1]);
        Assert.Equal("Made Terminal · work · start.", r.Page.ResultText.Text);

        r.Page.SelectForTest(1);
        answer = answer with { TaskAdded = true, IconFellBack = true };
        Click(r.Page.ShortcutButton);
        Assert.Equal(("work", App), asks[^1]);
        Assert.Equal("Made Terminal · work · start (with the clauderoo icon: couldn't save the chosen one)." +
                     " VS Code will ask once to allow automatic tasks; choose Allow.", r.Page.ResultText.Text);

        answer = null; // cancelled: no message
        Click(r.Page.ShortcutButton);
        Assert.Equal("", r.Page.ResultText.Text);
    });

    // ---------- open in a terminal or VS Code ----------

    [Fact]
    public void Open_RunsTheLauncherCommands_AndRecordsTheLaunch() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        r.Page.SelectForTest(1); // app

        Click(r.Page.TerminalButton);
        WpfWindowTestUtil.PumpUntil(() => r.Cli.Count == 1);
        Assert.Equal(["run", "work", App, "--tab", "--previous", "last"], r.Cli[0]);
        WpfWindowTestUtil.PumpUntil(() => r.Page.RowsForTest.Any(x => x.LastUsed == "just now"));

        WpfWindowTestUtil.PumpUntil(() => r.Page.CodeButton.IsEnabled);
        r.Page.SelectForTest(r.Page.RowsForTest.ToList().FindIndex(x => x.Dir == App));
        Click(r.Page.CodeButton);
        WpfWindowTestUtil.PumpUntil(() => r.Cli.Count == 2);
        Assert.Equal(["code", "work", App, "--claude", "--previous", "last"], r.Cli[1]);
        Assert.True(LauncherState.Load(pm.Paths).LastUsed.ContainsKey(LauncherModel.Key(App)));
    });

    [Fact]
    public void Open_UsesTheLaunchersPreviousChoice() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        new LauncherState { Previous = "ask" }.Save(pm.Paths);
        var r = new Rig(pm, false, "work");
        r.Page.SelectForTest(0);
        Click(r.Page.TerminalButton);
        WpfWindowTestUtil.PumpUntil(() => r.Cli.Count == 1);
        Assert.Equal("ask", r.Cli[0][^1]);
    });

    [Fact]
    public void Open_Failure_ShowsTheCliMessage_AndMissingFolderIsRefused() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        r.CliResult = (1, " no terminal \n");
        r.Page.SelectForTest(0);
        Click(r.Page.TerminalButton);
        WpfWindowTestUtil.PumpUntil(() => r.Errors.Count == 1);
        Assert.Equal(["no terminal"], r.Errors);
        Assert.Empty(LauncherState.Load(pm.Paths).LastUsed); // a failed launch isn't recorded

        r.CliResult = (1, "");
        WpfWindowTestUtil.PumpUntil(() => r.Page.CodeButton.IsEnabled);
        Click(r.Page.CodeButton);
        WpfWindowTestUtil.PumpUntil(() => r.Errors.Count == 2);
        Assert.Equal("Claude couldn't be started.", r.Errors[1]);

        // A folder that no longer exists: said, and the CLI isn't run.
        var p = new Rig(pm, false, "personal");
        p.Page.SelectForTest(0);
        Click(p.Page.TerminalButton);
        WpfWindowTestUtil.PumpUntil(() => p.Page.ResultText.Text.Length > 0);
        Assert.Equal("This folder no longer exists.", p.Page.ResultText.Text);
        Assert.Empty(p.Cli);
    });

    // ---------- the app page ----------

    [Fact]
    public void Launcher_ListsEveryFolder_GroupedByProfile_MissingMarked() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, true, null);
        var p = r.Page;
        WpfWindowTestUtil.PumpUntil(() => p.RowsForTest.Any(x => x.Missing));

        Assert.Equal("Folders & launcher", p.Title);
        // Config order of the profiles (personal, work, ci); the launcher's order inside one.
        Assert.Equal([("personal", Gone), ("work", Api), ("work", App), ("ci", Lib)], p.RowsForTest.Select(x => (x.Profile, x.Dir)));
        Assert.Equal("(missing)", p.RowsForTest[0].LastUsed);
        var view = p.FolderList.Items;
        Assert.Equal(["personal", "work", "ci"], view.Groups!.Cast<System.Windows.Data.CollectionViewGroup>().Select(g => (string)g.Name));
        Assert.Equal(Visibility.Visible, p.HotkeyRow.Visibility);
    });

    [Fact]
    public void Launcher_ShowsLastUsed_FromLauncherData() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var s = new LauncherState();
        s.MarkUsed(App, new DateTimeOffset(Now).AddHours(-3));
        s.Save(pm.Paths);
        var p = new Rig(pm, true, null).Page;
        Assert.Equal("3 hours ago", p.RowsForTest.Single(x => x.Dir == App).LastUsed);
    });

    [Fact]
    public void Launcher_Actions_UseTheRowsProfile() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, true, null);
        var p = r.Page;
        // The app page opens on its first folder, so its actions work at once (A-08).
        Assert.Same(p.RowsForTest[0], p.FolderList.SelectedItem);
        Assert.True(p.RemoveButton.IsEnabled);
        Assert.True(p.TerminalButton.IsEnabled);
        p.FolderList.SelectedItem = null;
        Assert.False(p.RemoveButton.IsEnabled);
        Assert.False(p.ShortcutButton.IsEnabled); // which profile? the selected folder's
        var i = p.RowsForTest.ToList().FindIndex(x => x.Dir == Lib);
        p.SelectForTest(i);
        Assert.Equal("ci", p.AddProfile.SelectedItem);
        Assert.True(p.AddGroup.Margin.Right >= 16, "Add sits clear of the page's overlay scrollbar");

        Click(p.TerminalButton);
        WpfWindowTestUtil.PumpUntil(() => r.Cli.Count == 1);
        Assert.Equal(["run", "ci", Lib, "--tab", "--previous", "last"], r.Cli[0]);

        string? shortcutFor = null;
        p.AskShortcut = (profile, _, _) => { shortcutFor = profile; return null; };
        Click(p.ShortcutButton);
        Assert.Equal("ci", shortcutFor);

        Click(p.RemoveButton);
        Assert.False(pm.Config.Folders.ContainsKey(Lib));
        Assert.Equal($"{Lib} no longer uses ci.", p.ResultText.Text);
        Assert.Equal(1, r.Changed);
    });

    [Fact]
    public void Launcher_Add_GoesToTheChosenProfile() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, true, null);
        r.Picked = @"C:\src\new";
        r.Page.AddProfile.SelectedItem = "ci";
        Click(r.Page.AddButton);
        Assert.Equal("ci", pm.Config.Folders[@"C:\src\new"]);
        Assert.Equal(["Choose a folder for ci"], r.Asked);
        Assert.Equal(1, r.Changed);
    });

    [Fact]
    public void Launcher_Hotkey_ShownAndChanged_ThroughTheServicesSeam() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, true, null);
        var p = r.Page;
        var defaultText = Hotkey.FromConfig(null)!.Value.ToString();
        Assert.Equal(defaultText, p.HotkeyText.Text);
        string? apply = null; // what the seam "applies": it saves, as the default does
        r.HotkeyHook = _ =>
        {
            if (apply == null) return Task.FromResult(false);
            pm.SetLauncherHotkey(apply);
            return Task.FromResult(true);
        };

        p.ChangeHotkeyAsync().GetAwaiter().GetResult(); // cancelled: nothing changes
        Assert.Equal(1, r.HotkeyAsks);
        Assert.Null(pm.Config.LauncherHotkey);
        Assert.Equal("", p.ResultText.Text);

        apply = "Ctrl+Alt+F";
        Click(p.ChangeHotkeyButton);
        WpfWindowTestUtil.PumpUntil(() => p.ResultText.Text.Length > 0);
        Assert.Equal(Hotkey.FromConfig("Ctrl+Alt+F")!.Value.ToString(), p.HotkeyText.Text);
        Assert.Equal($"The launcher hotkey is now {p.HotkeyText.Text}.", p.ResultText.Text);

        apply = "";
        p.ChangeHotkeyAsync().GetAwaiter().GetResult();
        Assert.Equal("Off", p.HotkeyText.Text);
        Assert.Equal("The launcher hotkey is off.", p.ResultText.Text);
        Assert.Equal("Change the launcher hotkey", System.Windows.Automation.AutomationProperties.GetName(p.ChangeHotkeyButton));
    });

    [Fact]
    public void Launcher_Hotkey_DefaultSeam_IsTheServicesOwn() => Sta.RunWpf(() =>
    {
        // Without a tray version, ChangeLauncherHotkey is the save-only default (not the page's own dialog code).
        var (pm, home) = Make();
        using var _h = home;
        var s = new ShellServices(pm);
        Assert.NotNull(s.ChangeLauncherHotkey);
        var custom = new ShellServices(pm) { ChangeLauncherHotkey = _ => Task.FromResult(true) };
        Assert.True(custom.ChangeLauncherHotkey(IntPtr.Zero).Result);
    });

    // ---------- missing folders, stale launcher state ----------

    [Fact]
    public void MissingFolders_AreDimmed_UnlessSelected() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var r = new Rig(pm, true, null);
            var w = new System.Windows.Window { Content = r.Page, Width = 900, Height = 700, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000 };
            w.Show();
            try
            {
                WpfWindowTestUtil.PumpUntil(() => r.Page.RowsForTest.Any(x => x.Missing));
                Sta.DoEvents();
                ListBoxItem Item(string dir) => (ListBoxItem)r.Page.FolderList.ItemContainerGenerator.ContainerFromItem(r.Page.RowsForTest.Single(x => x.Dir == dir));
                r.Page.FolderList.SelectedItem = null; // the page opens on its first row
                Sta.DoEvents();
                // A missing folder's path is Sub (A-19: AA, and the launcher's treatment), with the Missing tag.
                var mute = ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource("Sub")).Color;
                var tx = ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource("Tx")).Color;
                Color Fg(ListBoxItem i) => ((System.Windows.Media.SolidColorBrush)i.Foreground).Color;
                Assert.Equal(mute, Fg(Item(Gone)));
                Assert.Equal(tx, Fg(Item(App)));
                // Selected: the selection's text (SelItemTx), whether or not the folder is there.
                var selTx = ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource("SelItemTx")).Color;
                r.Page.SelectForTest(r.Page.RowsForTest.ToList().FindIndex(x => x.Dir == Gone));
                Sta.DoEvents();
                Assert.Equal(selTx, Fg(Item(Gone)));
                r.Page.SelectForTest(r.Page.RowsForTest.ToList().FindIndex(x => x.Dir == App));
                Sta.DoEvents();
                Assert.Equal(selTx, Fg(Item(App)));
                Assert.Equal(mute, Fg(Item(Gone)));
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    [Fact]
    public void Open_ReadsTheLauncherStateAtLaunch_AndDoesntOverwriteIt() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        r.Page.SelectForTest(0);
        // The launcher changes Previous after the page opened.
        var other = LauncherState.Load(pm.Paths);
        other.Previous = "new";
        other.Width = 777;
        other.Save(pm.Paths);

        Click(r.Page.TerminalButton);
        WpfWindowTestUtil.PumpUntil(() => r.Cli.Count == 1);
        Assert.Equal("new", r.Cli[0][^1]); // the new value, not the one read at Load
        WpfWindowTestUtil.PumpUntil(() => r.Page.TerminalButton.IsEnabled);
        var saved = LauncherState.Load(pm.Paths);
        Assert.Equal("new", saved.Previous); // not written back as "last"
        Assert.Equal(777, saved.Width);
        Assert.True(saved.LastUsed.ContainsKey(LauncherModel.Key(Api)));
    });

    [Fact]
    public void Launcher_NoFolders_SaysHowToMapOne() => Sta.RunWpf(() =>
    {
        var home = new TempHome();
        using var _h = home;
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        var p = new Rig(pm, true, null).Page;
        Assert.Empty(p.RowsForTest);
        Assert.Equal(LauncherWindow.EmptyText, p.EmptyText.Text);
        Assert.Equal(Visibility.Visible, p.EmptyText.Visibility);
    });

    // ---------- in the window ----------

    [Fact]
    public void Folders_InTheWindow_BothThemes_Render_AndTabOrderIsActionsThenList() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            foreach (var app in new[] { false, true })
            {
                var w = MainShellTests.NewWindow(pm);
                try
                {
                    MainShellTests.Show(w);
                    if (app) w.Open(null, "folders-launcher"); else w.Open("work", "folders");
                    Sta.DoEvents();
                    var page = Assert.IsType<FoldersPage>(w.Model.Page);
                    Assert.True(page.ActualWidth > 0 && page.ActualHeight > 0);
                    Assert.Equal(app ? "Folders & launcher" : "Folders", page.Title);

                    page.SelectForTest(0);
                    Sta.DoEvents();
                    WpfWindowTestUtil.ActivateUntilActive(w);
                    // Tab follows what's drawn: Add (with the profile it adds to, on the app page) beside the heading,
                    // then the list, then the footer: Remove, Shortcut on the left and Terminal, VS Code on the right.
                    Keyboard.Focus(app ? page.AddProfile : page.AddButton);
                    var order = new List<object>();
                    for (var i = 0; i < 9; i++)
                    {
                        var focused = WpfWindowTestUtil.FocusedIn(w)!;
                        order.Add(focused);
                        WpfWindowTestUtil.TabFrom((UIElement)focused);
                    }
                    var at = order.FindIndex(o => o is ListBoxItem);
                    Assert.True(at >= 0);
                    Assert.Same(page.AddButton, order[at - 1]);
                    if (app) Assert.True(MainWindow.IsInside(order[at - 2] as DependencyObject, page.AddProfile));
                    var actions = new List<object> { page.RemoveButton, page.ShortcutButton, page.TerminalButton, page.CodeButton };
                    Assert.Equal(actions, order.Skip(at + 1).Take(4).ToList());

                    // The footer stays inside the page (B-03): the edit group on one row; the open group after it on the
                    // same row when both fit, else on the next row, still in reading order.
                    var top = (UIElement e) => e.TranslatePoint(new Point(0, 0), page).Y;
                    Assert.Equal(top(page.RemoveButton), top(page.ShortcutButton), 1);
                    Assert.Equal(top(page.TerminalButton), top(page.CodeButton), 1);
                    Assert.True(page.CodeButton.TranslatePoint(new Point(page.CodeButton.ActualWidth, 0), page).X <= page.ActualWidth + 0.5);
                    if (page.ActionsWrapped) Assert.True(top(page.TerminalButton) > top(page.RemoveButton));
                    else Assert.True(page.ShortcutButton.TranslatePoint(new Point(page.ShortcutButton.ActualWidth, 0), page).X
                                     < page.TerminalButton.TranslatePoint(new Point(0, 0), page).X);
                }
                finally { w.Close(); }
            }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    [Fact]
    public void Remove_OffersUndo_WhichMapsTheFolderBack() => Sta.RunWpf(() =>
    {
        // A-32: Remove acts at once, so it can be undone for a while.
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        r.Page.SelectForTest(r.Page.RowsForTest.ToList().FindIndex(x => x.Dir == Api));
        Click(r.Page.RemoveButton);
        Assert.False(pm.Config.Folders.ContainsKey(Api));
        Assert.True(r.Page.UndoOffered);
        r.Page.UndoForTest();
        Assert.Equal("work", pm.Config.Folders[Api]);
        Assert.Contains(r.Page.RowsForTest, x => x.Dir == Api);
        Assert.Equal($"{Api} uses work again.", r.Page.ResultText.Text);
        Assert.False(r.Page.UndoOffered);
        Assert.Equal(2, r.Changed);

        // It goes after a while, and with the next action.
        var was = FoldersPage.UndoFor;
        FoldersPage.UndoFor = TimeSpan.FromMilliseconds(50);
        try
        {
            r.Page.SelectForTest(r.Page.RowsForTest.ToList().FindIndex(x => x.Dir == Api));
            Click(r.Page.RemoveButton);
            Assert.True(r.Page.UndoOffered);
            WpfWindowTestUtil.PumpUntil(() => !r.Page.UndoOffered);
            Assert.False(r.Page.UndoOffered);
        }
        finally { FoldersPage.UndoFor = was; }
    });

    [Fact]
    public void Undo_DoesntRemap_AFolderMappedElsewhereMeanwhile() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        r.Page.SelectForTest(r.Page.RowsForTest.ToList().FindIndex(x => x.Dir == Api));
        Click(r.Page.RemoveButton);
        pm.Map("ci", Api); // another window maps it meanwhile
        r.Page.UndoForTest();
        Assert.Equal("ci", pm.Config.Folders[Api]);
        Assert.Equal($"{Api} uses ci now, so it wasn't changed back.", r.Page.ResultText.Text);
        Assert.False(r.Page.UndoOffered);
    });

    [Fact]
    public void Undo_GoesWithThePage() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, false, "work");
        var w = new System.Windows.Window { Content = r.Page, Width = 900, Height = 700, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000 };
        w.Show();
        Sta.DoEvents();
        r.Page.SelectForTest(0);
        Click(r.Page.RemoveButton);
        Assert.True(r.Page.UndoOffered);
        w.Content = null; // the shell shows another page
        Sta.DoEvents();
        Assert.False(r.Page.UndoOffered);
        w.Close();
    });

    [Fact]
    public void Folders_AtTheWindowsMinimumSize_NothingClips_BothThemes() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            foreach (var app in new[] { false, true })
            {
                var w = MainShellTests.NewWindow(pm);
                try
                {
                    w.Width = w.MinWidth;
                    w.Height = w.MinHeight;
                    MainShellTests.Show(w);
                    if (app) w.Open(null, "folders-launcher"); else w.Open("work", "folders");
                    Sta.DoEvents();
                    var page = Assert.IsType<FoldersPage>(w.Model.Page);
                    page.UpdateLayout();
                    var card = page.Table;
                    bool Inside(FrameworkElement e, FrameworkElement within) =>
                        e.TranslatePoint(new Point(e.ActualWidth, 0), within).X <= within.ActualWidth + 0.5
                        && e.TranslatePoint(new Point(0, 0), within).X >= -0.5;
                    foreach (var b in new FrameworkElement[] { page.RemoveButton, page.ShortcutButton, page.TerminalButton, page.CodeButton })
                    {
                        Assert.True(Inside(b, card), $"{b.Name} is inside the card ({theme}, app {app})");
                        Assert.True(b.ActualWidth + b.Margin.Left + b.Margin.Right >= b.DesiredSize.Width - 0.5, $"{b.Name} isn't squeezed");
                    }
                    Assert.True(Inside(page.AddButton, page), "Add folder is inside the page");
                    // Clear of the scrollbar: in the window the shell's gutter (B-14) holds it, so Add ends on the
                    // page's edge (no second 16 px clearance) and at least the gutter's 24 px from the scroller's edge.
                    var addRight = page.AddButton.TranslatePoint(new Point(page.AddButton.ActualWidth, 0), page).X;
                    Assert.True(addRight >= page.ActualWidth - 0.5, $"Add folder ends {page.ActualWidth - addRight} px short of the page's edge");
                    var scroller = w.PageScroller;
                    var addInScroller = page.AddButton.TranslatePoint(new Point(page.AddButton.ActualWidth, 0), scroller).X;
                    Assert.True(addInScroller <= scroller.ActualWidth - 24 + 0.5,
                        $"Add folder ends {scroller.ActualWidth - addInScroller} px from the scroller's edge, inside the gutter");
                    // Open stays right of the edit actions, or on a row of its own under them: never on top of them.
                    var editBottom = page.ShortcutButton.TranslatePoint(new Point(0, page.ShortcutButton.ActualHeight), card).Y;
                    var openTop = page.TerminalButton.TranslatePoint(new Point(0, 0), card).Y;
                    var editRight = page.ShortcutButton.TranslatePoint(new Point(page.ShortcutButton.ActualWidth, 0), card).X;
                    var openLeft = page.TerminalButton.TranslatePoint(new Point(0, 0), card).X;
                    Assert.True(openTop >= editBottom - 0.5 || openLeft > editRight, "the open pair doesn't overlap the edit pair");
                }
                finally { w.Close(); }
            }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    [Fact]
    public void Folders_ColumnHeaders_LineUpWithTheCells_BothModes() => Sta.RunWpf(() =>
    {
        // A-28: the "Folder" and "Last used" headers start on the same x as the path and the time under them.
        var (pm, home) = Make();
        using var _h = home;
        var s = new LauncherState();
        s.MarkUsed(App, new DateTimeOffset(Now).AddHours(-3));
        s.Save(pm.Paths);
        foreach (var app in new[] { false, true })
        {
            var r = new Rig(pm, app, "work");
            var w = new System.Windows.Window { Content = r.Page, Width = 900, Height = 700, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000 };
            w.Show();
            try
            {
                Sta.DoEvents();
                r.Page.UpdateLayout();
                double X(UIElement e) => e.TranslatePoint(new Point(0, 0), r.Page.Table).X;
                var headers = Descendants<TextBlock>(r.Page.ColumnHeaders).ToList();
                var folderHeader = headers.Single(t => t.Text == "Folder");
                var usedHeader = headers.Single(t => t.Text == "Last used");
                var row = (ListBoxItem)r.Page.FolderList.ItemContainerGenerator.ContainerFromItem(r.Page.RowsForTest.Single(x => x.Dir == App));
                var cells = Descendants<TextBlock>(row).ToList();
                var path = cells.Single(t => t.Text == App);
                var used = cells.Single(t => t.Text == "3 hours ago");
                Assert.Equal(X(folderHeader), X(path), 0.5);
                Assert.Equal(X(usedHeader), X(used), 0.5);
            }
            finally { w.Close(); }
        }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    [Fact]
    public void Folders_Registered_AsTheTabAndTheAppPage()
    {
        // The two lines in ShellPages: both make the same page class, in its two forms.
        var (pm, home) = Make();
        using var _h = home;
        Sta.RunWpf(() =>
        {
            ShellPages.Services = new ShellServices(pm) { TryRunning = _ => [] };
            Assert.Equal("Folders", ShellPages.ProfileTab("folders")().Title);
            Assert.Equal("Folders & launcher", ShellPages.AppPage("folders-launcher")().Title);
        });
    }
}
