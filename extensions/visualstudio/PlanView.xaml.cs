using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Marmotte.VisualStudio;

internal partial class PlanView : UserControl
{
    private Graph graph = new();
    private Run run;
    private bool only, updating, detached, restoreOutput, outputAvailable;
    private string currentStep;
    private readonly bool french = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
    private Action<bool> confirm;
    private GridLength outputHeight = new(.38, GridUnitType.Star);

    internal event Action<string, bool> RunRequested;
    internal event Func<Task> TerminalRequested;
    internal bool Running => run?.Active == true;
    private string Selected => Targets.SelectedItem as string;

    internal PlanView()
    {
        InitializeComponent();
        if (french)
        {
            Warning.Text = "Ce script peut exécuter du code arbitraire. Continuez uniquement si vous faites confiance au script et au projet.";
            RememberScript.Content = "Ne plus me demander pour ce script";
            RememberScript.ToolTip = "Pour toutes les cibles de ce fichier, jusqu’à sa prochaine modification.";
            Cancel.Content = "Annuler";
            Confirm.Content = "Enregistrer et exécuter";
        }
        MarmotteIcon.Source = MarmotteArt.Mascot;
        Map.Selected += SelectTarget;
        Trail.Cards.MouseDoubleClick += OpenStep;
        // VsBrushes keys track live IDE theme changes. Use system colors outside the shell.
        void Fallback(string key, Brush brush)
        {
            if (TryFindResource("VsBrush." + key) == null) Resources["VsBrush." + key] = brush;
        }
        Fallback("ToolWindowBackground", SystemColors.ControlBrush);
        Fallback("ToolWindowText", SystemColors.ControlTextBrush);
        Fallback("ToolWindowBorder", SystemColors.ControlLightBrush);
        Fallback("ControlOutline", SystemColors.ActiveBorderBrush);
        Fallback("ControlLinkText", SystemColors.HotTrackBrush);
        Fallback("Window", SystemColors.WindowBrush);
        Fallback("WindowText", SystemColors.WindowTextBrush);
        Fallback("Highlight", SystemColors.HighlightBrush);
        Fallback("HighlightText", SystemColors.HighlightTextBrush);
        Fallback("CommandBarMouseOverBackgroundBegin", SystemColors.ControlLightBrush);
        Fallback("CommandBarTextHover", SystemColors.ControlTextBrush);
        ShowOutput(false);
    }

    internal void SetGraph(Graph value)
    {
        if (Running || detached || graph == value) return;
        var previous = Selected;
        bool canceled = confirm != null;
        if (canceled) Dismiss();
        graph = value;
        run = null;
        ShowOutput(false);
        only = false;
        ShowNotice(canceled ? "Script changed. Review it before running again." :
            graph.Errors.Count == 0 ? null : graph.Errors[0].Message);
        FilterTargets(previous);
    }

    internal void SelectTarget(string name, bool execute, bool noDeps)
    {
        if (Running || detached) return;
        if (confirm != null || only) Dismiss();
        Filter.Clear();
        Targets.SelectedItem = name;
        if (Selected != name) return;
        Targets.ScrollIntoView(name);
        if (execute) RunRequested?.Invoke(name, noDeps);
    }

    private void FilterChanged(object sender, TextChangedEventArgs e) => FilterTargets(Selected);

