using Clauderoo.Core;

namespace Clauderoo.Tray;

// The Desktop shortcut dialog's entry point; the window itself is Wpf/ShortcutWindow.
static class ShortcutDialog
{
    /// <summary>Shows the dialog above <paramref name="owner"/>; the created .lnk path, or null on Cancel.</summary>
    public static string? Ask(IWin32Window owner, string profile, string? initialDir, string desktopDir, ClauderooPaths paths,
        Func<IWin32Window, string, bool> confirmReplace, Func<string> trayExe, Action checkVsCode,
        Func<string, string?> terminalProblem, Func<string, TasksResult> ensureTasks,
        Func<IWin32Window, string, bool> confirmWithoutTask, out bool taskAdded, out bool iconFellBack)
    {
        var w = new ShortcutWindow(profile, initialDir, desktopDir, confirmReplace, trayExe, checkVsCode, terminalProblem,
            ensureTasks, confirmWithoutTask, paths);
        var created = WpfHost.ShowDialog(w, owner.Handle) == true ? w.CreatedPath : null;
        taskAdded = created is not null && w.TaskAdded;
        iconFellBack = created is not null && w.IconFellBack;
        return created;
    }
}
