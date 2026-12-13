using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Marmotte.VisualStudio;

internal sealed class Run(string name)
{
    private readonly string id = Guid.NewGuid().ToString("N");
    private readonly Dictionary<string, string> results = new();
    private readonly Dictionary<string, double> durations = new();
    private Process process;
    private long? startedAt;
    private string outcome;
    private bool stopping;
    private long offset;

    internal bool Active => outcome == null;
    internal object State => new { name, runId = id, active = Active, stopping, results, durations, startedAt, outcome };

    // Windows argv escaping. Never send script paths or names through a command shell.
    internal static string Quote(string value)
    {
        var result = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            result.Append('\\', c == '"' ? 2 * slashes + 1 : slashes).Append(c);
            slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }

    internal async Task ExecuteAsync(string path, bool only, Action<string> log, Action update)
    {
        string file = null;
        try
        {
            file = Path.GetTempFileName();
            var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
            var info = new ProcessStartInfo(dotnet, $"run --file {Quote(path)} -- --target {Quote(name)}" +
                (only ? " --no-deps" : ""))
            {
                WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            info.EnvironmentVariables["MARMOTTE_TARGET_PROGRESS"] = file;
            log($"{info.FileName} {info.Arguments}");
            process = Process.Start(info);
            async Task DrainAsync(StreamReader stream)
            {
                while (await stream.ReadLineAsync().ConfigureAwait(false) is string line) log(line);
            }
            var output = Task.WhenAll(DrainAsync(process.StandardOutput), DrainAsync(process.StandardError));
            while (!process.HasExited)
            {
                await Task.Delay(200);
                if (Poll(file)) update();
            }
            Poll(file);
            await Task.WhenAny(output, Task.Delay(1000));
            outcome = stopping || results.ContainsValue("Canceled") ? "Canceled" :
                process.ExitCode == 0 ? "Succeeded" : "Failed";
            log($"Exit code {process.ExitCode}");
        }
        catch (Exception ex)
        {
            outcome = "Failed";
            log(ex.Message);
        }
        finally
        {
            stopping = false;
            foreach (var key in results.Keys.ToArray())
                if (results[key] == "Running") results[key] = outcome == "Succeeded" ? "Unknown" : outcome;
            process?.Dispose();
            if (file != null)
            {
                try { File.Delete(file); }
                catch (Exception ex) { log(ex.Message); }
            }
            update();
        }
    }

    internal void Stop(string requestedId, Action<string> log)
    {
        if (!Active || id != requestedId || stopping || process == null || process.HasExited) return;
        try
        {
            using var kill = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                $"/PID {process.Id} /T /F") { UseShellExecute = false, CreateNoWindow = true });
            stopping = true;
        }
        catch (Exception ex) { log(ex.Message); }
    }

    internal bool Poll(string file)
    {
        try
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            input.Position = offset;
            var bytes = new List<byte>();
            bool changed = false;
            for (int b; (b = input.ReadByte()) != -1;)
            {
                if (b != '\n') { bytes.Add((byte)b); continue; }
                offset = input.Position;
                var line = Encoding.UTF8.GetString(bytes.ToArray()).TrimStart('\uFEFF');
                bytes.Clear();
                try
                {
                    var item = JObject.Parse(line);
                    if (item["name"]?.Type != JTokenType.String || item["status"]?.Type != JTokenType.String) continue;
                    string target = (string)item["name"], status = (string)item["status"];
                    if (status is not ("Running" or "Failed" or "Succeeded" or "Canceled" or "Skipped")) continue;
                    results[target] = status;
                    startedAt = status == "Running" ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : null;
                    if (item["durationMs"]?.Type is JTokenType.Float or JTokenType.Integer &&
                        double.TryParse(item["durationMs"].ToString(), out var ms) && ms >= 0 && !double.IsInfinity(ms))
                        durations[target] = ms;
                    changed = true;
                }
                catch (JsonException) { }
            }
            return changed;
        }
        catch (IOException) { return false; }
    }
}
