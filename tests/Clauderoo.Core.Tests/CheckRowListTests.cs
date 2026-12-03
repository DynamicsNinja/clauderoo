using System.Windows;
using System.Windows.Automation;
using Clauderoo.Core;
using Clauderoo.Tray;
using static Clauderoo.Core.Tests.WpfWindowTestUtil;

namespace Clauderoo.Core.Tests;

// The themed list of check rows (Check this PC now; the Vertex "Check setup" results in Task 10).
[Collection(WpfCollection.Name)]
public class CheckRowListTests
{
    private static CheckItem Ok(string label, string? key = null) => new(CheckStatus.Ok, label, null) { Key = key ?? label };
    private static CheckItem Fail(string label, string? detail = null) => new(CheckStatus.Fail, label, "Fix it like this", detail) { Key = label };
    private static CheckItem Warn(string label) => new(CheckStatus.Warn, label, "Not ideal") { Key = label };

    private static List<CheckItem> Rows(int done)
    {
        var keys = new[] { "gcloud", "signin", "gac", "iam", "leftovers", "claude", "model:sonnet", "model:opus", "model:haiku" };
        return keys.Select((k, i) => new CheckItem(i < done ? CheckStatus.Ok : CheckStatus.Running,
            $"Check {k} with a label long enough to wrap onto a second line in a narrow list", "Some hint text") { Key = k }).ToList();
    }

    // A window around the list, as a window gives it room: narrow, with a height cap so a long list scrolls.
    private static (Window w, CheckRowList list) Host()
    {
        var list = new CheckRowList { MaxContentHeight = 120 };
        var w = new Window { Content = list, Width = 320, Height = 220, WindowStyle = WindowStyle.None };
        ShowOffScreen(w);
        return (w, list);
    }

    [Fact]
    public void Finished_ProblemsFirst_PassedChecksFold() => Sta.RunWpf(() =>
    {
        var list = new CheckRowList();
        list.SetItems([Ok("A"), Ok("B"), Warn("W"), Fail("F"), new CheckItem(CheckStatus.Skipped, "S", "Skipped") { Key = "S" }]);

        Assert.Equal(["F", "W", "", "S"], list.RowsForTest.Select(r => r.Label));
        Assert.Equal([StateSymbols.Error, StateSymbols.Warning, StateSymbols.Success, StateSymbols.Skipped], list.RowsForTest.Select(r => r.Glyph));
        Assert.Equal(["Fail", "Warn", "Ok", "Skip"], list.RowsForTest.Select(r => r.Kind));
        Assert.Equal("2 checks passed", list.RowsForTest[2].SummaryText);
        Assert.Equal(Wpf.Ui.Controls.SymbolRegular.ChevronRight24, list.RowsForTest[2].Chevron);
        Assert.True(list.RowsForTest[2].IsSummary);
    });

    [Fact]
    public void SingleOk_IsNotFolded() => Sta.RunWpf(() =>
    {
        var list = new CheckRowList();
        list.SetItems([Ok("A"), Fail("F")]);
        Assert.Equal(["F", "A"], list.RowsForTest.Select(r => r.Label));
        Assert.DoesNotContain(list.RowsForTest, r => r.IsSummary);
    });

    [Fact]
    public void Summary_OpensAndFoldsThePassedChecks_InPlace() => Sta.RunWpf(() =>
    {
        var list = new CheckRowList();
        list.SetItems([Ok("A"), Ok("B"), Fail("F")]);
        var summary = list.RowsForTest[1];

        list.ToggleSummaryForTest();
        Assert.Equal(["F", "", "A", "B"], list.RowsForTest.Select(r => r.Label));
        Assert.Same(summary, list.RowsForTest[1]); // the row keeps its place, so it keeps the focus
        Assert.Equal(Wpf.Ui.Controls.SymbolRegular.ChevronDown24, summary.Chevron);
        Assert.Contains("(expanded)", summary.AccessName);

        list.ToggleSummaryForTest();
        Assert.Equal(["F", ""], list.RowsForTest.Select(r => r.Label));
        Assert.Contains("(collapsed)", summary.AccessName);
    });

    [Fact]
    public void Details_AreBehindTheirOwnLink() => Sta.RunWpf(() =>
    {
        var list = new CheckRowList();
        list.SetItems([Fail("F", "exit code 7")]);
        var row = list.RowsForTest[0];

        Assert.Equal(Visibility.Visible, row.LinkVisible);
        Assert.Equal("Show details", row.LinkText);
        Assert.Equal(Visibility.Collapsed, row.DetailVisible);

        row.DetailOpen = true;
        Assert.Equal("Hide details", row.LinkText);
        Assert.Equal(Visibility.Visible, row.DetailVisible);
        Assert.Equal("exit code 7", row.Detail);

        list.SetItems([Ok("A")]);
        Assert.Equal(Visibility.Collapsed, list.RowsForTest[0].LinkVisible); // no detail, no link
        Assert.Equal(Visibility.Collapsed, list.RowsForTest[0].HintVisible);
    });

