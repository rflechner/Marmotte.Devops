using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Marmotte.VisualStudio;

// Keep the logical order for keyboard navigation while wrapping the path back and forth.
internal sealed class TrailPanel : Panel
{
    private const double Gap = 20;
    private const double HeightPerStep = 66;
    private const double MinimumWidth = 176;
    private readonly Pen connector = new(new SolidColorBrush(Color.FromRgb(84, 162, 162)), 1.6);
    private int columns;
    private double width;

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int count = InternalChildren.Count;
        if (count == 0) return new Size();
        double available = double.IsInfinity(availableSize.Width) ? MinimumWidth : availableSize.Width;
        columns = Math.Min(count, Math.Max(1, (int)((available + Gap) / (MinimumWidth + Gap))));
        width = Math.Min(280, (available + Gap) / columns - Gap);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(width, HeightPerStep));
        int rows = (count + columns - 1) / columns;
        return new Size(columns * (width + Gap) - Gap, rows * (HeightPerStep + Gap) - Gap);
    }

    private Rect Bounds(int index, double available)
    {
        int row = index / columns;
        int column = row % 2 == 0 ? index % columns : columns - 1 - index % columns;
        double start = (available - columns * (width + Gap) + Gap) / 2;
        return new Rect(start + column * (width + Gap), row * (HeightPerStep + Gap), width, HeightPerStep);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(Bounds(i, finalSize.Width));
        return finalSize;
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        for (int i = 1; i < InternalChildren.Count; i++)
        {
            var previous = Bounds(i - 1, ActualWidth);
            var next = Bounds(i, ActualWidth);
            var direction = next.Top > previous.Top ? new Vector(0, 1) : new Vector(Math.Sign(next.Left - previous.Left), 0);
            var center = new Point((previous.Left + next.Right) / 2, (previous.Top + next.Bottom) / 2);
            var tip = center + direction * 7;
            var side = new Vector(direction.Y, -direction.X) * 4;
            context.DrawLine(connector, center - direction * 8, tip);
            context.DrawLine(connector, tip, tip - direction * 5 + side);
            context.DrawLine(connector, tip, tip - direction * 5 - side);
        }
    }
}
