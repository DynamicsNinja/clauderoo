using System.Windows;
using System.Windows.Automation.Peers;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;

namespace Clauderoo.Tray;

/// <summary>
/// A Fluent System Icons symbol (WPF-UI's <see cref="SymbolIcon"/>) that is decoration: the text beside it, or its
/// button's name, carries the meaning. A plain SymbolIcon has no peer of its own, so UI Automation walks into the
/// TextBlock it draws and Narrator reads its private-use character as gibberish. This one has a peer that is neither a
/// control nor content and has no children, so screen readers skip it and everything inside it. Use it for every icon.
/// </summary>
internal sealed class DecorativeSymbol : SymbolIcon
{
    static DecorativeSymbol()
    {
        // WPF-UI 4.3 turns a symbol into its character with a cast to char, which garbles every symbol above U+FFFF (about
        // a third of them: FolderOpen28, many newer icons). Each change of the symbol or its fill writes the right string.
        SymbolProperty.OverrideMetadata(typeof(DecorativeSymbol), new FrameworkPropertyMetadata(
            SymbolProperty.GetMetadata(typeof(SymbolIcon)).DefaultValue, (d, _) => ((DecorativeSymbol)d).FixGlyph()));
        FilledProperty.OverrideMetadata(typeof(DecorativeSymbol), new FrameworkPropertyMetadata(
            FilledProperty.GetMetadata(typeof(SymbolIcon)).DefaultValue, (d, _) => ((DecorativeSymbol)d).FixGlyph()));
    }

    /// <summary>The character of <paramref name="symbol"/> in the icon font, right above U+FFFF too.</summary>
    internal static string GlyphOf(SymbolRegular symbol, bool filled = false) =>
        char.ConvertFromUtf32(filled ? (int)symbol.Swap() : (int)symbol);

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        FixGlyph();
    }

    private void FixGlyph()
    {
        if (Symbol == SymbolRegular.Empty) return;
        var glyph = GlyphOf(Symbol, Filled);
        if (Glyph != glyph) Glyph = glyph;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SilentPeer(this);

    private sealed class SilentPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override List<AutomationPeer>? GetChildrenCore() => null;
        protected override bool IsControlElementCore() => false;
        protected override bool IsContentElementCore() => false;
        protected override string GetClassNameCore() => nameof(DecorativeSymbol);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
    }
}
