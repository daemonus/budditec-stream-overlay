using Avalonia;
using Avalonia.Controls;

namespace Budditec.Overlay.Desktop.Chat;

/// <summary>
/// Stacks children upwards from the bottom edge: the last child sits at the bottom and earlier ones are pushed up,
/// past the top once they don't fit (clip the parent to hide them). A bottom-aligned StackPanel can't do this: once
/// it's taller than its parent it's squeezed to fit and lays out from the top, cutting off the newest at the bottom.
/// </summary>
public sealed class BottomStackPanel : Panel
{
    public double Spacing { get; init; }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(availableSize.WithHeight(double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
        }
        return new Size(width, height + Spacing * Math.Max(0, Children.Count - 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var y = finalSize.Height;
        for (var i = Children.Count - 1; i >= 0; i--)
        {
            var child = Children[i];
            y -= child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
            y -= Spacing;
        }
        return finalSize;
    }
}
