using Clauderoo.Core;
using Clauderoo.Tray;
using static Clauderoo.Core.Tests.WpfWindowTestUtil;

namespace Clauderoo.Core.Tests;

// The Removed profiles window: Restore (the caller restores) and Delete permanently (after a confirmation).
// The pure text is covered in RemovedProfilesTests.
[Collection(WpfCollection.Name)]
public class RemovedProfilesDialogTests
{
    private static readonly DateTime T0 = new(2026, 11, 1, 9, 0, 0);
    private static readonly RemovedCopy Work = new("work", "20261101-090000", T0, 2048, @"C:\x\work", null);
    private static readonly RemovedCopy Ci = new("ci", "20261102-090000", T0.AddDays(1), 5 * 1024 * 1024, @"C:\x\ci", @"C:\x\ci-iso");
    private static readonly RemovedCopy IsolatedOnly = new("api", "20261103-090000", T0.AddDays(2), 100, null, @"C:\x\api-iso");

    private static RemovedProfilesDialog Open(Func<IReadOnlyList<RemovedCopy>> list, Func<IReadOnlyList<RemovedCopy>, Task<PurgeResult>>? purge = null)
    {
        var w = RemovedProfilesDialog.CreateForTest(list, purge ?? (_ => Task.FromResult(new PurgeResult([], [], 0))));
        ShowOffScreen(w);
        PumpUntil(() => w.LoadTask is { IsCompleted: true });
        Sta.DoEvents();
        return w;
    }

