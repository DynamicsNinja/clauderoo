using System.Text.Json.Nodes;

namespace Clauderoo.Core.Tests;

// PreviewImport says what Import would do, without doing it; FormatPreview is the compact text for the CLI and tray.
public class ImportPreviewTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0);

    private static (ProfileManager pm, TempHome home) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        return (pm, home);
    }

    private static string Export(params string[] profiles) =>
        "{\"schemaVersion\":1,\"profiles\":[" + string.Join(",", profiles) + "]}";

    private static string Login(string name) => $"{{\"name\":\"{name}\",\"provider\":\"login\"}}";

    [Fact]
    public void Preview_CreateSkipUpdate()
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Add("extra");
        var json = Export(Login("work"), Login("extra"));

        var p = pm.PreviewImport(json, force: false);
        Assert.Equal([("work", PreviewAction.Create), ("extra", PreviewAction.Skip)], p.Profiles.Select(x => (x.Name, x.Action)));

        p = pm.PreviewImport(json, force: true);
        Assert.Equal([("work", PreviewAction.Create), ("extra", PreviewAction.Update)], p.Profiles.Select(x => (x.Name, x.Action)));
        Assert.Equal("Claude login", p.Profiles[0].ProviderText);
    }

    [Fact]
    public void Preview_MatchesImport()
    {
        foreach (var force in new[] { false, true })
        {
            var (pm, home) = Make();
            using var _ = home;
            pm.Add("extra");
            var json = Export(Login("work"), Login("extra"), "{\"name\":\"bad\",\"provider\":\"nope\"}");

            var p = pm.PreviewImport(json, force);
            var r = pm.Import(json, force);

            Assert.Equal(r.Created.OrderBy(x => x), p.Profiles.Where(x => x.Action == PreviewAction.Create).Select(x => x.Name).OrderBy(x => x));
            Assert.Equal(r.Updated.OrderBy(x => x), p.Profiles.Where(x => x.Action == PreviewAction.Update).Select(x => x.Name).OrderBy(x => x));
            Assert.Equal(r.Skipped.Count, p.Profiles.Count(x => x.Action == PreviewAction.Skip));
        }
    }

    [Fact]
    public void Preview_NoEnvValues()
    {
        var (pm, home) = Make();
        using var _ = home;
        var json = Export("{\"name\":\"work\",\"provider\":\"vertex\",\"vertex\":{\"project\":\"my-gcp-project\",\"region\":\"europe-west1\"},"
            + "\"env\":{\"HTTPS_PROXY\":\"SUPERSECRET\",\"ANTHROPIC_MODEL\":\"SUPERSECRET\"}}");

        var p = pm.PreviewImport(json, force: false);
        var text = ProfileManager.FormatPreview(p, "https://host/team.json?…", 2355);

        Assert.DoesNotContain("SUPERSECRET", text);
        Assert.Equal(["ANTHROPIC_MODEL", "HTTPS_PROXY"], p.Profiles[0].EnvNames);
        Assert.Contains("+ work", text);
        Assert.Contains("Vertex AI · my-gcp-project / europe-west1", text);
        Assert.Contains("env: ANTHROPIC_MODEL, HTTPS_PROXY", text);
        Assert.StartsWith("Source: https://host/team.json?… (2.3 KB)", text);
    }

    [Fact]
    public void Preview_SecretProviders_NeedSecret()
    {
        var (pm, home) = Make();
        using var _ = home;
        var p = pm.PreviewImport(Export(
            "{\"name\":\"a\",\"provider\":\"apikey\"}", "{\"name\":\"b\",\"provider\":\"token\"}", Login("c")), force: false);

        Assert.Equal("API key (enter it after importing)", p.Profiles[0].ProviderText);
        Assert.Equal("Claude token (enter it after importing)", p.Profiles[1].ProviderText);
        Assert.Equal([true, true, false], p.Profiles.Select(x => x.NeedsSecret));
    }

    [Fact]
    public void Preview_Mappings_AddedAndSkipped()
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Add("extra");
        var other = Path.Combine(home.Dir, "api");
        pm.Map("extra", other);
        var company = Path.Combine(home.Dir, "company");
        var json = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["profiles"] = new JsonArray(JsonNode.Parse(Login("work"))),
            ["folders"] = new JsonArray(
                new JsonObject { ["dir"] = company, ["profile"] = "work" },
                new JsonObject { ["dir"] = other, ["profile"] = "work" }),
        }.ToJsonString();

        var p = pm.PreviewImport(json, force: false);

        Assert.Equal([(FolderMapKey(company), "work")], p.MappingsAdded);
        Assert.Equal([(FolderMapKey(other), "work", "extra")], p.MappingsSkipped);
        var text = ProfileManager.FormatPreview(p, null, null);
        Assert.Contains($"+ {FolderMapKey(company)} → work", text);
        Assert.Contains($"skipped: {FolderMapKey(other)}, already mapped to extra", text);
    }

    private static string FolderMapKey(string dir) => FolderMap.Normalize(dir);

    [Fact]
    public void Preview_AutoSwitch_Flagged()
    {
        var (pm, home) = Make();
        using var _ = home;
        var json = "{\"schemaVersion\":1,\"profiles\":[],\"autoSwitch\":{\"enabled\":true,\"threshold\":50,\"order\":[]}}";
        var p = pm.PreviewImport(json, force: false);
        Assert.True(p.HasAutoSwitch);
        Assert.Contains("Auto-switch settings: included (imported turned off)", ProfileManager.FormatPreview(p, null, null));
    }

    [Fact]
    public void Preview_ChangesNothing()
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Add("extra");
        var before = File.ReadAllBytes(home.Paths.ConfigFile);
        var json = "{\"schemaVersion\":1,\"profiles\":[" + Login("work") + "," + Login("extra")
            + "],\"folders\":[{\"dir\":" + JsonValue.Create(home.Dir).ToJsonString() + ",\"profile\":\"work\"}],\"autoSwitch\":{\"threshold\":50}}";

        pm.PreviewImport(json, force: true);

        Assert.Equal(before, File.ReadAllBytes(home.Paths.ConfigFile));
        Assert.False(Directory.Exists(home.Paths.ProfileDir("work")));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("{\"schemaVersion\":99}")]
    public void Preview_InvalidJson_SameMessageAsImport(string json)
    {
        var (pm, home) = Make();
        using var _ = home;
        var expected = Assert.Throws<ClauderooException>(() => pm.Import(json, false));
        var actual = Assert.Throws<ClauderooException>(() => pm.PreviewImport(json, false));
        Assert.Equal(expected.Message, actual.Message);
    }
}
