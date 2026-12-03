using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

internal sealed partial class FileTools
{
    [McpServerTool(Name = LlmToolNames.Files.Read, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read an entire UTF-8 file or a character range. Offset and length count UTF-16 characters from zero, excluding a UTF-8 BOM. Output is bounded; continue with nextOffset when truncated. Returns the file SHA-256 for optional edit checks.")]
    public async Task<FileTextResult> Read(string path, int offset = 0, int? length = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (length is not null)
            ArgumentOutOfRangeException.ThrowIfNegative(length.Value);
        var full = Resolve(path);
        var snapshot = await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, snapshot.Text.Length);
        var end = offset + (int)Math.Min(length ?? (long)snapshot.Text.Length, snapshot.Text.Length - offset);
        if (end > offset && end < snapshot.Text.Length && char.IsHighSurrogate(snapshot.Text[end - 1]) && char.IsLowSurrogate(snapshot.Text[end]))
            throw new ArgumentException("The requested length splits a Unicode surrogate pair.", nameof(length));
        return Slice(full, snapshot, offset, end);
    }

    [McpServerTool(Name = LlmToolNames.Files.Less, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read a page of a UTF-8 file, like non-interactive less. Lines start at one; newline characters are preserved. Returns offsets and SHA-256. If a page is truncated, use files_read at nextOffset to continue within a long line.")]
    public async Task<FileTextResult> Less(string path, int startLine = 1, int lineCount = 100, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(startLine);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lineCount);
        var full = Resolve(path);
        var snapshot = await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false);
        var starts = LineStarts(snapshot.Text);
        var offset = startLine <= starts.Count ? starts[startLine - 1] : snapshot.Text.Length;
        var after = (long)startLine - 1 + lineCount;
        var end = after < starts.Count ? starts[(int)after] : snapshot.Text.Length;
        return Slice(full, snapshot, offset, end);
    }

    [McpServerTool(Name = LlmToolNames.Files.Tail, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read the last lines of a UTF-8 file, preserving newlines. Output keeps the end of the requested tail when it exceeds the output limit; truncated indicates that leading text was omitted. Does not follow future changes.")]
    public async Task<FileTextResult> Tail(string path, int lineCount = 50, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lineCount);
        var full = Resolve(path);
        var snapshot = await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false);
        var starts = LineStarts(snapshot.Text);
        var requested = starts.Count > lineCount ? starts[starts.Count - lineCount] : 0;
        var offset = Math.Max(requested, snapshot.Text.Length - _maxOutputCharacters);
        if (offset > 0 && offset < snapshot.Text.Length && char.IsLowSurrogate(snapshot.Text[offset]) && char.IsHighSurrogate(snapshot.Text[offset - 1]))
            offset++;
        return Slice(full, snapshot, offset, snapshot.Text.Length) with { Truncated = offset > requested };
    }
}
