using Clauderoo.Core;
using Clauderoo.Tray;
using static Clauderoo.Core.Tests.WpfWindowTestUtil;

namespace Clauderoo.Core.Tests;

// The Problems window: plain-language titles, what the Fix does, the original text on demand, recent messages.
[Collection(WpfCollection.Name)]
public class ProblemsFormTests
{
    private static readonly Problem Fixable = new("work", "work's skills folder is its own", "work: skills is a real folder, not shared", ProblemFix.ShareAgain);
    private static readonly Problem Severe = new("", "Claude's settings are damaged", "settings.json: bad json at 3", null);

    private static ProblemsForm Make(Func<Problem, Task<FixOutcome>>? fix = null, Action? manage = null) =>
        new(fix ?? (_ => Task.FromResult(new FixOutcome(true, "Done."))), manage ?? (() => { }));

    // The fix completes at once, so the window's awaits don't need the dispatcher.
    private static void Wait(Task t) => t.GetAwaiter().GetResult();

    [Fact]
    public void NoProblems_SaysSo_WithoutAList() => Sta.RunWpf(() =>
    {
        var w = Make();
        Assert.False(w.ListVisibleForTest);
        Assert.True(w.EmptyVisibleForTest);
        Assert.Equal("No problems — every profile is in sync.", w.EmptyTextForTest);
        Assert.Equal("clauderoo checks your profiles every time Claude's settings change.", w.SummaryForTest);
        Assert.False(w.ActionsVisibleForTest);
        Assert.Equal("Recent messages", w.Title);
        Assert.IsAssignableFrom<ClauderooWindow>(w);
    });

