using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Marmotte.VisualStudio;

internal sealed class ScriptTrust(string directory)
{
    internal static readonly ScriptTrust Local = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Marmotte.Devops", "VisualStudio", "TrustedScripts"));

    internal static string Hash(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    private string Entry(string path)
    {
        if (!Path.IsPathRooted(directory)) throw new IOException("Local application data is unavailable.");
        return Path.Combine(directory, Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(path))) + ".sha256");
    }

    internal static string Fingerprint(string path, string editorText, Encoding encoding)
    {
        // Check the editor and hash the exact same bytes, including any byte order mark.
        var bytes = File.ReadAllBytes(path);
        using var reader = new StreamReader(new MemoryStream(bytes), encoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd() == editorText ? Hash(bytes) : null;
    }

    internal bool IsTrusted(string path, string fingerprint)
    {
        if (fingerprint == null) return false;
        try
        {
            var entry = Entry(path);
            return File.Exists(entry) && File.ReadAllText(entry) == fingerprint;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal bool Remember(string path, string fingerprint)
    {
        if (fingerprint == null) return false;
        try
        {
            var entry = Entry(path);
            Directory.CreateDirectory(directory);
            File.WriteAllText(entry, fingerprint);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
