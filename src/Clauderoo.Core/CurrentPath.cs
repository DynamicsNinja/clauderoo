namespace Clauderoo.Core;

/// <summary>
/// The PATH a process started now would get. A process keeps the PATH it started with, so a long-running one (the
/// tray, or a terminal it opened) doesn't see a folder an installer added later, such as Claude Code's.
/// </summary>
public static class CurrentPath
{
    /// <summary>The machine PATH, then the user PATH, from the registry, then the entries only this process has.</summary>
    public static string Read() =>
        Merge(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
            Environment.GetEnvironmentVariable("PATH"),
            Environment.ExpandEnvironmentVariables);

    /// <summary>
    /// Windows builds a new process's PATH as the machine entries then the user ones, with %VARS% expanded. Entries
    /// only <paramref name="current"/> has (put there by whoever started this process) are kept at the end.
    /// Duplicates are dropped, ignoring case, quotes and a trailing backslash.
    /// </summary>
    public static string Merge(string? machine, string? user, string? current, Func<string, string> expand)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<string>();
        void Add(string? path, bool expandVars)
        {
            foreach (var raw in (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var entry = expandVars ? expand(raw) : raw;
                if (seen.Add(entry.Trim('"').TrimEnd('\\'))) entries.Add(entry);
            }
        }
        Add(machine, true);
        Add(user, true);
        Add(current, false);
        return string.Join(';', entries);
    }

    /// <summary>Gives this process the current PATH, so what it starts from now on gets it too.</summary>
    public static void Refresh() => Environment.SetEnvironmentVariable("PATH", Read());
}
