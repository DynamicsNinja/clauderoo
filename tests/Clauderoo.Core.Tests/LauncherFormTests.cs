using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The folder launcher window: lists mapped folders by profile and starts them through the hidden CLI.
[Collection(WinFormsCollection.Name)]
public class LauncherFormTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private const string Billing = @"C:\src\company\billing";
    private const string Api = @"C:\src\company\api";
    private const string Blog = @"C:\home\blog";

    private readonly TempHome _home = new();
    private readonly List<IReadOnlyList<string>> _calls = [];
    private readonly List<string> _errors = [];
    private readonly List<ManualResetEventSlim> _gates = [];

    public void Dispose()
    {
        foreach (var g in _gates) g.Set(); // let blocked fake checks finish
        _home.Dispose();
    }

    private static ClauderooConfig Cfg()
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        c.Profiles["personal"] = new ProfileEntry();
        c.Folders[Billing] = "work";
        c.Folders[Api] = "work";
        c.Folders[Blog] = "personal";
        return c;
    }

    private LauncherForm Make(ClauderooConfig? cfg = null, (int, string)? result = null, Func<string, bool>? exists = null,
        TimeSpan? timeout = null, Func<IReadOnlyList<string>, (int, string)>? cli = null)
    {
        // As in the tray: awaits in the window come back on this (its UI) thread, through the message queue pumped
        // below. xunit puts its own context back after the test.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        return new(cfg ?? Cfg(), _home.Paths, new Dictionary<string, UsageReading>(),
            cli ?? (args => { lock (_calls) _calls.Add(args); return result ?? (0, ""); }), () => Now, exists ?? (_ => true),
            (_, text) => _errors.Add(text), timeout);
    }

    private ManualResetEventSlim Gate()
    {
        var g = new ManualResetEventSlim(false);
        _gates.Add(g);
        return g;
    }

    private static void PumpUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!done() && DateTime.UtcNow < until)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Assert.True(done(), "timed out");
    }

    private static void Enter(LauncherForm f, bool ctrl)
    {
        var t = f.EnterForTest(ctrl);
        PumpUntil(() => t.IsCompleted);
        t.GetAwaiter().GetResult();
    }

    [Fact]
    public void Opens_WithRememberedFilterAndPrevious()
    {
        new LauncherState { Filter = "work", Previous = "ask" }.Save(_home.Paths);
        using var f = Make();
        Assert.Equal("work", f.FilterForTest);
        Assert.Equal("ask", f.PreviousForTest);
        Assert.Equal(["All profiles | 3 folders", "work | Claude login", "personal | Claude login"], f.ProfilesForTest);
        Assert.Equal([$"api | {Api} · work | ", $"billing | {Billing} · work | "], f.RowsForTest);
    }

    [Fact]
    public void Search_FiltersRows()
    {
        using var f = Make();
        Assert.Null(f.FilterForTest);
        Assert.Equal(3, f.RowsForTest.Count);
        f.SearchForTest = "BILL";
        Assert.Equal([$"billing | {Billing} · work | "], f.RowsForTest);
        f.SearchForTest = "perso";
        Assert.Equal([$"blog | {Blog} · personal | "], f.RowsForTest);
    }

    [Fact]
    public void Enter_LaunchesTerminal()
    {
        using var f = Make();
        f.SearchForTest = "billing";
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.Equal($"run work {Billing} --tab --previous last", f.LastCliForTest);
        Assert.Equal(["run", "work", Billing, "--tab", "--previous", "last"], _calls.Single());
    }

    [Fact]
    public void CtrlEnter_LaunchesVsCode()
    {
        using var f = Make();
        f.SearchForTest = "billing";
        f.PreviousForTest = "new";
        f.SelectRowForTest(0);
        Enter(f, ctrl: true);
        Assert.Equal($"code work {Billing} --claude --previous new", f.LastCliForTest);
    }

    [Fact]
    public void Success_RecordsLastUsed_SavesStateOnClose()
    {
        using var f = Make();
        _ = f.Handle; // as when shown: closing then goes through FormClosing, which saves
        f.FilterForTest = "personal";
        f.PreviousForTest = "ask";
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.True(f.IsDisposed); // closed after the launch
        var s = LauncherState.Load(_home.Paths);
        Assert.Equal(Now, s.LastUsed[LauncherModel.Key(Blog)]);
        Assert.Equal("personal", s.Filter);
        Assert.Equal("ask", s.Previous);
        Assert.Empty(_errors);
    }

    [Fact]
    public void Failure_DoesNotRecordLastUsed()
    {
        using var f = Make(result: (1, "Unknown profile 'work'.\n"));
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.Single(_calls);
        Assert.Equal(["Unknown profile 'work'."], _errors);
        Assert.Empty(LauncherState.Load(_home.Paths).LastUsed);
        Assert.False(f.IsDisposed); // stays open after a failure
        Assert.False(f.BusyForTest);
        Assert.True(f.ControlsEnabledForTest);
    }

    [Fact]
    public void MissingRow_DoesNotLaunch()
    {
        using var f = Make(exists: d => d != Billing);
        PumpUntil(() => f.ChecksDoneForTest);
        f.SearchForTest = "billing";
        Assert.Equal([$"billing | {Billing} · work | (missing)"], f.RowsForTest);
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.Empty(_calls);
        Assert.Null(f.LastCliForTest);
        Assert.Equal("This folder no longer exists.", f.StatusForTest);
    }

    [Fact]
    public void EmptyState_ShowsHint()
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        using var f = Make(c);
        Assert.Empty(f.RowsForTest);
        Assert.Equal(["All profiles | 0 folders"], f.ProfilesForTest);
        Assert.Equal("No mapped folders yet. Map one on a profile's Folders tab, or with 'cr map <profile> <dir>'.", f.HintForTest);
        Enter(f, ctrl: false);
        Assert.Empty(_calls);
    }

    // ---------- final fixes ----------

    [Fact]
    public void Opens_AtOnce_WhileFolderChecksBlock_ThenMarksMissing()
    {
        var gate = Gate();
        var asked = 0;
        // A dead share: every check blocks until released; Billing then turns out to be gone.
        using var f = Make(exists: d => { Interlocked.Increment(ref asked); gate.Wait(); return d != Billing; },
            timeout: TimeSpan.FromSeconds(30));
        Assert.Equal(3, f.RowsForTest.Count); // all shown, as present, before any check answered
        Assert.DoesNotContain(f.RowsForTest, r => r.EndsWith("(missing)"));
        Assert.False(f.ChecksDoneForTest);
        PumpUntil(() => Volatile.Read(ref asked) == 3); // off the UI thread, all at once
        gate.Set();
        PumpUntil(() => f.ChecksDoneForTest);
        Assert.Equal([$"blog | {Blog} · personal | ", $"api | {Api} · work | ", $"billing | {Billing} · work | (missing)"], f.RowsForTest);
    }

    [Fact]
    public void FolderCheck_TimesOut_CountsAsPresent()
    {
        var gate = Gate();
        using var f = Make(exists: _ => { gate.Wait(); return false; }, timeout: TimeSpan.FromMilliseconds(50));
        PumpUntil(() => f.ChecksDoneForTest);
        Assert.DoesNotContain(f.RowsForTest, r => r.EndsWith("(missing)"));
        f.SearchForTest = "billing";
        f.SelectRowForTest(0);
        Enter(f, ctrl: false); // no second wait: the timed-out check counted
        Assert.Equal(["run", "work", Billing, "--tab", "--previous", "last"], _calls.Single());
    }

    [Fact]
    public void Enter_BeforeItsCheckAnswered_ChecksThatFolderFirst()
    {
        var gate = Gate();
        using var f = Make(exists: d => { if (d == Billing) gate.Wait(); return d != Billing; }, timeout: TimeSpan.FromSeconds(30));
        f.SearchForTest = "billing";
        f.SelectRowForTest(0);
        Assert.Equal([$"billing | {Billing} · work | "], f.RowsForTest); // not known yet
        var t = f.EnterForTest(ctrl: false);
        Assert.True(f.BusyForTest);
        Assert.False(t.IsCompleted); // waiting on that folder's check
        gate.Set();
        PumpUntil(() => t.IsCompleted);
        Assert.Empty(_calls);
        Assert.Equal("This folder no longer exists.", f.StatusForTest);
        Assert.Equal([$"billing | {Billing} · work | (missing)"], f.RowsForTest);
    }

    [Fact]
    public void Enter_BeforeItsCheckAnswered_LaunchesWhenItExists()
    {
        var gate = Gate();
        using var f = Make(exists: _ => { gate.Wait(); return true; }, timeout: TimeSpan.FromSeconds(30));
        f.SearchForTest = "api";
        f.SelectRowForTest(0);
        var t = f.EnterForTest(ctrl: false);
        Assert.Empty(_calls);
        gate.Set();
        PumpUntil(() => t.IsCompleted);
        Assert.Equal(["run", "work", Api, "--tab", "--previous", "last"], _calls.Single());
    }

    [Fact]
    public void Launch_RunsOffTheUiThread_AndKeepsTheWindowBusy()
    {
        var gate = Gate();
        var ui = Environment.CurrentManagedThreadId;
        var cliThread = 0;
        using var f = Make(cli: args =>
        {
            cliThread = Environment.CurrentManagedThreadId;
            gate.Wait();
            lock (_calls) _calls.Add(args);
            return (0, "");
        });
        _ = f.Handle;
        PumpUntil(() => f.ChecksDoneForTest);
        f.SelectRowForTest(0);
        var t = f.EnterForTest(ctrl: false);
        PumpUntil(() => Volatile.Read(ref cliThread) != 0);
        Assert.NotEqual(ui, cliThread);
        Assert.True(f.BusyForTest);
        Assert.False(f.ControlsEnabledForTest); // buttons and lists disabled while it runs
        var second = f.EnterForTest(ctrl: true); // a second Enter does nothing
        Assert.True(second.IsCompleted);
        gate.Set();
        PumpUntil(() => t.IsCompleted);
        Assert.Single(_calls);
        Assert.True(f.IsDisposed); // still closes on success
    }

    [Fact]
    public void ListItems_CarryTheFullTextForScreenReaders()
    {
        var s = new LauncherState();
        s.MarkUsed(Api, Now.AddMinutes(-5));
        s.Save(_home.Paths);
        using var f = Make();
        Assert.Equal(["All profiles, 3 folders", "work, Claude login", "personal, Claude login"], f.ProfileItemsForTest);
        Assert.Equal([$"api, {Api} · work, 5 minutes ago", $"blog, {Blog} · personal", $"billing, {Billing} · work"], f.RowItemsForTest);
    }

    [Fact]
    public void Metrics_ComeFromLogicalUnits_InApplyMetrics()
    {
        using var f = Make();
        Assert.Equal(f.ExpectedMetricsForTest, f.MetricsForTest);
        f.BreakMetricsForTest();
        f.ApplyMetricsForTest(); // what a DPI change runs
        Assert.Equal(f.ExpectedMetricsForTest, f.MetricsForTest);
    }
}