    [Fact]
    public void ListsTheCopies_WithTimeSizeAndNote_AndSummarises() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work, Ci, IsolatedOnly]);
        try
        {
            Assert.Equal(["work", "ci", "api"], w.RowsForTest.Select(r => r.Name));
            Assert.Equal(["", "with isolated folder", "isolated folder only"], w.RowsForTest.Select(r => r.Note));
            Assert.Equal(RemovedText.When(Work), w.RowsForTest[0].When);
            Assert.Equal(RemovedProfiles.FormatSize(Ci.Size), w.RowsForTest[1].Size);
            Assert.Equal(RemovedText.Summary([Work, Ci, IsolatedOnly]), w.SummaryForTest);
            Assert.Equal("Removed profiles", w.Title);
            Assert.IsAssignableFrom<ClauderooWindow>(w);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void NothingRemoved_SaysSo() => Sta.RunWpf(() =>
    {
        var w = Open(() => []);
        try
        {
            Assert.Equal("No removed profiles.", w.SummaryForTest);
            Assert.Equal((false, false), w.ButtonsForTest);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void ListThatThrows_SaysItCouldNotRead() => Sta.RunWpf(() =>
    {
        var w = Open(() => throw new IOException("no access"));
        try { Assert.Equal("Couldn't read the removed profiles: no access", w.SummaryForTest); }
        finally { w.Close(); }
    });

    [Fact]
    public void Buttons_FollowTheSelection() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work, Ci, IsolatedOnly]);
        try
        {
            Assert.Equal((true, true), w.ButtonsForTest);     // on open the first row is selected (C-27)
            w.SelectForTest();
            Assert.Equal((false, false), w.ButtonsForTest);   // nothing selected
            w.SelectForTest(0);
            Assert.Equal((true, true), w.ButtonsForTest);
            w.SelectForTest(0, 1);
            Assert.Equal((false, true), w.ButtonsForTest);    // Restore takes exactly one
            w.SelectForTest(2);
            Assert.Equal((false, true), w.ButtonsForTest);    // an isolated folder alone can't be restored, only deleted
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Restore_HandsTheChosenCopyToTheCaller() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work, Ci]);
        w.SelectForTest(1);
        w.RestoreForTest();
        Assert.Equal(Ci, w.ToRestore);
    });

    [Fact]
    public void Restore_OfAnIsolatedOnlyCopy_DoesNothing() => Sta.RunWpf(() =>
    {
        var w = Open(() => [IsolatedOnly]);
        try
        {
            w.SelectForTest(0);
            w.RestoreForTest();
            Assert.Null(w.ToRestore);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Delete_AsksFirst_DefaultingToNo_AndCancelDeletesNothing() => Sta.RunWpf(() =>
    {
        var purged = 0;
        var w = Open(() => [Work, Ci], _ => { purged++; return Task.FromResult(new PurgeResult([], [], 0)); });
        try
        {
            string? asked = null;
            w.ConfirmForTest = (text, caption) => { asked = caption + "|" + text; return false; };
            w.SelectForTest(0);

            w.DeleteForTest().GetAwaiter().GetResult();

            Assert.Equal("Delete permanently|" + RemovedText.ConfirmDelete([Work]), asked);
            Assert.Equal(0, purged);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Delete_Confirmed_PurgesTheSelection_AndReloads() => Sta.RunWpf(() =>
    {
        var left = new List<RemovedCopy> { Work, Ci };
        IReadOnlyList<RemovedCopy>? purged = null;
        var w = Open(() => left.ToList(), sel =>
        {
            purged = sel;
            left.RemoveAll(c => sel.Contains(c));
            return Task.FromResult(new PurgeResult(sel, [], 2048));
        });
        try
        {
            w.ConfirmForTest = (_, _) => true;
            w.SelectForTest(0);

            var delete = w.DeleteForTest();
            PumpUntil(() => delete.IsCompleted);
            PumpUntil(() => w.LoadTask!.IsCompleted && w.RowsForTest.Count == 1);

            Assert.Equal([Work], purged);
            Assert.Equal(["ci"], w.RowsForTest.Select(r => r.Name));
            Assert.Equal(RemovedText.Purged(new PurgeResult([Work], [], 2048)) + "  " + RemovedText.Summary([Ci]), w.SummaryForTest);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Delete_ThatFailsPartway_WarnsWithEachMessage() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work], _ => Task.FromResult(new PurgeResult([], [new PurgeFailure(Work, "work is in use")], 0)));
        try
        {
            string? warned = null;
            w.WarnForTest = t => warned = t;
            w.ConfirmForTest = (_, _) => true;
            w.SelectForTest(0);

            var delete = w.DeleteForTest();
            PumpUntil(() => delete.IsCompleted);

            Assert.Equal("work is in use", warned);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Delete_ThatThrows_WarnsAndReloads() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work], _ => throw new IOException("denied"));
        try
        {
            string? warned = null;
            w.WarnForTest = t => warned = t;
            w.ConfirmForTest = (_, _) => true;
            w.SelectForTest(0);

            var delete = w.DeleteForTest();
            PumpUntil(() => delete.IsCompleted);

            Assert.Equal("denied", warned);
            Assert.Equal(["work"], w.RowsForTest.Select(r => r.Name));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void ButtonsHaveAccessKeys() => Sta.RunWpf(() =>
    {
        var w = RemovedProfilesDialog.CreateForTest(() => [], _ => Task.FromResult(new PurgeResult([], [], 0)));
        Assert.Equal("_Restore", ((System.Windows.Controls.Button)w.FindName("RestoreButton")).Content);
        Assert.Equal("_Delete permanently…", ((System.Windows.Controls.Button)w.FindName("DeleteButton")).Content);
        Assert.Equal("Removed profiles", System.Windows.Automation.AutomationProperties.GetName((System.Windows.DependencyObject)w.FindName("List")));
        var close = (System.Windows.Controls.Button)w.FindName("CloseButton");
        Assert.True(close.IsCancel);
    });

    [Fact]
    public void Tab_GoesThroughTheActions_ThenClose() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work]);
        try
        {
            w.SelectForTest(0);
            var order = TabButtons((System.Windows.UIElement)w.FindName("List"));
            Assert.Equal(["_Restore", "_Delete permanently…", "Close"], order);
        }
        finally { w.Close(); }
    });

    // ---------- C-27: columns and the first selection ----------

    [Fact]
    public void Columns_AllHaveHeaders_AndSizeValuesEndUnderTheSizeHeader() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work, Ci]);
        try
        {
            w.UpdateLayout();
            var list = w.ListForTest;
            var headers = MainShellTests.Visible<System.Windows.Controls.GridViewColumnHeader>(list)
                .Where(h => h.Column != null).OrderBy(h => h.TransformToAncestor(list).Transform(new System.Windows.Point()).X).ToList();
            Assert.Equal(["Profile", "Removed", "Size", "Note"], headers.Select(h => (string)h.Column.Header));
            var size = headers.Single(h => (string)h.Column.Header == "Size");
            var headerText = MainShellTests.Visible<System.Windows.Controls.TextBlock>(size).Single(t => t.Text == "Size");
            double Right(System.Windows.FrameworkElement e) => e.TransformToAncestor(list).Transform(new System.Windows.Point(e.ActualWidth, 0)).X;
            var cell = MainShellTests.Visible<System.Windows.Controls.TextBlock>(list).First(t => t.Text == RemovedProfiles.FormatSize(Work.Size));
            Assert.Equal(Right(headerText), Right(cell), 1.0);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void OnOpen_TheFirstRowIsSelected_SoRestoreAndDeleteAreReady() => Sta.RunWpf(() =>
    {
        var w = Open(() => [Work, Ci]);
        try
        {
            Assert.Same(w.RowsForTest[0], w.ListForTest.SelectedItem);
            Assert.Equal((true, true), w.ButtonsForTest);
        }
        finally { w.Close(); }

        var empty = Open(() => []);
        try { Assert.Equal((false, false), empty.ButtonsForTest); }
        finally { empty.Close(); }
    });
}
