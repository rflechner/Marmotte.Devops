using Marmotte.VisualStudio;
using Newtonsoft.Json.Linq;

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
JToken Order(bool only) => JObject.FromObject(plan.Plan("Pack", only, null))["order"];
Check(JToken.DeepEquals(Order(false), new JArray("Build", "Test", "Pack")), "shared prerequisite once");
Check(JToken.DeepEquals(Order(true), new JArray("Pack")), "run only");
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
    Check(run.Poll(file) && !run.Poll(file) && (double)JObject.FromObject(run.State)["durations"]["Test"] == 12.5,
        "incremental progress");
}
finally { File.Delete(file); }
