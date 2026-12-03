using System.Windows;
using System.Windows.Controls;

namespace Clauderoo.Tray;

/// <summary>
/// The Segoe Fluent glyphs of the message states, the same as FieldMessage's (Styles.xaml); and, for a check's row
/// (CheckRowList), still checking (the "More" dots) and skipped (a dash); Info, a status that's neither (Account's
/// check line before a check).
/// </summary>
internal static class StateGlyphs
{
    public const string Error = "\uE783", Warning = "\uE7BA", Success = "\uE73E", Pending = "\uE712", Skipped = "\uE738",
        Info = "\uE946";
}

/// <summary>
/// The glyph beside a window's status heading (Update, Check this PC): the FieldMessage states' Segoe Fluent glyphs and
/// colours, at the heading's size. <see cref="FieldMessage.Hint"/> (or null) hides it.
/// </summary>
internal static class HeadingGlyph
{
    public static void Set(TextBlock glyph, string? state)
    {
        var (text, brush) = state switch
        {
            FieldMessage.Error => (StateGlyphs.Error, "Bad"),
            FieldMessage.Warning => (StateGlyphs.Warning, "Warn"),
            FieldMessage.Success => (StateGlyphs.Success, "Ok"),
            _ => ("", ""),
        };
        glyph.Text = text;
        if (brush.Length > 0) glyph.SetResourceReference(TextBlock.ForegroundProperty, brush);
        glyph.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        glyph.Tag = text.Length > 0 ? state : null;
    }

    /// <summary>The state shown (for tests): Error, Warning, Success, or null.</summary>
    public static string? State(TextBlock glyph) => glyph.Visibility == Visibility.Visible ? glyph.Tag as string : null;
}
