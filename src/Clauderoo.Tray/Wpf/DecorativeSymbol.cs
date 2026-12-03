using System.Windows;
using System.Windows.Automation.Peers;
using Wpf.Ui.Controls;

namespace Clauderoo.Tray;

/// <summary>
/// A Fluent System Icons symbol (WPF-UI's <see cref="SymbolIcon"/>) that is decoration: the text beside it, or its
/// button's name, carries the meaning. A plain SymbolIcon has no peer of its own, so UI Automation walks into the
/// TextBlock it draws and Narrator reads its private-use character as gibberish. This one has a peer that is neither a
/// control nor content and has no children, so screen readers skip it and everything inside it. Use it for every icon.
/// </summary>
internal sealed class DecorativeSymbol : SymbolIcon
{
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
