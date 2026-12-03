using System.Windows;
using Size = System.Windows.Size;

namespace Clauderoo.Tray;

/// <summary>
/// A footer of two groups: the first on the left, the second on the right of the same row when both fit, else on a
/// row of its own under the first, still on the right. So a narrow window never clips the actions (the Folders page's actions; the Conversations count and Continue).
/// </summary>
internal sealed class FooterSplit : System.Windows.Controls.Panel
{
    private const double Gap = 16, RowGap = 8;

    private bool Stacked(double width) =>
        InternalChildren.Count == 2
        && InternalChildren[0].DesiredSize.Width + Gap + InternalChildren[1].DesiredSize.Width > width + 0.5;

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in InternalChildren) child.Measure(new Size(available.Width, double.PositiveInfinity));
        if (InternalChildren.Count < 2) return InternalChildren.Count == 1 ? InternalChildren[0].DesiredSize : default;
        var (a, b) = (InternalChildren[0].DesiredSize, InternalChildren[1].DesiredSize);
        var width = double.IsInfinity(available.Width) ? a.Width + Gap + b.Width : available.Width;
        return Stacked(width)
            ? new Size(Math.Max(a.Width, b.Width), a.Height + RowGap + b.Height)
            : new Size(a.Width + Gap + b.Width, Math.Max(a.Height, b.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (InternalChildren.Count == 0) return final;
        var a = InternalChildren[0].DesiredSize;
        if (InternalChildren.Count == 1) { InternalChildren[0].Arrange(new Rect(0, 0, a.Width, final.Height)); return final; }
        var b = InternalChildren[1].DesiredSize;
        if (Stacked(final.Width))
        {
            InternalChildren[0].Arrange(new Rect(0, 0, Math.Min(a.Width, final.Width), a.Height));
            InternalChildren[1].Arrange(new Rect(Math.Max(0, final.Width - b.Width), a.Height + RowGap, b.Width, b.Height));
        }
        else
        {
            var h = Math.Max(a.Height, b.Height);
            InternalChildren[0].Arrange(new Rect(0, (h - a.Height) / 2, a.Width, a.Height));
            InternalChildren[1].Arrange(new Rect(final.Width - b.Width, (h - b.Height) / 2, b.Width, b.Height));
        }
        return final;
    }
}
