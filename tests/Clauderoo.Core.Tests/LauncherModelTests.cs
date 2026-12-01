using Clauderoo.Core;
using Xunit;

namespace Clauderoo.Core.Tests;

public class LauncherModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static ClauderooConfig Cfg()
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        c.Profiles["personal"] = new ProfileEntry();
        c.Profiles["spare"] = new ProfileEntry();
        c.Folders[@"C:\src\company\billing"] = "work";
        c.Folders[@"C:\src\company\api"] = "work";
        c.Folders[@"C:\home\blog"] = "personal";
        return c;
    }

    private static readonly IReadOnlyDictionary<string, UsageReading> NoUsage = new Dictionary<string, UsageReading>();

    [Fact]
    public void Profiles_AllFirst_ThenOnlyProfilesWithFolders()
    {
        var p = LauncherModel.Profiles(Cfg(), NoUsage);
        Assert.Equal([null, "work", "personal"], p.Select(x => x.Name));
        Assert.Equal("All profiles", p[0].Title);
        Assert.Equal("3 folders", p[0].Detail);
    }

    [Fact]
    public void Profiles_Detail_UsageOrProvider()
    {
        var c = Cfg();
        c.Profiles["v"] = new ProfileEntry { Provider = Providers.Vertex };
        c.Profiles["k"] = new ProfileEntry { Provider = Providers.ApiKey };
        c.Profiles["t"] = new ProfileEntry { Provider = Providers.Token };
        c.Folders[@"C:\v"] = "v"; c.Folders[@"C:\k"] = "k"; c.Folders[@"C:\t"] = "t";
        var usage = new Dictionary<string, UsageReading>
        {
            ["work"] = new("work", Now, null, [new("5h", 41.6, null), new("7d", 62.5, null)]),
        };
        var d = LauncherModel.Profiles(c, usage).Skip(1).ToDictionary(x => x.Name!, x => x.Detail);
        Assert.Equal("5h 42% · 7d 63%", d["work"]);
        Assert.Equal("Claude login", d["personal"]);
        Assert.Equal("Vertex AI", d["v"]);
        Assert.Equal("API key", d["k"]);
        Assert.Equal("Claude token", d["t"]);
    }

    private static IReadOnlyList<LauncherRow> R(ClauderooConfig c, LauncherState s, string? profile = null, string search = "",
        Func<string, bool>? exists = null) => LauncherModel.Rows(c, s, profile, search, Now, exists ?? (_ => true));

    [Fact]
    public void Rows_FilterByProfile_AndSearch()
    {
        var rows = R(Cfg(), new LauncherState(), "work", "BILL");
        Assert.Equal([@"C:\src\company\billing"], rows.Select(r => r.Dir));
        Assert.Equal(@"C:\src\company\billing · work", rows[0].Detail);
    }

    [Fact]
    public void Rows_SearchMatchesProfileName() =>
        Assert.Equal([@"C:\home\blog"], R(Cfg(), new LauncherState(), null, "perso").Select(r => r.Dir));

    [Fact]
    public void Rows_Order_LastUsedThenPath()
    {
        var c = Cfg();
        c.Folders[@"C:\a"] = "work";
        var s = new LauncherState();
        s.LastUsed[@"C:\src\company\billing"] = Now.AddDays(-1).AddHours(-2);
        s.LastUsed[@"c:\HOME\blog"] = Now.AddHours(-1);
        var rows = R(c, s);
        Assert.Equal([@"C:\home\blog", @"C:\src\company\billing", @"C:\a", @"C:\src\company\api"], rows.Select(r => r.Dir));
        Assert.Equal("1 hour ago", rows[0].LastUsedLabel);
        Assert.Equal("yesterday", rows[1].LastUsedLabel);
        Assert.Equal("", rows[2].LastUsedLabel);
    }

    [Fact]
    public void Rows_MissingFolder_Flagged()
    {
        var s = new LauncherState();
        s.LastUsed[@"C:\home\blog"] = Now;
        var r = R(Cfg(), s, "personal", exists: _ => false).Single();
        Assert.True(r.Missing);
        Assert.Equal("(missing)", r.LastUsedLabel);
    }

    [Fact]
    public void Rows_UnknownProfileMapping_Skipped()
    {
        var c = Cfg();
        c.Folders[@"C:\x"] = "gone";
        Assert.DoesNotContain(R(c, new LauncherState()), r => r.Dir == @"C:\x");
    }

    [Fact]
    public void Rows_NameIsLastSegment_DriveForRoot()
    {
        var c = Cfg();
        c.Folders[@"D:\"] = "work";
        var rows = R(c, new LauncherState());
        Assert.Equal("api", rows.First(r => r.Dir == @"C:\src\company\api").Name);
        Assert.Equal("D:", rows.First(r => r.Dir == @"D:\").Name);
    }

    [Theory, InlineData(20, "just now"), InlineData(300, "5 minutes ago"), InlineData(7200, "2 hours ago"),
        InlineData(30 * 3600, "yesterday"), InlineData(3 * 86400, "3 days ago")]
    public void Ago_Labels(int seconds, string expected) =>
        Assert.Equal(expected, LauncherModel.Ago(Now.AddSeconds(-seconds), Now));

    [Fact]
    public void State_RoundTrip()
    {
        using var h = new TempHome();
        var s = new LauncherState { Filter = "work", Previous = "ask", Width = 900, Height = 600 };
        s.LastUsed[@"C:\a"] = Now;
        s.Save(h.Paths);
        var l = LauncherState.Load(h.Paths);
        Assert.Equal("work", l.Filter);
        Assert.Equal("ask", l.Previous);
        Assert.Equal(900, l.Width);
        Assert.Equal(600, l.Height);
        Assert.Equal(Now, l.LastUsed[@"c:\A"]);
    }

    [Fact]
    public void State_CaseDuplicateKeys_LastWins()
    {
        using var h = new TempHome();
        Directory.CreateDirectory(h.Paths.Root);
        File.WriteAllText(h.Paths.LauncherFile,
            "{\"Filter\":\"work\",\"LastUsed\":{\"C:\\\\a\":\"2026-12-01T10:00:00Z\",\"c:\\\\a\":\"2026-12-01T11:00:00Z\"}}");
        var l = LauncherState.Load(h.Paths);
        Assert.Equal("work", l.Filter);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero), l.LastUsed[@"C:\a"]);
    }

    [Fact]
    public void ResolveFilter_UnknownOrUnmapped_GivesAll()
    {
        var c = Cfg();
        Assert.Equal("work", LauncherModel.ResolveFilter(c, "work"));
        Assert.Null(LauncherModel.ResolveFilter(c, "spare"));
        Assert.Null(LauncherModel.ResolveFilter(c, "gone"));
        Assert.Null(LauncherModel.ResolveFilter(c, null));
        c.Folders[@"C:\old"] = "gone"; // a mapping left behind by a removed profile
        Assert.Null(LauncherModel.ResolveFilter(c, "gone"));
        Assert.Equal("personal", LauncherModel.ResolveFilter(c, "personal"));
    }

    [Fact]
    public void MarkUsed_NormalizesKey_RowsFindsIt()
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        c.Folders[@"C:\src\api"] = "work";
        var s = new LauncherState();
        s.MarkUsed(@"c:\SRC\api\", Now.AddMinutes(-5));
        Assert.Equal("5 minutes ago", R(c, s).Single().LastUsedLabel);
    }

    [Fact]
    public void Profiles_IgnoresFoldersOfUnknownProfiles()
    {
        var c = Cfg();
        c.Folders[@"C:\x"] = "gone";
        var p = LauncherModel.Profiles(c, NoUsage);
        Assert.Equal("3 folders", p[0].Detail);
        Assert.DoesNotContain(p, x => x.Name == "gone");
    }

    [Fact]
    public void Profiles_SingularFolder()
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        c.Folders[@"C:\a"] = "work";
        Assert.Equal("1 folder", LauncherModel.Profiles(c, NoUsage)[0].Detail);
    }

    [Fact]
    public void Profiles_PartialWindow_ShowsDash()
    {
        var usage = new Dictionary<string, UsageReading> { ["work"] = new("work", Now, null, [new("5h", 42, null)]) };
        Assert.Equal("5h 42% · 7d -", LauncherModel.Profiles(Cfg(), usage)[1].Detail);
    }

    [Theory, InlineData(24 * 3600, "yesterday"), InlineData(48 * 3600, "2 days ago"), InlineData(-3600, "just now")]
    public void Ago_Boundaries(int seconds, string expected) =>
        Assert.Equal(expected, LauncherModel.Ago(Now.AddSeconds(-seconds), Now));

    [Theory, InlineData(""), InlineData("{"), InlineData("[]"), InlineData("{\"Previous\":\"bogus\"}")]
    public void State_Corrupt_GivesDefaults(string text)
    {
        using var h = new TempHome();
        Directory.CreateDirectory(h.Paths.Root);
        File.WriteAllText(h.Paths.LauncherFile, text);
        var l = LauncherState.Load(h.Paths);
        Assert.Equal("last", l.Previous);
        Assert.Null(l.Filter);
        Assert.Empty(l.LastUsed);
    }
}
