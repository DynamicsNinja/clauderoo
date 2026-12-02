using System.Windows;
using System.Windows.Controls;

namespace Clauderoo.Tray;

/// <summary>A page that isn't built yet (see <see cref="ShellPages"/>): its title and a short note. Never dirty.</summary>
internal sealed class PlaceholderPage : System.Windows.Controls.UserControl, IShellPage
{
    public PlaceholderPage(string title)
    {
        Title = title;
        var note = new TextBlock { Text = "Coming in a later step", Margin = new Thickness(0, 8, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
        Content = note;
    }

    public string Title { get; }
    public bool IsDirty => false;
    public void Load(string? profile) { }
    public bool Save() => true;
    public void Revert() { }

    // Never dirty, so never raised.
    public event Action? DirtyChanged { add { } remove { } }
}
