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

    public const string MayBeOpenNote = "Claude may still be open on this conversation.";

    public const string MayBeOpenStartingNew =
        "Claude may still be open on the last conversation here; starting a new one.";

    public const string IsolatedNote = "--previous doesn't apply to isolated runs; starting a new conversation.";

    /// <summary>A conversation written to this recently may still be open in another window.</summary>
    public static readonly TimeSpan RecentlyWritten = TimeSpan.FromMinutes(2);

    /// <summary>Whether <paramref name="c"/> is one <c>--previous</c> may offer for <paramref name="dir"/>.</summary>
    public static bool Offers(Conversation c, string profile, string dir) =>
        !c.Isolated && !c.Headless && c.Profile == profile && c.Cwd != null && SameFolder(c.Cwd, dir);

    public static Conversation? Latest(IEnumerable<Conversation> all, string profile, string dir) =>
        all.Where(c => Offers(c, profile, dir))
            .OrderByDescending(c => c.When)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>Reads conversation heads newest-first and stops at the first one it may offer.</summary>
    public static Conversation? Latest(ProfileManager pm, string profile, string dir) =>
        ConversationIndex.NewestFirst(pm, profile).FirstOrDefault(c => Offers(c, profile, dir));

    /// <summary>
    /// Whether Claude may still have <paramref name="c"/> open: its file was written in the last two minutes, or a
    /// clauderoo-started Claude of this profile is running in this folder. Resuming it then would have two windows
    /// appending to one conversation.
    /// </summary>
    public static bool MayBeOpen(Conversation c, string dir, DateTimeOffset now, IEnumerable<RunningSession> running) =>
        now - c.When < RecentlyWritten
        || running.Any(s => s.Profile == c.Profile && s.Dir != null && SameFolder(s.Dir, dir));

    /// <summary>Same folder, ignoring case, slash style and a trailing slash. A path that can't be resolved matches nothing.</summary>
    public static bool SameFolder(string a, string b) =>
        Full(a) is { } x && Full(b) is { } y && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);

    private static string? Full(string p)
    {
        try { return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return null;
        }
    }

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
    public static bool? AskConsole(Conversation c, TextReader input, TextWriter output, DateTimeOffset now, bool mayBeOpen = false)
    {
        // FirstPrompt is already trimmed and cut to PromptLength when it's read.
        var prompt = string.IsNullOrWhiteSpace(c.FirstPrompt) ? "(no prompt text)" : c.FirstPrompt!;
        if (mayBeOpen) output.WriteLine(MayBeOpenNote);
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

    /// <summary>Claude args that already pick a conversation (or start a fixed one), so --previous adds nothing.</summary>
    public static bool PicksConversation(IReadOnlyList<string> claudeArgs) =>
        claudeArgs.Any(a => a is "--resume" or "-r" or "--continue" or "-c" or "--session-id"
            || a.StartsWith("--resume=", StringComparison.Ordinal)
            || a.StartsWith("--continue=", StringComparison.Ordinal)
            || a.StartsWith("--session-id=", StringComparison.Ordinal));

    /// <param name="ask">Asks the person (the bool says Claude may still be open on it); null when it can't ask.</param>
    /// <param name="mayBeOpen">See <see cref="MayBeOpen"/>: `last` then asks first, as `ask` does.</param>
    public static IReadOnlyList<string> Args(PreviousMode mode, Conversation? latest,
        IReadOnlyList<string> extraClaudeArgs, Func<Conversation, bool, bool?> ask, TextWriter output, bool mayBeOpen = false)
    {
        if (mode == PreviousMode.New || latest == null) return [];
        if (PicksConversation(extraClaudeArgs)) return [];
        if (mode == PreviousMode.Last && !mayBeOpen) return ["--resume", latest.Id];
        var answer = ask(latest, mayBeOpen);
        if (answer == null)
        {
            output.WriteLine(mayBeOpen ? MayBeOpenStartingNew : CantAskNote);
            return [];
        }
        return answer == true ? ["--resume", latest.Id] : [];
    }
}
