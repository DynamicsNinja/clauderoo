using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace Clauderoo.Tray;

/// <summary>
/// Attached properties for the shared <c>SearchField</c> style (Styles.xaml): <see cref="TrailingProperty"/> is a key hint
/// drawn inside the field's right edge, such as "Esc".
/// <code>&lt;TextBox Style="{StaticResource SearchField}" Tag="Search folders" local:Field.Trailing="Esc" /&gt;</code>
/// The placeholder is the TextBox's Tag.
/// </summary>
public static class Field
{
    public static readonly DependencyProperty TrailingProperty = DependencyProperty.RegisterAttached(
        "Trailing", typeof(string), typeof(Field), new FrameworkPropertyMetadata(null));

    public static string? GetTrailing(DependencyObject d) => (string?)d.GetValue(TrailingProperty);

    public static void SetTrailing(DependencyObject d, string? value) => d.SetValue(TrailingProperty, value);
}

/// <summary>
/// The corner of a row style whose control has no CornerRadius of its own (ToggleRow, a ToggleSwitch): its template
/// binds to this, so a style based on it can change the corner without copying the template (GroupToggleRow).
/// </summary>
public static class RowStyle
{
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(CornerRadius), typeof(RowStyle), new FrameworkPropertyMetadata(default(CornerRadius)));

    public static CornerRadius GetCornerRadius(DependencyObject d) => (CornerRadius)d.GetValue(CornerRadiusProperty);

    public static void SetCornerRadius(DependencyObject d, CornerRadius value) => d.SetValue(CornerRadiusProperty, value);
}

/// <summary>
/// A list row's highlight, inherited by everything in it: true while the row is under the pointer or selected. The row
/// styles (SideItem, TableRow, FolderItem, LauncherItem, the flyout's rows) set it in the triggers that give the row its
/// Hover or Sel background, and the secondary text and icons in rows (RowCaption, RowMonoSub, RowIcon in Styles.xaml)
/// turn HoverSub on it: Sub as before, except in high contrast, where the row is the system highlight and they become
/// HighlightText, as the row's name does.
/// </summary>
public static class RowState
{
    public static readonly DependencyProperty HighlightedProperty = DependencyProperty.RegisterAttached(
        "Highlighted", typeof(bool), typeof(RowState), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetHighlighted(DependencyObject d) => (bool)d.GetValue(HighlightedProperty);

    public static void SetHighlighted(DependencyObject d, bool value) => d.SetValue(HighlightedProperty, value);
}

/// <summary>
/// The dialog contract's focus rule (audit C-06): every window says which control has the focus when it opens.
/// <code>&lt;local:ClauderooWindow … local:Dialog.FocusOnOpen="{Binding ElementName=LinkBox}"&gt;</code>
/// <see cref="ClauderooWindow"/> focuses it once the window is loaded. A window whose first focus depends on its state
/// (a list's first row, a folder that may be empty) sets it in code instead, in its own Loaded handler, which runs after
/// this one.
/// </summary>
public static class Dialog
{
    public static readonly DependencyProperty FocusOnOpenProperty = DependencyProperty.RegisterAttached(
        "FocusOnOpen", typeof(UIElement), typeof(Dialog), new FrameworkPropertyMetadata(null));

    public static UIElement? GetFocusOnOpen(DependencyObject d) => (UIElement?)d.GetValue(FocusOnOpenProperty);

    public static void SetFocusOnOpen(DependencyObject d, UIElement? value) => d.SetValue(FocusOnOpenProperty, value);

    /// <summary>
    /// Focuses the first focusable <typeparamref name="T"/> under <paramref name="root"/> (a list's first row, a picker's
    /// first check box), for a window whose first focus depends on what it shows. False when there is none.
    /// </summary>
    public static bool FocusFirst<T>(DependencyObject root) where T : UIElement
    {
        var queue = new Queue<DependencyObject>([root]);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is T t && t.Focusable && t.IsVisible && t.IsEnabled) return t.Focus();
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                queue.Enqueue(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        }
        return false;
    }
}

/// <summary>
/// Inline messages (audit C-04, C-05): sets a <c>FieldMessage</c> (Styles.xaml) and has Narrator read it. A
/// LiveSetting alone isn't enough on .NET: the change is only announced when the element raises LiveRegionChanged.
/// </summary>
public static class FieldMessage
{
    /// <summary>The states a FieldMessage's Tag can take: no glyph in Sub, or a glyph in Bad, Warn or Ok.</summary>
    public const string Hint = "Hint", Error = "Error", Warning = "Warning", Success = "Success";

    /// <summary>
    /// Shows <paramref name="text"/> in <paramref name="state"/> (empty text clears it) and announces it, once: setting the
    /// same text and state again (a hint re-set on every key press) stays silent.
    /// </summary>
    public static void Show(System.Windows.Controls.ContentControl message, string? text, string state = Hint)
    {
        text ??= "";
        if (Equals(message.Tag, state) && Equals(message.Content, text)) return;
        message.Tag = state;
        message.Content = text;
        if (text.Length > 0) Announce(message);
    }

    /// <summary>Raises LiveRegionChanged on <paramref name="element"/>, so a screen reader reads its new text.</summary>
    public static void Announce(UIElement element)
    {
        if (AutomationProperties.GetLiveSetting(element) == AutomationLiveSetting.Off)
            AutomationProperties.SetLiveSetting(element, AutomationLiveSetting.Polite);
        (UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element))
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
