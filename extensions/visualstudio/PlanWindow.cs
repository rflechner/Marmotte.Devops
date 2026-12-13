using System.Threading.Tasks;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Marmotte.VisualStudio;

internal sealed class PlanWindow : Window
{
    private const string Url = "https://marmotte.invalid/plan.html";
    private readonly WebView2 browser = new();
    private readonly TextBox output = new()
    {
        IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 165
    };
    private readonly ITextDocument document;
    private readonly Analysis analysis;
    private string selected;
    private bool only, ready, closed, detached;
    private Run run;

    internal PlanWindow(ITextDocument document, Analysis analysis)
    {
        this.document = document;
        this.analysis = analysis;
        Title = $"Marmotte.Devops — {document.FilePath}";
        Width = 1040;
        Height = 780;
        Owner = Application.Current.MainWindow;
        DockPanel.SetDock(output, Dock.Bottom);
        Content = new DockPanel { Children = { output, browser } };
        analysis.TagsChanged += Refresh;
        Loaded += (_, _) => _ = InitializeAsync();
        Closed += (_, _) =>
        {
            closed = true;
            analysis.TagsChanged -= Refresh;
            browser.Dispose();
        };
    }

    internal void Detach()
    {
        detached = true;
        if (run?.Active != true) Close();
        else Log("Editor closed. Reopen the script to start another run.");
    }

    private async Task InitializeAsync()
    {
        try
        {
            var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Marmotte.Devops", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(null, profile);
            if (closed) return;
            await browser.EnsureCoreWebView2Async(environment);
            if (closed) return;
            var core = browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.SetVirtualHostNameToFolderMapping("marmotte.invalid",
                Path.Combine(Path.GetDirectoryName(typeof(PlanWindow).Assembly.Location), "media"),
                CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Url;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += Message;
            core.Navigate(Url);
        }
        catch (Exception ex) { Log(ex.Message); }
    }

    private void Message(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closed || e.Source != Url) return;
        var message = JObject.Parse(e.WebMessageAsJson);
        switch ((string)message["type"])
        {
            case "ready":
                ready = true;
                Refresh();
                break;
            case "stop":
                run?.Stop((string)message["runId"], Log);
                Progress();
                break;
            case "select":
            case "run":
                _ = SelectTargetAsync((string)message["name"], (string)message["type"] == "run", (bool?)message["noDeps"] == true);
                break;
        }
    }

    internal async Task SelectTargetAsync(string name, bool execute, bool noDeps)
    {
        if (detached || closed) return;
        selected = name;
        only = noDeps;
        Refresh();
        if (!execute || run?.Active == true) return;
        try
        {
            var path = document.FilePath;
            var snapshot = document.TextBuffer.CurrentSnapshot;
            if (snapshot != analysis.Snapshot || !analysis.Graph.Targets.Exists(t => t.Name == name) ||
                name.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
            {
                Log("Target unavailable or analysis in progress. Try again after editing.");
                return;
            }
            if (MessageBox.Show(this, $"Save and run '{name}' {(only ? "without" : "with")} dependencies?\n\n{path}\n\n" +
                "This runs arbitrary code. Continue only if you trust the script and its project.",
                "Marmotte.Devops", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                != MessageBoxResult.Yes) return;
            if (closed || detached || path != document.FilePath || snapshot != document.TextBuffer.CurrentSnapshot) return;
            if (document.IsDirty) document.Save();
            if (document.IsDirty || path != document.FilePath || snapshot != document.TextBuffer.CurrentSnapshot)
            {
                Log("Script changed while saving. Review it before running again.");
                return;
            }
            output.Clear();
            run = new Run(name);
            Progress();
            await run.ExecuteAsync(path, noDeps, Log, Progress);
        }
        catch (Exception ex) { Log(ex.Message); }
    }

    private void Log(string line) => _ = Dispatcher.BeginInvoke(new Action(() =>
    {
        if (closed) return;
        if (output.Text.Length > 250000) output.Clear();
        output.AppendText(line + Environment.NewLine);
        output.ScrollToEnd();
    }));

    private void Refresh(object sender = null, EventArgs args = null)
    {
        if (ready && !closed) Send(analysis.Graph.Plan(selected, only, run?.State));
    }

    private void Progress()
    {
        if (ready && !closed) Send(new { type = "progress", progress = run?.State });
    }

    private void Send(object message) => browser.CoreWebView2.PostWebMessageAsJson(
        JsonConvert.SerializeObject(message, new JsonSerializerSettings { MaxDepth = 512 }));
}
