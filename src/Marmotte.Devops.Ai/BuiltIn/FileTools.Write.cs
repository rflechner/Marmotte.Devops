using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

internal sealed partial class FileTools
{
    [McpServerTool(Name = LlmToolNames.Files.Write, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Create a UTF-8 text file, creating missing parent directories. Replacing an existing file requires overwrite=true. Optional expectedSha256 must match the current file. Content is written verbatim; existing UTF-8 BOM and Unix mode are preserved.")]
    public async Task<FileChangeResult> Write(string path, string content, bool overwrite = false,
        string? expectedSha256 = null, CancellationToken cancellationToken = default)
    {
        var full = ResolveWritable(path);
        Snapshot? original = null;
        if (File.Exists(full))
        {
            if (!overwrite)
                throw new IOException("The file exists. Set overwrite=true to replace it.");
            original = await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false);
            CheckHash(original, expectedSha256);
        }
        else if (expectedSha256 is not null)
            throw new FileNotFoundException("An expected hash was supplied but the file does not exist.");
        return await SaveAsync(full, content, original, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = LlmToolNames.Files.Replace, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Replace an exact, case-sensitive text fragment in a UTF-8 file. The number of non-overlapping matches must equal expectedOccurrences (one by default), otherwise no edit is made. Use empty newText to remove the fragment. Newlines are not normalized.")]
    public async Task<FileChangeResult> Replace(string path, string oldText, string newText, int expectedOccurrences = 1,
        string? expectedSha256 = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldText);
        ArgumentNullException.ThrowIfNull(newText);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedOccurrences);
        var full = ResolveWritable(path);
        var original = await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false);
        CheckHash(original, expectedSha256);
        var count = 0;
        var position = 0;
        while ((position = original.Text.IndexOf(oldText, position, StringComparison.Ordinal)) >= 0)
        {
            count++;
            position += oldText.Length;
        }
        if (count != expectedOccurrences)
            throw new InvalidOperationException($"Expected {expectedOccurrences} matching fragments, found {count}. No edit was made.");
        var newBytes = (long)Utf8.GetByteCount(original.Text) + (long)count * (Utf8.GetByteCount(newText) - Utf8.GetByteCount(oldText)) + (original.HasBom ? Bom.Length : 0);
        if (newBytes > _maxFileBytes)
            throw new InvalidDataException("The replacement exceeds maxFileBytes.");
        return await SaveAsync(full, original.Text.Replace(oldText, newText, StringComparison.Ordinal), original, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = LlmToolNames.Files.EditLines, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Edit a UTF-8 file at a one-based startLine: delete deleteLineCount complete lines and insert content verbatim. Zero deleted lines inserts before startLine; lineCount+1 inserts at EOF. Empty content deletes lines. Include newline characters in content when needed to separate it from the following line.")]
    public async Task<FileChangeResult> EditLines(string path, int startLine, int deleteLineCount, string content,
        string? expectedSha256 = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(startLine);
        ArgumentOutOfRangeException.ThrowIfNegative(deleteLineCount);
        ArgumentNullException.ThrowIfNull(content);
        var full = ResolveWritable(path);
        var original = await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false);
        CheckHash(original, expectedSha256);
        var starts = LineStarts(original.Text);
        var first = startLine - 1;
        if (first > starts.Count || deleteLineCount > starts.Count - first)
            throw new ArgumentOutOfRangeException(nameof(startLine), "The requested line range is outside the file.");
        var offset = first < starts.Count ? starts[first] : original.Text.Length;
        var after = first + deleteLineCount;
        var end = after < starts.Count ? starts[after] : original.Text.Length;
        return await SaveAsync(full, original.Text[..offset] + content + original.Text[end..], original, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = LlmToolNames.Files.Append, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Append text verbatim to a UTF-8 file, creating it and parent directories when missing. No newline is added automatically. Optional expectedSha256 checks an existing file before editing.")]
    public Task<FileChangeResult> Append(string path, string content, string? expectedSha256 = null, CancellationToken cancellationToken = default)
        => AddTextAsync(path, content, prepend: false, expectedSha256, cancellationToken);

    [McpServerTool(Name = LlmToolNames.Files.Prepend, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Prepend text verbatim to a UTF-8 file, creating it and parent directories when missing. No newline is added automatically. A UTF-8 BOM remains at the start of the file.")]
    public Task<FileChangeResult> Prepend(string path, string content, string? expectedSha256 = null, CancellationToken cancellationToken = default)
        => AddTextAsync(path, content, prepend: true, expectedSha256, cancellationToken);

    private async Task<FileChangeResult> AddTextAsync(string path, string content, bool prepend, string? expectedSha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var full = ResolveWritable(path);
        var original = File.Exists(full) ? await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false) : null;
        if (original is not null)
            CheckHash(original, expectedSha256);
        else if (expectedSha256 is not null)
            throw new FileNotFoundException("An expected hash was supplied but the file does not exist.");
        var text = original?.Text ?? "";
        return await SaveAsync(full, prepend ? content + text : text + content, original, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = LlmToolNames.Files.Delete, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Delete a single UTF-8 text file. Does not delete directories. Optional expectedSha256 prevents deleting a file whose content has changed. A missing file returns deleted=false unless an expected hash was supplied.")]
    public async Task<FileDeleteResult> Delete(string path, string? expectedSha256 = null, CancellationToken cancellationToken = default)
    {
        var full = ResolveWritable(path);
        cancellationToken.ThrowIfCancellationRequested();
        if (Directory.Exists(full))
            throw new ArgumentException("Supply a file, not a directory.", nameof(path));
        if (!File.Exists(full))
        {
            if (expectedSha256 is not null)
                throw new FileNotFoundException("An expected hash was supplied but the file does not exist.");
            return new(Relative(full), false);
        }
        CheckHash(await ReadSnapshotAsync(full, cancellationToken).ConfigureAwait(false), expectedSha256);
        cancellationToken.ThrowIfCancellationRequested();
        Resolve(full);
        File.Delete(full);
        return new(Relative(full), true);
    }
}
