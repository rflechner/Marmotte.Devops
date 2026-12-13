using System.IO;
using System.Text;
using Marmotte.VisualStudio;
#if WINDOWS
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
#endif

static void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine($"PASS {description}");
}

const string prefix = "using static Marmotte.Devops.Build.Targets;\n";
foreach (var (script, count) in new[] { ("build.cs", 8), ("build-website.cs", 3),
    ("samples/AspNetCoreStart/build.cs", 2), ("samples/Llm/build.cs", 5) })
{
    var graph = Graph.Parse(File.ReadAllText("../../" + script));
    Check(graph.Targets.Count == count && graph.Errors.Count == 0, script);
}

var source = prefix + """
    // 🦫 Target("Fake", F);
    Target("Build", F);
    Target("Test", ["build"], F);
    Target("Pack", new[] { "Build", "Test" }, F);
    """;
var plan = Graph.Parse(source);
Check(plan.Links.Count == 3 && plan.Links.First().Value.Start == source.IndexOf("\"Build\"", StringComparison.Ordinal),
    "UTF-16 navigation and case-insensitive lookup");
Check(plan.Plan("Pack", false).Select(step => step.Target.Name).SequenceEqual(["Build", "Test", "Pack"]),
    "shared prerequisite once");
Check(plan.Plan("Pack", true).Single().Target.Name == "Pack", "run only");
var tree = plan.Plan("Pack", false, tree: true);
Check(tree.Select(s => (s.Number, s.Depth, s.Reference)).SequenceEqual([(3, 0, false), (1, 1, false),
    (2, 1, false), (1, 2, true)]), "dependency tree links to the original step");
Check(plan.Plan("Pack", true, tree: true).Single().Number == 1, "run only in tree view");
Check(plan.Plan("Removed", false).Count == 0, "removed target");
Check(Graph.Parse(prefix + """Target("A", ["a"], F);""").Plan("A", false, tree: true).Last().Reference, "bounded cycle preview");
Check(Graph.Parse(prefix + """Target("A", ["a"], F);""").Errors.Single().Message.Contains("cycle"), "cycle");
Check(Graph.Parse(prefix + """Target("A", F); Target("a", F);""").Errors.Count == 2, "duplicate names");
Check(Graph.Parse(prefix + """Target("A", ["B"], F);""").Errors.Count == 1, "unknown dependency");
Check(Graph.Parse(prefix + """Target(variable, F); Target("A", ["B"], F);""").Errors.Count == 0, "dynamic name");
Check(Graph.Parse("""using T = Marmotte.Devops.Build.Targets; T.Target(name: "X", action: F);""")
    .Targets.Single().Name == "X", "alias and named arguments");
Check(Graph.Parse("""Target("X", F);""").Targets.Count == 0, "unrelated code");
Check(BuildCommand.Quote("a b\\") == "\"a b\\\\\"" && BuildCommand.Quote("a\"b") == "\"a\\\"b\"", "Windows quoting");
var file = Path.GetTempFileName();
try
{
    var run = new Run("Test");
    File.WriteAllText(file, "bad\n" + """{"name":"Test","status":"Running"}""");
    Check(!run.Poll(file), "wait for complete events");
    File.AppendAllText(file, "\n" + """{"name":"Test","status":"Succeeded","durationMs":12.5}""" + "\n");
    Check(run.Poll(file) && !run.Poll(file) && run.Status("test") == "Succeeded" &&
        run.Duration("Test") == 12.5 && run.Current == null,
        "incremental progress");
}
finally { File.Delete(file); }

