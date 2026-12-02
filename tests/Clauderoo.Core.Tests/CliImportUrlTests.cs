using Clauderoo.Cli;

namespace Clauderoo.Core.Tests;

/// <summary>`cr import https://…`: a fake fetch seam stands in for the network, so nothing here goes online.</summary>
[Collection("AppLog")]
public class CliImportUrlTests
{
    private const string Link = "https://acct.blob.core.windows.net/cfg/team.json?sv=2024&sig=SECRET123";
    private const string Masked = "https://acct.blob.core.windows.net/cfg/team.json?…";
    private const string Export = "{\"schemaVersion\":1,\"profiles\":[{\"name\":\"team\",\"provider\":\"login\"}]}";

    private sealed class Fetch
    {
        public List<(Uri Url, ImportHeader? Header)> Calls { get; } = [];
        public string Body { get; init; } = Export;
        public Task<string> Invoke(Uri u, ImportHeader? h) { Calls.Add((u, h)); return Task.FromResult(Body); }
    }

    private static (int code, string o, string e) Run(ProfileManager pm, Fetch fetch, Func<TextReader?> input,
        Func<string?>? secret = null, Func<string, string?>? env = null, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = Commands.Run(args, o, e, pm, _ => 0, _ => 0, wtAvailable: true, claudePath: "claude.cmd",
            readSecret: secret ?? (() => throw new InvalidOperationException("no secret expected")),
            getEnv: env ?? (_ => null), askInput: input, fetch: fetch.Invoke);
        return (code, o.ToString(), e.ToString());
    }

    private static string ConfigText(ProfileManager pm) => File.ReadAllText(pm.Paths.ConfigFile);

