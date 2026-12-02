using System.Windows.Automation;
using Clauderoo.Tray;
using Wpf.Ui.Controls;

namespace Clauderoo.Core.Tests;

// The Sharing tab of the main window: a toggle row per shared item, the same confirmations and Core calls as the
// Sharing window (SharingDialogTests), saved at once.
internal sealed class SharingTestHost : ClauderooWindow;

[Collection(WpfCollection.Name)]
public class SharingPageTests
{
    private static (ProfileManager pm, TempHome home) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => new DateTime(2026, 11, 18));
        pm.Init();
        var skills = Path.Combine(home.Paths.DefaultHomeDir, "skills");
        Directory.CreateDirectory(Path.Combine(skills, "a"));
        Directory.CreateDirectory(Path.Combine(skills, "b"));
        pm.Add("work");
        return (pm, home);
    }

    private static (SharingPage Page, Func<int> Changed, Func<int> Writes) NewPage(ProfileManager pm, string profile = "work")
    {
        var changed = 0;
        var writes = 0;
        var gate = new WriteGate();
        var s = new ShellServices(pm) { Gate = gate, TryRunning = _ => [] };
        s.ProfilesChanged = () => changed++;
        var page = new SharingPage(s);
        page.Load(profile);
        return (page, () => changed, () => writes);
    }

    private static void Run(Task t)
    {
        WpfWindowTestUtil.PumpUntil(() => t.IsCompleted);
        t.GetAwaiter().GetResult();
    }

    private static List<string> Rows(SharingPage p) => p.RowsForTest.Select(r => $"{r.Item} | {r.Kind} | {r.How} | {r.Shared} | {r.Note}").ToList();

    [Fact]
    public void Sharing_ShowsEachItemsState_AsAToggleRow() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Exclude("work", "skills/a");
        pm.Own("work", "CLAUDE.md");
        var (page, _, _) = NewPage(pm);

        Assert.Equal("Sharing", page.Title);
        Assert.False(page.IsDirty);
        Assert.True(page.Save());
        var rows = Rows(page);
        Assert.Contains("skills | Folder | Shared, leaving out 1 | True | Shared, leaving out 1: a", rows);
        Assert.Contains("CLAUDE.md | File | Own copy | False | Own copy: Not updated from home", rows);
        Assert.Contains("mcpServers | MCP servers | Shared from home | True | Shared from home", rows);
        Assert.Contains("plugins | Folder | Shared from home | True | Shared from home", rows);
        Assert.StartsWith("Choose what this profile shares with your home profile", page.IntroForTest);
        Assert.False(page.ResultVisibleForTest);
    });

    [Fact]
    public void Sharing_Home_ShowsWhatsShared_AndNoRows() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, _, _) = NewPage(pm, "personal");
        Assert.Equal(AccountPage.WhatsSharedText, page.IntroForTest);
        Assert.Empty(page.RowsForTest);
        Assert.Equal(System.Windows.Visibility.Collapsed, ((System.Windows.FrameworkElement)page.FindName("MoreButton")).Visibility);
    });

    [Fact]
    public void Sharing_ToggleOff_IsOwn_WithNoQuestion_AndRefreshes() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, changed, _) = NewPage(pm);
        var asked = false;
        page.Confirm = (_, _) => { asked = true; return true; };

        Run(page.ToggleAsync("skills", false));

        Assert.False(asked);
        Assert.Contains("skills", pm.Get("work").Overrides);
        Assert.Contains("skills | Folder | Own copy | False | Own copy: Not updated from home", Rows(page));
        Assert.Contains("work now has its own skills.", page.ResultForTest);
        Assert.Contains("Running sessions pick up changes when restarted.", page.ResultForTest);
        Assert.True(page.ResultVisibleForTest);
        Assert.Equal(1, changed());
    });

    [Fact]
    public void Sharing_ToggleOn_AsksFirst_Cancel_WritesNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Own("work", "CLAUDE.md");
        var (page, changed, _) = NewPage(pm);
        string? asked = null;
        page.Confirm = (text, caption) => { asked = caption + ": " + text; return false; };

        Run(page.ToggleAsync("CLAUDE.md", true));

        Assert.Equal("Share again: work will use home's CLAUDE.md again. Its own copy is kept as a backup next to it.", asked);
        Assert.Contains("CLAUDE.md", pm.Get("work").Overrides);
        Assert.Contains("CLAUDE.md | File | Own copy | False | Own copy: Not updated from home", Rows(page));
        Assert.Equal(0, changed());
        Assert.False(page.ResultVisibleForTest);
    });

    [Fact]
    public void Sharing_ToggleOn_Confirmed_GoesBackToHome() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Own("work", "CLAUDE.md");
        var (page, changed, _) = NewPage(pm);
        page.Confirm = (_, _) => true;

        Run(page.ToggleAsync("CLAUDE.md", true));

        Assert.DoesNotContain("CLAUDE.md", pm.Get("work").Overrides);
        Assert.Contains("CLAUDE.md | File | Shared from home | True | Shared from home", Rows(page));
        Assert.Contains("work now shares CLAUDE.md from home.", page.ResultForTest);
        Assert.Equal(1, changed());
    });

    [Fact]
    public void Sharing_Choose_SavesWhatThePickerLeavesOut_AndCancelSavesNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, changed, _) = NewPage(pm);

        string? help = null;
        IReadOnlyList<string>? offered = null;
        page.Pick = (h, item, inHome, excluded) => { help = h; offered = inHome; return ["b"]; };
        Run(page.ChooseAsync("skills"));

        Assert.StartsWith("Ticked entries of skills are shared with work.", help);
        Assert.Equal(["a", "b"], offered!.OrderBy(x => x));
        Assert.Contains("skills | Folder | Shared, leaving out 1 | True | Shared, leaving out 1: b", Rows(page));
        Assert.Contains("Saved what work gets from skills.", page.ResultForTest);
        Assert.Equal(1, changed());

        page.Pick = (_, _, _, _) => null; // Cancel
        Run(page.ChooseAsync("skills"));
        Assert.Contains("skills | Folder | Shared, leaving out 1 | True | Shared, leaving out 1: b", Rows(page));
        Assert.Equal(1, changed());
    });

    [Fact]
    public void Sharing_Choose_NeedsASharedItemThatCanExclude() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Own("work", "skills");
        var (page, _, _) = NewPage(pm);
        var asked = false;
        page.Pick = (_, _, _, _) => { asked = true; return []; };
        Run(page.ChooseAsync("settings.json")); // can't exclude
        Run(page.ChooseAsync("skills"));        // own copy
        Assert.False(asked);
        Assert.False(page.RowsForTest.Single(r => r.Item == "skills").CanChoose);
        Assert.False(page.RowsForTest.Single(r => r.Item == "settings.json").CanChoose);
        Assert.True(page.RowsForTest.Single(r => r.Item == "plugins").CanChoose);
    });

    [Fact]
    public void Sharing_FailedWrite_ShowsTheMessage_AndStillTheRowsFollow() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, changed, _) = NewPage(pm);
        Run(page.RunAsync(() => throw new ClauderooException("busy right now"), "done"));
        Assert.Equal("busy right now", page.ResultForTest);
        Assert.True(page.ResultVisibleForTest);
        Assert.Equal(0, changed()); // nothing was saved
        Assert.All(page.RowsForTest, r => Assert.True(r.Enabled));
    });

    [Fact]
    public void Sharing_BusyGate_ShowsTheBusyMessage() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, _, _) = NewPage(pm);
        // A write that fails as the busy gate does.
        Run(page.RunAsync(() => throw new ClauderooException(TrayText.Busy), "done"));
        Assert.Equal(TrayText.Busy, page.ResultForTest);
    });

    [Fact]
    public void Sharing_SharingButton_OpensTheWindow_AndRefreshes() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, changed, _) = NewPage(pm);
        var more = (System.Windows.Controls.Button)page.FindName("MoreButton");
        Assert.Equal("Sharin_g…", more.Content);
        Assert.Equal("Sharing", AutomationProperties.GetName(more));

        string? opened = null;
        page.OpenWindow = p => { opened = p; pm.Own(p, "CLAUDE.md"); }; // what the window did while it was open
        WpfWindowTestUtil.Click(more);

        Assert.Equal("work", opened);
        Assert.Contains("CLAUDE.md | File | Own copy | False | Own copy: Not updated from home", Rows(page));
        Assert.Equal(1, changed());
    });

    [Fact]
    public void Sharing_Rows_HaveAccessibleNames_AndEachToggleIsATabStop() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, _, _) = NewPage(pm);
        var w = new SharingTestHost { Content = page, Width = 700, Height = 700 };
        WpfWindowTestUtil.ShowOffScreen(w);
        try
        {
            Sta.DoEvents();
            Assert.Equal("Shared items", AutomationProperties.GetName((System.Windows.DependencyObject)page.FindName("Items")));
            var toggles = WpfWindowTestUtil.Descendants<ToggleSwitch>(page).Where(t => AutomationProperties.GetName(t).Length > 0).ToList();
            Assert.Equal(page.RowsForTest.Count, toggles.Count);
            Assert.Equal(page.RowsForTest.Select(r => r.Item), toggles.Select(t => AutomationProperties.GetName(t)));
            Assert.All(toggles, t => Assert.True(t.Focusable && t.IsTabStop));
            toggles[0].Focus();
            toggles[0].MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            // Next is the toggle's own Choose button (skills can exclude), then the next row's toggle.
            Assert.IsType<System.Windows.Controls.Button>(System.Windows.Input.FocusManager.GetFocusedElement(w));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Sharing_SpaceOnAToggle_TurnsItOff_ThroughTheSameOwnCall() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, changed, _) = NewPage(pm);
        var w = new SharingTestHost { Content = page, Width = 700, Height = 700 };
        WpfWindowTestUtil.ShowOffScreen(w);
        try
        {
            Sta.DoEvents();
            var toggle = WpfWindowTestUtil.Descendants<ToggleSwitch>(page).Single(t => AutomationProperties.GetName(t) == "CLAUDE.md");
            Assert.True(toggle.IsChecked);
            toggle.Focus();
            WpfWindowTestUtil.PressKey(toggle, System.Windows.Input.Key.Space);
            WpfWindowTestUtil.PumpUntil(() => changed() == 1);
            Assert.Contains("CLAUDE.md", pm.Get("work").Overrides);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Sharing_IsDirty_AlwaysFalse_AndCleanAfterSaveOrRevert() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var (page, _, _) = NewPage(pm);
        var raised = 0;
        page.DirtyChanged += () => raised++;
        Run(page.ToggleAsync("skills", false));
        Assert.False(page.IsDirty); // every change is saved at once
        Assert.True(page.Save());
        page.Revert();
        Assert.False(page.IsDirty);
        Assert.Equal(0, raised);
    });

    [Fact]
    public void Sharing_RegisteredAsTheSharingTab() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        ShellPages.Services = new ShellServices(pm) { TryRunning = _ => [] };
        Assert.IsType<SharingPage>(ShellPages.ProfileTab("sharing")());
    });

    [Fact]
    public void Sharing_BothThemes_Render() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Own("work", "CLAUDE.md");
        pm.Exclude("work", "skills/a");
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var (page, _, _) = NewPage(pm);
            var w = new SharingTestHost { Content = page, Width = 760, Height = 700 };
            try
            {
                WpfWindowTestUtil.ShowOffScreen(w);
                Sta.DoEvents();
                Assert.True(page.ActualWidth > 0);
                Assert.NotEmpty(WpfWindowTestUtil.Descendants<ToggleSwitch>(page));
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });
}