    [Fact]
    public void Live_KeepsCheckOrder_NothingFolds_AndHintsSayWhatIsHappening() => Sta.RunWpf(() =>
    {
        var model = new CheckProgressModel();
        model.Apply(new CheckItem(CheckStatus.Pending, "gcloud installed", null) { Key = "gcloud" });
        model.Apply(new CheckItem(CheckStatus.Pending, "Sign-in", null) { Key = "signin" });
        model.Apply(new CheckItem(CheckStatus.Ok, "gcloud installed", null) { Key = "gcloud" });
        model.Apply(new CheckItem(CheckStatus.Running, "Sign-in", null) { Key = "signin" });
        var list = new CheckRowList();
        list.SetItems(model);

        Assert.Equal(["gcloud installed", "Sign-in"], list.RowsForTest.Select(r => r.Label));
        Assert.DoesNotContain(list.RowsForTest, r => r.IsSummary);
        Assert.Equal(["Ok", "Wait"], list.RowsForTest.Select(r => r.Kind));
        Assert.Equal("Testing…", list.RowsForTest[1].Hint);
        Assert.Equal(StateSymbols.Pending, list.RowsForTest[1].Glyph);
    });

    [Fact]
    public void Live_RowsFillInWhereTheyAre_KeepingOpenDetails() => Sta.RunWpf(() =>
    {
        var list = new CheckRowList();
        var before = new CheckItem(CheckStatus.Fail, "A", null, "raw") { Key = "a" };
        var waiting = new CheckItem(CheckStatus.Pending, "B", "Checking…") { Key = "b" };
        list.SetItems([before, waiting], live: true);
        var first = list.RowsForTest[0];
        first.DetailOpen = true;

        list.SetItems([before, waiting with { Status = CheckStatus.Ok, Hint = null }], live: true);

        Assert.Same(first, list.RowsForTest[0]); // not rebuilt
        Assert.True(first.DetailOpen);
        Assert.Equal("Ok", list.RowsForTest[1].Kind);
    });

    [Fact]
    public void Results_AreTheCliLines_InShownOrder_AndRowsAreNamedLikeThem() => Sta.RunWpf(() =>
    {
        var list = new CheckRowList();
        var items = new List<CheckItem> { Ok("A"), Fail("F", "raw detail"), Ok("B") };
        list.SetItems(items);

        var expected = string.Join(Environment.NewLine,
            new[] { items[1], items[0], items[2] }.Select(CheckItemFormatter.Format));
        Assert.Equal(expected, list.ResultsText);
        Assert.Equal(CheckItemFormatter.Format(items[1]), list.RowsForTest[0].AccessName);
        Assert.Equal(3, list.Count);
    });

    [Fact]
    public void Shown_RowsAreOnScreen_AndTheListIsNamed() => Sta.RunWpf(() =>
    {
        var (w, list) = Host();
        try
        {
            Assert.Equal("Check results", AutomationProperties.GetName(list));
            list.SetItems([Ok("Claude Code installed"), Fail("gcloud missing", "x")]);
            Sta.DoEvents();
            var texts = Descendants<System.Windows.Controls.TextBlock>(list).Select(t => t.Text).ToList();
            Assert.Contains("Claude Code installed", texts);
            Assert.Contains("gcloud missing", texts);
            var marks = Descendants<DecorativeSymbol>(list).Select(g => g.Symbol).ToList();
            Assert.Contains(StateSymbols.Error, marks);
            Assert.Contains(StateSymbols.Success, marks);
            Assert.Contains("Show details", texts.Concat(Descendants<System.Windows.Controls.Button>(list).Select(b => b.Content as string ?? "")));
        }
        finally { w.Close(); }
    });

    // ---- the list follows a running check (ported from the WinForms CheckListView's scroll tests) ----

    [Fact]
    public void Live_FollowsWaitingRows_WhenUserHasNotScrolled() => Sta.RunWpf(() =>
    {
        var (w, list) = Host();
        try
        {
            list.SetItems(Rows(0), live: true);
            Sta.DoEvents();
            list.SetItems(Rows(6), live: true);
            Sta.DoEvents();
            Assert.True(list.ScrollOffset > 0); // moved down to the rows still running
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Live_UserScrolledUp_IsNotPulledBack() => Sta.RunWpf(() =>
    {
        var (w, list) = Host();
        try
        {
            list.SetItems(Rows(6), live: true);
            Sta.DoEvents();
            list.UserScrollBy(-100_000); // the user scrolls to the top to read a finished row
            Assert.Equal(0, list.ScrollOffset);
            list.SetItems(Rows(7), live: true); // another check finishes
            Sta.DoEvents();
            list.SetItems(Rows(8), live: true);
            Sta.DoEvents();
            Assert.Equal(0, list.ScrollOffset);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void NewLiveRun_FollowsAgain() => Sta.RunWpf(() =>
    {
        var (w, list) = Host();
        try
        {
            list.SetItems(Rows(6), live: true);
            Sta.DoEvents();
            list.UserScrollBy(-100_000);
            list.SetItems(Rows(9), live: false); // check finished
            Sta.DoEvents();
            Assert.Equal(0, list.ScrollOffset); // the finished list starts at the top
            list.SetItems(Rows(0), live: true);  // next check starts
            Sta.DoEvents();
            list.SetItems(Rows(6), live: true);
            Sta.DoEvents();
            Assert.True(list.ScrollOffset > 0);
        }
        finally { w.Close(); }
    });
}
