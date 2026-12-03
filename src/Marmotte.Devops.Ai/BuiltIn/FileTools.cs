using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

internal sealed record FileTextResult(string Path, string Content, int Offset, int NextOffset, int TotalCharacters,
    bool HasMore, bool Truncated, string Sha256);
internal sealed record FileChangeResult(string Path, int Characters, string Sha256);
internal sealed record FileDeleteResult(string Path, bool Deleted);

[McpServerToolType]
internal sealed partial class FileTools
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly byte[] Bom = [0xef, 0xbb, 0xbf];
    private readonly string _root;
    private readonly int _maxOutputCharacters;
    private readonly int _maxFileBytes;
    private readonly HashSet<string>? _writablePaths;

    internal FileTools(PathInfo rootDirectory, int maxOutputCharacters, int maxFileBytes, IReadOnlyCollection<string>? writablePaths)
    {
        _root = Path.TrimEndingDirectorySeparator(ToolExecution.ResolveDirectory(rootDirectory).Value);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxOutputCharacters, 2);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFileBytes);
        _maxOutputCharacters = maxOutputCharacters;
        _maxFileBytes = maxFileBytes;
        RejectLink(_root);
        _writablePaths = writablePaths is null ? null : new(writablePaths.Select(Resolve),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    private string Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path, _root);
        var relative = Path.GetRelativePath(_root, full);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("The path must be inside the configured file root.", nameof(path));
        RejectLink(_root);
        var current = _root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            RejectLink(current);
        }
        return full;
    }

    private static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null ||
            ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
            throw new ArgumentException("File tools do not follow symbolic links or reparse points.");
    }

    private string ResolveWritable(string path)
    {
        var full = Resolve(path);
        if (_writablePaths is not null && !_writablePaths.Contains(full))
            throw new ArgumentException("This file is not included in the configured writablePaths.", nameof(path));
        return full;
    }

    private string Relative(string path) => Path.GetRelativePath(_root, path).Replace(Path.DirectorySeparatorChar, '/');

    private sealed record Snapshot(string Text, bool HasBom, string Sha256);

    private async Task<Snapshot> ReadSnapshotAsync(string fullPath, CancellationToken cancellationToken)
    {
        Resolve(fullPath);
        await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
        if (stream.Length > _maxFileBytes)
            throw new InvalidDataException("The file exceeds maxFileBytes.");
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > _maxFileBytes)
                throw new InvalidDataException("The file exceeds maxFileBytes.");
            buffer.Write(chunk, 0, read);
        }
        var bytes = buffer.ToArray();
        var hasBom = bytes.AsSpan().StartsWith(Bom);
        var text = Utf8.GetString(bytes, hasBom ? Bom.Length : 0, bytes.Length - (hasBom ? Bom.Length : 0));
        if (text.Contains('\0'))
            throw new InvalidDataException("The file contains binary data. File text tools require UTF-8 without NUL characters.");
        return new(text, hasBom, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static void CheckHash(Snapshot snapshot, string? expectedSha256)
    {
        if (expectedSha256 is not null && !string.Equals(snapshot.Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The file changed since it was read; read it again before editing.");
    }

    private async Task<FileChangeResult> SaveAsync(string fullPath, string content, Snapshot? original, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Contains('\0'))
            throw new ArgumentException("Text must not contain NUL characters.", nameof(content));
        var byteCount = Utf8.GetByteCount(content) + (original?.HasBom == true ? Bom.Length : 0);
        if (byteCount > _maxFileBytes)
            throw new InvalidDataException("The new content exceeds maxFileBytes.");
        var bytes = new byte[byteCount];
        var prefix = original?.HasBom == true ? Bom.Length : 0;
        if (prefix > 0)
            Bom.CopyTo(bytes, 0);
        Utf8.GetBytes(content, bytes.AsSpan(prefix));
        cancellationToken.ThrowIfCancellationRequested();
        ResolveWritable(fullPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporary = Path.Combine(Path.GetDirectoryName(fullPath)!, ".marmotte-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, useAsync: true))
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            ResolveWritable(fullPath);
            if (original is not null)
            {
                CheckHash(await ReadSnapshotAsync(fullPath, cancellationToken).ConfigureAwait(false), original.Sha256);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temporary, File.GetUnixFileMode(fullPath));
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, fullPath, overwrite: original is not null);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        return new(Relative(fullPath), content.Length, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private FileTextResult Slice(string path, Snapshot snapshot, int offset, int end)
    {
        if (offset > 0 && offset < snapshot.Text.Length && char.IsLowSurrogate(snapshot.Text[offset]) && char.IsHighSurrogate(snapshot.Text[offset - 1]))
            throw new ArgumentException("The offset splits a Unicode surrogate pair.", nameof(offset));
        var next = offset + Math.Min(end - offset, _maxOutputCharacters);
        if (next > offset && next < snapshot.Text.Length && char.IsHighSurrogate(snapshot.Text[next - 1]) && char.IsLowSurrogate(snapshot.Text[next]))
            next--;
        return new(Relative(path), snapshot.Text[offset..next], offset, next, snapshot.Text.Length,
            next < snapshot.Text.Length, next < end, snapshot.Sha256);
    }

    // The final newline terminates the preceding line; it does not create an extra empty line.
    private static List<int> LineStarts(string text)
    {
        List<int> starts = [];
        if (text.Length > 0)
            starts.Add(0);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is not ('\r' or '\n'))
                continue;
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                index++;
            if (index + 1 < text.Length)
                starts.Add(index + 1);
        }
        return starts;
    }
}
