using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WpfButton = System.Windows.Controls.Button;

namespace Clauderoo.Tray;

/// <summary>The window <see cref="Themed.Message"/> opens: a WPF-UI message box in the app's theme.</summary>
internal sealed partial class MessageWindow : ClauderooWindow
{
    /// <summary>The app's name, which callers pass as the caption: the title bar's icon already says it (C-03).</summary>
    internal const string AppCaption = "clauderoo";

    private readonly MessageBoxResult _closeResult;
    private readonly List<(WpfButton Button, MessageBoxResult Result)> _buttons = [];

    /// <summary>What the user chose (the close result when the window was closed another way).</summary>
    public MessageBoxResult Result { get; private set; }

    /// <summary>The standard button sets, as the system message box has them.</summary>
    internal MessageWindow(string text, string caption, MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult defaultResult)
        : this(null, text, caption, icon, buttons switch
        {
            MessageBoxButton.OKCancel => [(MessageBoxResult.OK, "OK"), (MessageBoxResult.Cancel, "Cancel")],
            MessageBoxButton.YesNo => [(MessageBoxResult.Yes, "_Yes"), (MessageBoxResult.No, "_No")],
            MessageBoxButton.YesNoCancel => [(MessageBoxResult.Yes, "_Yes"), (MessageBoxResult.No, "_No"), (MessageBoxResult.Cancel, "Cancel")],
            _ => [(MessageBoxResult.OK, "OK")],
        }, defaultResult)
    { }

    /// <summary>
    /// A question answered with a verb (C-22): "Remove" (OK) and "Cancel" (Cancel). A destructive one has Cancel as the
    /// default, so Enter never destroys anything.
    /// </summary>
    internal MessageWindow(string? heading, string text, string caption, string primary, string cancel, bool destructive,
        MessageBoxImage icon)
        : this(heading, text, caption, icon, [(MessageBoxResult.OK, primary), (MessageBoxResult.Cancel, cancel)],
            destructive ? MessageBoxResult.Cancel : MessageBoxResult.OK)
    { }

    private MessageWindow(string? heading, string text, string caption, MessageBoxImage icon,
        (MessageBoxResult Result, string Label)[] set, MessageBoxResult defaultResult)
    {
        InitializeComponent();
        Title = caption;
        // The app's own name adds nothing next to its icon: the bar shows just the icon, while the window keeps the name
        // for Alt+Tab and the screen reader.
        if (string.Equals(caption, AppCaption, StringComparison.OrdinalIgnoreCase)) Bar.Title = "";
        AutomationProperties.SetName(this, heading ?? caption);
        TextBlock.Text = text;
        if (!string.IsNullOrEmpty(heading))
        {
            Heading.Text = heading;
            Heading.Visibility = Visibility.Visible;
        }

        // Like the system message box: the first button is the default unless another is asked for.
        var defaultButton = set.Any(b => b.Result == defaultResult) ? defaultResult : set[0].Result;
        // Closing with the X or Esc answers the way the system one does: Cancel when there is one, else No, else OK.
        _closeResult = set.Any(b => b.Result == MessageBoxResult.Cancel) ? MessageBoxResult.Cancel
            : set.Any(b => b.Result == MessageBoxResult.No) ? MessageBoxResult.No : MessageBoxResult.OK;
        Result = _closeResult;
        // The accent marks the affirmative answer (Yes, OK, the verb), which sits on the right. The default button (the
        // one Enter presses and the focus starts on) may be another, such as No on a removal: it keeps the plain style.
        var affirmative = set[0].Result;

        foreach (var (result, label) in set)
        {
            var button = new WpfButton { Content = label, IsDefault = result == defaultButton, IsCancel = result == _closeResult };
            button.SetResourceReference(StyleProperty, result == affirmative ? "DialogPrimaryButton" : "DialogButton");
            var chosen = result;
            button.Click += (_, _) => { Result = chosen; Close(); };
            _buttons.Add((button, result));
        }
        // The dialog template's order (C-01): right-aligned, the set reversed, so the affirmative answer is the rightmost
        // button and Cancel / No sit to its left. Tab follows the same order, left to right.
        foreach (var (button, _) in Enumerable.Reverse(_buttons))
        {
            button.Margin = new Thickness(Buttons.Children.Count == 0 ? 0 : 8, 0, 0, 0);
            Buttons.Children.Add(button);
        }
        Loaded += (_, _) => _buttons.First(b => b.Result == defaultButton).Button.Focus();

        var (glyph, brush) = icon switch
        {
            MessageBoxImage.Error => (StateSymbols.Error, "Bad"),
            MessageBoxImage.Warning => (StateSymbols.Warning, "Warn"),
            MessageBoxImage.Information => (StateSymbols.Info, "Acc"),
            MessageBoxImage.Question => (Wpf.Ui.Controls.SymbolRegular.QuestionCircle24, "Acc"),
            _ => (Wpf.Ui.Controls.SymbolRegular.Empty, ""),
        };
        if (brush.Length > 0)
        {
            IconGlyph.Symbol = glyph;
            IconGlyph.SetResourceReference(Wpf.Ui.Controls.IconElement.ForegroundProperty, brush);
            IconBadge.Visibility = Visibility.Visible;
        }
    }

    /// <summary>The buttons in the set's order (they show right to left), with the answer each gives (for tests).</summary>
    internal IReadOnlyList<(WpfButton Button, MessageBoxResult Result)> ButtonList => _buttons;

    /// <summary>The buttons left to right, as they show (for tests).</summary>
    internal IReadOnlyList<WpfButton> ButtonsShown => Buttons.Children.OfType<WpfButton>().ToList();
}
