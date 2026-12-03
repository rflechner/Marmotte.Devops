using System.ComponentModel;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

internal sealed record FileEntry(string Path, bool IsDirectory);
internal sealed record FileListResult(FileEntry[] Entries, bool Truncated);
internal sealed record FileSearchMatch(string Path, int Line, int Column, string Text, int TextStartColumn, bool Truncated);
internal sealed record FileSearchResult(FileSearchMatch[] Matches, int FilesScanned, int FilesSkipped, bool Truncated);

internal sealed partial class FileTools
{
    [McpServerTool(Name = LlmToolNames.Files.List, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("List files and directories under the configured root. Pattern matches entry names using * and ?. Recursive traversal skips symbolic links, reparse points and .git directories. Results are bounded by maxEntries and the output character limit.")]
    public FileListResult List(string path = ".", string pattern = "*", bool recursive = false, int maxEntries = 200,
        CancellationToken cancellationToken = default)
    {
        ValidatePattern(pattern);
        ValidateLimit(maxEntries, 1000);
        var full = Resolve(path);
        var entries = new List<FileEntry>();
        var characters = 0;
        foreach (var entry in Walk(full, recursive, cancellationToken))
        {
            if (!FileSystemName.MatchesSimpleExpression(pattern, entry.Name, OperatingSystem.IsWindows()))
                continue;
            var relative = Relative(entry.FullName);
            if (entries.Count == maxEntries || relative.Length > _maxOutputCharacters - characters)
                return new(entries.ToArray(), true);
            characters += relative.Length;
            entries.Add(new(relative, (entry.Attributes & FileAttributes.Directory) != 0));
        }
        return new(entries.ToArray(), false);
    }

    [McpServerTool(Name = LlmToolNames.Files.Grep, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Search UTF-8 files for literal text, or a .NET regular expression when regex=true. One result per matching line, with one-based line and column. Path may be a file or directory; filePattern matches names using * and ?. Traversal skips links and .git directories. Binary, invalid UTF-8 and oversized files are counted as skipped. Check truncated and filesSkipped for incomplete results.")]
    public async Task<FileSearchResult> Grep(string pattern, string path = ".", string filePattern = "*", bool recursive = true,
        bool regex = false, bool ignoreCase = false, int maxMatches = 100, int maxFiles = 1000, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        ValidatePattern(filePattern);
        ValidateLimit(maxMatches, 1000);
        ValidateLimit(maxFiles, 10000);
        var expression = regex ? new Regex(pattern, RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None), TimeSpan.FromMilliseconds(200)) : null;
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = Resolve(path);
        IEnumerable<FileSystemInfo> files = Directory.Exists(full)
            ? Walk(full, recursive, cancellationToken).Where(entry => (entry.Attributes & FileAttributes.Directory) == 0)
            : [new FileInfo(full)];
        var matches = new List<FileSearchMatch>();
        var scanned = 0;
        var skipped = 0;
        var remaining = _maxOutputCharacters;
        var truncated = false;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!FileSystemName.MatchesSimpleExpression(filePattern, file.Name, OperatingSystem.IsWindows()))
                continue;
            if (scanned == maxFiles)
                return new(matches.ToArray(), scanned, skipped, true);
            scanned++;
            Snapshot snapshot;
            try { snapshot = await ReadSnapshotAsync(file.FullName, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (exception is InvalidDataException or DecoderFallbackException)
            {
                skipped++;
                continue;
            }
            var starts = LineStarts(snapshot.Text);
            for (var index = 0; index < starts.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var end = index + 1 < starts.Count ? starts[index + 1] : snapshot.Text.Length;
                var line = snapshot.Text[starts[index]..end].TrimEnd('\r', '\n');
                var match = expression?.Match(line);
                var column = expression is null ? line.IndexOf(pattern, comparison) : match!.Success ? match.Index : -1;
                if (column < 0)
                    continue;
                if (matches.Count == maxMatches || remaining == 0)
                    return new(matches.ToArray(), scanned, skipped, true);
                var previewStart = Math.Max(0, column - 120);
                if (previewStart > 0 && char.IsLowSurrogate(line[previewStart]) && char.IsHighSurrogate(line[previewStart - 1]))
                    previewStart--;
                var previewEnd = previewStart + Math.Min(line.Length - previewStart, remaining);
                if (previewEnd > previewStart && previewEnd < line.Length && char.IsHighSurrogate(line[previewEnd - 1]) && char.IsLowSurrogate(line[previewEnd]))
                    previewEnd--;
                var preview = line[previewStart..previewEnd];
                var partial = previewStart > 0 || previewEnd < line.Length;
                truncated |= partial;
                remaining -= preview.Length;
                matches.Add(new(Relative(file.FullName), index + 1, column + 1, preview, previewStart + 1, partial));
            }
        }
        return new(matches.ToArray(), scanned, skipped, truncated);
    }

    private IEnumerable<FileSystemInfo> Walk(string directory, bool recursive, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Resolve(current);
            foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget is not null)
                    continue;
                var isDirectory = (entry.Attributes & FileAttributes.Directory) != 0;
                if (isDirectory && string.Equals(entry.Name, ".git", StringComparison.OrdinalIgnoreCase))
                    continue;
                yield return entry;
                if (recursive && isDirectory)
                    pending.Push(entry.FullName);
            }
        }
    }

    private static void ValidatePattern(string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        if (pattern.IndexOfAny(['/', '\\']) >= 0)
            throw new ArgumentException("Supply a filename pattern; use path and recursive to select directories.", nameof(pattern));
    }

    private static void ValidateLimit(int value, int maximum)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, maximum);
    }
}
