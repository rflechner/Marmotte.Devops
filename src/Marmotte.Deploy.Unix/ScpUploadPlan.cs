using Marmotte.Devops;
using Marmotte.Devops.Deploy;

namespace Marmotte.Deploy.Unix;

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
        var upload = UploadPlan.Create(source, remoteDirectory);
        var groups = upload.RelativeFiles
            .GroupBy(relative => UploadPlan.JoinRemote(upload.RemoteDirectory, Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? ""))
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

        return new ScpUploadPlan(upload.LocalDirectory, remoteDirectories, batches);
    }

    /// <summary>Every level of a remote directory, parents first: <c>a</c>, <c>a/b</c> for <c>a/b</c>.</summary>
    private static IEnumerable<string> Ancestors(string directory)
    {
        if (directory is "." or "/" or [_, ':', '/'])
            yield break;

        for (var index = directory.IndexOf('/', 1); index > 0; index = directory.IndexOf('/', index + 1))
            if (index != 2 || directory[1] != ':')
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
