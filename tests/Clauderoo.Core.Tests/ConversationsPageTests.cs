using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Tray;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using Control = System.Windows.Controls.Control;
using Label = System.Windows.Controls.Label;
using ListView = System.Windows.Controls.ListView;
using ListViewItem = System.Windows.Controls.ListViewItem;
using TextBox = System.Windows.Controls.TextBox;
using TextBlock = System.Windows.Controls.TextBlock;
using Point = System.Windows.Point;

namespace Clauderoo.Core.Tests;

/// <summary>
/// The Conversations page (the old ConversationsForm's behaviour in the main window): search, the profile filter, the
/// columns, Continue as, Enter, double-click, the empty and loading states and the background loading.
/// </summary>
[Collection(WpfCollection.Name)]
public class ConversationsPageTests
{
    private static readonly DateTime Now = new(2026, 11, 17, 10, 0, 0);

    private static Conversation C(string profile, string cwd, string? prompt, DateTimeOffset when, bool isolated = false, string? id = null) =>
        new(id ?? Guid.NewGuid().ToString(), profile, isolated, "slug", cwd, when, prompt, Path.Combine(@"C:\x", Guid.NewGuid() + ".jsonl"));

    private static List<Conversation> Sample() =>
    [
        C("personal", @"C:\src\upload-client", "Add retry logic to the upload client", new DateTimeOffset(DateTime.Now.Date.AddDays(-1).AddHours(23).AddMinutes(50))),
        C("work", @"C:\src\api", "Why does the health check time out behind the proxy?", new DateTimeOffset(DateTime.Now.Date.AddDays(-1).AddHours(21).AddMinutes(15))),
        C("personal", @"C:\src\website", "Write a README section on running the tests", new DateTimeOffset(DateTime.Now.Date.AddDays(-15))),
        C("ci", @"C:\src\photo-tools", null, new DateTimeOffset(DateTime.Now.Date.AddDays(-17)), isolated: true),
    ];

