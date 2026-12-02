using System.Windows;
using System.Windows.Input;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The Ctrl+K command bar: what it finds (CommandBarModel) and how it opens (MainWindow).
[Collection(WpfCollection.Name)]
public class CommandBarTests
{
    static (ProfileManager pm, TempHome home, string api, string web) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => DateTime.Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        var api = Path.Combine(home.Paths.Root, "src", "api");
        var web = Path.Combine(home.Paths.Root, "src", "website");
        Directory.CreateDirectory(api);
        Directory.CreateDirectory(web);
        pm.Map("work", api);
        pm.Map("personal", web);
        return (pm, home, api, web);
    }

    static CommandBarModel Model(ProfileManager pm) => new(pm, () => DateTimeOffset.Now, _ => true);

    [Fact]
    public void CommandBar_FindsProfilesFoldersPages()
    {
        var (pm, home, api, web) = Make();
        using var _h = home;
        var bar = Model(pm);

        // Empty: everything, profiles first, then folders, then the app pages.
        var all = bar.Search("");
        Assert.Equal(
        [
            "Start personal", "Open personal", "Start work", "Open work",
            "api", "api", "website", "website",
            "Folders & launcher", "Conversations", "Auto-switch", "Settings",
        ], all.Select(c => c.Title));
        Assert.Equal(
        [
            CommandKind.StartProfile, CommandKind.OpenProfile, CommandKind.StartProfile, CommandKind.OpenProfile,
            CommandKind.FolderTerminal, CommandKind.FolderCode, CommandKind.FolderTerminal, CommandKind.FolderCode,
            CommandKind.OpenPage, CommandKind.OpenPage, CommandKind.OpenPage, CommandKind.OpenPage,
        ], all.Select(c => c.Kind));

        // A profile name: its two commands, and its folders (LauncherModel matches the profile too).
        var wo = bar.Search("wor");
        Assert.Equal(["Start work", "Open work", "api", "api"], wo.Select(c => c.Title));
        Assert.All(wo, c => Assert.Equal("work", c.Profile));
        Assert.Equal($"Open in a terminal · {api} · work", wo[2].Detail);
        Assert.Equal($"Open in VS Code · {api} · work", wo[3].Detail);
        Assert.Equal(api, wo[2].Dir);

        // A folder: by its path.
        Assert.Equal([CommandKind.FolderTerminal, CommandKind.FolderCode], bar.Search("websi").Select(c => c.Kind));
        Assert.All(bar.Search("websi"), c => Assert.Equal(web, c.Dir));

        // An app page, by its title, case-insensitive.
        var sett = Assert.Single(bar.Search("SETT"));
        Assert.Equal((CommandKind.OpenPage, "settings"), (sett.Kind, sett.Page));
        Assert.Equal("conversations", Assert.Single(bar.Search("conv")).Page);
        Assert.Empty(bar.Search("zzz"));

        // The CLI a folder command runs: the launcher's, with its saved Previous choice.
        Assert.Equal(["run", "work", api, "--tab", "--previous", "last"], CommandBarModel.CliArgs(wo[2], "last"));
        Assert.Equal(["code", "work", api, "--claude", "--previous", "new"], CommandBarModel.CliArgs(wo[3], "new"));
        Assert.Throws<ArgumentException>(() => CommandBarModel.CliArgs(wo[0], "last"));
    }

    [Fact]
    public void CommandBar_CtrlK_InBothThemes() => Sta.RunWpf(() =>
    {
        var (pm, home, _, _) = Make();
        using var _h = home;
        var started = new List<string>();
        try
        {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                ThemeService.Apply(theme);
                var w = MainShellTests.NewWindow(pm, startSession: started.Add);
                try
                {
                    MainShellTests.Show(w);
                    w.Open("personal");
                    Sta.DoEvents();
                    // The title bar's search button, in both looks.
                    Assert.True(w.CommandBarButton.IsVisible);
                    Assert.False(w.CommandBarPanel.IsVisible);

                    MainShellTests.Binding(w, Key.K, ModifierKeys.Control).Command.Execute(null);
                    Sta.DoEvents();
                    Assert.True(w.CommandBarPanel.IsVisible);
                    Assert.Equal(12, w.CommandBarResults.Items.Count);

                    w.CommandBarSearch.Text = "start wo";
                    Sta.DoEvents();
                    Assert.Empty(w.CommandBarResults.Items); // "start wo" is no name
                    w.CommandBarSearch.Text = "wor";
                    Sta.DoEvents();
                    Assert.Equal(0, w.CommandBarResults.SelectedIndex);
                    w.RunSelectedCommand(); // Enter
                    Sta.DoEvents();
                    Assert.False(w.CommandBarPanel.IsVisible);
                    Assert.Equal("work", started.Last());

                    // Open a page from the bar; Esc closes it without doing anything.
                    w.OpenCommandBar();
                    w.CommandBarSearch.Text = "settings";
                    Sta.DoEvents();
                    w.RunSelectedCommand();
                    Sta.DoEvents();
                    Assert.Equal("settings", w.Model.PageKey);
                    w.OpenCommandBar();
                    Assert.Equal("", w.CommandBarSearch.Text);
                    w.CloseCommandBar();
                    Sta.DoEvents();
                    Assert.False(w.CommandBarPanel.IsVisible);
                }
                finally { w.Close(); }
            }
            Assert.Equal(2, started.Count);
        }
        finally { ThemeService.Apply(AppTheme.Light); }
    });

    [Fact]
    public async Task CommandBar_Typing_ReadsNoDisk_FoldersCheckedInTheBackground()
    {
        var (pm, home, api, web) = Make();
        using var _h = home;
        var calls = 0;
        var bar = new CommandBarModel(pm, () => DateTimeOffset.Now, d => { Interlocked.Increment(ref calls); return d != web; });
        bar.Reload();
        bar.Search("a");
        bar.Search("ap");
        bar.Search("api");
        Assert.Equal(0, calls); // typing checks nothing
        Assert.DoesNotContain(bar.Search(""), c => c.Missing); // not checked yet: counts as there

        await bar.RefreshFolders();
        Assert.Equal(2, calls);
        var website = bar.Search("websi");
        Assert.All(website, c => Assert.True(c.Missing));
        Assert.EndsWith("· " + LauncherModel.MissingLabel, website[0].Detail);
        Assert.All(bar.Search("api"), c => Assert.False(c.Missing));

        // Profiles and folders are read when the bar opens (Reload), not per key.
        pm.Add("later");
        Assert.DoesNotContain(bar.Search(""), c => c.Profile == "later");
        bar.Reload();
        Assert.Contains(bar.Search(""), c => c.Profile == "later");
    }

    [Fact]
    public void CommandBar_Keys_WorkAnywhereInTheBar() => Sta.RunWpf(() =>
    {
        var (pm, home, _, _) = Make();
        using var _h = home;
        var started = new List<string>();
        var prompts = new FakePrompts();
        var pages = new Dictionary<string, FakePage>();
        var w = MainShellTests.NewWindow(pm, startSession: started.Add, prompts: prompts, tab: k => pages[k] = new FakePage(k));
        var asked = new List<string>();
        w.AskLeave = q => { asked.Add(q); return LeaveAnswer.Cancel; };
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            Sta.DoEvents();
            var row = (IInputElement)w.ProfileList.ItemContainerGenerator.ContainerFromItem(w.ProfileList.SelectedItem);
            MainShellTests.FocusIn(w, row);

            MainShellTests.Binding(w, Key.K, ModifierKeys.Control).Command.Execute(null);
            Sta.DoEvents();
            Assert.True(w.IsCommandBarOpen);
            Assert.True(MainWindow.IsInside(Keyboard.FocusedElement as DependencyObject, w.CommandBarSearch));

            // Arrows from the search box, and from the results list.
            MainShellTests.Press(Key.Down);
            Assert.Equal(1, w.CommandBarResults.SelectedIndex);
            Keyboard.Focus((IInputElement)w.CommandBarResults.ItemContainerGenerator.ContainerFromIndex(1));
            Sta.DoEvents();
            MainShellTests.Press(Key.Up);
            Assert.Equal(0, w.CommandBarResults.SelectedIndex);

            // Tab stays inside the bar.
            for (var i = 0; i < 6; i++)
            {
                ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                Sta.DoEvents();
                Assert.True(MainWindow.IsInside(Keyboard.FocusedElement as DependencyObject, w.CommandBarPanel),
                    $"Tab left the bar for {Keyboard.FocusedElement}");
            }

            // While it's open, Ctrl+N and Ctrl+S do nothing.
            Assert.False(MainShellTests.Binding(w, Key.N, ModifierKeys.Control).Command.CanExecute(null));
            MainShellTests.Binding(w, Key.N, ModifierKeys.Control).Command.Execute(null);
            Assert.Empty(prompts.NewAsks);
            pages["account"].IsDirty = true;
            MainShellTests.Binding(w, Key.S, ModifierKeys.Control).Command.Execute(null);
            Assert.Equal(0, pages["account"].Saves);
            pages["account"].IsDirty = false;

            // Esc, from anywhere in it: closed, and the focus is back on the list.
            MainShellTests.Press(Key.Escape);
            Assert.False(w.IsCommandBarOpen);
            Assert.Same(row, Keyboard.FocusedElement);

            // Enter runs the command picked, and only it (not the window's Enter as well).
            w.OpenCommandBar();
            w.CommandBarSearch.Text = "personal";
            Sta.DoEvents();
            MainShellTests.Press(Key.Enter);
            Assert.False(w.IsCommandBarOpen);
            Assert.Equal(["personal"], started);

            // "Start work" while work's page has unsaved edits: through the question.
            pages["account"].IsDirty = true;
            w.OpenCommandBar();
            w.CommandBarSearch.Text = "start work";
            Sta.DoEvents();
            w.CommandBarSearch.Text = "work";
            Sta.DoEvents();
            MainShellTests.Press(Key.Enter);
            Assert.Equal(["Save changes to work?"], asked);
            Assert.Equal(["personal"], started);
            pages["account"].IsDirty = false;
        }
        finally { w.Close(); }
    });
}
