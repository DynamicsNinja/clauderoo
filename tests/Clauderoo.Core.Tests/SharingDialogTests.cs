using System.Windows.Automation;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The Sharing window (#4): it shows ProfileManager.SharingOf and calls Own / Share / SetExclusions, nothing more.
[Collection(WpfCollection.Name)]
public class SharingDialogTests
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

    private static Task<SyncReport> Inline(Func<SyncReport> w) => Task.FromResult(w());

    // The writer completes at once, so the dialog's awaits don't need the dispatcher.
    private static void Wait(Task t) => t.GetAwaiter().GetResult();

    [Fact]
    public void Rows_ShowEachItemsState() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Exclude("work", "skills/a");
        pm.Own("work", "CLAUDE.md");
        var dlg = new SharingDialog(pm, "work", Inline);

        var rows = dlg.RowsForTest;
        Assert.Contains("skills | Folder | Shared, leaving out 1 | a", rows);
        Assert.Contains("CLAUDE.md | File | Own copy | Not updated from home", rows);
        Assert.Contains("mcpServers | MCP servers | Shared from home | ", rows);
        Assert.Contains("plugins | Folder | Shared from home | ", rows);
    });

    [Fact]
    public void Window_NamesTheProfile_AndTheList() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var dlg = new SharingDialog(pm, "work", Inline);
        Assert.Equal("What work shares", dlg.Title);
        Assert.StartsWith("work gets these from your home profile.", dlg.IntroForTest);
        Assert.False(dlg.ResultVisibleForTest);
        Assert.IsAssignableFrom<ClauderooWindow>(dlg);
    });

    [Fact]
    public void Buttons_FollowTheSelectedItem() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Own("work", "CLAUDE.md");
        var dlg = new SharingDialog(pm, "work", Inline);

        dlg.SelectForTest("skills");
        Assert.Equal((true, false, true), dlg.ButtonsForTest);
        dlg.SelectForTest("CLAUDE.md");
        Assert.Equal((false, true, false), dlg.ButtonsForTest);
        dlg.SelectForTest("settings.json");
        Assert.Equal((true, false, false), dlg.ButtonsForTest);
    });

    [Fact]
    public void Own_GoesThroughTheWriter_AndRefreshes() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var writes = 0;
        var dlg = new SharingDialog(pm, "work", w => { writes++; return Task.FromResult(w()); });
        dlg.SelectForTest("skills");

        Wait(dlg.OwnForTest());

        Assert.Equal(1, writes);
        Assert.Contains("skills", pm.Get("work").Overrides);
        Assert.Contains("skills | Folder | Own copy | Not updated from home", dlg.RowsForTest);
        Assert.Contains("work now has its own skills.", dlg.ResultForTest);
        Assert.Contains("Running sessions pick up changes when restarted.", dlg.ResultForTest);
        Assert.True(dlg.ResultVisibleForTest);
    });

    [Fact]
    public void FailedWrite_ShowsTheMessage() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var dlg = new SharingDialog(pm, "work", Inline);
        Wait(dlg.RunForTest("plugins", () => throw new ClauderooException("busy right now"), "done"));
        Assert.Equal("busy right now", dlg.ResultForTest);
    });

    [Fact]
    public void ShareAgain_AsksFirst_Cancel_WritesNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Own("work", "CLAUDE.md");
        var writes = 0;
        var dlg = new SharingDialog(pm, "work", w => { writes++; return Task.FromResult(w()); });
        string? asked = null;
        dlg.ConfirmForTest = (text, caption) => { asked = caption + ": " + text; return false; };
        dlg.SelectForTest("CLAUDE.md");

        Wait(dlg.ShareForTest());

        Assert.Equal("Share again: work will use home's CLAUDE.md again. Its own copy is kept as a backup next to it.", asked);
        Assert.Equal(0, writes);
        Assert.Contains("CLAUDE.md | File | Own copy | Not updated from home", dlg.RowsForTest);
    });

    [Fact]
    public void ShareAgain_Confirmed_GoesBackToHome() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Own("work", "CLAUDE.md");
        var dlg = new SharingDialog(pm, "work", Inline) { ConfirmForTest = (_, _) => true };
        dlg.SelectForTest("CLAUDE.md");

        Wait(dlg.ShareForTest());

        Assert.Contains("CLAUDE.md | File | Shared from home | ", dlg.RowsForTest);
        Assert.Contains("work now shares CLAUDE.md from home.", dlg.ResultForTest);
    });

    [Fact]
    public void Choose_SavesWhatThePickerLeavesOut_AndCancelSavesNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var dlg = new SharingDialog(pm, "work", Inline);
        dlg.SelectForTest("skills");

        string? help = null;
        IReadOnlyList<string>? offered = null;
        dlg.PickForTest = (h, item, inHome, excluded) => { help = h; offered = inHome; return ["b"]; };
        Wait(dlg.ChooseForTest());

        Assert.StartsWith("Ticked entries of skills are shared with work.", help);
        Assert.Equal(["a", "b"], offered!.OrderBy(x => x));
        Assert.Contains("skills | Folder | Shared, leaving out 1 | b", dlg.RowsForTest);
        Assert.Contains("Saved what work gets from skills.", dlg.ResultForTest);

        dlg.PickForTest = (_, _, _, _) => null; // Cancel
        Wait(dlg.ChooseForTest());
        Assert.Contains("skills | Folder | Shared, leaving out 1 | b", dlg.RowsForTest);
    });

    [Fact]
    public void Choose_NeedsAnItemThatCanExclude() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var dlg = new SharingDialog(pm, "work", Inline);
        var asked = false;
        dlg.PickForTest = (_, _, _, _) => { asked = true; return []; };
        dlg.SelectForTest("settings.json");
        Wait(dlg.ChooseForTest());
        Assert.False(asked);
    });

    [Fact]
    public void ListAndButtons_HaveAccessibleNamesAndKeys() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var dlg = new SharingDialog(pm, "work", Inline);
        var list = (System.Windows.FrameworkElement)dlg.FindName("Items");
        Assert.Equal("Shared items", AutomationProperties.GetName(list));
        Assert.Equal("_Own", ((System.Windows.Controls.Button)dlg.FindName("OwnButton")).Content);
        Assert.Equal("_Share again", ((System.Windows.Controls.Button)dlg.FindName("ShareButton")).Content);
        Assert.Equal("_Choose what's shared…", ((System.Windows.Controls.Button)dlg.FindName("ChooseButton")).Content);
    });

    [Fact]
    public void Picker_UntickedAreExcluded_MissingOnesListed() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", ["a", "b"], ["b", "gone"]);
        var list = p.EntriesForTest;
        Assert.Equal(3, list.Count);
        Assert.True(list[0].IsChecked);
        Assert.False(list[1].IsChecked);
        Assert.Equal("gone  (not in home)", list[2].Text);
        Assert.Equal(["b", "gone"], p.Excluded);

        list[1].IsChecked = true;
        list[2].IsChecked = true;
        list[0].IsChecked = false;
        Assert.Equal(["a"], p.Excluded);
    });

    [Fact]
    public void Picker_Titled_Named_AndSaysWhenHomeHasNothing() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", [], []);
        Assert.Equal("Choose what's shared: skills", p.Title);
        Assert.True(p.EmptyVisibleForTest);
        Assert.Equal("skills", AutomationProperties.GetName((System.Windows.DependencyObject)p.FindName("Entries")));
        Assert.Empty(p.Excluded);

        Assert.False(ExclusionPicker.CreateForTest("skills", ["a"], []).EmptyVisibleForTest);
    });

    [Fact]
    public void Picker_ShownInTheWindow_ListsEachEntryAsACheckBox() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("plugins", ["x@m", "my_plugin@m"], ["x@m"]);
        p.Left = -20000;
        p.Top = -20000;
        p.ShowActivated = false;
        p.ShowInTaskbar = false;
        p.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        WpfHost.ShowModeless(p, Backdrop.None);
        Sta.DoEvents();
        try
        {
            var boxes = Descendants<System.Windows.Controls.CheckBox>(p).ToList();
            Assert.Equal(2, boxes.Count);
            Assert.False(boxes[0].IsChecked);
            Assert.True(boxes[1].IsChecked);
            // An underscore in a name stays an underscore (it isn't an access key).
            var texts = Descendants<System.Windows.Controls.TextBlock>(boxes[1]).Select(t => t.Text).ToList();
            Assert.Contains("my_plugin@m", texts);
        }
        finally { p.Close(); }
    });

    private static IEnumerable<T> Descendants<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    [Fact]
    public void Tab_GoesThroughTheActions_ThenClose() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _ = home;
        var dlg = new SharingDialog(pm, "work", Inline);
        WpfWindowTestUtil.ShowOffScreen(dlg);
        try
        {
            var order = WpfWindowTestUtil.TabButtons((System.Windows.UIElement)dlg.FindName("Items"));
            Assert.Equal(["_Own", "_Choose what's shared…", "Close"], order); // Share again is off for a shared item
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void Picker_EveryCheckBoxIsATabStop_AndSpaceTicksIt() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", ["a", "b", "c"], ["b"]);
        WpfWindowTestUtil.ShowOffScreen(p);
        try
        {
            var boxes = Descendants<System.Windows.Controls.CheckBox>(p).ToList();
            Assert.Equal(3, boxes.Count);
            Assert.All(boxes, b => Assert.True(b.Focusable && b.IsTabStop));
            boxes[0].Focus();
            boxes[0].MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            Assert.Same(boxes[1], System.Windows.Input.FocusManager.GetFocusedElement(p));
            boxes[1].MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            Assert.Same(boxes[2], System.Windows.Input.FocusManager.GetFocusedElement(p));

            Assert.False(boxes[1].IsChecked); // "b" is left out
            boxes[1].Focus();
            WpfWindowTestUtil.PressKey(boxes[1], System.Windows.Input.Key.Space);
            Assert.True(boxes[1].IsChecked);
            Assert.Empty(p.Excluded);

            WpfWindowTestUtil.PressKey(boxes[0], System.Windows.Input.Key.Space);
            Assert.Equal(["a"], p.Excluded);
        }
        finally { p.Close(); }
    });

    [Fact]
    public void Picker_OkAndCancelAreDefaultAndCancel() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", ["a"], []);
        WpfWindowTestUtil.ShowOffScreen(p);
        try
        {
            var buttons = Descendants<System.Windows.Controls.Button>(p).Where(b => b.Content is string).ToList();
            Assert.True(buttons.Single(b => (string)b.Content == "OK").IsDefault);
            Assert.True(buttons.Single(b => (string)b.Content == "Cancel").IsCancel);
        }
        finally { p.Close(); }
    });

    [Fact]
    public void Text_PluginsSayTurnedOff()
    {
        var s = new SharedItemStatus("plugins", SharedKind.Folder, ShareState.Excluding, ["x@m", "y@m"], true, true);
        Assert.Equal("Shared, 2 plugins turned off", SharingText.State(s));
        Assert.Equal("x@m, y@m", SharingText.Detail(s));
    }
}

[Collection(WinFormsCollection.Name)]
public class SharingDialogProfilesFormTests
{
    [Fact]
    public void ProfilesForm_HasTheSharingButton()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => new DateTime(2026, 11, 18));
        pm.Init();
        pm.Add("work");
        using var _ = home;
        using var form = new ProfilesForm(pm, _ => { });
        Assert.Equal("Sharin&g…", form.SharingButtonForTest.Text);
    }
}
