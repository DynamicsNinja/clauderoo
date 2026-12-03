using System.Runtime.InteropServices;
using System.Windows.Controls;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// "Use from Claude…": shows the one-time `claude mcp add` command (the same text `cr mcp install` prints) with a Copy
/// button. It only shows and copies: it never runs the command and never writes ~/.claude.json.
/// </summary>
sealed partial class UseFromClaudeDialog : ClauderooWindow
{
    private readonly Func<string, bool> _copyToClipboard;

    /// <param name="command">The command text (<see cref="McpRegistration.Command()"/>).</param>
    /// <param name="copyToClipboard">Puts text on the clipboard; true when it worked. Tests inject it.</param>
    internal UseFromClaudeDialog(string command, Func<string, bool>? copyToClipboard = null)
    {
        _copyToClipboard = copyToClipboard ?? SetClipboard;
        InitializeComponent();
        Explanation.Text = McpRegistration.Explanation;
        Command.Text = command;
        // Focus on open: Copy, nothing pre-selected in the command (C-20).
        Loaded += (_, _) => CopyButton.Focus();
    }

    internal string CommandText => Command.Text;
    internal string ExplanationText => Explanation.Text;
    internal string StatusText => Status.Content as string ?? "";

    private void OnCopy(object sender, System.Windows.RoutedEventArgs e) => Copy();

    internal void Copy()
    {
        bool ok;
        try { ok = _copyToClipboard(Command.Text); }
        catch (Exception) { ok = false; }
        if (ok) FieldMessage.Show(Status, "Copied. Paste it into a terminal and run it once.", FieldMessage.Success);
        else FieldMessage.Show(Status, "Couldn't copy to the clipboard. Select the command and copy it yourself.", FieldMessage.Warning);
    }

    private static bool SetClipboard(string text)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException) { return false; } // clipboard busy (a COMException is one)
    }

    public static void ShowFor(IWin32Window owner)
    {
        var dlg = new UseFromClaudeDialog(McpRegistration.Command());
        if (owner.Handle == IntPtr.Zero)
        {
            dlg.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen;
            dlg.Topmost = true;
            WpfHost.ShowDialog(dlg);
        }
        else WpfHost.ShowDialog(dlg, owner.Handle);
    }
}
