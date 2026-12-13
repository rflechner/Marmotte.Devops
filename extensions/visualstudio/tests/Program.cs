using System.IO;
using Marmotte.VisualStudio;
#if WINDOWS
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
Check(Run.Quote("a b\\") == "\"a b\\\\\"" && Run.Quote("a\"b") == "\"a\\\"b\"", "Windows quoting");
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

#if WINDOWS
var ui = new Thread(() =>
{
    static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    var view = new PlanView();
    int launches = 0;
    view.RunRequested += (_, only) => view.Ask("build.cs", only, () => launches++);
    view.SetGraph(plan);
    view.SelectTarget("Pack", false, false);
    Check(view.Steps.Items.Count == 3 && view.Output.Visibility == Visibility.Collapsed, "native preview");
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
        !view.RunAll.IsEnabled && launches == 0, "inline confirmation before run only");
    Click(view.Cancel);
    Check(view.Steps.Items.Count == 3 && view.RunAll.IsEnabled && launches == 0, "cancel restores the plan");
    view.Filter.Text = "tes";
    Check(view.Targets.Items.Count == 1 && view.Heading.Text == "Test", "filter targets");
    view.SelectTarget("Pack", true, false);
    view.SetGraph(Graph.Parse(source));
    Click(view.Confirm);
    Check(view.Confirmation.Visibility == Visibility.Collapsed && launches == 0, "edits invalidate confirmation");
    Click(view.RunAll);
    Click(view.Confirm);
    Click(view.Confirm);
    Check(launches == 1, "confirmation is single-use");
    var active = new Run("Pack");
    view.Start(active);
    Check(view.Output.Visibility == Visibility.Visible && view.Stop.Visibility == Visibility.Visible &&
        !view.Explorer.IsEnabled, "active build controls");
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
