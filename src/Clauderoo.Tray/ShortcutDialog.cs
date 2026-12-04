using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>What the shortcut dialog made or saved, and what the caller still has to do (pin it) or say.</summary>
internal sealed record ShortcutDialogResult(ShortcutEntry Saved, string? Path, bool TaskAdded, bool IconFellBack,
    bool PinRequested, bool PinnedNameKept);

// The Desktop shortcut dialog's entry point; the window itself is Wpf/ShortcutWindow.
static class ShortcutDialog
{
    /// <summary>
    /// Shows the dialog above <paramref name="owner"/>, for a new shortcut or, with <paramref name="editing"/>, to edit
    /// one; what it made or saved, or null on Cancel.
    /// </summary>
    public static ShortcutDialogResult? Ask(IWin32Window owner, string profile, string? initialDir, string desktopDir, ClauderooPaths paths,
        Func<IWin32Window, string, bool> confirmReplace, Func<string> trayExe, Action checkVsCode,
        Func<string, string?> terminalProblem, Func<string, TasksResult> ensureTasks,
        Func<IWin32Window, string, bool> confirmWithoutTask,
        IReadOnlyList<TerminalChoice.Option>? terminals = null, TerminalChoice.Option? preferredTerminal = null,
        ShortcutEntry? editing = null)
    {
        var w = new ShortcutWindow(profile, initialDir, desktopDir, confirmReplace, trayExe, checkVsCode, terminalProblem,
            ensureTasks, confirmWithoutTask, paths, terminals: terminals, preferredTerminal: preferredTerminal, editing: editing);
        if (!w.ShowAsDialog(owner.Handle) || w.Saved is null) return null;
        return new ShortcutDialogResult(w.Saved, w.CreatedPath, w.TaskAdded, w.IconFellBack, w.PinRequested, w.PinnedNameKept);
    }
}
