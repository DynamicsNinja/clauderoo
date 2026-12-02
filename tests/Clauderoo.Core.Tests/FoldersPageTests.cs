using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Tray;
using WpfButton = System.Windows.Controls.Button;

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

        public Rig(ProfileManager pm, bool app, string? profile)
        {
            var services = new ShellServices(pm)
            {
                TryRunning = _ => [],
                Now = () => new DateTimeOffset(Now),
                DirExists = d => !string.Equals(d, Gone, StringComparison.OrdinalIgnoreCase),
                RunCli = args => { Cli.Add(args); return CliResult; },
            };
            services.ProfilesChanged = () => Changed++;
            Page = new FoldersPage(services, app)
            {
                ShowError = Errors.Add,
                PickFolder = title => { Asked.Add(title); return Picked; },
                Confirm = text => { Asked.Add(text); return Answer; },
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
        Assert.Equal("Projects that use this profile", r.Page.Heading.Text);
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
        Assert.Equal($@"{App} uses work now.{Environment.NewLine}{Environment.NewLine}Use ci for it instead?", q);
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
        var answer = ((string?)@"C:\Users\x\Desktop\work.lnk", false, false);
        r.Page.AskShortcut = (p, d) => { asks.Add((p, d)); return answer; };

        Click(r.Page.ShortcutButton);
        Assert.Equal(("work", start), asks[^1]);
        Assert.Equal("Made a desktop shortcut: work.lnk.", r.Page.ResultText.Text);

        r.Page.SelectForTest(1);
        answer = (@"C:\Users\x\Desktop\work.lnk", true, true);
        Click(r.Page.ShortcutButton);
        Assert.Equal(("work", App), asks[^1]);
        Assert.Equal("Made a desktop shortcut: work.lnk (with the clauderoo icon: couldn't save the chosen one)." +
                     " VS Code will ask once to allow automatic tasks; choose Allow.", r.Page.ResultText.Text);

        answer = (null, false, false); // cancelled: no message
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
        Assert.False(p.RemoveButton.IsEnabled);
        Assert.False(p.ShortcutButton.IsEnabled); // which profile? the selected folder's
        var i = p.RowsForTest.ToList().FindIndex(x => x.Dir == Lib);
        p.SelectForTest(i);
        Assert.Equal("ci", p.AddProfile.SelectedItem);

        Click(p.TerminalButton);
        WpfWindowTestUtil.PumpUntil(() => r.Cli.Count == 1);
        Assert.Equal(["run", "ci", Lib, "--tab", "--previous", "last"], r.Cli[0]);

        string? shortcutFor = null;
        p.AskShortcut = (profile, _) => { shortcutFor = profile; return (null, false, false); };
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
    public void Launcher_Hotkey_ShownAndChanged() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var r = new Rig(pm, true, null);
        var p = r.Page;
        var defaultText = Hotkey.FromConfig(null)!.Value.ToString();
        Assert.Equal(defaultText, p.HotkeyText.Text);
        var asked = new List<string?>();
        string? answer = null;
        p.AskHotkey = current => { asked.Add(current); return answer; };

        Click(p.ChangeHotkeyButton); // cancelled: nothing changes
        Assert.Equal([defaultText], asked);
        Assert.Null(pm.Config.LauncherHotkey);

        answer = "Ctrl+Alt+F";
        Click(p.ChangeHotkeyButton);
        Assert.Equal("Ctrl+Alt+F", pm.Config.LauncherHotkey);
        Assert.Equal(Hotkey.FromConfig("Ctrl+Alt+F")!.Value.ToString(), p.HotkeyText.Text);

        answer = "";
        Click(p.ChangeHotkeyButton);
        Assert.Equal("", pm.Config.LauncherHotkey);
        Assert.Equal("Off", p.HotkeyText.Text);
        Assert.Equal("The launcher hotkey is off.", p.ResultText.Text);
        Assert.Equal(Hotkey.FromConfig("Ctrl+Alt+F")!.Value.ToString(), asked[^1]);
        Assert.Equal("Change the launcher hotkey", System.Windows.Automation.AutomationProperties.GetName(p.ChangeHotkeyButton));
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
                    w.Activate();
                    Sta.DoEvents();
                    Keyboard.Focus(page.AddProfile.Visibility == Visibility.Visible ? page.AddProfile : page.AddButton);
                    var order = new List<object>();
                    for (var i = 0; i < 6; i++)
                    {
                        order.Add(Keyboard.FocusedElement);
                        ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                    }
                    var actions = new List<object> { page.AddButton, page.RemoveButton, page.ShortcutButton, page.TerminalButton, page.CodeButton };
                    if (app) actions.Insert(0, page.AddProfile);
                    Assert.Equal(actions, order.Take(actions.Count).ToList());
                }
                finally { w.Close(); }
            }
        }
        ThemeService.Apply(AppTheme.Light);
    });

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
