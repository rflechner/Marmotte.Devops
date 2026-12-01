using System.Text.Json;

namespace Marmotte.Devops.DotnetCli.Testing;

internal sealed class TestProgressState
{
    private readonly Dictionary<TestCaseKey, string> _states = new();
    private HashSet<TestCaseKey>? _discovered;
    private int? _total;
    private readonly Dictionary<TestCaseKey, TestProgressEvent> _failures = new();
    internal IEnumerable<TestProgressEvent> Failures => _failures.Values;
    internal bool HasEvents => _states.Count > 0;

    internal void SetDiscovery(TestDiscovery discovery)
    {
        _discovered = discovery.Tests;
        _total = _discovered.Count;
    }

    internal void Update(TestProgressEvent update)
    {
        if (update.State is not ("discovered" or "running" or "passed" or "failed" or "skipped" or "cancelled"))
            return;
        // xUnit can reuse the theory UID for lazily enumerated data rows with different display names.
        var key = Key(update.Assembly, update.Architecture, update.Uid, update.DisplayName);
        // Lazy theories and changing data sources can produce different cases from discovery.
        // A discovered count is no longer a denominator once that happens.
        if (_discovered is not null && !_discovered.Contains(key))
            _total = null;
        if (update.State != "discovered" || !_states.ContainsKey(key))
        {
            _states[key] = update.State;
            if (update.State == "failed")
                _failures[key] = update;
            else
                _failures.Remove(key);
        }
    }

    internal Dotnet.TestProgress Snapshot()
        => new(_total, _states.Values.Count(state => state == "passed"),
            _states.Values.Count(state => state == "failed"), _states.Values.Count(state => state == "skipped"),
            _states.Values.Count(state => state == "running"), _states.Values.Count(state => state == "cancelled"));

    internal static TestCaseKey Key(string assembly, string architecture, string uid, string? displayName = null)
        => new(OperatingSystem.IsWindows() ? Path.GetFullPath(assembly).ToUpperInvariant() : Path.GetFullPath(assembly),
            architecture.ToLowerInvariant(), uid, displayName ?? uid);
}

internal readonly record struct TestCaseKey(string Assembly, string Architecture, string Uid, string DisplayName);

internal sealed record TestDiscovery(string[] Assemblies, HashSet<TestCaseKey> Tests,
    string BuildOutput = "")
{
    internal static TestDiscovery? Parse(string output)
    {
        // Build warnings can precede the CLI's versioned JSON document on stdout.
        var start = output.StartsWith('{') ? 0 : output.IndexOf("\n{", StringComparison.Ordinal) + 1;
        try
        {
            using var document = JsonDocument.Parse(output.AsMemory(start));
            var root = document.RootElement;
            if (root.GetProperty("version").GetString() != "1.0")
                return null;
            var assemblies = new HashSet<string>();
            var tests = new HashSet<TestCaseKey>();
            foreach (var container in root.GetProperty("testContainers").EnumerateArray())
            {
                var assembly = container.GetProperty("assemblyPath").GetString();
                var architecture = container.GetProperty("architecture").GetString();
                if (string.IsNullOrEmpty(assembly) || !Path.IsPathFullyQualified(assembly) || string.IsNullOrEmpty(architecture))
                    return null;
                assemblies.Add(assembly);
                foreach (var test in container.GetProperty("tests").EnumerateArray())
                {
                    var uid = test.GetProperty("uid").GetString();
                    if (string.IsNullOrEmpty(uid))
                        return null;
                    var name = test.TryGetProperty("displayName", out var displayName) ? displayName.GetString() : null;
                    tests.Add(TestProgressState.Key(assembly, architecture, uid, name));
                }
            }
            return new([.. assemblies], tests, output[..start]);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
