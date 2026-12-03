using System.Collections.Concurrent;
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
internal sealed record Command(CommandKind Kind, string Title, string Detail, string? Profile = null, string? Dir = null, string? Page = null,
    bool Missing = false)
{
    /// <summary>
    /// The row's leading icon (a WPF-UI symbol name), so the kinds scan apart: Start is the play action, a profile its
    /// person, a folder its terminal or VS Code (as Settings' Terminal row and the Folders page's VS Code button), a page
    /// the page's own sidebar icon.
    /// </summary>
    public string Icon => Kind switch
    {
        CommandKind.StartProfile => "Play24",
        CommandKind.OpenProfile => "Person24",
        CommandKind.FolderTerminal => "WindowText24",
        CommandKind.FolderCode => "Code24",
        _ => Page is { } page ? ShellPages.AppPageIcon(page) : "Document24",
    };
}

/// <summary>
/// The Ctrl+K bar, with no UI: profiles (start, open), mapped folders (open in a terminal or VS Code) and the app
/// pages that match what was typed. Folders are found as the folder launcher finds them (<see cref="LauncherModel.Rows"/>:
/// the path or the profile's name, most recently used first); profiles and pages by their names, the same way.
/// <para>Typing never touches the disk: the profiles, config and launcher state are read by <see cref="Reload"/> (when
/// the bar opens), and whether each folder exists is checked off the UI thread by <see cref="RefreshFolders"/>; a
/// folder not checked yet counts as there.</para>
/// </summary>
internal sealed class CommandBarModel(ProfileManager pm, Func<DateTimeOffset> now, Func<string, bool> dirExists)
{
    private readonly ConcurrentDictionary<string, bool> _exists = new(StringComparer.OrdinalIgnoreCase);
    private ClauderooConfig? _cfg;
    private IReadOnlyList<ProfileInfo> _profiles = [];
    private LauncherState _state = new();
    private bool _loaded;
    private int _checking;

    /// <summary>Reads the profiles, the config and the launcher state (once, when the bar opens).</summary>
    public void Reload()
    {
        try
        {
            _cfg = pm.Config;
            _profiles = pm.List();
        }
        catch (Exception) { (_cfg, _profiles) = (null, []); } // a broken config: only the pages are offered
        try { _state = LauncherState.Load(pm.Paths); }
        catch (Exception) { _state = new LauncherState(); }
        _loaded = true;
    }

    /// <summary>Checks, on a worker thread, which mapped folders exist (one pass at a time).</summary>
    public Task RefreshFolders()
    {
        if (!_loaded) Reload();
        var dirs = _cfg?.Folders?.Keys.ToList() ?? [];
        if (Interlocked.Exchange(ref _checking, 1) == 1) return Task.CompletedTask;
        return Task.Run(() =>
        {
            try
            {
                foreach (var d in dirs)
                {
                    bool there;
                    try { there = dirExists(d); }
                    catch (Exception) { there = true; }
                    _exists[d] = there;
                }
            }
            finally { Interlocked.Exchange(ref _checking, 0); }
        });
    }

    /// <summary>The matching commands: profiles first, then folders, then the app pages. Empty text: all of them.</summary>
    public IReadOnlyList<Command> Search(string q)
    {
        if (!_loaded) Reload();
        q = (q ?? "").Trim();
        var list = new List<Command>();
        foreach (var p in _profiles.Where(p => Matches(p.Name, q)))
        {
            var what = TrayText.Describe(p);
            list.Add(new Command(CommandKind.StartProfile, $"Start {p.Name}", $"Start a session · {what}", Profile: p.Name));
            list.Add(new Command(CommandKind.OpenProfile, $"Open {p.Name}", $"Show its settings · {what}", Profile: p.Name));
        }

        if (_cfg != null)
        {
            foreach (var row in LauncherModel.Rows(_cfg, _state, null, q, now(), d => !_exists.TryGetValue(d, out var there) || there))
            {
                var missing = row.Missing ? " · " + LauncherModel.MissingLabel : "";
                list.Add(new Command(CommandKind.FolderTerminal, row.Name, $"Open in a terminal · {row.Detail}{missing}", row.Profile, row.Dir, Missing: row.Missing));
                list.Add(new Command(CommandKind.FolderCode, row.Name, $"Open in VS Code · {row.Detail}{missing}", row.Profile, row.Dir, Missing: row.Missing));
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
    public string Previous() => _state.Previous;

    /// <summary>The CLI a folder command runs: the folder launcher's, with its Previous choice.</summary>
    public static IReadOnlyList<string> CliArgs(Command c, string previous) => c.Kind switch
    {
        CommandKind.FolderTerminal => ["run", c.Profile!, c.Dir!, "--tab", DesktopShortcut.PreviousArgument, previous],
        CommandKind.FolderCode => ["code", c.Profile!, c.Dir!, DesktopShortcut.StartClaudeArgument, DesktopShortcut.PreviousArgument, previous],
        _ => throw new ArgumentException($"{c.Kind} runs no CLI.", nameof(c)),
    };

    private static bool Matches(string text, string q) => q.Length == 0 || text.Contains(q, StringComparison.OrdinalIgnoreCase);
}
