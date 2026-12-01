using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Marmotte.Devops.DotnetCli.Testing;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.Messages;

namespace Marmotte.Devops.TestReporter;

/// <summary>Registers the reporter loaded by Dotnet.Test for the current invocation.</summary>
public static class TestingPlatformBuilderHook
{
    /// <summary>Registers a data consumer when the parent process requests progress events.</summary>
    public static void AddExtensions(ITestApplicationBuilder builder, string[] arguments)
    {
        var directory = Environment.GetEnvironmentVariable("MARMOTTE_TEST_PROGRESS_DIRECTORY");
        if (!string.IsNullOrEmpty(directory))
            builder.TestHost.AddDataConsumer(_ => new Reporter(directory));
    }

    private sealed class Reporter(string directory) : IDataConsumer, IDisposable
    {
        private readonly object _gate = new();
        private StreamWriter? _writer;
        private bool _unavailable;
        private readonly string _assembly = Assembly.GetEntryAssembly()!.Location;
        private readonly string _architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

        public string Uid => "Marmotte.Devops.TestReporter";
        public string Version => "1.0.0";
        public string DisplayName => "Marmotte.Devops test progress";
        public string Description => "Streams test state changes to the parent build script.";
        public Type[] DataTypesConsumed => [typeof(TestNodeUpdateMessage)];
        Task<bool> IExtension.IsEnabledAsync() => Task.FromResult(true);

        Task IDataConsumer.ConsumeAsync(IDataProducer producer, IData data, CancellationToken cancellationToken)
        {
            if (data is not TestNodeUpdateMessage update)
                return Task.CompletedTask;

            var state = update.TestNode.Properties.OfType<TestNodeStateProperty>().FirstOrDefault() switch
            {
                DiscoveredTestNodeStateProperty => "discovered",
                InProgressTestNodeStateProperty => "running",
                PassedTestNodeStateProperty => "passed",
                SkippedTestNodeStateProperty => "skipped",
                FailedTestNodeStateProperty or ErrorTestNodeStateProperty or TimeoutTestNodeStateProperty => "failed",
#pragma warning disable MTP0001 // Consume legacy cancellation notifications without producing them.
                CancelledTestNodeStateProperty => "cancelled",
#pragma warning restore MTP0001
                _ => null,
            };
            if (state is null)
                return Task.CompletedTask;
            if (update.TestNode.Properties.OfType<RetryAttemptProperty>().Any(attempt => attempt.IsSuperseded))
                state = "running";
            var error = update.TestNode.Properties.OfType<TestNodeStateProperty>().FirstOrDefault() switch
            {
                FailedTestNodeStateProperty failure => failure.Exception?.ToString() ?? failure.Explanation,
                ErrorTestNodeStateProperty failure => failure.Exception?.ToString() ?? failure.Explanation,
                TimeoutTestNodeStateProperty failure => failure.Exception?.ToString() ?? failure.Explanation,
                _ => null,
            };

            lock (_gate)
            {
                if (_unavailable)
                    return Task.CompletedTask;
                try
                {
                    _writer ??= new StreamWriter(new FileStream(
                        Path.Combine(directory, Guid.NewGuid().ToString("N") + ".jsonl"),
                        FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false))
                    { AutoFlush = true };
                    _writer.WriteLine(JsonSerializer.Serialize(new TestProgressEvent(
                        _assembly, _architecture, update.TestNode.Uid.Value, state, update.TestNode.DisplayName, error),
                        TestProgressJsonContext.Default.TestProgressEvent));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Display failures must never change a test's outcome or prevent the run from finishing.
                    _unavailable = true;
                }
            }
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                try { _writer?.Dispose(); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
