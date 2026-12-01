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

    public void Dispose() => _home.Dispose();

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

    private LauncherForm Make(ClauderooConfig? cfg = null, (int, string)? result = null, Func<string, bool>? exists = null) =>
        new(cfg ?? Cfg(), _home.Paths, new Dictionary<string, UsageReading>(),
            args => { _calls.Add(args); return result ?? (0, ""); }, () => Now, exists ?? (_ => true),
            (_, text) => _errors.Add(text));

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
        f.EnterForTest(ctrl: false);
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
        f.EnterForTest(ctrl: true);
        Assert.Equal($"code work {Billing} --claude --previous new", f.LastCliForTest);
    }

    [Fact]
    public void Success_RecordsLastUsed_AndSavesState()
    {
        using var f = Make();
        f.FilterForTest = "personal";
        f.PreviousForTest = "ask";
        f.SelectRowForTest(0);
        f.EnterForTest(ctrl: false);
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
        f.EnterForTest(ctrl: false);
        Assert.Single(_calls);
        Assert.Equal(["Unknown profile 'work'."], _errors);
        Assert.Empty(LauncherState.Load(_home.Paths).LastUsed);
        Assert.False(f.IsDisposed); // stays open after a failure
    }

    [Fact]
    public void MissingRow_DoesNotLaunch()
    {
        using var f = Make(exists: d => d != Billing);
        f.SearchForTest = "billing";
        Assert.Equal([$"billing | {Billing} · work | (missing)"], f.RowsForTest);
        f.SelectRowForTest(0);
        f.EnterForTest(ctrl: false);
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
        f.EnterForTest(ctrl: false);
        Assert.Empty(_calls);
    }
}
