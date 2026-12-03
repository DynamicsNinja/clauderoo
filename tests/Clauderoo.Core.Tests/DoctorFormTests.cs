using Clauderoo.Core;
using Clauderoo.Tray;
using static Clauderoo.Core.Tests.WpfWindowTestUtil;

namespace Clauderoo.Core.Tests;

// "Check this PC": the checklist fills in as each check finishes; the window changes nothing itself.
[Collection(WpfCollection.Name)]
public class DoctorFormTests
{
    private static CheckItem Item(CheckStatus s, string label, string key) => new(s, label, null) { Key = key };

    // A run that reports two rows and finishes with `result`.
    private static DoctorForm.CheckRun Run(Func<int> counter, params CheckItem[] result) => (ct, progress) =>
    {
        counter();
        foreach (var r in result) progress.Report(r with { Status = CheckStatus.Pending });
        foreach (var r in result) progress.Report(r);
        return Task.FromResult<IReadOnlyList<CheckItem>>(result);
    };

    [Fact]
    public void Opens_RunsTheChecks_AndSaysEverythingLooksGood() => Sta.RunWpf(() =>
    {
        var runs = 0;
        var w = new DoctorForm(Run(() => ++runs, Item(CheckStatus.Ok, "Claude Code", "claude"), Item(CheckStatus.Ok, "gcloud", "gcloud")));
        ShowOffScreen(w);
        try
        {
            PumpUntil(() => w.RunTask is { IsCompleted: true } && w.AgainEnabledForTest);
            PumpUntil(() => w.StatusForTest == "Everything looks good.");
            Assert.Equal(1, runs);
            Assert.Equal(2, w.ListForTest.Count);
            Assert.Equal("Check this PC", w.Title);
            Assert.IsAssignableFrom<ClauderooWindow>(w);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Status_CountsProblemsAndWarnings() => Sta.RunWpf(() =>
    {
        var one = new DoctorForm(Run(() => 0, Item(CheckStatus.Fail, "A", "a"), Item(CheckStatus.Warn, "B", "b")));
        ShowOffScreen(one);
        try { PumpUntil(() => one.StatusForTest == "1 problem found."); }
        finally { one.Close(); }

        var two = new DoctorForm(Run(() => 0, Item(CheckStatus.Fail, "A", "a"), Item(CheckStatus.Fail, "B", "b")));
        ShowOffScreen(two);
        try { PumpUntil(() => two.StatusForTest == "2 problems found."); }
        finally { two.Close(); }

        var warn = new DoctorForm(Run(() => 0, Item(CheckStatus.Ok, "A", "a"), Item(CheckStatus.Warn, "B", "b")));
        ShowOffScreen(warn);
        try { PumpUntil(() => warn.StatusForTest == "Works, with 1 warning."); }
        finally { warn.Close(); }
    });

    [Fact]
    public void WhileRunning_ShowsProgress_AndCheckAgainIsOff() => Sta.RunWpf(() =>
    {
        var gate = new TaskCompletionSource<IReadOnlyList<CheckItem>>();
        var w = new DoctorForm((ct, progress) =>
        {
            progress.Report(Item(CheckStatus.Ok, "A", "a"));
            progress.Report(Item(CheckStatus.Running, "B", "b"));
            return gate.Task;
        });
        ShowOffScreen(w);
        try
        {
            PumpUntil(() => w.StatusForTest == "Checking… 1 of 2 done");
            Assert.False(w.AgainEnabledForTest);
            Assert.Equal(2, w.ListForTest.RowsForTest.Count);
            Assert.Equal("Testing…", w.ListForTest.RowsForTest[1].Hint);

            gate.SetResult([Item(CheckStatus.Ok, "A", "a"), Item(CheckStatus.Ok, "B", "b")]);
            PumpUntil(() => w.AgainEnabledForTest);
            Assert.Equal("Everything looks good.", w.StatusForTest);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void CheckAgain_RunsAgain_AndTheOldRunIsIgnored() => Sta.RunWpf(() =>
    {
        var runs = 0;
        var first = new TaskCompletionSource<IReadOnlyList<CheckItem>>();
        CancellationToken firstToken = default;
        var w = new DoctorForm((ct, progress) =>
        {
            if (++runs == 1) { firstToken = ct; return first.Task; }
            return Task.FromResult<IReadOnlyList<CheckItem>>([Item(CheckStatus.Fail, "New", "n")]);
        });
        ShowOffScreen(w);
        try
        {
            PumpUntil(() => runs == 1);
            w.AgainForTest();
            PumpUntil(() => w.StatusForTest == "1 problem found.");
            Assert.True(firstToken.IsCancellationRequested);

            first.SetResult([Item(CheckStatus.Ok, "Old", "o")]); // late: must not replace the new result
            Thread.Sleep(50);
            Sta.DoEvents();
            Assert.Equal("1 problem found.", w.StatusForTest);
            Assert.Equal(2, runs);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void FailedRun_ShowsTheMessage_AndAllowsCheckingAgain() => Sta.RunWpf(() =>
    {
        var w = new DoctorForm((ct, progress) => throw new IOException("disk on fire"));
        ShowOffScreen(w);
        try
        {
            PumpUntil(() => w.StatusForTest == "disk on fire");
            Assert.True(w.AgainEnabledForTest);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Closing_CancelsTheRunning_Check() => Sta.RunWpf(() =>
    {
        CancellationToken token = default;
        var gate = new TaskCompletionSource<IReadOnlyList<CheckItem>>();
        var w = new DoctorForm((ct, progress) => { token = ct; return gate.Task; });
        ShowOffScreen(w);
        PumpUntil(() => token != default);
        Assert.False(w.IsDisposed);

        w.Close();

        Assert.True(token.IsCancellationRequested);
        Assert.True(w.IsDisposed);
    });

    [Fact]
    public void ButtonsHaveAccessKeys_AndCloseIsCancel() => Sta.RunWpf(() =>
    {
        var w = new DoctorForm(Run(() => 0, Item(CheckStatus.Ok, "A", "a")));
        Assert.Equal("_Check again", ((System.Windows.Controls.Button)w.FindName("AgainButton")).Content);
        Assert.Equal("Cop_y results", ((System.Windows.Controls.Button)w.FindName("CopyButton")).Content);
        var close = Descendants<System.Windows.Controls.Button>(w).FirstOrDefault(b => b.Content as string == "Close")
                    ?? LogicalButtons(w).Single(b => b.Content as string == "Close");
        Assert.True(close.IsCancel);
    });

    private static IEnumerable<System.Windows.Controls.Button> LogicalButtons(System.Windows.DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is System.Windows.Controls.Button b) yield return b;
            foreach (var d in LogicalButtons(child)) yield return d;
        }
    }

    [Fact]
    public void CloseButton_ClosesTheModelessWindow() => Sta.RunWpf(() =>
    {
        var w = new DoctorForm(Run(() => 0, Item(CheckStatus.Ok, "A", "a")));
        ShowOffScreen(w);
        Assert.True(w.IsVisible);
        Click((System.Windows.Controls.Button)w.FindName("CloseButton"));
        Assert.True(w.IsDisposed); // Closed fired
        Assert.False(w.IsVisible);
    });

    [Fact]
    public void Escape_ClosesTheModelessWindow() => Sta.RunWpf(() =>
    {
        var w = new DoctorForm(Run(() => 0, Item(CheckStatus.Ok, "A", "a")));
        ShowOffScreen(w);
        PressKey(w, System.Windows.Input.Key.Escape);
        Assert.True(w.IsDisposed);
        Assert.False(w.IsVisible);
    });

    [Fact]
    public void Tab_GoesThroughTheActions_ThenClose() => Sta.RunWpf(() =>
    {
        var w = new DoctorForm(Run(() => 0, Item(CheckStatus.Ok, "A", "a")));
        ShowOffScreen(w);
        try
        {
            PumpUntil(() => w.AgainEnabledForTest);
            var order = TabButtons((System.Windows.UIElement)w.FindName("AgainButton"));
            Assert.Equal("Close", order[^1]);
            Assert.Contains("Cop_y results", order);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Closing_DisposesTheCancellationSource() => Sta.RunWpf(() =>
    {
        CancellationToken token = default;
        var w = new DoctorForm((ct, progress) => { token = ct; return new TaskCompletionSource<IReadOnlyList<CheckItem>>().Task; });
        ShowOffScreen(w);
        PumpUntil(() => token != default);
        w.Close();
        Assert.True(token.IsCancellationRequested);
        w.Dispose(); // closing twice must stay harmless
    });

    [Fact]
    public void RunningRing_WhileTheChecksRun_ThenTheSummaryGlyph() => Sta.RunWpf(() =>
    {
        var done = new TaskCompletionSource<IReadOnlyList<CheckItem>>();
        var w = new DoctorForm((_, _) => done.Task);
        ShowOffScreen(w);
        try
        {
            PumpUntil(() => w.RunningForTest); // a spinning ring besides the text (C-24)
            Assert.Null(w.StatusStateForTest);
            done.SetResult([Item(CheckStatus.Ok, "A", "a"), Item(CheckStatus.Warn, "B", "b")]);
            PumpUntil(() => !w.RunningForTest);
            Assert.Equal(FieldMessage.Warning, w.StatusStateForTest);
        }
        finally { w.Close(); }

        foreach (var (status, state) in new[] { (CheckStatus.Ok, FieldMessage.Success), (CheckStatus.Fail, FieldMessage.Error) })
        {
            var f = new DoctorForm(Run(() => 0, Item(status, "A", "a")));
            ShowOffScreen(f);
            try { PumpUntil(() => f.StatusStateForTest == state && !f.RunningForTest); }
            finally { f.Close(); }
        }
    });
}
