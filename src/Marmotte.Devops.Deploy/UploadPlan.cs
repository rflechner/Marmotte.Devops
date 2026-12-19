namespace Marmotte.Devops.Deploy;

/// <summary>Resolves files, globs and directory trees identically for all transports.</summary>
internal sealed record UploadPlan(PathInfo LocalDirectory, string RemoteDirectory, IReadOnlyList<string> RelativeFiles)
{
    internal static UploadPlan Create(PathInfo source, string remoteDirectory)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(remoteDirectory);

        var (localDirectory, files) = FindFiles(source);
        var remoteRoot = NormalizeRemoteDirectory(remoteDirectory);

        var relativeFiles = files
            .Select(file => Path.GetRelativePath(localDirectory, Path.GetFullPath(file)).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
        return new UploadPlan(localDirectory, remoteRoot, relativeFiles);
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

        if (normalized is [_, ':', '/']) return normalized;
        normalized = normalized.Length > 1 ? normalized.TrimEnd('/') : normalized;
        return normalized.Length == 0 ? "." : normalized;
    }

    internal static string JoinRemote(string directory, string relative)
        => relative.Length == 0 ? directory
            : directory == "." ? relative
            : directory.EndsWith('/') ? directory + relative
            : directory + "/" + relative;
}
