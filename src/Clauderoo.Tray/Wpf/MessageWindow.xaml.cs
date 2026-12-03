using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WpfButton = System.Windows.Controls.Button;

namespace Clauderoo.Tray;

/// <summary>The window <see cref="Message.Show"/> opens: a WPF-UI message box in the app's theme.</summary>
internal sealed partial class MessageWindow : ClauderooWindow
{
    private readonly MessageBoxResult _closeResult;
    private readonly List<(WpfButton Button, MessageBoxResult Result)> _buttons = [];

    /// <summary>What the user chose (the close result when the window was closed another way).</summary>
    public MessageBoxResult Result { get; private set; }

    internal MessageWindow(string text, string caption, MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult defaultResult)
    {
        InitializeComponent();
        Title = caption;
        TextBlock.Text = text;
        AutomationProperties.SetName(this, caption);

        var set = buttons switch
        {
            MessageBoxButton.OKCancel => new[] { (MessageBoxResult.OK, "OK"), (MessageBoxResult.Cancel, "Cancel") },
            MessageBoxButton.YesNo => new[] { (MessageBoxResult.Yes, "_Yes"), (MessageBoxResult.No, "_No") },
            MessageBoxButton.YesNoCancel =>
                new[] { (MessageBoxResult.Yes, "_Yes"), (MessageBoxResult.No, "_No"), (MessageBoxResult.Cancel, "Cancel") },
            _ => new[] { (MessageBoxResult.OK, "OK") },
        };
        // Like the system message box: the first button is the default unless another is asked for.
        var defaultButton = set.Any(b => b.Item1 == defaultResult) ? defaultResult : set[0].Item1;
        // Closing with the X or Esc answers the way the system one does: Cancel when there is one, else No, else OK.
        _closeResult = set.Any(b => b.Item1 == MessageBoxResult.Cancel) ? MessageBoxResult.Cancel
            : set.Any(b => b.Item1 == MessageBoxResult.No) ? MessageBoxResult.No : MessageBoxResult.OK;
        Result = _closeResult;

        foreach (var (result, label) in set)
        {
            var isDefault = result == defaultButton;
            var button = new WpfButton { Content = label, IsDefault = isDefault, IsCancel = result == _closeResult };
            button.SetResourceReference(StyleProperty, isDefault ? "DialogPrimaryButton" : "DialogButton");
            var chosen = result;
            button.Click += (_, _) => { Result = chosen; Close(); };
            _buttons.Add((button, result));
        }
        // The dialog template's order (C-01): right-aligned, the set reversed, so the affirmative answer (Yes, OK) is the
        // rightmost button and Cancel / No sit to its left.
        foreach (var (button, _) in Enumerable.Reverse(_buttons))
        {
            button.Margin = new Thickness(Buttons.Children.Count == 0 ? 0 : 8, 0, 0, 0);
            Buttons.Children.Add(button);
        }
        Loaded += (_, _) => _buttons.First(b => b.Result == defaultButton).Button.Focus();

        var (glyph, brush) = icon switch
        {
            MessageBoxImage.Error => ("✕", "Bad"),
            MessageBoxImage.Warning => ("!", "Warn"),
            MessageBoxImage.Information => ("i", "Acc"),
            MessageBoxImage.Question => ("?", "Acc"),
            _ => ("", ""),
        };
        if (glyph.Length > 0)
        {
            IconGlyph.Text = glyph;
            IconBadge.SetResourceReference(Border.BackgroundProperty, brush);
            IconBadge.Visibility = Visibility.Visible;
        }
    }

    /// <summary>The buttons in the set's order (they show right to left), with the answer each gives (for tests).</summary>
    internal IReadOnlyList<(WpfButton Button, MessageBoxResult Result)> ButtonList => _buttons;
}
