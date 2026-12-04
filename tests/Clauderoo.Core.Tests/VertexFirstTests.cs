using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

/// <summary>Colleagues whose only access is their company's Vertex AI: no Claude subscription, so home is never signed in.</summary>
public class VertexFirstTests
{
    private static readonly VertexSettings Vertex = new() { Project = "my-proj", Region = "us-east5" };

    private static (ProfileManager pm, TempHome home, FakeEnv env) Make(bool homeSignedIn = false)
    {
        var home = new TempHome();
        if (homeSignedIn)
            File.WriteAllText(Path.Combine(home.Dir, ".claude.json"), """{"oauthAccount":{"emailAddress":"me@example.com"}}""");
        var env = new FakeEnv();
        var pm = new ProfileManager(home.Paths, env, () => new DateTime(2026, 12, 4));
        pm.Init();
        pm.Add("work");
        return (pm, home, env);
    }

    [Fact]
    public void VertexProfile_HomeNotSignedIn_BecomesTheDefault()
    {
        var (pm, home, env) = Make();
        using var _ = home;
        var report = pm.SetProvider("work", Providers.Vertex, Vertex);
        Assert.Equal("work", pm.Config.DefaultProfile);
        Assert.Equal(home.Paths.ProfileDir("work"), env.User["CLAUDE_CONFIG_DIR"]); // plain `claude` uses it too
        Assert.Contains(report.Notices, n => n.StartsWith("'work' is now your default profile"));
    }

    [Fact]
    public void VertexProfile_HomeSignedIn_LeavesTheDefault()
    {
        var (pm, home, env) = Make(homeSignedIn: true);
        using var _ = home;
        var report = pm.SetProvider("work", Providers.Vertex, Vertex);
        Assert.Equal("personal", pm.Config.DefaultProfile);
        Assert.False(env.User.ContainsKey("CLAUDE_CONFIG_DIR"));
        Assert.DoesNotContain(report.Notices, n => n.Contains("default profile"));
    }

    [Fact]
    public void VertexProfile_ADefaultWasPicked_LeavesIt()
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.Add("other");
        pm.SetDefaultByUser("other");
        pm.SetProvider("work", Providers.Vertex, Vertex);
        Assert.Equal("other", pm.Config.DefaultProfile);
    }

    [Fact]
    public void LoginProfile_LeavesTheDefault()
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.Login);
        Assert.Equal("personal", pm.Config.DefaultProfile);
    }

    [Fact]
    public void ImportingAVertexProfile_HomeNotSignedIn_MakesItTheDefault()
    {
        string export;
        {
            var (src, srcHome, _) = Make(homeSignedIn: true);
            using var _s = srcHome;
            src.SetProvider("work", Providers.Vertex, Vertex);
            export = src.Export(["work"], includeEnv: false);
        }
        using var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => new DateTime(2026, 12, 4));
        pm.Init();
        var result = pm.Import(export, force: false);
        Assert.Equal("work", pm.Config.DefaultProfile);
        Assert.NotNull(result.Notices);
        Assert.Contains(result.Notices, n => n.StartsWith("'work' is now your default profile"));
    }

    [Fact]
    public void Init_ClaudeNeverRunYet_MakesTheEmptyFolder()
    {
        using var home = new TempHome();
        Directory.Delete(Path.Combine(home.Dir, ".claude"));
        File.Delete(Path.Combine(home.Dir, ".claude.json"));
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => new DateTime(2026, 12, 4));
        pm.Init();
        Assert.True(Directory.Exists(Path.Combine(home.Dir, ".claude")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(home.Dir, ".claude")));
    }

    [Fact]
    public void Init_MissingHomeGivenWithHomeOption_StillFails()
    {
        using var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => new DateTime(2026, 12, 4));
        var ex = Assert.Throws<ClauderooException>(() => pm.Init(homeDir: Path.Combine(home.Dir, "nope")));
        Assert.StartsWith("Home folder not found", ex.Message);
    }

    private static ProfileInfo P(string name, bool home = false, bool isDefault = false, string? email = null) =>
        new(name, home, isDefault, email, [], @"C:\x");

    [Fact]
    public void Tray_HidesAHomeNobodySignedInTo_WhenAnotherProfileIsDefault()
    {
        var shown = TrayProfiles.Visible([P("personal", home: true), P("work", isDefault: true)]);
        Assert.Equal(["work"], shown.Select(p => p.Name));
    }

    [Theory]
    [InlineData(true, false, 2)]  // signed in: shown
    [InlineData(false, true, 2)]  // still the default: shown
    public void Tray_KeepsHome_WhenItIsUsed(bool signedIn, bool homeDefault, int expected)
    {
        var shown = TrayProfiles.Visible([P("personal", home: true, isDefault: homeDefault, email: signedIn ? "me@x.com" : null),
            P("work", isDefault: !homeDefault)]);
        Assert.Equal(expected, shown.Count);
    }

    [Fact]
    public void Tray_KeepsHome_WhenItIsTheOnlyProfile() =>
        Assert.Single(TrayProfiles.Visible([P("personal", home: true)]));
}