    [Fact]
    public void Problems_AreListed_TheFirstIsSelected_AndExplained() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable, Severe]);

        Assert.True(w.ListVisibleForTest);
        Assert.False(w.EmptyVisibleForTest);
        Assert.Equal([Fixable.Title, Severe.Title], w.TitlesForTest);
        Assert.Equal([StateSymbols.Warning, StateSymbols.Error], w.GlyphsForTest); // amber when there is a fix, red when there is none
        Assert.Equal($"{TrayText.Problems(2)} from the last sync. Select one to see what clauderoo can do.", w.SummaryForTest);
        Assert.Equal(Fixable.Title, w.SelectedTitleForTest);
        Assert.Equal(TrayText.Explain(Fixable), w.ExplainForTest);
        Assert.Equal((true, "_Share it again", true), w.FixForTest); // WinForms "&" access key as WPF "_"
    });

    [Fact]
    public void SelectingAProblemWithoutAFix_HidesTheFixButton() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable, Severe]);
        w.SelectForTest(1);
        Assert.False(w.FixForTest.Visible);
        Assert.Equal(TrayText.Explain(Severe), w.ExplainForTest);
        Assert.True(w.ActionsVisibleForTest);
    });

    [Fact]
    public void NewList_KeepsTheSelectionOnTheSameProblem() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable, Severe]);
        w.SelectForTest(1);
        w.SetProblems([Fixable, new Problem("ci", "Another", "x", null), Severe]);
        Assert.Equal(Severe.Title, w.SelectedTitleForTest);

        w.SetProblems([Fixable]); // the selected one went: back to the first
        Assert.Equal(Fixable.Title, w.SelectedTitleForTest);

        w.SetProblems([]);
        Assert.Null(w.SelectedTitleForTest);
        Assert.True(w.EmptyVisibleForTest);
    });

    [Fact]
    public void ConfigError_SaysSoInsteadOfNoProblems() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable]);
        w.ShowConfigError("Your clauderoo settings can't be read");

        Assert.Equal("Your clauderoo settings can't be read.", w.SummaryForTest);
        Assert.True(w.EmptyVisibleForTest);
        Assert.Equal("Problems can't be checked until this is sorted out. Click the clauderoo tray icon for options.", w.EmptyTextForTest);
        Assert.Empty(w.TitlesForTest);
        Assert.False(w.ActionsVisibleForTest);
    });

    [Fact]
    public void TechnicalDetails_AreBehindTheLink() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable]);
        Assert.False(w.DetailsVisibleForTest);
        Assert.Equal("Show technical details", w.ToggleTextForTest);

        w.ToggleForTest();
        Assert.True(w.DetailsVisibleForTest);
        Assert.Equal(Fixable.Detail, w.DetailsForTest);
        Assert.Equal("Hide technical details", w.ToggleTextForTest);

        w.ToggleForTest();
        Assert.False(w.DetailsVisibleForTest);
    });

    [Fact]
    public void Fix_RunsOnTheSelectedProblem_AndShowsTheOutcome() => Sta.RunWpf(() =>
    {
        Problem? fixedProblem = null;
        var w = Make(p => { fixedProblem = p; return Task.FromResult(new FixOutcome(true, "work now shares skills.")); });
        w.SetProblems([Fixable]);

        Wait(w.FixForTestAsync());

        Assert.Equal(Fixable, fixedProblem);
        Assert.Equal("work now shares skills.", w.StatusForTest);
        Assert.True(w.StatusOkForTest);
        Assert.True(w.FixForTest.Enabled);

        var bad = Make(_ => Task.FromResult(new FixOutcome(false, "Still a real folder.")));
        bad.SetProblems([Fixable]);
        Wait(bad.FixForTestAsync());
        Assert.Equal("Still a real folder.", bad.StatusForTest);
        Assert.False(bad.StatusOkForTest);
    });

    [Fact]
    public void Fix_ThatThrows_SaysItCouldNotFixIt() => Sta.RunWpf(() =>
    {
        var w = Make(_ => throw new IOException("locked"));
        w.SetProblems([Fixable]);
        Wait(w.FixForTestAsync());
        Assert.Equal("Couldn't fix it: locked", w.StatusForTest);
        Assert.False(w.StatusOkForTest);
        Assert.True(w.FixForTest.Enabled);
    });

    [Fact]
    public void Fix_IsOffWhileItRuns() => Sta.RunWpf(() =>
    {
        var gate = new TaskCompletionSource<FixOutcome>();
        var calls = 0;
        var w = Make(_ => { calls++; return gate.Task; });
        w.SetProblems([Fixable]);

        var running = w.FixForTestAsync();
        Assert.False(w.FixForTest.Enabled);
        Assert.Equal("Fixing…", w.StatusForTest);
        Wait(w.FixForTestAsync()); // a second click while busy does nothing
        Assert.Equal(1, calls);

        gate.SetResult(new FixOutcome(true, "ok"));
        Wait(running);
        Assert.True(w.FixForTest.Enabled);
    });

    [Fact]
    public void ChoosingAnotherProblem_ClearsTheResultLine() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable, Severe]);
        Wait(w.FixForTestAsync());
        Assert.Equal("Done.", w.StatusForTest);
        w.SelectForTest(1);
        Assert.Equal("", w.StatusForTest);
    });

    [Fact]
    public void RecentMessages_ListedWithBullets_OnlyTheLastEight() => Sta.RunWpf(() =>
    {
        var w = Make();
        Assert.Equal("", w.RecentForTest);

        w.AddRecent(Enumerable.Range(1, 6).Select(i => $"line {i}"));
        w.AddRecent(Enumerable.Range(7, 4).Select(i => $"line {i}"));

        var lines = w.RecentForTest.Split(Environment.NewLine);
        Assert.Equal(8, lines.Length);
        Assert.Equal("• line 3", lines[0]);
        Assert.Equal("• line 10", lines[^1]);
    });

    [Fact]
    public void OpenManageProfiles_CallsBack() => Sta.RunWpf(() =>
    {
        var opened = 0;
        var w = Make(manage: () => opened++);
        w.ManageForTest();
        Assert.Equal(1, opened);
    });

    [Fact]
    public void CopyText_IsTitleProfileAndWhatClauderooSaw()
    {
        Assert.Equal("work's skills folder is its own\r\nProfile: work\r\nWhat clauderoo saw:\r\nwork: skills is a real folder, not shared",
            ProblemsForm.CopyText(Fixable));
        Assert.Equal("Claude's settings are damaged\r\nWhat clauderoo saw:\r\nsettings.json: bad json at 3", ProblemsForm.CopyText(Severe));
    }

    [Fact]
    public void ShownAndClosed_TracksIsDisposedAndVisible() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable, Severe]);
        Assert.False(w.IsDisposed);
        Assert.False(w.Visible);

        ShowOffScreen(w);
        Assert.True(w.Visible);
        // The rows reach the screen.
        var texts = Descendants<System.Windows.Controls.TextBlock>(w).Select(t => t.Text).ToList();
        Assert.Contains(Fixable.Title, texts);

        w.Close();
        Assert.True(w.IsDisposed);
        Assert.False(w.Visible);
    });

    [Fact]
    public void CloseButton_ClosesTheModelessWindow() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable]);
        ShowOffScreen(w);
        Click((System.Windows.Controls.Button)w.FindName("CloseButton"));
        Assert.True(w.IsDisposed);
        Assert.False(w.IsVisible);
    });

    [Fact]
    public void Escape_ClosesTheModelessWindow() => Sta.RunWpf(() =>
    {
        var w = Make();
        ShowOffScreen(w);
        PressKey(w, System.Windows.Input.Key.Escape);
        Assert.True(w.IsDisposed);
        Assert.False(w.IsVisible);
    });

    [Fact]
    public void Tab_GoesThroughTheActions_ThenClose() => Sta.RunWpf(() =>
    {
        var w = Make();
        w.SetProblems([Fixable]);
        ShowOffScreen(w);
        try
        {
            var order = TabButtons((System.Windows.UIElement)w.FindName("List"));
            Assert.Equal("Close", order[^1]);
            Assert.Contains("_Share it again", order);
            Assert.Contains("Manage profiles…", order);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Summary_IsAHeading_TheWindowOpensCompact_AndTheLinkReadsAsAnAction() => Sta.RunWpf(() =>
    {
        var w = Make();
        Assert.Same(w.FindResource("CardTitle"), w.SummaryBlockForTest.Style); // as Check this PC's heading (C-25)
        Assert.Equal(520, w.Height);
        Assert.Equal("Manage profiles…", w.ManageButtonForTest.Content);
    });
}
