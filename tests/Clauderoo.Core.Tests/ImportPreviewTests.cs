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
            // Same skipped entries, name and reason (the "exists" reason is worded for the preview).
            var fromPreview = p.Profiles.Where(x => x.Action == PreviewAction.Skip)
                .Select(x => $"{x.Name}: {(x.ProviderText.StartsWith("exists") ? "already exists (use --force to update it)" : x.ProviderText)}")
                .Concat(p.MappingsSkipped.Select(m => $"folder {m.Dir}: {m.Reason}"));
            Assert.Equal(r.Skipped.OrderBy(x => x), fromPreview.OrderBy(x => x));
        }
    }

    [Fact]
    public void Preview_DuplicateNames_MatchImport()
    {
        foreach (var force in new[] { false, true })
        {
            var (pm, home) = Make();
            using var _ = home;
            var json = Export(Login("work"), Login("work"));

            var p = pm.PreviewImport(json, force);
            var r = pm.Import(json, force);

            Assert.Equal(r.Created, p.Profiles.Where(x => x.Action == PreviewAction.Create).Select(x => x.Name));
            Assert.Equal(r.Updated, p.Profiles.Where(x => x.Action == PreviewAction.Update).Select(x => x.Name));
            Assert.Equal(r.Skipped.Count, p.Profiles.Count(x => x.Action == PreviewAction.Skip));
            foreach (var (skip, line) in p.Profiles.Where(x => x.Action == PreviewAction.Skip).Zip(r.Skipped))
            {
                // Same reason as Import's line for that entry; the preview words "already exists" as its own short form.
                Assert.StartsWith(skip.Name + ": ", line);
                var reason = line[(skip.Name.Length + 2)..];
                if (reason.StartsWith("already exists", StringComparison.Ordinal)) reason = "exists; --force updates it";
                Assert.Equal(reason, skip.ProviderText);
            }
            Assert.Equal(force ? 0 : 1, r.Skipped.Count); // without --force the second "work" is skipped, so the loop ran
        }
    }

    [Fact]
    public void Preview_ExistsSkip_Text()
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Add("extra");
        var text = ProfileManager.FormatPreview(pm.PreviewImport(Export(Login("extra")), false), null, null);
        Assert.Contains("= extra  skip (exists; --force updates it)", text);
    }

    [Fact]
    public void Preview_StartDir_ExistingMissingCleared()
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Add("extra");
        var existing = JsonValue.Create(home.Dir).ToJsonString();
        var missing = JsonValue.Create(Path.Combine(home.Dir, "nope")).ToJsonString();
        pm.SetStartDir("extra", home.Dir);

        var json = Export(
            $"{{\"name\":\"a\",\"startDir\":{existing}}}",
            $"{{\"name\":\"b\",\"startDir\":{missing}}}",
            "{\"name\":\"extra\",\"startDir\":null}",
            "{\"name\":\"c\",\"startDir\":\"\"}");
        var p = pm.PreviewImport(json, force: true);
        var text = ProfileManager.FormatPreview(p, null, null);

        Assert.Contains($"start: {home.Dir}" + Environment.NewLine, text + Environment.NewLine);
        Assert.DoesNotContain($"start: {home.Dir} (", text);
        Assert.Contains($"start: {Path.Combine(home.Dir, "nope")} (not on this machine, won't be set)", text);
        Assert.Contains("start: (cleared)", text);
        Assert.Equal(1, text.Split("(cleared)").Length - 1); // "c" is new: nothing to clear
    }

    [Fact]
    public void Preview_UpdateWithSecret_Texts()
    {
        var home = new TempHome();
        using var _ = home;
        var keys = new FakeSecretStore();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, keys, new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("k");
        pm.SetProvider("k", Providers.ApiKey, apiKey: "sk-ant-api03-X");
        pm.Add("v");
        pm.SetProvider("v", Providers.ApiKey, apiKey: "sk-ant-api03-Y");
        pm.SetProvider("v", Providers.Login); // key kept, not in use: reused when the import asks for apikey

        var p = pm.PreviewImport(Export(Login("k"), "{\"name\":\"k2\",\"provider\":\"apikey\"}",
            "{\"name\":\"v\",\"provider\":\"apikey\"}"), force: true);
        Assert.Equal("keeps its API key", p.Profiles[0].ProviderText);
        Assert.Equal("API key (enter it after importing)", p.Profiles[1].ProviderText);
        Assert.Equal("API key (the saved one is reused)", p.Profiles[2].ProviderText);
        Assert.Equal([false, true, false], p.Profiles.Select(x => x.NeedsSecret));
    }

    [Fact]
    public void Preview_MappingSkipReasons_MatchImport()
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Add("extra");
        var taken = Path.Combine(home.Dir, "taken");
        pm.Map("extra", taken);
        var json = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["profiles"] = new JsonArray(JsonNode.Parse(Login("work")), JsonNode.Parse("{\"name\":\"bad\",\"provider\":\"nope\"}")),
            ["folders"] = new JsonArray(
                new JsonObject { ["dir"] = taken, ["profile"] = "work" },
                new JsonObject { ["dir"] = Path.Combine(home.Dir, "x"), ["profile"] = "bad" },
                new JsonObject { ["dir"] = Path.Combine(home.Dir, "y"), ["profile"] = "ghost" },
                new JsonObject { ["dir"] = "bad\0path", ["profile"] = "work" }),
        }.ToJsonString();

        var p = pm.PreviewImport(json, force: false);
        var r = pm.Import(json, force: false);

        Assert.Equal(4, p.MappingsSkipped.Count);
        Assert.Equal(r.Skipped.Where(s => s.StartsWith("folder ")).OrderBy(x => x),
            p.MappingsSkipped.Select(m => $"folder {m.Dir}: {m.Reason}").OrderBy(x => x));
        var text = ProfileManager.FormatPreview(p, null, null);
        Assert.Contains("already mapped to extra", text);
        Assert.Contains("not a valid path", text);
        Assert.Contains("profile 'bad' doesn't exist here", text);
        Assert.Contains("profile 'ghost' doesn't exist here", text);
    }

    [Fact]
    public void Preview_Force_MappingReplacesOther()
    {
        var (pm, home) = Make();
        using var _ = home;
        pm.Add("extra");
        var dir = Path.Combine(home.Dir, "api");
        pm.Map("extra", dir);
        var json = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["profiles"] = new JsonArray(JsonNode.Parse(Login("work"))),
            ["folders"] = new JsonArray(new JsonObject { ["dir"] = dir, ["profile"] = "work" }),
        }.ToJsonString();

        var p = pm.PreviewImport(json, force: true);
        Assert.Equal([(FolderMapKey(dir), "work", (string?)"extra")], p.MappingsAdded);
        Assert.Contains($"+ {FolderMapKey(dir)} → work (replaces extra)", ProfileManager.FormatPreview(p, null, null));
    }

    [Fact]
    public void Preview_AutoSwitch_BadThreshold_Skipped()
    {
        var (pm, home) = Make();
        using var _ = home;
        var json = "{\"schemaVersion\":1,\"profiles\":[],\"autoSwitch\":{\"threshold\":2}}";
        var p = pm.PreviewImport(json, force: false);
        var r = pm.Import(json, force: false);
        Assert.False(p.HasAutoSwitch);
        Assert.NotNull(p.AutoSwitchSkipped);
        // Every problem Import reports is in the preview, joined.
        var reported = r.Skipped.Where(s => s.StartsWith("auto-switch: ")).Select(s => s["auto-switch: ".Length..]);
        Assert.Equal(string.Join("; ", reported), p.AutoSwitchSkipped);
        Assert.Contains($"Auto-switch settings: skipped ({p.AutoSwitchSkipped})", ProfileManager.FormatPreview(p, null, null));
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

        Assert.Equal([(FolderMapKey(company), "work", (string?)null)], p.MappingsAdded);
        Assert.Equal([(FolderMapKey(other), "work", "already mapped to extra")], p.MappingsSkipped);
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
