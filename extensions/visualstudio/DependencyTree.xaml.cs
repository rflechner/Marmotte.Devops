using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Marmotte.VisualStudio;

internal partial class DependencyTree : UserControl
{
    internal event Action<string, bool, bool> Selected;
    private bool fit, center;

    public DependencyTree()
    {
        InitializeComponent();
        Cards.SizeChanged += Resize;
        Viewport.ScrollChanged += (_, e) =>
        {
            if (center && Viewport.ViewportWidth > 0)
            {
                center = false;
                Viewport.ScrollToHorizontalOffset(Viewport.ScrollableWidth / 2);
            }
        };
    }

    internal void SetPlan(PlanView.Row[] rows)
    {
        Cards.ItemsSource = rows;
        center = true;
        Viewport.ScrollToTop();
    }

    internal void Reveal(PlanView.Row row)
    {
        if (row != null && Cards.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement card)
            card.BringIntoView();
    }

    private static PlanView.Row Item(object sender) => (PlanView.Row)((Button)sender).DataContext;
    private void Inspect(object sender, RoutedEventArgs e) => Selected?.Invoke(Item(sender).Name, false, false);
    private void RunAll(object sender, RoutedEventArgs e) => Selected?.Invoke(Item(sender).Name, true, false);
    private void RunOnly(object sender, RoutedEventArgs e) => Selected?.Invoke(Item(sender).Name, true, true);
    private void Jump(object sender, RoutedEventArgs e) =>
        Reveal(Cards.Items.OfType<PlanView.Row>().FirstOrDefault(r => r.Name == Item(sender).Name && !r.Reference));

    private void Resize(object sender, SizeChangedEventArgs e)
    {
        if (fit) Fit(sender, e);
    }

    private void Fit(object sender, RoutedEventArgs e)
    {
        fit = true;
        if (Cards.ActualWidth <= 0 || Cards.ActualHeight <= 0) return;
        ApplyZoom(Math.Min(1, Math.Min((Viewport.ActualWidth - 32) / Cards.ActualWidth,
            (Viewport.ActualHeight - 28) / Cards.ActualHeight)));
    }

    private void ApplyZoom(double value)
    {
        center = true;
        Scale.ScaleX = Scale.ScaleY = Math.Max(.05, value);
        Percent.Content = $"{Math.Round(Scale.ScaleX * 100)}%";
    }

    internal void Zoom(int direction)
    {
        fit = false;
        ApplyZoom(direction == 0 ? 1 : Math.Max(.25, Math.Min(1.75, Scale.ScaleX + direction * .1)));
    }

    private void Reset(object sender, RoutedEventArgs e) => Zoom(0);
    private void ZoomOut(object sender, RoutedEventArgs e) => Zoom(-1);
    private void ZoomIn(object sender, RoutedEventArgs e) => Zoom(1);
    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        Zoom(Math.Sign(e.Delta));
        e.Handled = true;
    }
}
