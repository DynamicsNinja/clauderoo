using System.Diagnostics;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>
/// Before the tray opens a terminal or VS Code for a profile: is Claude Code installed? If not, it offers to install
/// it instead of opening a window that only says it's missing. Nothing is installed without the user's click.
/// </summary>
internal sealed class ClaudeCheck(Func<string?> find, Func<bool> ask, Action install)
{
    public const string Heading = "Claude Code isn't installed";
    public const string Text =
        "clauderoo starts Claude Code for your profiles, so it needs it installed first.\n\n" +
        "Install it now? A window opens and runs Anthropic's installer (" + ClaudeInstaller.ScriptUrl + "). " +
        "When it's done, start your profile again.";
    public const string InstallButton = "Install Claude Code";

    /// <summary>The real one: finds claude on the current PATH, asks in the themed dialog, opens the installer window.</summary>
    public static ClaudeCheck Default { get; } = new(FindClaude, AskToInstall, OpenInstaller);

    public static string? FindClaude()
    {
        try { return Launcher.ResolveClaude(); }
        catch (ClauderooException) { return null; }
    }

    /// <summary>The themed question; WPF must be running (the tray's is; a desktop shortcut starts it first).</summary>
    public static bool AskToInstall() =>
        ThemedMessage.Confirm(null, Heading, Text, InstallButton, icon: System.Windows.MessageBoxImage.Information);

    public static void OpenInstaller() => Process.Start(ClaudeInstaller.WindowStartInfo())?.Dispose();

    /// <summary>A check that always passes: the isolated tray of the tests, which never starts anything real.</summary>
    public static ClaudeCheck Skip { get; } = new(() => "claude", () => false, () => { });

    /// <summary>True when claude is installed. Otherwise offers to install it (opening the installer if accepted) and returns false.</summary>
    public bool Ready()
    {
        if (find() != null) return true;
        if (ask()) install();
        return false;
    }
}
