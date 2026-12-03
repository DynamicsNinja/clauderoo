using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Clauderoo.Tray;
using WpfButton = System.Windows.Controls.Button;

namespace Clauderoo.Core.Tests;

/// <summary>
/// The main window's layout polish (audit B): nothing clips at the minimum width, the scroll bar has its own gutter,
/// every page's result is the footer's, and the header, tabs and command bar behave as the design system says.
/// </summary>
[Collection(WpfCollection.Name)]
public class MainWindowPolishTests
{
    static readonly DateTime Now = new(2026, 11, 19, 10, 0, 0);

    static (ProfileManager, TempHome) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        pm.Map("work", @"C:\src\app");
        return (pm, home);
    }

    /// <summary>A page that saves through the footer, and reports through the shell.</summary>
    sealed class FooterPage(string title) : IShellPage
    {
        private bool _dirty;
        public string Title { get; } = title;
        public bool IsDirty
        {
            get => _dirty;
            set { _dirty = value; DirtyChanged?.Invoke(); }
        }
        public bool HasFooterSave => true;
        public event Action? DirtyChanged;
        public void Load(string? profile) { }
        public bool Save() { IsDirty = false; return true; }
        public void Revert() => IsDirty = false;
    }

    static MainWindow Open(ProfileManager pm, double width, string profile, string page, Func<string, IShellPage>? tab = null)
    {
        var w = MainShellTests.NewWindow(pm, tab: tab);
        w.Width = width;
        MainShellTests.Show(w);
        w.Open(profile, page);
        Sta.DoEvents();
        w.UpdateLayout();
        Sta.DoEvents();
        return w;
    }

    // The element's bounds in the window.
    static Rect Bounds(FrameworkElement e, Visual root) =>
        e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    [Fact]
    public void Folders_ActionBar_NeverClips_AtTheMinimumWidth_AndIsOneLineWhenItFits() => Sta.RunWpf(() =>
    {
        // B-03: at MinWidth the five buttons need more than the card has; the open group goes under the edit group.
        var (pm, home) = Make();
        using var _h = home;
        var w = Open(pm, 760, "work", "folders");
        try
        {
            Assert.Equal(760, w.ActualWidth);
            var page = Assert.IsType<FoldersPage>(w.Model.Page);
            Assert.True(page.ActionsWrapped);
            var card = Bounds(page.Table, w);
            foreach (var b in new[] { page.AddButton, page.RemoveButton, page.ShortcutButton, page.TerminalButton, page.CodeButton })
            {
                var r = Bounds(b, w);
                Assert.True(b.ActualWidth >= b.DesiredSize.Width - b.Margin.Left - b.Margin.Right - 0.5, $"{b.Content} is squeezed");
                Assert.True(r.Right <= card.Right + 0.5, $"{b.Content} ends at {r.Right}, past the card's {card.Right}");
            }
            // The tab order is still the visual order: the edit group, then Open in terminal and Open in VS Code.
            Assert.True(Bounds(page.TerminalButton, w).Top > Bounds(page.AddButton, w).Top);

            w.Width = 1280;
            Sta.DoEvents();
            w.UpdateLayout();
            Sta.DoEvents();
            Assert.False(page.ActionsWrapped);
            Assert.Equal(Bounds(page.AddButton, w).Top, Bounds(page.CodeButton, w).Top, tolerance: 1.0);
            Assert.Equal(Bounds(page.CodeButton, w).Right, Bounds(page.Table, w).Right - 13, tolerance: 1.0); // 12 padding + 1 edge
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Header_AtTheMinimumWidth_KeepsTheNameAndPills_AndSetAsDefaultIsItsStar() => Sta.RunWpf(() =>
    {
        // B-18: the right-hand buttons used to push the pills off and trim the name.
        var (pm, home) = Make();
        using var _h = home;
        var w = Open(pm, 760, "work", "account");
        try
        {
            Assert.True(w.HeaderIsCompact);
            Assert.Equal(Visibility.Visible, w.DefaultButton.Visibility);
            Assert.Equal(w.DefaultButton.ActualHeight, w.DefaultButton.ActualWidth, tolerance: 1.0); // the star alone, square
            Assert.Equal("Set as default", MainShellTests.AutomationProperties(w.DefaultButton)); // still named
            Assert.Equal("Set as default", w.DefaultButton.ToolTip);
            Assert.True(w.HeaderTitle.ActualWidth >= w.HeaderTitle.DesiredSize.Width - 0.5);
            var title = Bounds(w.HeaderTitle, w);
            var buttons = Bounds(w.DefaultButton, w);
            Assert.True(title.Right < buttons.Left);

            w.Width = 1280;
            Sta.DoEvents();
            w.UpdateLayout();
            Assert.False(w.HeaderIsCompact);
            Assert.True(w.DefaultButton.ActualWidth > 80); // with its words again
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Header_OnTheDefaultProfile_HasNoDefaultButton_AndAnAppPageHasNoBlankSubline() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var w = Open(pm, 960, "personal", "account");
        try
        {
            Assert.Equal(Visibility.Collapsed, w.DefaultButton.Visibility); // B-28: the pill and the ★ say it
            Assert.Contains("Default", w.Model.Labels);
            w.Open(null, "settings");
            Sta.DoEvents();
            Assert.Equal("", w.Model.HeaderSubline);
            Assert.Equal(Visibility.Collapsed, w.HeaderSub.Visibility); // B-15
            w.Open(null, "conversations");
            Sta.DoEvents();
            Assert.Equal("Pick one to continue, in any profile", w.Model.HeaderSubline); // A-21
            Assert.Equal(Visibility.Visible, w.HeaderSub.Visibility);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Page_HasAScrollBarGutter_AndOpensAtItsTop() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var w = MainShellTests.NewWindow(pm);
        w.Height = 520;
        MainShellTests.Show(w);
        try
        {
            w.Open(null, "settings");
            Sta.DoEvents();
            w.UpdateLayout();
            // B-14: the page ends 24 left of the scroll viewer's edge, where the bar is drawn.
            var scroller = Bounds(w.PageScroller, w);
            var page = Bounds(w.PageHost, w);
            Assert.Equal(scroller.Right - 24, page.Right, tolerance: 1.0);
            Assert.True(w.PageScroller.ScrollableHeight > 0);

            // B-20: scrolled down, another page opens at its top.
            w.PageScroller.ScrollToEnd();
            Sta.DoEvents();
            Assert.True(w.PageScroller.VerticalOffset > 0);
            w.Open(null, "auto-switch");
            Sta.DoEvents();
            Assert.Equal(0, w.PageScroller.VerticalOffset);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Footer_OnAPageThatSavesThere_KeepsSaveAndRevert_DisabledUntilAnEdit() => Sta.RunWpf(() =>
    {
        // B-26: the footer doesn't grow on the first keystroke.
        var (pm, home) = Make();
        using var _h = home;
        FooterPage? page = null;
        var w = Open(pm, 960, "work", "account", tab: k => page = new FooterPage(k));
        try
        {
            Assert.Equal(Visibility.Visible, w.SaveButton.Visibility);
            Assert.Equal(Visibility.Visible, w.RevertButton.Visibility);
            Assert.False(w.SaveButton.IsEnabled);
            Assert.False(w.RevertButton.IsEnabled);
            var height = w.Footer.ActualHeight;
            page!.IsDirty = true;
            Sta.DoEvents();
            w.UpdateLayout();
            Assert.True(w.SaveButton.IsEnabled);
            Assert.True(w.RevertButton.IsEnabled);
            Assert.Equal(height, w.Footer.ActualHeight);
            // Revert, then Save: the primary is the rightmost, and Tab follows that order.
            Assert.True(Bounds(w.RevertButton, w).Right < Bounds(w.SaveButton, w).Left);
            page.IsDirty = false; // nothing to ask about on close
        }
        finally { w.Close(); }
    });

    [Fact]
    public void PageResults_ShowInTheFooter_AndGoWithThePage() => Sta.RunWpf(() =>
    {
        // B-21: a page's result is the shell's result line, not a line at the bottom of the page.
        var (pm, home) = Make();
        using var _h = home;
        var w = Open(pm, 960, "work", "account");
        try
        {
            var account = Assert.IsType<AccountPage>(w.Model.Page);
            account.ResetStartDirButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Sta.DoEvents();
            Assert.Equal("work's sessions now start in your user folder.", w.Model.Status);
            Assert.Equal(Visibility.Visible, w.StatusText.Visibility);
            Assert.Equal(Visibility.Collapsed, account.ResultBlock.Visibility);

            w.Open("work", "sharing");
            Sta.DoEvents();
            Assert.Equal("", w.Model.Status); // the result went with its page
        }
        finally { w.Close(); }
    });

    [Fact]
    public void PageResults_AClearFromAPage_LeavesTheShellsOwnResult() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var w = Open(pm, 960, "work", "account");
        try
        {
            var services = (ShellServices)typeof(MainWindow)
                .GetField("_s", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(w)!;
            services.ShowStatus!(w.Model.Page!, "Done.", false, null);
            Assert.Equal("Done.", w.Model.Status);
            services.ShowStatus!(new object(), "", false, null); // another page's clear: ignored
            Assert.Equal("Done.", w.Model.Status);
            services.ShowStatus!(w.Model.Page!, "", false, null);
            Assert.Equal("", w.Model.Status);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void CommandBar_SaysWhenNothingMatches() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var w = Open(pm, 960, "work", "account");
        try
        {
            w.OpenCommandBar();
            Assert.Equal(Visibility.Collapsed, w.CommandBarEmpty.Visibility);
            w.CommandBarSearch.Text = "zzzz-nothing";
            Sta.DoEvents();
            Assert.Empty(w.CommandBarResults.Items);
            Assert.Equal(Visibility.Visible, w.CommandBarEmpty.Visibility);
            Assert.Equal("No profile, folder or page matches 'zzzz-nothing'.", w.CommandBarEmpty.Text);
            w.CommandBarSearch.Text = "work";
            Sta.DoEvents();
            Assert.Equal(Visibility.Collapsed, w.CommandBarEmpty.Visibility);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void CommandBarButton_StartsOnThePageColumn_AndStaysClearOfTheCaptionButtons() => Sta.RunWpf(() =>
    {
        // B-25: it floated between the title and the window's centre.
        var (pm, home) = Make();
        using var _h = home;
        foreach (var width in new double[] { 760, 960 })
        {
            var w = Open(pm, width, "work", "account");
            try
            {
                w.AlignCommandBarButton();
                w.UpdateLayout();
                var button = Bounds(w.CommandBarButton, w);
                Assert.Equal(Bounds(w.MainArea, w).Left, button.Left, tolerance: 1.0);
                Assert.True(button.Right <= w.ActualWidth - 3 * 46, $"at {width}: ends at {button.Right}");
            }
            finally { w.Close(); }
        }
    });

    [Fact]
    public void Tabs_DontMove_WhenTheSelectedOneTurnsBold() => Sta.RunWpf(() =>
    {
        // B-27: each tab reserves its SemiBold width.
        var (pm, home) = Make();
        using var _h = home;
        var w = Open(pm, 960, "work", "account");
        try
        {
            double SharingLeft()
            {
                var item = (ListBoxItem)w.TabList.ItemContainerGenerator.ContainerFromIndex(w.TabList.Items.Count - 1);
                return Bounds(item, w).Left;
            }
            var before = SharingLeft();
            w.Open("work", "folders");
            Sta.DoEvents();
            w.UpdateLayout();
            Assert.Equal(before, SharingLeft(), tolerance: 0.01);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Environment_EmptyTable_HugsItsRow_AndSaysHowToAdd() => Sta.RunWpf(() =>
    {
        // B-23: no 120 px of empty card; a line under the empty row instead.
        var (pm, home) = Make();
        using var _h = home;
        var page = new EnvironmentPage(new ShellServices(pm) { TryRunning = _ => [] }) { ShowError = _ => { } };
        page.Load("work");
        Assert.True(page.EmptyHintShown);
        Assert.Equal(0, page.TableForTest.MinHeight);
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["HTTPS_PROXY"] = "http://proxy" });
        page.Load("work");
        Assert.False(page.EmptyHintShown);
    });

    [Fact]
    public void Sharing_Rows_UseNamesInWords_AndAClickOnTheRowToggles() => Sta.RunWpf(() =>
    {
        // B-22: whole-row switches named in words, with the folder or file in the note.
        var row = new SharingToggleRow(new SharedItemStatus("output-styles", SharedKind.Folder, ShareState.Shared, [], false, true), "work");
        Assert.Equal("Output styles", row.DisplayName);
        Assert.StartsWith("output-styles · ", row.Detail);
        Assert.Equal("Choose what's shared: Output styles", row.ChooseName);
        Assert.Equal("my-extra", SharingText.DisplayName("my-extra"));

        var (pm, home) = Make();
        using var _h = home;
        var page = new SharingPage(new ShellServices(pm) { TryRunning = _ => [] });
        page.Load("work");
        var w = new SharingTestHost { Content = page, Width = 760, Height = 700 };
        WpfWindowTestUtil.ShowOffScreen(w);
        try
        {
            Sta.DoEvents();
            var rows = WpfWindowTestUtil.Descendants<Wpf.Ui.Controls.ToggleSwitch>(page)
                .Where(t => System.Windows.Automation.AutomationProperties.GetName(t).Length > 0).ToList();
            Assert.NotEmpty(rows);
            var style = page.FindResource("GroupToggleRow");
            Assert.All(rows, t => Assert.Same(style, t.Style)); // the whole row is the switch
            Assert.Contains(rows, t => System.Windows.Automation.AutomationProperties.GetName(t) == "Output styles");
        }
        finally { w.Content = null; w.Close(); }
    });
}
