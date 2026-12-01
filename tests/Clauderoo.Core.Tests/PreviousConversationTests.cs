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
    public void AskConsole_ShowsPromptTrimmed()
    {
        var output = new StringWriter();
        var long_ = new string('a', ConversationIndex.PromptLength + 20);
        PreviousConversation.AskConsole(C("a", @"C:\p", T, prompt: long_), new StringReader("\n"), output, T);
        Assert.Contains($"\"{new string('a', ConversationIndex.PromptLength)}\"", output.ToString());
        Assert.DoesNotContain(new string('a', ConversationIndex.PromptLength + 1), output.ToString());
    }

    private static readonly IReadOnlyList<string> None = [];

    [Fact]
    public void Args_New_Empty() =>
        Assert.Empty(PreviousConversation.Args(PreviousMode.New, C("a", @"C:\p", T), None, _ => throw new Exception(), new StringWriter()));

    [Fact]
    public void Args_Last_Resumes() =>
        Assert.Equal(["--resume", "a"], PreviousConversation.Args(PreviousMode.Last, C("a", @"C:\p", T), None, _ => throw new Exception(), new StringWriter()));

    [Fact]
    public void Args_Ask_YesNo()
    {
        var c = C("a", @"C:\p", T);
        Assert.Equal(["--resume", "a"], PreviousConversation.Args(PreviousMode.Ask, c, None, _ => true, new StringWriter()));
        Assert.Empty(PreviousConversation.Args(PreviousMode.Ask, c, None, _ => false, new StringWriter()));
    }

    [Fact]
    public void Args_Ask_CantAsk_StartsNewWithNote()
    {
        var o = new StringWriter();
        Assert.Empty(PreviousConversation.Args(PreviousMode.Ask, C("a", @"C:\p", T), None, _ => null, o));
        Assert.Contains("Can't ask about the previous conversation here (no console input); starting a new one.", o.ToString());
    }

    [Fact]
    public void Args_NoLatest_NeverAsks() =>
        Assert.Empty(PreviousConversation.Args(PreviousMode.Ask, null, None, _ => throw new Exception(), new StringWriter()));

    [Theory, InlineData("--resume"), InlineData("-r"), InlineData("--continue"), InlineData("-c")]
    public void Args_ExplicitClaudeArg_Wins(string a) =>
        Assert.Empty(PreviousConversation.Args(PreviousMode.Last, C("a", @"C:\p", T), [a], _ => throw new Exception(), new StringWriter()));
}
