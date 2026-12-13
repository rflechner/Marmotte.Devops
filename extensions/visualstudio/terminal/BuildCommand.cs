using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Marmotte.VisualStudio;

internal sealed class BuildCommand(string path, string name, bool only, string progress, string fingerprint)
{
    internal string Directory => Path.GetDirectoryName(path);
    internal string Title => $"Marmotte · {name}";
    internal string StatusFile => progress + ".status";

    // Pass data through the terminal profile without shell parsing or environment expansion.
    internal string Encode() => Convert.ToBase64String(Encoding.UTF8.GetBytes(
        string.Join("\0", path, name, only ? "1" : "0", progress, fingerprint)));

    internal static BuildCommand Decode(string data)
    {
        var fields = Encoding.UTF8.GetString(Convert.FromBase64String(data)).Split('\0');
        if (fields.Length != 5) throw new ArgumentException("Invalid terminal command.");
        return new BuildCommand(fields[0], fields[1], fields[2] == "1", fields[3], fields[4]);
    }

    internal ProcessStartInfo Prepare()
    {
        // Terminal activation is asynchronous. Check the approved bytes again just before launch.
        if (!File.Exists(progress) || ScriptTrust.Hash(File.ReadAllBytes(path)) != fingerprint)
            throw new InvalidOperationException("Run expired or script changed. Review it before running again.");

        var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        var info = new ProcessStartInfo(dotnet, $"run --file {Quote(path)} -- --target {Quote(name)}" +
            (only ? " --no-deps" : "")) { WorkingDirectory = Directory, UseShellExecute = false };
        info.EnvironmentVariables["MARMOTTE_TARGET_PROGRESS"] = progress;
        return info;
    }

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
}