var sandbox = Directory.CreateTempSubdirectory("MarmotteTrust-");
try
{
    var directory = Path.Combine(sandbox.FullName, "TrustedScripts");
    var script = Path.Combine(sandbox.FullName, "build.cs");
    var copy = Path.Combine(sandbox.FullName, "copy.cs");
    var trust = new ScriptTrust(directory);
    File.WriteAllText(script, source);
    File.Copy(script, copy);
    var original = ScriptTrust.Fingerprint(script, source, Encoding.UTF8);
    string progressPath = null;
    var session = new Run("Pack \"été\" & %PATH%");
    await session.ExecuteAsync(script, true, original, (command, _) =>
    {
        var decoded = BuildCommand.Decode(command.Encode());
        var start = decoded.Prepare();
        progressPath = start.EnvironmentVariables["MARMOTTE_TARGET_PROGRESS"];
        Check(start.WorkingDirectory == sandbox.FullName && !start.UseShellExecute &&
            !start.RedirectStandardOutput && start.Arguments.EndsWith("--target \"Pack \\\"été\\\" & %PATH%\" --no-deps"),
            "terminal command preserves literal arguments, working directory and console handles");
        File.WriteAllText(progressPath, """{"name":"Build","status":"Succeeded","durationMs":123}""" + "\n");
        return Task.FromResult(1);
    }, () => { });
    Check(session.Outcome == "Failed" && session.Duration("Build") == 123 && !session.UsingOutput &&
        progressPath != null && !File.Exists(progressPath), "terminal exit code, progress and cleanup");
    var canceled = new Run("Test");
    var untilStopped = canceled.ExecuteAsync(script, false, original, async (_, stop) =>
    {
        await Task.Delay(Timeout.Infinite, stop);
        return 0;
    }, () => { });
    canceled.Stop();
    await untilStopped.WaitAsync(TimeSpan.FromSeconds(5));
    Check(canceled.Outcome == "Canceled", "stop cancels the terminal run");
    var lost = new Run("Test");
    await lost.ExecuteAsync(script, false, original,
        (_, _) => throw new IOException("Terminal disconnected"), () => { });
    Check(lost.Outcome == "Failed" && !lost.UsingOutput && lost.Error == "Terminal disconnected",
        "a launch error never triggers a second execution");
    Check(original != null && !trust.IsTrusted(script, original), "new scripts require confirmation");
    Check(trust.Remember(script, original) && new ScriptTrust(directory).IsTrusted(script, original),
        "approval survives reopening the script");
    Check(!trust.IsTrusted(copy, ScriptTrust.Fingerprint(copy, source, Encoding.UTF8)),
        "same content at a different path requires confirmation");
    var edited = source.Replace("Pack", "Ship");
    var unsaved = ScriptTrust.Fingerprint(script, edited, Encoding.UTF8);
    Check(unsaved == null && !trust.IsTrusted(script, unsaved) && !trust.Remember(script, unsaved),
        "unsaved editor changes cannot reuse or create approval");
    var timestamp = File.GetLastWriteTimeUtc(script);
    File.SetLastWriteTimeUtc(script, timestamp.AddMinutes(1));
    Check(trust.IsTrusted(script, ScriptTrust.Fingerprint(script, source, Encoding.UTF8)),
        "timestamp changes alone preserve approval");
    File.WriteAllText(script, edited);
    try
    {
        new BuildCommand(script, "Pack", false, copy, original).Prepare();
        throw new Exception("Stale terminal launch was allowed.");
    }
    catch (InvalidOperationException) { Check(true, "terminal verifies the script again after activation"); }
    File.SetLastWriteTimeUtc(script, timestamp);
    var changed = ScriptTrust.Fingerprint(script, edited, Encoding.UTF8);
    Check(changed != null && !trust.IsTrusted(script, changed),
        "changes with the same length and timestamp require confirmation");
    Check(ScriptTrust.Fingerprint(script, source, Encoding.UTF8) == null, "stale editor after external edit");
    Check(trust.Remember(script, changed) && trust.IsTrusted(script, changed) && !trust.IsTrusted(script, original),
        "confirming a new version replaces the old approval");
    File.WriteAllText(script, edited, Encoding.Unicode);
    var unicode = ScriptTrust.Fingerprint(script, edited, Encoding.UTF8);
    Check(unicode != null && !trust.IsTrusted(script, unicode), "encoding changes require confirmation");
    File.WriteAllText(Directory.GetFiles(directory).Single(), "corrupt");
    Check(!trust.IsTrusted(script, changed), "corrupt approval is ignored");
    var unavailable = new ScriptTrust(copy);
    Check(!unavailable.IsTrusted(script, changed) && !unavailable.Remember(script, changed),
        "unavailable preference storage cannot silently approve a script");
}
finally { sandbox.Delete(recursive: true); }

