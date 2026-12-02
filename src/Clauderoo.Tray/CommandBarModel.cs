using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>What a command-bar entry does.</summary>
internal enum CommandKind
{
    /// <summary>Start a session of <see cref="Command.Profile"/>.</summary>
    StartProfile,
    /// <summary>Show <see cref="Command.Profile"/> in the main window.</summary>
    OpenProfile,
    /// <summary>Open <see cref="Command.Dir"/> in a terminal with its profile, as the folder launcher's Enter.</summary>
    FolderTerminal,
    /// <summary>Open <see cref="Command.Dir"/> in VS Code with its profile, as the folder launcher's Ctrl+Enter.</summary>
    FolderCode,
    /// <summary>Show the app page <see cref="Command.Page"/>.</summary>
    OpenPage,
}

/// <summary>A command-bar entry: its title and the line under it, and what it acts on.</summary>
internal sealed record Command(CommandKind Kind, string Title, string Detail, string? Profile = null, string? Dir = null, string? Page = null);

/// <summary>
/// The Ctrl+K bar, with no UI: profiles (start, open), mapped folders (open in a terminal or VS Code) and the app
/// pages that match what was typed. Folders are found as the folder launcher finds them (<see cref="LauncherModel.Rows"/>:
/// the path or the profile's name, most recently used first); profiles and pages by their names, the same way.
/// </summary>
internal sealed class CommandBarModel(ProfileManager pm, Func<DateTimeOffset> now, Func<string, bool> dirExists)
{
    /// <summary>The matching commands: profiles first, then folders, then the app pages. Empty text: all of them.</summary>
    public IReadOnlyList<Command> Search(string q)
    {
        q = (q ?? "").Trim();
        var list = new List<Command>();
        ClauderooConfig? cfg;
        IReadOnlyList<ProfileInfo> profiles;
        try
        {
            cfg = pm.Config;
            profiles = pm.List();
        }
        catch (Exception) { cfg = null; profiles = []; } // a broken config: only the pages are offered

        foreach (var p in profiles.Where(p => Matches(p.Name, q)))
        {
            var what = TrayText.Describe(p);
            list.Add(new Command(CommandKind.StartProfile, $"Start {p.Name}", $"Start a session · {what}", Profile: p.Name));
            list.Add(new Command(CommandKind.OpenProfile, $"Open {p.Name}", $"Show its settings · {what}", Profile: p.Name));
        }

        if (cfg != null)
        {
            var state = LauncherState.Load(pm.Paths);
            foreach (var row in LauncherModel.Rows(cfg, state, null, q, now(), dirExists))
            {
                list.Add(new Command(CommandKind.FolderTerminal, row.Name, $"Open in a terminal · {row.Detail}", row.Profile, row.Dir));
                list.Add(new Command(CommandKind.FolderCode, row.Name, $"Open in VS Code · {row.Detail}", row.Profile, row.Dir));
            }
        }

        foreach (var key in ShellPages.AppPageKeys)
        {
            var title = ShellPages.AppPageTitle(key);
            if (Matches(title, q)) list.Add(new Command(CommandKind.OpenPage, title, "Open the page", Page: key));
        }
        return list;
    }

    /// <summary>The saved Previous choice of the folder launcher ("last", "ask" or "new"), which folder commands use too.</summary>
    public string Previous()
    {
        try { return LauncherState.Load(pm.Paths).Previous; }
        catch (Exception) { return "last"; }
    }

    /// <summary>The CLI a folder command runs: the folder launcher's, with its Previous choice.</summary>
    public static IReadOnlyList<string> CliArgs(Command c, string previous) => c.Kind switch
    {
        CommandKind.FolderTerminal => ["run", c.Profile!, c.Dir!, "--tab", DesktopShortcut.PreviousArgument, previous],
        CommandKind.FolderCode => ["code", c.Profile!, c.Dir!, DesktopShortcut.StartClaudeArgument, DesktopShortcut.PreviousArgument, previous],
        _ => throw new ArgumentException($"{c.Kind} runs no CLI.", nameof(c)),
    };

    private static bool Matches(string text, string q) => q.Length == 0 || text.Contains(q, StringComparison.OrdinalIgnoreCase);
}
