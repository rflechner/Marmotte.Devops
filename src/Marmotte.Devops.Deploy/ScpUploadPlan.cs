namespace Marmotte.Devops.Deploy;

/// <summary>
/// What an upload does: the remote directories to create, then the files to copy, grouped by remote directory.
/// Computed from the local file system, without connecting to the remote host.
/// </summary>
/// <param name="LocalDirectory">
/// The absolute local directory the files are relative to, used as working directory of <c>scp</c>.
/// </param>
/// <param name="RemoteDirectories">
/// Every remote directory to create, parents first, such as <c>app</c>, <c>app/bin</c>.
/// </param>
/// <param name="Batches">The <c>scp</c> commands to run, each copying files into a single remote directory.</param>
internal sealed record ScpUploadPlan(
    PathInfo LocalDirectory,
    IReadOnlyList<string> RemoteDirectories,
    IReadOnlyList<ScpUploadBatch> Batches)
{
    /// <summary>
    /// The maximum length of the file arguments of one <c>scp</c> command, well under the 32,767 characters of a
    /// Windows command line.
    /// </summary>
    internal const int DefaultMaximumArgumentsLength = 8_000;

    /// <summary>Plans the upload of the files targeted by <paramref name="source"/> to <paramref name="remoteDirectory"/>.</summary>
    /// <param name="source">A glob, a directory or a file. See <see cref="IRemoteSession.Upload"/>.</param>
    /// <param name="remoteDirectory">The remote directory, relative to the home directory of the remote user, or absolute.</param>
    /// <param name="maximumArgumentsLength">The maximum length of the file arguments of one <c>scp</c> command.</param>
    public static ScpUploadPlan Create(PathInfo source, string remoteDirectory, int maximumArgumentsLength = DefaultMaximumArgumentsLength)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(remoteDirectory);

        var (localDirectory, files) = FindFiles(source);
        var remoteRoot = NormalizeRemoteDirectory(remoteDirectory);

        var groups = files
            .Select(file => Path.GetRelativePath(localDirectory, Path.GetFullPath(file)).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .GroupBy(relative => JoinRemote(remoteRoot, Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? ""))
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToList();

        var batches = groups
            .SelectMany(group => Chunk(group.Select(relative => "./" + relative), maximumArgumentsLength)
                .Select(chunk => new ScpUploadBatch(group.Key, chunk)))
            .ToList();

        var remoteDirectories = groups
            .SelectMany(group => Ancestors(group.Key))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(directory => directory.Count(character => character == '/'))
            .ThenBy(directory => directory, StringComparer.Ordinal)
            .ToList();

        return new ScpUploadPlan(localDirectory, remoteDirectories, batches);
    }

    /// <summary>The local directory the files are relative to, and the files: matches of a glob, or the tree of a directory.</summary>
    private static (PathInfo Directory, IReadOnlyList<PathInfo> Files) FindFiles(PathInfo source)
    {
        if (source.IsGlob)
            return (Path.GetFullPath(StaticPrefix(source)), [.. source.GetChildren().Where(path => path.IsFile)]);

        if (source.IsDirectory)
            return (Path.GetFullPath(source), [.. (source / "**").GetChildren().Where(path => path.IsFile)]);

        if (source.IsFile)
            return (Path.GetDirectoryName(Path.GetFullPath(source))!, [source]);

        return (Path.GetFullPath("."), []);
    }

    /// <summary>The segments of a glob before the first one with a wildcard: <c>src</c> for <c>src/**/*.cs</c>.</summary>
    private static string StaticPrefix(PathInfo glob)
    {
        var separator = Path.DirectorySeparatorChar;
        var segments = glob.Value.Split(separator).TakeWhile(segment => segment.IndexOfAny(['*', '?']) < 0).ToList();
        var prefix = string.Join(separator, segments);

        if (prefix.Length == 0)
            return glob.Value.StartsWith(separator) ? separator.ToString() : ".";

        // A drive alone, such as C:, is the current directory of that drive: keep its root instead.
        return prefix.EndsWith(':') ? prefix + separator : prefix;
    }

    /// <summary>
    /// Uses <c>/</c> as separator, removes the trailing one, and turns <c>~/app</c> into <c>app</c>: SFTP paths are
    /// already relative to the home directory, and SFTP does not expand <c>~</c>.
    /// </summary>
    private static string NormalizeRemoteDirectory(string remoteDirectory)
    {
        var normalized = remoteDirectory.Replace('\\', '/');
        if (normalized == "~")
            normalized = "";
        else if (normalized.StartsWith("~/", StringComparison.Ordinal))
            normalized = normalized[2..];

        normalized = normalized.Length > 1 ? normalized.TrimEnd('/') : normalized;
        return normalized.Length == 0 ? "." : normalized;
    }

    private static string JoinRemote(string directory, string relative)
        => relative.Length == 0 ? directory
            : directory == "." ? relative
            : directory.EndsWith('/') ? directory + relative
            : directory + "/" + relative;

    /// <summary>Every level of a remote directory, parents first: <c>a</c>, <c>a/b</c> for <c>a/b</c>.</summary>
    private static IEnumerable<string> Ancestors(string directory)
    {
        if (directory is "." or "/")
            yield break;

        for (var index = directory.IndexOf('/', 1); index > 0; index = directory.IndexOf('/', index + 1))
            yield return directory[..index];

        yield return directory;
    }

    private static IEnumerable<IReadOnlyList<string>> Chunk(IEnumerable<string> arguments, int maximumLength)
    {
        var chunk = new List<string>();
        var length = 0;
        foreach (var argument in arguments)
        {
            if (chunk.Count > 0 && length + argument.Length + 1 > maximumLength)
            {
                yield return chunk;
                chunk = [];
                length = 0;
            }

            chunk.Add(argument);
            length += argument.Length + 1;
        }

        if (chunk.Count > 0)
            yield return chunk;
    }
}

/// <summary>One <c>scp</c> command: local files, relative to the plan's local directory, copied into one remote directory.</summary>
/// <param name="RemoteDirectory">The remote directory the files are copied into.</param>
/// <param name="LocalFiles">The local files, as <c>./relative/path</c> with <c>/</c> separators.</param>
internal sealed record ScpUploadBatch(string RemoteDirectory, IReadOnlyList<string> LocalFiles);
