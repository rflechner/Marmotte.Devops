using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.VisualStudio.Text;

namespace Marmotte.VisualStudio;

internal sealed class PlanWindow : Window
{
    private readonly PlanView plan = new();
    private readonly ITextDocument document;
    private readonly Analysis analysis;
    private bool closed, detached;

    internal PlanWindow(ITextDocument document, Analysis analysis)
    {
        this.document = document;
        this.analysis = analysis;
        Title = $"Marmotte.Devops — {Path.GetFileName(document.FilePath)}";
        Owner = Application.Current.MainWindow;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(900, SystemParameters.WorkArea.Width * .9);
        Height = Math.Min(560, SystemParameters.WorkArea.Height * .9);
        MinWidth = 720;
        MinHeight = 430;
        Content = plan;
        plan.RunRequested += RequestRun;
        analysis.TagsChanged += Refresh;
        plan.SetGraph(analysis.Graph);
        Closed += (_, _) =>
        {
            closed = true;
            analysis.TagsChanged -= Refresh;
        };
    }

    internal void Detach()
    {
        detached = true;
        analysis.TagsChanged -= Refresh;
        if (plan.Running) plan.Detach();
        else Close();
    }

    internal void SelectTarget(string name, bool execute, bool noDeps) =>
        plan.SelectTarget(name, execute, noDeps);

    private void Refresh(object sender, EventArgs e) => plan.SetGraph(analysis.Graph);

    private void RequestRun(string name, bool only)
    {
        if (detached || closed || plan.Running) return;
        var path = document.FilePath;
        var snapshot = document.TextBuffer.CurrentSnapshot;
        if (snapshot != analysis.Snapshot || !analysis.Graph.Targets.Exists(t => t.Name == name) ||
            name.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
        {
            plan.ShowNotice("Target unavailable or analysis in progress. Try again after editing.");
            return;
        }

        plan.Ask(path, only, () => _ = ExecuteAsync(name, only, path, snapshot));
    }

    private async Task ExecuteAsync(string name, bool only, string path, ITextSnapshot snapshot)
    {
        bool Changed() => detached || closed || path != document.FilePath ||
            snapshot != document.TextBuffer.CurrentSnapshot;
        try
        {
            if (!Changed() && document.IsDirty) document.Save();
            if (Changed() || document.IsDirty)
            {
                plan.ShowNotice("Script changed. Review it before running again.");
                return;
            }

            var run = new Run(name);
            plan.Start(run);
            await run.ExecuteAsync(path, only, () =>
            {
                if (!closed) plan.UpdateProgress();
            });
        }
        catch (Exception ex) { plan.ShowNotice(ex.Message); }
        finally
        {
            if (!closed)
            {
                plan.SetGraph(analysis.Graph);
                plan.UpdateProgress();
            }
        }
    }
}