#if WINDOWS
var ui = new Thread(() =>
{
    static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    var view = new PlanView();
    var launches = new List<bool>();
    view.RunRequested += (_, only) => view.Ask("build.cs", only, launches.Add);
    view.SetGraph(plan);
    view.SelectTarget("Pack", false, false);
    Check(view.Map.Cards.Items.Count == 4 && view.Map.Visibility == Visibility.Visible &&
        view.Output.Visibility == Visibility.Collapsed, "dependency cards are the default view");
    view.Measure(new Size(960, 645));
    view.Arrange(new Rect(0, 0, 960, 645));
    view.UpdateLayout();
    Point CardPosition(int index) => ((ContentPresenter)view.Map.Cards.ItemContainerGenerator.ContainerFromIndex(index))
        .TranslatePoint(new Point(), view.Map.Cards);
    Check(CardPosition(0).Y < CardPosition(1).Y && CardPosition(1).Y == CardPosition(2).Y &&
        CardPosition(1).X < CardPosition(0).X && CardPosition(0).X < CardPosition(2).X &&
        CardPosition(2).Y < CardPosition(3).Y, "branch layout centers the parent above its dependencies");
    view.Map.Zoom(-1);
    Check(view.Map.Scale.ScaleX == .9 && view.Map.Scale.ScaleY == .9, "zoom scales the whole graph");
    static IEnumerable<Button> Buttons(DependencyObject root)
    {
        if (root is Button button) yield return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    Click(Buttons(view.Map.Cards.ItemContainerGenerator.ContainerFromIndex(2))
        .Single(b => b.Content as string == "Run only"));
    Check(view.Heading.Text == "Test" && view.Map.Cards.Items.Count == 1 &&
        view.Confirmation.Visibility == Visibility.Visible && launches.Count == 0,
        "run only on a dependency card goes through the normal confirmation");
    Click(view.Cancel);
    view.SelectTarget("Pack", false, false);
    view.Marmottes.IsChecked = true;
    Click(view.Marmottes);
    var cards = view.Trail.Cards;
    Check(view.Trail.Visibility == Visibility.Visible && view.Steps.Visibility == Visibility.Collapsed &&
        cards.Items.Count == 3 && view.Trail.Mascot.Source != null, "Marmottes tab uses the selected plan");
    view.Measure(new Size(720, 425));
    view.Arrange(new Rect(0, 0, 720, 425));
    view.UpdateLayout();
    Point Position(int index) => ((ListBoxItem)cards.ItemContainerGenerator.ContainerFromIndex(index))
        .TranslatePoint(new Point(), cards);
    Check(Position(0).X < Position(1).X && Position(2).X == Position(1).X && Position(2).Y > Position(1).Y,
        "trail turns at the edge of a narrow panel");
    var walk = MarmotteArt.Animation;
    byte[] Pixels(int index)
    {
        var image = (BitmapSource)walk.KeyFrames[index].Value;
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return pixels;
    }
    var first = Pixels(0);
    var second = Pixels(1);
    Check(walk.IsFrozen && walk.Duration.HasTimeSpan && walk.Duration.TimeSpan > TimeSpan.Zero &&
        first.Length == second.Length && !first.SequenceEqual(second) &&
        first.Take(720).SequenceEqual(second.Take(720)), "animated hiker preserves the skyline across partial frames");
    Click(view.RunOnly);
    Check(cards.Items.Count == 1 && view.Confirmation.Visibility == Visibility.Visible &&
        !view.RunAll.IsEnabled && launches.Count == 0 && view.RememberScript.IsChecked == false,
        "inline confirmation before run only defaults to a single run");
    view.RememberScript.IsChecked = true;
    Click(view.Cancel);
    Check(view.Steps.Items.Count == 3 && view.RunAll.IsEnabled && launches.Count == 0, "cancel restores the plan");
    view.Filter.Text = "tes";
    Check(view.Targets.Items.Count == 1 && view.Heading.Text == "Test", "filter targets");
    view.SelectTarget("Pack", true, false);
    Check(view.RememberScript.IsChecked == false, "cancel discards the checkbox selection");
    view.RememberScript.IsChecked = true;
    view.SetGraph(Graph.Parse(source));
    Click(view.Confirm);
    Check(view.Confirmation.Visibility == Visibility.Collapsed && launches.Count == 0, "edits invalidate confirmation");
    Click(view.RunAll);
    Click(view.Confirm);
    Click(view.Confirm);
    Check(launches.SequenceEqual([false]), "confirmation is single-use");
    Click(view.RunAll);
    view.RememberScript.IsChecked = true;
    Click(view.Confirm);
    Check(launches.SequenceEqual([false, true]), "only explicit confirmation passes on the decision to remember");
    var direct = new PlanView();
    direct.SetGraph(plan);
    direct.SelectTarget("Pack", false, false);
    direct.Start(new Run("Pack"), true);
    Check(direct.Steps.Items.Count == 1 && direct.Confirmation.Visibility == Visibility.Collapsed,
        "trusted run only skips dependencies without a prompt");
    var active = new Run("Pack");
    view.Start(active, false);
    Check(view.Output.Visibility == Visibility.Collapsed && view.Stop.Visibility == Visibility.Visible &&
        !view.Explorer.IsEnabled && !view.Map.Cards.IsEnabled, "terminal builds keep the plan visible");
    var shown = false;
    view.TerminalRequested += () => { shown = true; return Task.CompletedTask; };
    Click(view.OutputToggle);
    Check(shown && view.Output.Visibility == Visibility.Collapsed, "terminal button restores the IDE terminal");
    var progress = Path.GetTempFileName();
    try
    {
        File.WriteAllLines(progress, ["""{"name":"Build","status":"Succeeded"}""", """{"name":"Test","status":"Running"}"""]);
        active.Poll(progress);
        view.UpdateProgress();
        Check(view.Trail.Fraction.ScaleX == 1.0 / 3 && view.Trail.Hiker.Source != null, "live trail progress");
        view.Order.IsChecked = true;
        Click(view.Order);
        Check(view.Trail.Visibility == Visibility.Collapsed && view.Steps.Visibility == Visibility.Visible &&
            view.Running && view.Steps.Items.Count == 3, "switch views without restarting the run");
    }
    finally { File.Delete(progress); }
});
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ui.Join();
#endif