    [Fact]
    public void Url_PreviewThenYes_Imports()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => new StringReader("y\n"), args: ["import", Link]);
        Assert.Equal(0, r.code);
        Assert.Contains($"Source: {Masked} (", r.o);
        Assert.Contains("+ team", r.o);
        Assert.Contains("Import this? [y/N] ", r.o);
        Assert.Contains("Created: team", r.o);
        Assert.True(pm.Config.Profiles.ContainsKey("team"));
        var call = Assert.Single(fetch.Calls);
        Assert.Equal(Link, call.Url.AbsoluteUri);
        Assert.Null(call.Header);
    }

    [Fact]
    public void Url_GitHubLink_IsRewrittenBeforeFetchAndShown()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => new StringReader("y\n"), args: ["import", "https://github.com/o/r/blob/main/team.json", "--yes"]);
        Assert.Equal(0, r.code);
        Assert.Equal("https://raw.githubusercontent.com/o/r/main/team.json", Assert.Single(fetch.Calls).Url.AbsoluteUri);
        Assert.Contains("Source: https://raw.githubusercontent.com/o/r/main/team.json (", r.o);
    }

    [Theory]
    [InlineData("n\n")]
    [InlineData("\n")]
    [InlineData("no\n")]
    [InlineData("yess\n")]
    [InlineData("ok\n")]
    public void Url_No_NothingImported_ConfigUnchanged(string answer)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var before = ConfigText(pm);
        var r = Run(pm, new Fetch(), () => new StringReader(answer), args: ["import", Link]);
        Assert.Equal(1, r.code);
        Assert.Contains("Nothing imported.", r.o);
        Assert.Equal(before, ConfigText(pm));
    }

    [Theory]
    [InlineData("y\n")]
    [InlineData("Y\n")]
    [InlineData("yes\n")]
    [InlineData(" YES \n")]
    [InlineData("Yes\n")]
    public void Url_YesAnswers_Import(string answer)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = Run(pm, new Fetch(), () => new StringReader(answer), args: ["import", Link]);
        Assert.Equal(0, r.code);
        Assert.Contains("Import this? [y/N] ", r.o);
        Assert.Contains("Created: team", r.o);
    }

    [Fact]
    public void Url_LeadingSpace_IsStillALink_QueryNotEchoed()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch { Body = "not json" };
        var r = Run(pm, fetch, () => null, args: ["import", " " + Link, "--yes"]);
        Assert.Equal(1, r.code);
        Assert.Equal(Link, Assert.Single(fetch.Calls).Url.AbsoluteUri);
        Assert.DoesNotContain("File not found", r.e);
        Assert.DoesNotContain("SECRET123", r.o + r.e);
    }

    [Theory]
    [InlineData("acct.blob.core.windows.net/cfg/t.json?sv=1&sig=SECRET123")]
    [InlineData("ftp://host/x.json?sig=SECRET123")]
    public void NotAnHttpsLink_RefusedWithoutEcho_NoFileLookup(string arg)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        AppLog.Start(home.Paths, "test");
        var fetch = new Fetch();
        (int code, string o, string e) r;
        try { r = Run(pm, fetch, () => null, args: ["import", arg, "--yes"]); }
        finally { AppLog.Stop(); }
        Assert.Equal(1, r.code);
        Assert.Contains("That isn't a valid https:// link. Only https:// links are supported.", r.e);
        Assert.DoesNotContain("File not found", r.e);
        Assert.Empty(fetch.Calls);
        var log = string.Concat(Directory.GetFiles(Path.Combine(home.Paths.Root, "logs")).Select(AtomicFile.ReadAllTextShared));
        Assert.DoesNotContain("SECRET123", r.o + r.e + log);
    }

    [Fact]
    public void LocalFile_StillImports()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var file = Path.Combine(home.Paths.Root, "team.json");
        File.WriteAllText(file, Export);
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => null, args: ["import", file]);
        Assert.Equal(0, r.code);
        Assert.Contains("Created: team", r.o);
        Assert.Empty(fetch.Calls);
    }

    [Fact]
    public void HeaderEnv_NameWithTrailingNewline_Refused()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var asked = new List<string>();
        var r = Run(pm, new Fetch(), () => null, env: n => { asked.Add(n); return "v"; },
            args: ["import", Link, "--yes", "--header-env", "x-api-key=TEAM_KEY\n"]);
        Assert.Equal(1, r.code);
        Assert.Contains("must be an environment variable name", r.e);
        Assert.Empty(asked);
    }

    [Theory]
    [InlineData("x-api-key=sk-live-abc123")]
    [InlineData("x-api-key=1SECRET")]
    [InlineData("x-api-key=sk live abc123")]
    public void HeaderEnv_ValueInsteadOfName_RefusedWithoutEcho(string spec)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        AppLog.Start(home.Paths, "test");
        var fetch = new Fetch();
        var asked = new List<string>();
        (int code, string o, string e) r;
        try { r = Run(pm, fetch, () => null, env: n => { asked.Add(n); return null; }, args: ["import", Link, "--yes", "--header-env", spec]); }
        finally { AppLog.Stop(); }
        Assert.Equal(1, r.code);
        Assert.Contains("The part after = in --header-env must be an environment variable name, not the value.", r.e);
        Assert.Empty(asked);
        Assert.Empty(fetch.Calls);
        var secret = spec[(spec.IndexOf('=') + 1)..];
        var log = string.Concat(Directory.GetFiles(Path.Combine(home.Paths.Root, "logs")).Select(AtomicFile.ReadAllTextShared));
        Assert.Contains("cr import:", log);
        Assert.DoesNotContain(secret, r.o + r.e + log);
    }

    [Fact]
    public void Url_Eof_Cancels()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var before = ConfigText(pm);
        var r = Run(pm, new Fetch(), () => new StringReader(""), args: ["import", Link]);
        Assert.Equal(1, r.code);
        Assert.Contains("Nothing imported.", r.o);
        Assert.Equal(before, ConfigText(pm));
    }

    [Fact]
    public void Url_Yes_Flag_SkipsQuestion()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = Run(pm, new Fetch(), () => throw new InvalidOperationException("no question expected"), args: ["import", Link, "--yes"]);
        Assert.Equal(0, r.code);
        Assert.Contains("Source: ", r.o);
        Assert.DoesNotContain("Import this?", r.o);
        Assert.Contains("Created: team", r.o);
    }

    [Fact]
    public void Url_NoConsole_NoYes_Refuses()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var before = ConfigText(pm);
        var r = Run(pm, fetch, () => null, args: ["import", Link]);
        Assert.Equal(1, r.code);
        Assert.Contains("Add --yes to import from a URL without a console.", r.e);
        Assert.Empty(fetch.Calls);
        Assert.Equal(before, ConfigText(pm));
    }

    [Fact]
    public void Url_Force_UpdatesExisting()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        pm.Add("team");
        var r = Run(pm, new Fetch(), () => null, args: ["import", Link, "--yes"]);
        Assert.Contains("= team", r.o);
        Assert.Contains("Skipped:", r.o);
        r = Run(pm, new Fetch(), () => null, args: ["import", Link, "--yes", "--force"]);
        Assert.Contains("~ team", r.o);
        Assert.Contains("Updated: team", r.o);
    }

    [Fact]
    public void Url_Http_Refused()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => null, args: ["import", "http://x.test/a.json", "--yes"]);
        Assert.Equal(1, r.code);
        Assert.Contains("Only https:// links are supported.", r.e);
        Assert.Empty(fetch.Calls);
    }

    [Fact]
    public void Header_Prompt_UsesSecretReader_ValueNotInOutput()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var asked = 0;
        var r = Run(pm, fetch, () => new StringReader("y\n"), () => { asked++; return "hunter2-VALUE"; },
            args: ["import", Link, "--header", "x-api-key"]);
        Assert.Equal(0, r.code);
        Assert.Equal(1, asked);
        Assert.Equal(new ImportHeader("x-api-key", "hunter2-VALUE"), Assert.Single(fetch.Calls).Header);
        Assert.DoesNotContain("hunter2", r.o + r.e);
    }

    [Fact]
    public void Header_EmptyValue_Refuses()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => new StringReader("y\n"), () => "  ", args: ["import", Link, "--header", "x-api-key"]);
        Assert.Equal(1, r.code);
        Assert.Contains("No value was given for header x-api-key.", r.e);
        Assert.Empty(fetch.Calls);
    }

    [Fact]
    public void Header_InvalidName_Refused()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => new StringReader("y\n"), () => "v", args: ["import", Link, "--header", "Host"]);
        Assert.Equal(1, r.code);
        Assert.Contains("The Host header can't be set.", r.e);
        Assert.Empty(fetch.Calls);
    }

    [Fact]
    public void HeaderEnv_ReadsVariable()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => null, env: n => n == "TEAM_KEY" ? "hunter2-VALUE" : null,
            args: ["import", Link, "--yes", "--header-env", "x-api-key=TEAM_KEY"]);
        Assert.Equal(0, r.code);
        Assert.Equal(new ImportHeader("x-api-key", "hunter2-VALUE"), Assert.Single(fetch.Calls).Header);
        Assert.DoesNotContain("hunter2", r.o + r.e);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void HeaderEnv_Missing_Message(string? value)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => null, env: _ => value, args: ["import", Link, "--yes", "--header-env", "x-api-key=TEAM_KEY"]);
        Assert.Equal(1, r.code);
        Assert.Contains("Environment variable TEAM_KEY is not set.", r.e);
        Assert.Empty(fetch.Calls);
    }

    [Theory]
    [InlineData("x-api-key")]
    [InlineData("=TEAM_KEY")]
    [InlineData("x-api-key=")]
    public void HeaderEnv_BadForm_UsageError(string spec)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = Run(pm, new Fetch(), () => null, args: ["import", Link, "--yes", "--header-env", spec]);
        Assert.Equal(1, r.code);
        Assert.Contains("Usage: clauderoo import <file|https-url>", r.e);
    }

    [Fact]
    public void Header_And_HeaderEnv_Together_UsageError()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = Run(pm, new Fetch(), () => null, () => "v", n => "v",
            args: ["import", Link, "--yes", "--header", "a", "--header-env", "b=C"]);
        Assert.Equal(1, r.code);
        Assert.Contains("Usage: clauderoo import <file|https-url>", r.e);
    }

    [Fact]
    public void Header_NoConsole_Refuses()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => null, args: ["import", Link, "--yes", "--header", "x-api-key"]);
        Assert.Equal(1, r.code);
        Assert.Contains("--header needs a console to ask for the value; use --header-env <name>=<ENVVAR> instead.", r.e);
        Assert.Empty(fetch.Calls);
    }

    [Theory]
    [InlineData("--header", "x-api-key")]
    [InlineData("--header-env", "x-api-key=TEAM_KEY")]
    public void Header_WithLocalFile_UsageError(string flag, string value)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var file = Path.Combine(home.Dir, "team.json");
        File.WriteAllText(file, Export);
        var r = Run(pm, new Fetch(), () => null, () => "v", _ => "v", args: ["import", file, flag, value]);
        Assert.Equal(1, r.code);
        Assert.Contains("Usage: clauderoo import <file|https-url> [--force] [--yes] [--header <name> | --header-env <name>=<ENVVAR>]", r.e);
        Assert.False(pm.Config.Profiles.ContainsKey("team"));
    }

    [Fact]
    public void LocalFile_Unchanged_NoQuestion()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var file = Path.Combine(home.Dir, "team.json");
        File.WriteAllText(file, Export);
        var fetch = new Fetch();
        var r = Run(pm, fetch, () => throw new InvalidOperationException("no question expected"), args: ["import", file]);
        Assert.Equal(0, r.code);
        Assert.Equal("Created: team" + Environment.NewLine, r.o);
        Assert.Empty(fetch.Calls);
    }

    [Fact]
    public void Output_NeverContainsQueryOrHeaderValue()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        AppLog.Start(home.Paths, "test");
        var outputs = new List<string>();
        try
        {
            // Success, a refused answer, a fetch failure and an invalid export: none may echo the query or the header value.
            var ok = Run(pm, new Fetch(), () => new StringReader("y\n"), () => "hunter2-VALUE", args: ["import", Link, "--header", "x-api-key"]);
            Assert.Equal(0, ok.code);
            outputs.Add(ok.o + ok.e);
            var no = Run(pm, new Fetch(), () => new StringReader("n\n"), () => "hunter2-VALUE", args: ["import", Link, "--header", "x-api-key"]);
            outputs.Add(no.o + no.e);
            var bad = Run(pm, new Fetch { Body = "not json" }, () => null, env: _ => "hunter2-VALUE",
                args: ["import", Link, "--yes", "--header-env", "x-api-key=TEAM_KEY"]);
            Assert.Equal(1, bad.code);
            outputs.Add(bad.o + bad.e);
            var failing = new Func<Uri, ImportHeader?, Task<string>>((u, h) =>
                throw new ClauderooException($"Couldn't download {ImportSource.Mask(u)}: no route"));
            var o = new StringWriter();
            var e = new StringWriter();
            Assert.Equal(1, Commands.Run(["import", Link, "--yes"], o, e, pm, _ => 0, _ => 0, wtAvailable: true,
                askInput: () => null, fetch: failing));
            outputs.Add(o.ToString() + e);
            Assert.Contains($"Couldn't download {Masked}: no route", e.ToString());
        }
        finally { AppLog.Stop(); }
        var log = string.Concat(Directory.GetFiles(Path.Combine(home.Paths.Root, "logs")).Select(AtomicFile.ReadAllTextShared));
        Assert.Contains(Masked, log);
        foreach (var text in outputs.Append(log))
        {
            Assert.DoesNotContain("SECRET123", text);
            Assert.DoesNotContain("sig=", text);
            Assert.DoesNotContain("hunter2", text);
        }
    }
}
