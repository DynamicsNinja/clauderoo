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
        Loaded += (_, _) => { Command.Focus(); Command.SelectAll(); };
    }

    internal string CommandText => Command.Text;
    internal string ExplanationText => Explanation.Text;
    internal string StatusText => Status.Text;

    private void OnCopy(object sender, System.Windows.RoutedEventArgs e) => Copy();

    internal void Copy()
    {
        bool ok;
        try { ok = _copyToClipboard(Command.Text); }
        catch (Exception) { ok = false; }
        if (ok) Show("✓", "Ok", "Copied. Paste it into a terminal and run it once.");
        else Show("!", "Warn", "Couldn't copy to the clipboard. Select the command and copy it yourself.");
    }

    private void Show(string glyph, string brush, string text)
    {
        StatusGlyph.Text = glyph;
        Status.Text = text;
        StatusGlyph.SetResourceReference(TextBlock.ForegroundProperty, brush);
        Status.SetResourceReference(TextBlock.ForegroundProperty, brush);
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
