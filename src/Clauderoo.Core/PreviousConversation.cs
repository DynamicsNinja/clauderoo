namespace Clauderoo.Core;

public enum PreviousMode { New, Last, Ask }

/// <summary>
/// Finds the latest conversation of a profile in a folder, asks whether to resume it, and works out Claude's extra args.
/// </summary>
public static class PreviousConversation
{
    public const string Flag = "--previous";
    public const string EnvVar = "CLAUDEROO_PREVIOUS";

    public const string CantAskNote =
        "Can't ask about the previous conversation here (no console input); starting a new one.";

    public static bool TryParse(string? s, out PreviousMode m)
    {
        m = PreviousMode.New;
        if (string.IsNullOrEmpty(s)) return false;
        switch (s.ToLowerInvariant())
        {
            case "last": m = PreviousMode.Last; return true;
            case "ask": m = PreviousMode.Ask; return true;
            case "new": m = PreviousMode.New; return true;
            default: return false;
        }
    }

    public static string Id(PreviousMode m) => m switch
    {
        PreviousMode.Last => "last",
        PreviousMode.Ask => "ask",
        _ => "new",
    };

    public static Conversation? Latest(IEnumerable<Conversation> all, string profile, string dir)
    {
        var want = Trim(dir);
        return all
            .Where(c => !c.Isolated && c.Profile == profile && c.Cwd != null &&
                        string.Equals(Trim(c.Cwd), want, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.When)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    public static Conversation? Latest(ProfileManager pm, string profile, string dir) =>
        Latest(ConversationIndex.List(pm, profile), profile, dir);

    private static string Trim(string p) => p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var d = now - when;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return Plural((int)d.TotalMinutes, "minute");
        if (d < TimeSpan.FromDays(1)) return Plural((int)d.TotalHours, "hour");
        return Plural((int)d.TotalDays, "day");
    }

    private static string Plural(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")} ago";

    /// <summary>True: resume. False: start new. Null: couldn't ask (end of input).</summary>
    public static bool? AskConsole(Conversation c, TextReader input, TextWriter output, DateTimeOffset now)
    {
        var prompt = string.IsNullOrWhiteSpace(c.FirstPrompt) ? "(no prompt text)" : c.FirstPrompt!;
        if (prompt.Length > ConversationIndex.PromptLength) prompt = prompt[..ConversationIndex.PromptLength];
        output.WriteLine($"Last conversation here: {Ago(c.When, now)} — \"{prompt}\"");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            output.Write("Resume it? [Y/n] ");
            output.Flush();
            var line = input.ReadLine();
            if (line == null) return null;
            switch (line.Trim())
            {
                case "" or "y" or "Y": return true;
                case "n" or "N": return false;
            }
        }
        return false;
    }

    public static IReadOnlyList<string> Args(PreviousMode mode, Conversation? latest,
        IReadOnlyList<string> extraClaudeArgs, Func<Conversation, bool?> ask, TextWriter output)
    {
        if (mode == PreviousMode.New || latest == null) return [];
        if (extraClaudeArgs.Any(a => a is "--resume" or "-r" or "--continue" or "-c")) return [];
        if (mode == PreviousMode.Last) return ["--resume", latest.Id];
        var answer = ask(latest);
        if (answer == null)
        {
            output.WriteLine(CantAskNote);
            return [];
        }
        return answer == true ? ["--resume", latest.Id] : [];
    }
}
