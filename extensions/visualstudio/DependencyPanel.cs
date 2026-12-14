using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Marmotte.VisualStudio;

// Graph.Plan supplies a pre-order walk. Each branch owns the span of its leaves.
internal sealed class DependencyPanel : Panel
{
    private const double WidthPerNode = 238, HeightPerNode = 110, ColumnGap = 24, RowGap = 32;
    private static readonly Pen Connector = new(new SolidColorBrush(Color.FromRgb(84, 162, 162)), 1.4);
    private readonly List<Node> nodes = new();

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        InvalidateVisual();
    }

    private sealed class Node(UIElement element, int depth)
    {
        internal readonly List<Node> Children = new();
        internal double Span = WidthPerNode;
        internal Point Top;
        internal Point Bottom => new(Top.X, Top.Y + HeightPerNode);

        internal void Place(double left)
        {
            Top = new Point(left + Span / 2, depth * (HeightPerNode + RowGap));
            element.Arrange(new Rect(Top.X - WidthPerNode / 2, Top.Y, WidthPerNode, HeightPerNode));
            foreach (var child in Children)
            {
                child.Place(left);
                left += child.Span + ColumnGap;
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        nodes.Clear();
        var ancestors = new Stack<Node>();
        int levels = 0;
        foreach (ContentPresenter item in InternalChildren)
        {
            var row = (PlanView.Row)item.Content;
            item.Measure(new Size(WidthPerNode, HeightPerNode));
            var node = new Node(item, row.Depth);
            while (ancestors.Count > row.Depth) ancestors.Pop();
            if (ancestors.Count > 0) ancestors.Peek().Children.Add(node);
            ancestors.Push(node);
            nodes.Add(node);
            levels = Math.Max(levels, ancestors.Count);
        }
        if (levels == 0) return new Size();
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            var node = nodes[i];
            if (node.Children.Count == 0) continue;
            node.Span = (node.Children.Count - 1) * ColumnGap;
            foreach (var child in node.Children) node.Span += child.Span;
        }
        return new Size(nodes[0].Span, levels * (HeightPerNode + RowGap) - RowGap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (nodes.Count > 0) nodes[0].Place((finalSize.Width - nodes[0].Span) / 2);
        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        foreach (var node in nodes)
        {
            var children = node.Children;
            if (children.Count == 0) continue;
            var hub = node.Bottom + new Vector(0, RowGap / 2);
            dc.DrawLine(Connector, node.Bottom, hub);
            dc.DrawLine(Connector, new Point(children[0].Top.X, hub.Y),
                new Point(children[children.Count - 1].Top.X, hub.Y));
            foreach (var child in children)
                dc.DrawLine(Connector, new Point(child.Top.X, hub.Y), child.Top);
        }
    }
}
