using System.Collections.Concurrent;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// Whether mapped folders exist, as the folder launcher checks them (LauncherWindow's CheckAsync): on a worker thread,
/// and an answer that doesn't come within the timeout (a dead share) counts as present. The flyout lists only folders
/// not known to be missing, and checks a folder again before starting it.
/// </summary>
internal sealed class FolderChecks(Func<string, bool> dirExists, TimeSpan? timeout = null)
{
    private readonly TimeSpan _timeout = timeout ?? LauncherWindow.DefaultCheckTimeout;
    private readonly ConcurrentDictionary<string, bool> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last answer for <paramref name="dir"/>; not checked yet counts as present, as in the launcher.</summary>
    public bool Exists(string dir) => !_known.TryGetValue(dir, out var known) || known;

    /// <summary>Checks <paramref name="dirs"/> in the background (each flyout open), so the next search lists what's there.</summary>
    public Task Prime(IEnumerable<string> dirs) =>
        Task.WhenAll(dirs.Distinct(StringComparer.OrdinalIgnoreCase).Select(CheckAsync).ToList());

    /// <summary>Checks <paramref name="dir"/> now (on a worker thread, with the timeout) and remembers the answer.</summary>
    public async Task<bool> CheckAsync(string dir)
    {
        var check = Task.Run(() =>
        {
            try { return dirExists(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
            catch (Exception) { return true; } // "don't know", like a timeout
        });
        var found = await Task.WhenAny(check, Task.Delay(_timeout)).ConfigureAwait(false) != check || await check.ConfigureAwait(false);
        _known[dir] = found;
        return found;
    }
}

/// <summary>
/// Starts a session in a mapped folder from the flyout's search, the way the folder launcher does: the folder is
/// checked first, then the hidden CLI runs <c>run &lt;profile&gt; &lt;dir&gt; --tab --previous &lt;mode&gt;</c> with
/// the launcher's saved Previous choice, and the launch is recorded in launcher.json (most recently used first).
/// </summary>
internal static class FolderStart
{
    /// <summary>The CLI arguments, as LauncherWindow builds them for a terminal launch.</summary>
    public static IReadOnlyList<string> Args(string profile, string dir, string previous) =>
        ["run", profile, dir, "--tab", DesktopShortcut.PreviousArgument, previous];

    /// <summary>Null when the session started; otherwise what went wrong, in plain words (the tray shows a balloon).</summary>
    public static async Task<string?> RunAsync(string profile, string dir, FolderChecks checks, ClauderooPaths paths,
        Func<IReadOnlyList<string>, (int Code, string Err)> runCli, Func<DateTimeOffset> now)
    {
        if (!await checks.CheckAsync(dir)) return LauncherWindow.MissingText;
        var state = LauncherState.Load(paths);
        var args = Args(profile, dir, state.Previous);
        var result = await Task.Run(() => runCli(args));
        if (result.Code != 0)
        {
            var text = result.Err.Trim();
            return text.Length > 0 ? text : "Claude couldn't be started.";
        }
        var fresh = LauncherState.Load(paths); // the launcher may have saved meanwhile: keep its changes
        fresh.MarkUsed(dir, now());
        fresh.Save(paths);
        return null;
    }
}