    private void FilterTargets(string previous)
    {
        updating = true;
        var query = Filter.Text.Trim();
        var names = graph.Targets.Select(t => t.Name)
            .Where(n => n.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        Hint.Visibility = Filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        TargetCount.Text = query.Length == 0 ? names.Length.ToString() : $"{names.Length} / {graph.Targets.Count}";
        NoMatches.Visibility = names.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Targets.ItemsSource = names;
        Targets.SelectedItem = names.Contains(previous) ? previous : names.FirstOrDefault();
        if (Selected != previous) only = false;
        updating = false;
        RefreshPlan();
    }

    private void TargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating) return;
        only = false;
        RefreshPlan();
    }

    private void ChangeView(object sender, RoutedEventArgs e) => RefreshPlan();

    private void RefreshPlan()
    {
        var selected = Selected;
        bool trail = Marmottes.IsChecked == true;
        bool tree = Tree.IsChecked == true;
        Trail.Visibility = trail ? Visibility.Visible : Visibility.Collapsed;
        Map.Visibility = tree ? Visibility.Visible : Visibility.Collapsed;
        Steps.Visibility = Columns.Visibility = trail || tree ? Visibility.Collapsed : Visibility.Visible;
        Heading.Text = selected ?? "No target selected";
        var steps = graph.Plan(selected, only, tree);
        int count = steps.Count(s => !s.Reference);
        Summary.Text = only ? "Dependencies skipped" : count == 1 ? "1 step" : $"{count} steps";
        var rows = steps.Select(s => new Row(s, selected)).ToArray();
        Steps.ItemsSource = rows;
        Map.SetPlan(tree ? rows : null);
        Trail.Cards.ItemsSource = trail ? rows : null;
        currentStep = null;
        UpdateProgress();
    }

    private void OpenStep(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement((ItemsControl)sender, e.OriginalSource as DependencyObject) is ListBoxItem item)
            Inspect(item.DataContext as Row);
    }

    private void Inspect(Row row)
    {
        if (row != null && !Running && confirm == null) SelectTarget(row.Name, false, false);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && confirm != null) CancelRun(sender, e);
        else if (e.Key == Key.Escape && Filter.IsKeyboardFocused) Filter.Clear();
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && Explorer.IsEnabled)
        {
            Filter.Focus();
            Filter.SelectAll();
        }
        else if (e.Key == Key.Enter && Steps.IsKeyboardFocusWithin) Inspect(Steps.SelectedItem as Row);
        else if (e.Key == Key.Enter && Trail.Cards.IsKeyboardFocusWithin) Inspect(Trail.Cards.SelectedItem as Row);
        else if (e.Key == Key.Enter && Filter.IsKeyboardFocused) Targets.Focus();
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus or Key.D0 or Key.NumPad0)
        {
            if (Tree.IsChecked == true)
            {
                Map.Zoom(e.Key is Key.Add or Key.OemPlus ? 1 : e.Key is Key.Subtract or Key.OemMinus ? -1 : 0);
                e.Handled = true;
                return;
            }
            double size = Steps.FontSize;
            Trail.Cards.FontSize = Steps.FontSize = e.Key switch
            {
                Key.Add or Key.OemPlus => Math.Min(17, size + 1),
                Key.Subtract or Key.OemMinus => Math.Max(11, size - 1),
                _ => FontSize
            };
        }
        else return;
        e.Handled = true;
    }

    private void RequestRun(object sender, RoutedEventArgs e)
    {
        if (Selected != null && !Running && confirm == null) RunRequested?.Invoke(Selected, sender == RunOnly);
    }

    internal void Ask(string path, bool noDeps, Action<bool> onConfirm)
    {
        only = noDeps;
        confirm = onConfirm;
        RememberScript.IsChecked = false;
        Prompt.Text = french
            ? $"Exécuter « {Selected} » {(only ? "sans" : "avec")} les dépendances ?"
            : $"Run '{Selected}' {(only ? "without" : "with")} dependencies?";
        ScriptPath.Text = path;
        ShowNotice(graph.Errors.Count == 0 ? null : graph.Errors[0].Message);
        Confirmation.Visibility = Visibility.Visible;
        restoreOutput = Output.IsVisible;
        ShowOutput(false);
        RefreshPlan();
        Cancel.Focus();
    }

    private void Dismiss()
    {
        if (confirm != null && restoreOutput) ShowOutput(true);
        confirm = null;
        only = false;
        Confirmation.Visibility = Visibility.Collapsed;
        RefreshPlan();
    }

    private void CancelRun(object sender, RoutedEventArgs e)
    {
        Dismiss();
        RunAll.Focus();
    }

    private void ConfirmRun(object sender, RoutedEventArgs e)
    {
        var execute = confirm;
        confirm = null;
        Confirmation.Visibility = Visibility.Collapsed;
        execute?.Invoke(RememberScript.IsChecked == true);
    }

    internal void ShowNotice(string message)
    {
        Notice.Text = message;
        Notice.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void Start(Run current, bool noDeps)
    {
        run = current;
        only = noDeps;
        Output.Clear();
        outputAvailable = false;
        ShowOutput(false);
        RefreshPlan();
    }

    internal void Detach()
    {
        detached = true;
        ShowNotice("Editor closed. Reopen the script to start another run.");
        UpdateProgress();
    }

    private void StopRun(object sender, RoutedEventArgs e)
    {
        run?.Stop();
        UpdateProgress();
    }

    internal void UpdateProgress()
    {
        Explorer.IsEnabled = !Running && !detached && confirm == null;
        Map.Cards.IsEnabled = Explorer.IsEnabled;
        RunOnly.IsEnabled = RunAll.IsEnabled = Explorer.IsEnabled && Selected != null;
        RunOnly.Visibility = RunAll.Visibility = Running ? Visibility.Collapsed : Visibility.Visible;
        Stop.Visibility = Running ? Visibility.Visible : Visibility.Collapsed;
        Stop.IsEnabled = Running && !run.Stopping;
        Stop.Content = run?.Stopping == true ? "Stopping…" : "Stop";
        OutputToggle.Visibility = run == null ? Visibility.Collapsed : Visibility.Visible;
        OutputToggle.IsEnabled = confirm == null;
        if (run?.UsingOutput == true && !outputAvailable)
        {
            outputAvailable = true;
            ShowOutput(true);
        }
        if (!outputAvailable) OutputToggle.Content = "▣  Terminal";
        if (run == null)
        {
            if (Marmottes.IsChecked == true) Trail.Update(null, 0);
            RunStatus.Text = "";
            return;
        }

        string status = run.Stopping ? "Stopping" : run.Outcome ?? "Running";
        string current = run.Current;
        RunStatus.Text = $"{status}  ·  {current ?? run.Name}  ·  {Time(run.Elapsed)}";
        if (!Running && !run.HasResults) RunStatus.Text += outputAvailable ? "  ·  See output for details" : "  ·  See terminal for details";
        int completed = 0;
        foreach (Row row in Steps.Items)
        {
            row.Update(run);
            if (!row.Reference && row.Status is "Succeeded" or "Skipped") completed++;
        }
        if (Marmottes.IsChecked == true) Trail.Update(run, completed);
        if (current != currentStep)
        {
            currentStep = current;
            if (current != null && Steps.Items.OfType<Row>().FirstOrDefault(row =>
                string.Equals(row.Name, current, StringComparison.OrdinalIgnoreCase)) is Row step)
            {
                if (Tree.IsChecked == true) Map.Reveal(step);
                else (Marmottes.IsChecked == true ? Trail.Cards : Steps).ScrollIntoView(step);
            }
        }

        var text = run.TakeOutput();
        if (text.Length == 0) return;
        bool follow = Output.VerticalOffset + Output.ViewportHeight >= Output.ExtentHeight - 1;
        int excess = Output.Text.Length + text.Length - Run.OutputLimit;
        if (excess > 0) Output.Text = Output.Text.Substring(excess);
        Output.AppendText(text);
        if (follow) Output.ScrollToEnd();
    }

    private void ToggleOutput(object sender, RoutedEventArgs e)
    {
        if (outputAvailable) ShowOutput(OutputRow.Height.Value == 0);
        else _ = TerminalRequested?.Invoke();
    }

    private void ShowOutput(bool show)
    {
        if (!show && OutputRow.Height.Value > 0) outputHeight = OutputRow.Height;
        OutputRow.MinHeight = show ? 75 : 0;
        OutputRow.Height = show ? outputHeight : new GridLength(0);
        OutputSplitter.IsEnabled = show;
        OutputToggle.Content = show ? "▾  Output" : "▸  Output";
        Output.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Time(double ms) => ms < 1000 ? $"{ms:0} ms" :
        ms < 60000 ? $"{ms / 1000:0.0} s" : $"{(int)(ms / 60000)}m {(int)(ms / 1000) % 60}s";

    internal sealed class Row(Graph.Step step, string selected) : INotifyPropertyChanged
    {
        public int Number => step.Number;
        public int Depth => step.Depth;
        public bool Reference => step.Reference;
        public string Name => step.Target.Name;
        public string Label => (step.Reference ? "↗  " : "") + Name;
        public bool IsTarget => Name == selected;
        public FontWeight Weight => IsTarget ? FontWeights.SemiBold : FontWeights.Normal;
        public string Status { get; private set; } = "Ready";
        public string Duration { get; private set; } = "—";
        public Brush Marker => Status switch
        {
            "Running" => Brushes.DodgerBlue,
            "Succeeded" => Brushes.MediumSeaGreen,
            "Failed" => Brushes.IndianRed,
            "Canceled" => Brushes.DarkOrange,
            _ => Brushes.Gray
        };

        public event PropertyChangedEventHandler PropertyChanged;

        internal void Update(Run current)
        {
            var status = current.Status(Name) ?? (current.Active ? "Pending" : "Not run");
            var duration = current.Duration(Name) is double ms ? Time(ms) : "—";
            if (Status == status && Duration == duration) return;
            Status = status;
            Duration = duration;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }
}
