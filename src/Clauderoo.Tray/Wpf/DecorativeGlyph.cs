using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Clauderoo.Tray;

/// <summary>
/// A Segoe Fluent icon-font glyph drawn as text (a state icon beside a heading, a row's mark). It is decoration: the text
/// next to it carries the meaning, and its private-use character would be read as gibberish, so it has no automation
/// peer and UI Automation (Narrator) skips it. WPF has no AccessibilityView, which is why this is a type of its own.
/// </summary>
internal sealed class DecorativeGlyph : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