    private static (ProfileManager, TempHome) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        return (pm, home);
    }

    private sealed class Rig : IDisposable
    {
        public readonly TempHome Home;
        public readonly ProfileManager Pm;
        public readonly ConversationsPage Page;
        public readonly Window Host;
        public readonly List<(Conversation, ContinueTarget)> Continued = [];
        public Func<Conversation, ContinueTarget, Task<CopyOutcome>> Continue = (_, _) => Task.FromResult(CopyOutcome.Copied);
        public readonly ShellServices Services;

        public Rig(Func<Task<IReadOnlyList<Conversation>>>? load = null, bool show = true)
        {
            (Pm, Home) = Make();
            Services = new ShellServices(Pm)
            {
                TryRunning = _ => [],
                LoadConversations = load ?? (() => Task.FromResult<IReadOnlyList<Conversation>>(Sample())),
                ContinueConversation = (c, t) => { Continued.Add((c, t)); return Continue(c, t); },
            };
            Page = new ConversationsPage(Services);
            Host = new Window { Content = Page, Width = 900, Height = 520 };
            if (show) WpfWindowTestUtil.ShowOffScreen(Host);
        }

        public void Loaded()
        {
            Page.Load(null);
            Sta.DoEvents();
        }

        public void Dispose()
        {
            Host.Close();
            Home.Dispose();
        }
    }

    // ---------- loading ----------

    [Fact]
    public void Conversations_ShowsRowsWithTheOldLabels_AndTheCount() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        var rows = r.Page.Rows;
        Assert.Equal(4, rows.Count);
        Assert.Equal("Yesterday 23:50", rows[0].When);
        Assert.Equal("personal", rows[0].Profile);
        Assert.Equal(@"C:\src\upload-client", rows[0].Folder);
        Assert.Equal("Add retry logic to the upload client", rows[0].Prompt);
        Assert.Equal("(no text)", rows[3].Prompt);
        Assert.Equal("ci (isolated)", rows[3].Profile);
        Assert.Equal("4 conversations", r.Page.Status); // a count fragment, no full stop (A-26)
        Assert.Equal("", r.Page.EmptyStateText);
    });

    [Fact]
    public void Conversations_HasTheFourColumns() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        var list = (ListView)r.Page.FindName("List");
        var grid = (GridView)list.View;
        Assert.Equal(["When", "Profile", "Folder", "First prompt"], grid.Columns.Select(c => c.Header as string));
    });

    [Fact]
    public void Conversations_Loading_ShowsTheLoadingLine_ThenTheRows() => Sta.RunWpf(() =>
    {
        var gate = new TaskCompletionSource<IReadOnlyList<Conversation>>();
        using var r = new Rig(() => gate.Task);
        r.Loaded();
        Assert.Equal("Looking for conversations…", r.Page.Status);
        Assert.Empty(r.Page.Rows);
        gate.SetResult(Sample());
        Sta.DoEvents();
        Assert.Equal(4, r.Page.Rows.Count);
    });

    [Fact]
    public void Conversations_LoadsOnABackgroundTask_AndResumesOnTheUiThread() => Sta.RunWpf(() =>
    {
        var uiThread = Environment.CurrentManagedThreadId;
        int? loadThread = null;
        using var r = new Rig(() => Task.Run(() =>
        {
            loadThread = Environment.CurrentManagedThreadId;
            return (IReadOnlyList<Conversation>)Sample();
        }));
        r.Page.Load(null);
        WpfWindowTestUtil.PumpUntil(() => r.Page.Rows.Count == 4);
        Assert.NotEqual(uiThread, loadThread);
    });

    [Fact]
    public void Conversations_Empty_SaysNoneFoundYet() => Sta.RunWpf(() =>
    {
        using var r = new Rig(() => Task.FromResult<IReadOnlyList<Conversation>>([]));
        r.Loaded();
        // On the table, not under it (A-23); the status line has no count to give.
        Assert.Equal(ConversationsPage.NoneTitle, r.Page.EmptyStateText);
        Assert.Equal("", r.Page.Status);
        Assert.False(((Button)r.Page.FindName("ClearSearchButton")).IsVisible);
        Assert.False(r.Page.ContinueEnabled);
    });

    [Fact]
    public void Conversations_LoadFails_SaysWhy_InRed() => Sta.RunWpf(() =>
    {
        using var r = new Rig(() => Task.FromException<IReadOnlyList<Conversation>>(new IOException("disk gone")));
        r.Loaded();
        Assert.Equal("Couldn't list conversations: disk gone", r.Page.Status);
        Assert.False(r.Page.StatusOk); // the footer's error
    });

    [Fact]
    public void Conversations_ALaterLoad_WinsOverAnEarlierOne() => Sta.RunWpf(() =>
    {
        var first = new TaskCompletionSource<IReadOnlyList<Conversation>>();
        var second = new TaskCompletionSource<IReadOnlyList<Conversation>>();
        var calls = 0;
        using var r = new Rig(() => ++calls == 1 ? first.Task : second.Task);
        r.Page.Load(null);
        _ = r.Page.ReloadAsync();
        second.SetResult([Sample()[0]]);
        Sta.DoEvents();
        first.SetResult(Sample()); // the older read finishes last: ignored
        Sta.DoEvents();
        Assert.Single(r.Page.Rows);
    });

    // ---------- search and the profile filter ----------

    [Fact]
    public void Conversations_Search_FiltersAndCounts() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        r.Page.SearchText = "README";
        Assert.Single(r.Page.Rows);
        Assert.Equal("1 of 4 conversations", r.Page.Status);
        r.Page.SearchText = "retry upload"; // every word, any order
        Assert.Single(r.Page.Rows);
        r.Page.SearchText = "zzz";
        Assert.Empty(r.Page.Rows);
        Assert.Equal(ConversationsPage.NoMatchTitle, r.Page.EmptyStateText);
        Assert.Equal("0 of 4 conversations", r.Page.Status);
        // Clear search, on the empty state, brings every row back.
        var clear = (Button)r.Page.FindName("ClearSearchButton");
        Assert.Equal(Visibility.Visible, clear.Visibility);
        MainShellTests.Invoke(clear);
        Assert.Equal("", r.Page.SearchText);
        Assert.Equal(4, r.Page.Rows.Count);
        Assert.Equal("", r.Page.EmptyStateText);
        Assert.Equal("4 conversations", r.Page.Status);
    });

    [Fact]
    public void Conversations_ProfileFilter_ListsEachProfileOnce_AndFilters() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        Assert.Equal(["All profiles", "ci", "personal", "work"], r.Page.FilterItems);
        Assert.Equal("All profiles", r.Page.Filter);
        r.Page.Filter = "personal";
        Assert.Equal(2, r.Page.Rows.Count);
        Assert.All(r.Page.Rows, row => Assert.Equal("personal", row.Profile));
        Assert.Equal("2 of 4 conversations", r.Page.Status);
        r.Page.Filter = "All profiles";
        Assert.Equal(4, r.Page.Rows.Count);
    });

    [Fact]
    public void Conversations_SearchAndFilter_Combine() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        r.Page.Filter = "personal";
        r.Page.SearchText = "website";
        Assert.Single(r.Page.Rows);
        Assert.Equal(@"C:\src\website", r.Page.Rows[0].Folder);
    });

    [Fact]
    public void Conversations_Reload_KeepsTheSelection_AndTheFilter() => Sta.RunWpf(() =>
    {
        var list = Sample();
        using var r = new Rig(() => Task.FromResult<IReadOnlyList<Conversation>>(list));
        r.Loaded();
        r.Page.Filter = "personal";
        r.Page.Select(1);
        var chosen = r.Page.Selected!;
        _ = r.Page.ReloadAsync();
        Sta.DoEvents();
        Assert.Equal("personal", r.Page.Filter);
        Assert.Same(chosen, r.Page.Selected);
    });

    // ---------- Continue as ----------

    [Fact]
    public void ContinueAs_OffersEveryProfile_HomeOnlyIsolated() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        Assert.Equal(["personal (isolated)", "work", "work (isolated)"], r.Page.TargetItems.Select(t => t.Label));
    });

    [Fact]
    public void ContinueAs_FollowsTheSelection_UntilTheUserChooses() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        r.Page.Select(0); // a personal conversation: another profile is the default
        Assert.Equal("work", r.Page.Target!.Label);
        r.Page.Select(1); // a work one: the first target that isn't work
        Assert.Equal("personal (isolated)", r.Page.Target!.Label);
        r.Page.Target = r.Page.TargetItems.Single(t => t.Label == "work (isolated)"); // the user chooses
        r.Page.Select(0);
        Assert.Equal("work (isolated)", r.Page.Target!.Label); // no longer follows
    });

    [Fact]
    public void Continue_NeedsASelection() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        Assert.False(r.Page.ContinueEnabled);
        r.Page.Select(0);
        Assert.True(r.Page.ContinueEnabled);
    });

    // ---------- Continue ----------

    [Fact]
    public void Continue_CopiesToTheChosenTarget_AndSaysSo() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        r.Page.Select(0);
        _ = r.Page.ContinueForTest();
        Sta.DoEvents();
        var (conversation, target) = Assert.Single(r.Continued);
        Assert.Same(r.Page.Selected, conversation);
        Assert.Equal("work", target.Profile);
        Assert.Equal("Opened a new tab in work.", r.Page.Status);
        Assert.True(r.Page.StatusOk);
        Assert.True(r.Page.ContinueEnabled);
    });

    [Fact]
    public void Continue_BackedUp_SaysThePreviousCopyWasKept() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Continue = (_, _) => Task.FromResult(CopyOutcome.BackedUpAndCopied);
        r.Loaded();
        r.Page.Select(0);
        _ = r.Page.ContinueForTest();
        Sta.DoEvents();
        Assert.Equal("Opened a new tab in work. Its older copy of the conversation was kept as a .bak file.", r.Page.Status);
    });

    [Fact]
    public void Continue_Fails_ShowsTheWords_InRed_AndStaysUsable() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Continue = (_, _) => Task.FromException<CopyOutcome>(new ClauderooException("The folder C:\\gone no longer exists."));
        r.Loaded();
        r.Page.Select(0);
        _ = r.Page.ContinueForTest();
        Sta.DoEvents();
        Assert.Equal("The folder C:\\gone no longer exists.", r.Page.Status);
        Assert.False(r.Page.StatusOk); // the footer's error
        Assert.False(r.Page.Busy);
        Assert.True(r.Page.ContinueEnabled);
    });

    [Fact]
    public void Continue_WhileBusy_IsIgnored_AndDisablesTheButton() => Sta.RunWpf(() =>
    {
        var gate = new TaskCompletionSource<CopyOutcome>();
        using var r = new Rig();
        r.Continue = (_, _) => gate.Task;
        r.Loaded();
        r.Page.Select(0);
        _ = r.Page.ContinueForTest();
        Assert.True(r.Page.Busy);
        Assert.False(r.Page.ContinueEnabled);
        Assert.Equal("Copying the conversation to work…", r.Page.Status);
        _ = r.Page.ContinueForTest();
        Assert.Single(r.Continued);
        gate.SetResult(CopyOutcome.Copied);
        Sta.DoEvents();
        Assert.False(r.Page.Busy);
        Assert.True(r.Page.ContinueEnabled);
    });

    [Fact]
    public void Continue_Button_Click_Continues() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        r.Page.Select(0);
        MainShellTests.Invoke((Button)r.Page.FindName("GoButton"));
        Sta.DoEvents();
        Assert.Single(r.Continued);
    });

    [Fact]
    public void Continue_DoubleClickOnARow_Continues_ButNotOnTheEmptyList() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        var list = (ListView)r.Page.FindName("List");
        list.RaiseEvent(DoubleClick(list, list)); // not on a row
        Sta.DoEvents();
        Assert.Empty(r.Continued);
        r.Page.Select(0);
        var row = (ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        list.RaiseEvent(DoubleClick(list, row)); // a Direct event: the list raises its own, with the row as the original source
        Sta.DoEvents();
        Assert.Single(r.Continued);
    });

    [Fact]
    public void Continue_Enter_OnTheList_AndInSearch_Continues() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        r.Page.Select(0);
        var list = (ListView)r.Page.FindName("List");
        WpfWindowTestUtil.PressKey(list, Key.Enter);
        Sta.DoEvents();
        Assert.Single(r.Continued);
        r.Page.Select(1);
        WpfWindowTestUtil.PressKey((TextBox)r.Page.FindName("SearchBox"), Key.Enter);
        Sta.DoEvents();
        Assert.Equal(2, r.Continued.Count);
    });

    // ---------- the page contract ----------

    [Fact]
    public void Conversations_IsNeverDirty() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        var raised = 0;
        r.Page.DirtyChanged += () => raised++;
        r.Page.SearchText = "x";
        r.Page.Filter = "work";
        r.Page.Select(0);
        _ = r.Page.ContinueForTest();
        Sta.DoEvents();
        Assert.False(r.Page.IsDirty);
        Assert.True(r.Page.Save());
        r.Page.Revert();
        Assert.Equal(0, raised);
        Assert.Equal("Conversations", r.Page.Title);
    });

    [Fact]
    public void Conversations_IsRegisteredAsTheAppPage() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        ShellPages.Services = new ShellServices(pm) { TryRunning = _ => [] };
        Assert.IsType<ConversationsPage>(ShellPages.AppPage("conversations")());
    });

    [Fact]
    public void Conversations_Controls_HaveNamesAndAccessKeys() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        Assert.Equal("Search conversations", System.Windows.Automation.AutomationProperties.GetName((DependencyObject)r.Page.FindName("SearchBox")));
        Assert.Equal("Profile filter", System.Windows.Automation.AutomationProperties.GetName((DependencyObject)r.Page.FindName("FilterBox")));
        Assert.Equal("Conversations", System.Windows.Automation.AutomationProperties.GetName((DependencyObject)r.Page.FindName("List")));
        Assert.Equal("Continue as", System.Windows.Automation.AutomationProperties.GetName((DependencyObject)r.Page.FindName("AsBox")));
        Assert.Equal("Continue", System.Windows.Automation.AutomationProperties.GetName((DependencyObject)r.Page.FindName("GoButton")));
        // Continue with the Enter key cap (A-25), its access key on the C.
        var go = (Button)r.Page.FindName("GoButton");
        Assert.Equal("_Continue", Descendants<AccessText>(go).Single().Text);
        var labels = Descendants<Label>(r.Page).Select(l => l.Content as string).ToList();
        Assert.Contains("Continue _as", labels);
        // The search box and the filter have no visible label (A-22): Alt+S and Alt+P still reach them.
        r.Host.Activate();
        Sta.DoEvents();
        var scope = PresentationSource.FromVisual(r.Page);
        Assert.Contains("_Search", labels);
        Assert.Contains("_Profile", labels);
        Assert.True(AccessKeyManager.IsKeyRegistered(scope, "S"));
        AccessKeyManager.ProcessKey(scope, "S", false);
        Sta.DoEvents();
        Assert.True(((TextBox)r.Page.FindName("SearchBox")).IsKeyboardFocusWithin);
        AccessKeyManager.ProcessKey(scope, "P", false);
        Sta.DoEvents();
        Assert.True(((System.Windows.Controls.ComboBox)r.Page.FindName("FilterBox")).IsKeyboardFocusWithin);
    });

    [Fact]
    public void Conversations_Footer_ControlsOnTheRight_NeverClipped_StatusInTheShell() => Sta.RunWpf(() =>
    {
        // A-25, B-21: Continue as and Continue on the right, inside the page down to the window's minimum width (a page
        // of about 470); the count and a Continue's outcome are the shell footer's, so the page has no line of its own.
        foreach (var width in new[] { 900.0, 470.0 })
        {
            using var r = new Rig();
            r.Host.Width = width;
            r.Loaded();
            r.Page.Select(0);
            r.Page.UpdateLayout();
            Assert.Null(r.Page.FindName("StatusText"));
            var go = (Button)r.Page.FindName("GoButton");
            var right = go.TranslatePoint(new Point(go.ActualWidth, 0), r.Page).X;
            Assert.True(right <= r.Page.ActualWidth + 0.5, $"Continue is inside the page at {width}");
            Assert.Equal(r.Page.ActualWidth, right, 1.0); // on the right edge
            var asLeft = ((FrameworkElement)r.Page.FindName("AsBox")).TranslatePoint(new Point(0, 0), r.Page).X;
            Assert.True(asLeft >= 0, $"Continue as is inside the page at {width}");
            // The table's columns fit its card: no clipped header (First prompt), no horizontal scroll bar.
            var list = (ListView)r.Page.FindName("List");
            var columns = ((GridView)list.View).Columns.Sum(c => c.ActualWidth);
            Assert.True(columns <= list.ActualWidth, $"columns {columns} fit the table {list.ActualWidth} at {width}");
        }
    });

    [Fact]
    public void Conversations_Status_GoesToTheShellsFooter() => Sta.RunWpf(() =>
    {
        // B-21: hosted, the count and a Continue's outcome are the footer's, as every page's result; a failure is its error.
        using var r = new Rig(show: false);
        var shown = new List<(string Text, bool Problems)>();
        r.Services.ShowStatus = (page, text, problems, _, _) => { Assert.Same(r.Page, page); shown.Add((text, problems)); };
        WpfWindowTestUtil.ShowOffScreen(r.Host);
        r.Loaded();
        Assert.Equal(("4 conversations", false), shown[^1]);
        r.Continue = (_, _) => Task.FromException<CopyOutcome>(new ClauderooException("That folder no longer exists."));
        r.Page.Select(0);
        _ = r.Page.ContinueForTest();
        Sta.DoEvents();
        Assert.Equal(("That folder no longer exists.", true), shown[^1]);
    });

    [Fact]
    public void Conversations_TabOrder_SearchFilterListContinueAsContinue() => Sta.RunWpf(() =>
    {
        using var r = new Rig();
        r.Loaded();
        r.Page.Select(0);
        WpfWindowTestUtil.ActivateUntilActive(r.Host);
        var search = (TextBox)r.Page.FindName("SearchBox");
        Keyboard.Focus(search);
        Sta.DoEvents();
        var seen = new List<string>();
        for (var i = 0; i < 12 && seen.Count < 5; i++)
        {
            var focused = WpfWindowTestUtil.FocusedIn(r.Host) as DependencyObject;
            var name = Owner(focused, r.Page);
            if (name != null && (seen.Count == 0 || seen[^1] != name)) seen.Add(name);
            if (focused is UIElement u) WpfWindowTestUtil.TabFrom(u);
        }
        Assert.Equal(["SearchBox", "FilterBox", "List", "AsBox", "GoButton"], seen);
    });

    [Fact]
    public void Conversations_BothThemes_Render() => Sta.RunWpf(() =>
    {
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            using var r = new Rig();
            r.Loaded();
            r.Page.Select(0);
            Sta.DoEvents();
            Assert.True(r.Page.ActualWidth > 0 && r.Page.ActualHeight > 0);
            Assert.Equal(4, r.Page.Rows.Count);
        }
        ThemeService.Apply(AppTheme.Light);
    });

    // ---------- in the main window, and the tray's entry point ----------

    [Fact]
    public void Window_OpensOnTheConversationsPage_WithTheServicesSeams() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var loads = 0;
        var services = new ShellServices(pm)
        {
            TryRunning = _ => [],
            LoadConversations = () => { loads++; return Task.FromResult<IReadOnlyList<Conversation>>(Sample()); },
        };
        var w = new MainWindow(services, new FakePrompts());
        try
        {
            MainShellTests.Show(w);
            w.Open(page: "conversations");
            Sta.DoEvents();
            var page = Assert.IsType<ConversationsPage>(w.Model.Page);
            Assert.Equal(1, loads);
            Assert.Equal(4, page.Rows.Count);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void ShowConversations_OpensTheMainWindowOnThePage_WithTheTraySeams() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var readyAsked = 0;
        var continued = 0;
        var loads = 0;
        // The tray hands its conversation seams in with the services, once, at start.
        UiWindows.Init(new ShellServices(pm)
        {
            TryRunning = _ => [],
            LoadConversations = () => { loads++; return Task.FromResult<IReadOnlyList<Conversation>>(Sample()); },
            ContinueConversation = (_, _) => { continued++; return Task.FromResult(CopyOutcome.Copied); },
        });
        try
        {
            UiWindows.ShowConversations(() => { readyAsked++; return true; });
            Sta.DoEvents();
            var w = Assert.IsType<MainWindow>(UiWindows.Main);
            Assert.Equal(1, readyAsked); // not open yet: the config check runs
            var page = Assert.IsType<ConversationsPage>(w.Model.Page);
            Assert.Equal(4, page.Rows.Count);
            page.Select(0);
            _ = page.ContinueForTest();
            Sta.DoEvents();
            Assert.Equal(1, continued);
            // Open already: it just comes to the front, without the check.
            UiWindows.ShowConversations(() => { readyAsked++; return true; });
            Sta.DoEvents();
            Assert.Same(w, UiWindows.Main);
            Assert.Equal(1, readyAsked);
            Assert.Equal(2, loads); // showing it again re-read the list
        }
        finally
        {
            UiWindows.Main?.Close();
            UiWindows.Main = null;
        }
    });

    [Fact]
    public void Conversations_NavigatedAwayMidLoad_DoesNotUpdateTheDeadPage() => Sta.RunWpf(() =>
    {
        var gate = new TaskCompletionSource<IReadOnlyList<Conversation>>();
        using var r = new Rig(() => gate.Task);
        r.Page.Load(null);
        Assert.Equal("Looking for conversations…", r.Page.Status);
        r.Host.Content = null; // the shell drops the page: Unloaded
        Sta.DoEvents();
        gate.SetResult(Sample());
        Sta.DoEvents();
        Assert.Empty(r.Page.Rows);
        Assert.Equal("Looking for conversations…", r.Page.Status);
    });

    [Fact]
    public void Conversations_SubtitleIsTheShells_NotThePagesOwn() => Sta.RunWpf(() =>
    {
        // A-21: the shell's subline says it under the page's name, so the page doesn't say it again.
        using var r = new Rig();
        r.Loaded();
        Assert.Equal("Pick one to continue, in any profile", MainShellModel.AppPageSubline("conversations"));
        Assert.DoesNotContain("Pick one to continue, in any profile", Descendants<TextBlock>(r.Page).Select(t => t.Text));
    });

    [Fact]
    public void ShowConversations_ConfigNotReady_OpensNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        UiWindows.ShowConversations(() => false);
        Assert.Null(UiWindows.Main);
    });

    // ---------- helpers ----------


    private static MouseButtonEventArgs DoubleClick(object _, object original) =>
        new(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent, Source = original };

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    // The page's named control the element is in (or is).
    private static string? Owner(DependencyObject? element, ConversationsPage page)
    {
        foreach (var name in new[] { "SearchBox", "FilterBox", "List", "AsBox", "GoButton" })
            if (page.FindName(name) is DependencyObject c && MainWindow.IsInside(element, c)) return name;
        return null;
    }
}
