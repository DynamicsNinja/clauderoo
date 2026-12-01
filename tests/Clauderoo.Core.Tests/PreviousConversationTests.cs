using Clauderoo.Core;
using Xunit;

namespace Clauderoo.Core.Tests;

public class PreviousConversationTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static Conversation C(string id, string? cwd, DateTimeOffset when, string profile = "p", bool isolated = false,
        string? prompt = "hello") => new(id, profile, isolated, "slug", cwd, when, prompt, "f.jsonl");

    [Fact]
    public void Latest_PicksNewestInFolder()
    {
        var all = new[] { C("old", @"C:\p", T.AddHours(-2)), C("new", @"C:\p", T), C("other", @"C:\other", T.AddHours(1)) };
        Assert.Equal("new", PreviousConversation.Latest(all, "p", @"C:\p")!.Id);
    }

    [Fact]
    public void Latest_IgnoresSubfolderOtherProfileIsolatedNullCwd()
    {
        var all = new[]
        {
            C("sub", @"C:\p\sub", T), C("x", @"C:\p", T, profile: "x"),
            C("iso", @"C:\p", T, isolated: true), C("nul", null, T),
        };
        Assert.Null(PreviousConversation.Latest(all, "p", @"C:\p"));
    }

    [Fact]
    public void Latest_FolderMatchIgnoresCaseAndTrailingSlash()
    {
        var all = new[] { C("a", @"c:\P\", T) };
        Assert.Equal("a", PreviousConversation.Latest(all, "p", @"C:\p")!.Id);
    }

    [Theory, InlineData("last", PreviousMode.Last), InlineData("ASK", PreviousMode.Ask), InlineData("new", PreviousMode.New)]
    public void TryParse_Known(string s, PreviousMode m)
    {
        Assert.True(PreviousConversation.TryParse(s, out var got));
        Assert.Equal(m, got);
    }

    [Theory, InlineData(null), InlineData(""), InlineData("resume")]
    public void TryParse_Unknown(string? s) => Assert.False(PreviousConversation.TryParse(s, out _));

    [Fact]
    public void Id_RoundTrips()
    {
        foreach (var m in Enum.GetValues<PreviousMode>())
        {
            Assert.True(PreviousConversation.TryParse(PreviousConversation.Id(m), out var back));
            Assert.Equal(m, back);
        }
    }

    [Theory, InlineData(30, "just now"), InlineData(60, "1 minute ago"), InlineData(150, "2 minutes ago"),
        InlineData(3600, "1 hour ago"), InlineData(7300, "2 hours ago"), InlineData(86400, "1 day ago"),
        InlineData(3 * 86400, "3 days ago")]
    public void Ago_Formats(int seconds, string expected) =>
        Assert.Equal(expected, PreviousConversation.Ago(T.AddSeconds(-seconds), T));

    [Theory, InlineData("\n", true), InlineData("y\n", true), InlineData("Y\n", true), InlineData("n\n", false),
        InlineData("N\n", false), InlineData("x\ny\n", true), InlineData("x\nq\n", false), InlineData("", null)]
    public void AskConsole_Answers(string typed, bool? expected)
    {
        var output = new StringWriter();
        var got = PreviousConversation.AskConsole(C("a", @"C:\p", T.AddMinutes(-5), prompt: null), new StringReader(typed), output, T);
        Assert.Equal(expected, got);
        var text = output.ToString();
        Assert.Contains("Last conversation here: 5 minutes ago — \"(no prompt text)\"", text);
        Assert.Contains("Resume it? [Y/n] ", text);
    }

    [Fact]
    public void AskConsole_ShowsPromptAsRead()
    {
        // The index already cuts the prompt to PromptLength when it reads it (ConversationTests checks that), so the
        // question shows it as it is.
        var output = new StringWriter();
        var prompt = new string('a', ConversationIndex.PromptLength);
        PreviousConversation.AskConsole(C("a", @"C:\p", T, prompt: prompt), new StringReader("\n"), output, T);
        Assert.Contains($"\"{prompt}\"", output.ToString());
    }

    private static readonly IReadOnlyList<string> None = [];

    [Fact]
    public void Args_New_Empty() =>
        Assert.Empty(PreviousConversation.Args(PreviousMode.New, C("a", @"C:\p", T), None, (_, _) => throw new Exception(), new StringWriter()));

    [Fact]
    public void Args_Last_Resumes() =>
        Assert.Equal(["--resume", "a"], PreviousConversation.Args(PreviousMode.Last, C("a", @"C:\p", T), None, (_, _) => throw new Exception(), new StringWriter()));

    [Fact]
    public void Args_Ask_YesNo()
    {
        var c = C("a", @"C:\p", T);
        Assert.Equal(["--resume", "a"], PreviousConversation.Args(PreviousMode.Ask, c, None, (_, _) => true, new StringWriter()));
        Assert.Empty(PreviousConversation.Args(PreviousMode.Ask, c, None, (_, _) => false, new StringWriter()));
    }

    [Fact]
    public void Args_Ask_CantAsk_StartsNewWithNote()
    {
        var o = new StringWriter();
        Assert.Empty(PreviousConversation.Args(PreviousMode.Ask, C("a", @"C:\p", T), None, (_, _) => null, o));
        Assert.Contains("Can't ask about the previous conversation here (no console input); starting a new one.", o.ToString());
    }

    [Fact]
    public void Args_NoLatest_NeverAsks() =>
        Assert.Empty(PreviousConversation.Args(PreviousMode.Ask, null, None, (_, _) => throw new Exception(), new StringWriter()));

    [Theory, InlineData("--resume"), InlineData("-r"), InlineData("--continue"), InlineData("-c")]
    public void Args_ExplicitClaudeArg_Wins(string a) =>
        Assert.Empty(PreviousConversation.Args(PreviousMode.Last, C("a", @"C:\p", T), [a], (_, _) => throw new Exception(), new StringWriter()));

    [Theory, InlineData("--resume=abc"), InlineData("--continue=x"), InlineData("--session-id"), InlineData("--session-id=11111111-1111-1111-1111-111111111111")]
    public void Args_ExplicitClaudeArgWithValue_Wins(string a) =>
        Assert.Empty(PreviousConversation.Args(PreviousMode.Last, C("a", @"C:\p", T), ["--model", "opus", a], (_, _) => throw new Exception(), new StringWriter()));

    [Fact]
    public void Args_ExplicitClaudeArg_OtherArgsDontCount() =>
        Assert.Equal(["--resume", "a"], PreviousConversation.Args(PreviousMode.Last, C("a", @"C:\p", T), ["--model", "--resumes"], (_, _) => throw new Exception(), new StringWriter()));

    [Fact]
    public void Args_Last_MayBeOpen_AsksFirst()
    {
        var c = C("a", @"C:\p", T);
        bool? sawOpen = null;
        Assert.Equal(["--resume", "a"], PreviousConversation.Args(PreviousMode.Last, c, None, (_, open) => { sawOpen = open; return true; }, new StringWriter(), mayBeOpen: true));
        Assert.True(sawOpen);
        Assert.Empty(PreviousConversation.Args(PreviousMode.Last, c, None, (_, _) => false, new StringWriter(), mayBeOpen: true));
    }

    [Fact]
    public void Args_Ask_MayBeOpen_PassesItOn()
    {
        bool? sawOpen = null;
        PreviousConversation.Args(PreviousMode.Ask, C("a", @"C:\p", T), None, (_, open) => { sawOpen = open; return false; }, new StringWriter(), mayBeOpen: true);
        Assert.True(sawOpen);
    }

    [Theory, InlineData(PreviousMode.Last), InlineData(PreviousMode.Ask)]
    public void Args_MayBeOpen_CantAsk_StartsNewWithNote(PreviousMode mode)
    {
        var o = new StringWriter();
        Assert.Empty(PreviousConversation.Args(mode, C("a", @"C:\p", T), None, (_, _) => null, o, mayBeOpen: true));
        Assert.Contains("Claude may still be open on the last conversation here; starting a new one.", o.ToString());
        Assert.DoesNotContain("Can't ask", o.ToString());
    }

    [Fact]
    public void AskConsole_MayBeOpen_SaysSoFirst()
    {
        var output = new StringWriter();
        PreviousConversation.AskConsole(C("a", @"C:\p", T), new StringReader("n\n"), output, T, mayBeOpen: true);
        var text = output.ToString();
        Assert.StartsWith("Claude may still be open on this conversation." + Environment.NewLine + "Last conversation here:", text);
    }

    [Fact]
    public void AskConsole_NotOpen_NoNote() =>
        Assert.DoesNotContain("may still be open", Ask(C("a", @"C:\p", T)));

    private static string Ask(Conversation c)
    {
        var output = new StringWriter();
        PreviousConversation.AskConsole(c, new StringReader("n\n"), output, T);
        return output.ToString();
    }

    [Fact]
    public void Ago_FutureIsJustNow() => Assert.Equal("just now", PreviousConversation.Ago(T.AddMinutes(5), T));

    [Fact]
    public void Latest_FolderMatchIgnoresSlashStyle()
    {
        Assert.Equal("a", PreviousConversation.Latest([C("a", "C:/p/sub/", T)], "p", @"C:\p\sub")!.Id);
        Assert.Equal("b", PreviousConversation.Latest([C("b", @"C:\p\sub", T)], "p", "c:/P/sub")!.Id);
    }

    [Fact]
    public void SameFolder_UnresolvablePathMatchesNothing() =>
        Assert.False(PreviousConversation.SameFolder("C:\\p\0x", "C:\\p\0x"));

    [Theory, InlineData("sdk-cli"), InlineData("sdk-ts"), InlineData("SDK-py")]
    public void Latest_SkipsHeadlessRuns(string entrypoint)
    {
        var all = new[]
        {
            C("old", @"C:\p", T.AddHours(-1)) with { Entrypoint = "cli" },
            C("headless", @"C:\p", T) with { Entrypoint = entrypoint },
        };
        Assert.Equal("old", PreviousConversation.Latest(all, "p", @"C:\p")!.Id);
    }

    [Fact]
    public void Latest_NoEntrypointCounts() =>
        Assert.Equal("a", PreviousConversation.Latest([C("a", @"C:\p", T)], "p", @"C:\p")!.Id);

    private static RunningSession Session(string profile, string? dir) => new(profile, 1, T.UtcDateTime, dir);

    [Fact]
    public void MayBeOpen_WrittenInTheLastTwoMinutes()
    {
        Assert.True(PreviousConversation.MayBeOpen(C("a", @"C:\p", T.AddSeconds(-110)), @"C:\p", T, []));
        Assert.True(PreviousConversation.MayBeOpen(C("a", @"C:\p", T.AddSeconds(30)), @"C:\p", T, [])); // clock skew
        Assert.False(PreviousConversation.MayBeOpen(C("a", @"C:\p", T.AddMinutes(-3)), @"C:\p", T, []));
    }

    [Fact]
    public void MayBeOpen_LiveSessionOfThisProfileInThisFolder()
    {
        var c = C("a", @"C:\p", T.AddHours(-1));
        Assert.True(PreviousConversation.MayBeOpen(c, @"C:\p", T, [Session("p", "c:/P/")]));
        Assert.False(PreviousConversation.MayBeOpen(c, @"C:\p", T, [Session("x", @"C:\p")]));
        Assert.False(PreviousConversation.MayBeOpen(c, @"C:\p", T, [Session("p", @"C:\p\sub")]));
        Assert.False(PreviousConversation.MayBeOpen(c, @"C:\p", T, [Session("p", null)]));
    }
}
