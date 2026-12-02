using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Marmotte.Devops.DotnetCli.Testing;

internal sealed class TestProgressSession : IDisposable
{
    private const string ReporterName = "Marmotte.Devops.TestReporter.dll";
    private readonly List<string> _manifests = [];
    private readonly Dictionary<string, EventReader> _readers = new();
    internal string DirectoryPath { get; } = Directory.CreateTempSubdirectory("marmotte-tests-").FullName;

    internal static bool Supports(TestDiscovery discovery)
        => discovery.Assemblies.Length > 0 && discovery.Assemblies.All(assembly =>
        {
            var platform = Path.Combine(Path.GetDirectoryName(assembly)!, "Microsoft.Testing.Platform.dll");
            if (!File.Exists(platform))
                return false;
            var productVersion = FileVersionInfo.GetVersionInfo(platform).ProductVersion?.Split('+', '-')[0];
            // This reporter is compiled against the MTP 2.5 contract, including retry attribution.
            return Version.TryParse(productVersion, out var version) && version.Major == 2 && version.Minor >= 5;
        });

    internal void Install(TestDiscovery discovery)
    {
        var reporter = ExtractReporter();
        foreach (var directory in discovery.Assemblies.Select(Path.GetDirectoryName).Distinct())
        {
            var path = Path.Combine(directory!, "marmotte-" + Guid.NewGuid().ToString("N") + ".testingplatformextensions.json");
            _manifests.Add(path);
            var temporary = path + ".tmp";
            _manifests.Add(temporary);
            using (var stream = File.Create(temporary))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteStartArray("extensions");
                writer.WriteStartObject();
                writer.WriteString("id", "Marmotte.Devops.TestReporter");
                writer.WriteString("displayName", "Marmotte.Devops test progress");
                writer.WriteString("assemblyPath", reporter);
                writer.WriteString("typeFullName", "Marmotte.Devops.TestReporter.TestingPlatformBuilderHook");
                writer.WriteEndObject();
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            // Another invocation may already be starting a host in this directory.
            File.Move(temporary, path);
        }
    }

    private static string ExtractReporter()
    {
        var assembly = typeof(TestProgressSession).Assembly;
        // A stable assembly path lets MTP deduplicate manifests from concurrent runs of this library.
        var directory = Path.Combine(Path.GetTempPath(), "marmotte-test-reporter", assembly.ManifestModule.ModuleVersionId.ToString("N"));
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, ReporterName);
        if (File.Exists(destination))
            return destination;
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var input = assembly.GetManifestResourceStream(ReporterName)
                               ?? throw new InvalidOperationException("The embedded MTP reporter is missing."))
            using (var output = File.Create(temporary))
                input.CopyTo(output);
            try { File.Move(temporary, destination); }
            catch (IOException) when (File.Exists(destination)) { }
        }
        finally
        {
            File.Delete(temporary);
        }
        return destination;
    }

    internal void Drain(TestProgressState state)
    {
        foreach (var path in Directory.EnumerateFiles(DirectoryPath, "*.jsonl"))
        {
            if (!_readers.TryGetValue(path, out var reader))
            {
                reader = new EventReader(path);
                _readers.Add(path, reader);
            }
            reader.Drain(state);
        }
    }

    public void Dispose()
    {
        foreach (var reader in _readers.Values)
            reader.Dispose();
        foreach (var path in _manifests)
            TryDelete(() => File.Delete(path));
        TryDelete(() => Directory.Delete(DirectoryPath, recursive: true));
    }

    private static void TryDelete(Action delete)
    {
        try { delete(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private sealed class EventReader(string path) : IDisposable
    {
        private readonly StreamReader _reader = new(new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete));
        private readonly StringBuilder _line = new();
        private readonly char[] _buffer = new char[4096];

        internal void Drain(TestProgressState state)
        {
            int count;
            while ((count = _reader.Read(_buffer, 0, _buffer.Length)) > 0)
            {
                for (var index = 0; index < count; index++)
                {
                    var character = _buffer[index];
                    if (character != '\n')
                    {
                        _line.Append(character);
                        continue;
                    }
                    try
                    {
                        if (JsonSerializer.Deserialize(_line.ToString(), TestProgressJsonContext.Default.TestProgressEvent) is { } update)
                            state.Update(update);
                    }
                    catch (JsonException) { }
                    _line.Clear();
                }
            }
        }

        public void Dispose() => _reader.Dispose();
    }
}
