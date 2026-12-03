using System.Windows;
using Wpf.Ui.Controls;

namespace Clauderoo.Tray;

/// <summary>
/// The Fluent symbols of the message states, the same as FieldMessage's (Styles.xaml); and, for a check's row
/// (CheckRowList), still checking (the "More" dots) and skipped (a dash); Info, a status that's neither (Account's check
/// line before a check). All 24 px designs, as every icon in the app, drawn at the token sizes (IconSize…).
/// </summary>
internal static class StateSymbols
{
    public const SymbolRegular Error = SymbolRegular.ErrorCircle24, Warning = SymbolRegular.Warning24,
        Success = SymbolRegular.CheckmarkCircle24, Pending = SymbolRegular.MoreHorizontal24,
        Skipped = SymbolRegular.SubtractCircle24, Info = SymbolRegular.Info24;
}

/// <summary>
/// The symbol beside a window's status heading (Update, Check this PC): the FieldMessage states' symbols and colours, at
/// the heading's size. <see cref="FieldMessage.Hint"/> (or null) hides it.
/// </summary>
internal static class HeadingGlyph
{
    public static void Set(DecorativeSymbol glyph, string? state)
    {
        var (symbol, brush) = state switch
        {
            FieldMessage.Error => (StateSymbols.Error, "Bad"),
            FieldMessage.Warning => (StateSymbols.Warning, "Warn"),
            FieldMessage.Success => (StateSymbols.Success, "Ok"),
            _ => (SymbolRegular.Empty, ""),
        };
        glyph.Symbol = symbol;
        if (brush.Length > 0) glyph.SetResourceReference(IconElement.ForegroundProperty, brush);
        glyph.Visibility = brush.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        glyph.Tag = brush.Length > 0 ? state : null;
    }

    /// <summary>The state shown (for tests): Error, Warning, Success, or null.</summary>
    public static string? State(DecorativeSymbol glyph) => glyph.Visibility == Visibility.Visible ? glyph.Tag as string : null;
}
