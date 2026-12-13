using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace Marmotte.VisualStudio;

[Export(typeof(ITaggerProvider))]
[ContentType("CSharp")]
[TagType(typeof(ErrorTag))]
internal sealed class Diagnostics : ITaggerProvider
{
    public ITagger<T> CreateTagger<T>(ITextBuffer buffer) where T : ITag =>
        Analysis.For(buffer) as ITagger<T>;
}

internal sealed class Analysis : ITagger<ErrorTag>
{
    private CancellationTokenSource pending;
    internal Graph Graph { get; private set; } = new();
    internal ITextSnapshot Snapshot { get; private set; }
    public event EventHandler<SnapshotSpanEventArgs> TagsChanged;

    internal static Analysis For(ITextBuffer buffer) =>
        buffer.Properties.GetOrCreateSingletonProperty(() => new Analysis(buffer));

    private Analysis(ITextBuffer buffer)
    {
        buffer.Changed += (_, e) => _ = ScheduleAsync(e.After);
        _ = ScheduleAsync(buffer.CurrentSnapshot);
    }

    private async Task ScheduleAsync(ITextSnapshot snapshot)
    {
        var next = new CancellationTokenSource();
        var token = next.Token;
        Interlocked.Exchange(ref pending, next)?.Cancel();
        try
        {
            await Task.Delay(180, token).ConfigureAwait(false);
            var graph = Graph.Parse(snapshot.GetText());
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);
            if (token.IsCancellationRequested || snapshot != snapshot.TextBuffer.CurrentSnapshot) return;
            Snapshot = snapshot;
            Graph = graph;
            TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(snapshot, 0, snapshot.Length)));
        }
        catch (OperationCanceledException) { }
    }

    public IEnumerable<ITagSpan<ErrorTag>> GetTags(NormalizedSnapshotSpanCollection spans)
    {
        if (spans.Count == 0 || spans[0].Snapshot != Snapshot) yield break;
        foreach (var error in Graph.Errors)
        {
            var span = new SnapshotSpan(Snapshot, error.Span.Start, error.Span.Length);
            if (spans.IntersectsWith(span))
                yield return new TagSpan<ErrorTag>(span, new ErrorTag("syntax error", error.Message));
        }
    }
}

[Export(typeof(IWpfTextViewMarginProvider))]
[Name("Marmotte.Targets")]
[MarginContainer(PredefinedMarginNames.Left)]
[Order(After = PredefinedMarginNames.Glyph)]
[ContentType("CSharp")]
[TextViewRole(PredefinedTextViewRoles.Document)]
internal sealed class MarginProvider : IWpfTextViewMarginProvider
{
    [Import] internal ITextDocumentFactoryService Documents { get; set; }

    public IWpfTextViewMargin CreateMargin(IWpfTextViewHost host, IWpfTextViewMargin container) =>
        new TargetMargin(host.TextView, Documents);
}

internal sealed class TargetMargin : Canvas, IWpfTextViewMargin
{
    private readonly IWpfTextView view;
    private readonly Analysis analysis;
    private readonly ITextDocumentFactoryService documents;
    private PlanWindow plan;

    internal TargetMargin(IWpfTextView view, ITextDocumentFactoryService documents)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.view = view;
        this.documents = documents;
        analysis = Analysis.For(view.TextBuffer);
        ClipToBounds = true;
        view.LayoutChanged += Refresh;
        analysis.TagsChanged += Refresh;
        view.VisualElement.PreviewMouseLeftButtonDown += Navigate;
        Refresh(null, EventArgs.Empty);
    }

    private void Refresh(object sender, EventArgs args)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (analysis.Graph.Targets.Count == 0 && Width == 0) return;
        Children.Clear();
        Width = analysis.Graph.Targets.Count == 0 ? 0 : 20;
        if (view.IsClosed || view.TextSnapshot != analysis.Snapshot || view.TextViewLines == null) return;
        foreach (var group in analysis.Graph.Targets.GroupBy(t => view.TextSnapshot.GetLineNumberFromPosition(t.Token.SpanStart)))
        {
            var line = view.TextViewLines.FirstOrDefault(l => l.Start.GetContainingLine().LineNumber == group.Key);
            if (line == null) continue;
            var button = new Button
            {
                Content = "▶", ToolTip = "Marmotte.Devops targets", Width = 19, Height = line.Height,
                Foreground = Brushes.MediumSeaGreen, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), Padding = new Thickness(0), Cursor = Cursors.Hand
            };
            var menu = new ContextMenu { PlacementTarget = button };
            foreach (var target in group)
            {
                void Add(string label, bool run, bool only)
                {
                    var item = new MenuItem { Header = new TextBlock { Text = label } };
                    item.Click += (_, _) =>
                    {
                        ThreadHelper.ThrowIfNotOnUIThread();
                        Open(target.Name, run, only);
                    };
                    menu.Items.Add(item);
                }
                Add($"Run {target.Name}", true, false);
                Add($"Run {target.Name} --no-deps", true, true);
                Add($"Show plan for {target.Name}", false, false);
            }
            button.Click += (_, _) => menu.IsOpen = true;
            SetTop(button, line.Top - view.ViewportTop);
            Children.Add(button);
        }
    }

    private void Open(string name, bool run, bool only)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (!documents.TryGetTextDocument(view.TextBuffer, out var document)) return;
        try
        {
            if (plan == null)
            {
                plan = new PlanWindow(document, analysis);
                plan.Closed += () => plan = null;
            }
            plan.ShowTarget(name, run, only);
        }
        catch (Exception ex)
        {
            ActivityLog.LogError("Marmotte.Devops", ex.ToString());
            if (ServiceProvider.GlobalProvider.GetService(typeof(SVsStatusbar)) is IVsStatusbar status)
                status.SetText($"Marmotte.Devops · {ex.Message} (0x{ex.HResult:X8})");
        }
    }

    private void Navigate(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || view.TextSnapshot != analysis.Snapshot) return;
        var point = e.GetPosition(view.VisualElement);
        var line = view.TextViewLines.GetTextViewLineContainingYCoordinate(point.Y + view.ViewportTop);
        var position = line?.GetBufferPositionFromXCoordinate(point.X + view.ViewportLeft);
        if (!position.HasValue) return;
        foreach (var link in analysis.Graph.Links)
        {
            if (!link.Key.Contains(position.Value.Position)) continue;
            e.Handled = true;
            view.Caret.MoveTo(new SnapshotPoint(view.TextSnapshot, link.Value.Start));
            view.Caret.EnsureVisible();
            return;
        }
    }

    public FrameworkElement VisualElement => this;
    public double MarginSize => ActualWidth;
    public bool Enabled => true;
    public ITextViewMargin GetTextViewMargin(string name) => name == "Marmotte.Targets" ? this : null;

    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        view.LayoutChanged -= Refresh;
        analysis.TagsChanged -= Refresh;
        view.VisualElement.PreviewMouseLeftButtonDown -= Navigate;
        plan?.Detach();
    }
}
