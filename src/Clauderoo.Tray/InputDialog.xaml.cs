using System.Windows.Automation;
using System.Windows.Controls;
using Clauderoo.Core;

namespace Clauderoo.Tray;

sealed partial class InputDialog : ClauderooWindow
{
    private readonly Func<string, string?>? _validate;
    private readonly string _hint;

    private InputDialog(string title, string prompt, Func<string, string?>? validate, string? hint, bool lowercase)
    {
        _validate = validate;
        _hint = hint ?? "";
        InitializeComponent();
        Title = title;
        var label = LabelText(prompt);
        Prompt.Text = label;
        Box.CharacterCasing = lowercase ? System.Windows.Controls.CharacterCasing.Lower : System.Windows.Controls.CharacterCasing.Normal;
        AutomationProperties.SetName(Box, label);
        Loaded += (_, _) => Box.Focus();
    }

    /// <summary>
    /// A prompt as the dialog's labels read (C-19): no trailing colon, and a quoted name in curly quotes, so callers'
    /// "New name for 'work':" shows as New name for “work”. The shell's own prompts are already written so.
    /// </summary>
    internal static string LabelText(string prompt)
    {
        var text = prompt.Trim().TrimEnd(':').TrimEnd();
        return System.Text.RegularExpressions.Regex.Replace(text, "'([^']+)'", "“$1”");
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => CheckInput();

    // Belt and braces: OK is disabled while the input is invalid; never close with a bad value.
    private void OnOk(object sender, System.Windows.RoutedEventArgs e)
    {
        if (CheckInput() == null) return;
        DialogResult = true;
    }

    /// <summary>The trimmed input, or null when it can't be accepted yet. Updates the message line and OK.</summary>
    private string? CheckInput()
    {
        if (Ok == null) return null; // TextChanged during InitializeComponent
        var text = Box.Text.Trim();
        var error = text.Length == 0 ? "" : _validate?.Invoke(text);
        if (string.IsNullOrEmpty(error))
        {
            FieldMessage.Show(Message, _hint, FieldMessage.Hint);
        }
        else
        {
            FieldMessage.Show(Message, error, FieldMessage.Error);
        }
        Ok.IsEnabled = error == null;
        return error == null ? text : null;
    }

    /// <summary>What is typed, trimmed; setting it runs the check (for tests).</summary>
    internal string InputText { get => Box.Text; set => Box.Text = value; }
    internal string MessageText => Message.Content as string ?? "";
    internal string PromptText => Prompt.Text;
    internal bool OkEnabled => Ok.IsEnabled;

    /// <param name="owner">Window to stack above (e.g. the main window); null from the tray menu.</param>
    /// <param name="initial">Text to prefill (selected, so typing replaces it).</param>
    /// <param name="validate">
    /// Checks the trimmed input as the user types: null = acceptable; "" = not acceptable, nothing to say (e.g. unchanged);
    /// otherwise the message shown under the box. OK stays disabled until the input is acceptable. Empty input is never.
    /// </param>
    /// <param name="hint">Grey help line shown under the box while there is no error.</param>
    /// <param name="lowercase">Lowercases as the user types.</param>
    public static string? Ask(string title, string prompt, IWin32Window? owner = null, string? initial = null,
        Func<string, string?>? validate = null, string? hint = null, bool lowercase = false)
    {
        var dlg = new InputDialog(title, prompt, validate, hint, lowercase);
        if (!string.IsNullOrEmpty(initial))
        {
            dlg.Box.Text = lowercase ? initial.ToLowerInvariant() : initial; // as the box would have typed it
            dlg.Box.SelectAll();
        }
        dlg.CheckInput();
        bool? ok;
        if (owner == null || owner.Handle == IntPtr.Zero)
        {
            dlg.Topmost = true;
            ok = WpfHost.ShowDialog(dlg);
        }
        else
        {
            dlg.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner;
            ok = WpfHost.ShowDialog(dlg, owner.Handle);
        }
        return ok == true ? dlg.Box.Text.Trim() : null;
    }

    /// <summary>Help line for <see cref="ProfileNameRule"/>.</summary>
    public const string ProfileNameHint = "Lowercase letters, digits and -, e.g. work or client-a.";

    /// <summary>
    /// The profile-name rules for <see cref="Ask"/>: a-z, 0-9 and -; not a name in <paramref name="existing"/>; not a
    /// reserved folder name (profiles\_removed). Entering <paramref name="current"/> again is "unchanged" (OK disabled, no message).
    /// </summary>
    public static Func<string, string?> ProfileNameRule(IEnumerable<string> existing, string? current = null)
    {
        var names = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        return text =>
        {
            if (current != null && string.Equals(text, current, StringComparison.OrdinalIgnoreCase)) return "";
            if (text.StartsWith('_')) return "Names starting with _ are reserved.";
            if (text.StartsWith('-')) return "Names can't start with -.";
            try { ProfileName.Validate(text); }
            catch (ClauderooException) { return "Use only lowercase letters, digits and - (no spaces)."; }
            if (names.Contains(text)) return $"There is already a profile named '{text}'.";
            return null;
        };
    }
}
