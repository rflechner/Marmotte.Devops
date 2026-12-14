using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;

namespace Marmotte.VisualStudio;

internal sealed class PlanWindow : WindowPane
{
    private enum Approval { Check, Once, Remember }

    private static readonly Guid PlanSlot = new("A983B93B-79AA-44DF-82C0-D4537059D85A");
    private static uint nextInstance;
    private readonly PlanView plan = new();
    private readonly VsTerminal terminal = new();
    private readonly ITextDocument document;
    private readonly Analysis analysis;
    private IVsWindowFrame frame;
    internal event Action Closed;
    private bool closed, detached;

    internal PlanWindow(ITextDocument document, Analysis analysis)
    {
        this.document = document;
        this.analysis = analysis;
        Content = plan;
        plan.RunRequested += RequestRun;
        plan.TerminalRequested += ShowTerminalAsync;
        analysis.TagsChanged += Refresh;
        plan.SetGraph(analysis.Graph);
    }

    internal void ShowTarget(string name, bool execute, bool noDeps)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (frame == null)
        {
            var shell = ServiceProvider.GlobalProvider.GetService(typeof(SVsUIShell)) as IVsUIShell
                ?? throw new InvalidOperationException("Visual Studio could not open the plan tab.");
            // Host the WPF pane in the document well without registering a fictitious file in the RDT.
            const uint flags = (uint)(__VSCREATETOOLWIN.CTW_fInitNew | __VSCREATETOOLWIN.CTW_fMultiInstance)
                | (uint)__VSCREATETOOLWIN2.CTW_fDocumentLikeTool;
            var classId = Guid.Empty;
            var slot = PlanSlot;
            var activate = Guid.Empty;
            ErrorHandler.ThrowOnFailure(shell.CreateToolWindow(flags, ++nextInstance, this,
                ref classId, ref slot, ref activate, null, $"Marmotte · {Path.GetFileName(document.FilePath)}",
                null, out var created));
            frame = created;
        }
        ErrorHandler.ThrowOnFailure(frame.Show());
        plan.SelectTarget(name, execute, noDeps);
    }

    protected override void OnClose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        closed = true;
        frame = null;
        analysis.TagsChanged -= Refresh;
        plan.RunRequested -= RequestRun;
        plan.TerminalRequested -= ShowTerminalAsync;
        if (!plan.Running) terminal.Dispose();
        Closed?.Invoke();
        base.OnClose();
    }

    internal void Detach()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        detached = true;
        analysis.TagsChanged -= Refresh;
        if (plan.Running) plan.Detach();
        else frame?.CloseFrame((uint)__FRAMECLOSE.FRAMECLOSE_NoSave);
    }

    private void Refresh(object sender, EventArgs e) => plan.SetGraph(analysis.Graph);

    private async Task ShowTerminalAsync()
    {
        try { await terminal.ShowAsync(); }
        catch (Exception ex) { plan.ShowNotice(ex.GetBaseException().Message); }
    }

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

        _ = ExecuteAsync(name, only, path, snapshot, Approval.Check);
    }

    private async Task ExecuteAsync(string name, bool only, string path, ITextSnapshot snapshot, Approval approval)
    {
        bool Changed() => detached || closed || path != document.FilePath ||
            snapshot != document.TextBuffer.CurrentSnapshot;
        try
        {
            if (approval != Approval.Check && !Changed() && document.IsDirty) document.Save();
            if (Changed() || (approval != Approval.Check && document.IsDirty))
            {
                plan.ShowNotice("Script changed. Review it before running again.");
                return;
            }

            var fingerprint = document.IsDirty ? null : ScriptTrust.Fingerprint(path, snapshot.GetText(), document.Encoding);
            if (!document.IsDirty && fingerprint == null)
            {
                plan.ShowNotice("Script changed on disk. Reload it and review it before running again.");
                return;
            }
            if (approval == Approval.Check && !ScriptTrust.Local.IsTrusted(path, fingerprint))
            {
                plan.Ask(path, only, remember => _ = ExecuteAsync(name, only, path, snapshot,
                    remember ? Approval.Remember : Approval.Once));
                return;
            }

            if (approval == Approval.Remember && !ScriptTrust.Local.Remember(path, fingerprint))
                plan.ShowNotice("Could not save your preference. You will be asked again next time.");
            else
                plan.ShowNotice(analysis.Graph.Errors.Count == 0 ? null : analysis.Graph.Errors[0].Message);

            var run = new Run(name);
            plan.Start(run, only);
            await run.ExecuteAsync(path, only, fingerprint, terminal.ExecuteAsync, () =>
            {
                if (!closed) plan.UpdateProgress();
            });
            if (!closed && run.Error != null) plan.ShowNotice(run.Error);
        }
        catch (Exception ex) { plan.ShowNotice(ex.Message); }
        finally
        {
            if (closed) terminal.Dispose();
            else
            {
                plan.SetGraph(analysis.Graph);
                plan.UpdateProgress();
            }
        }
    }
}
