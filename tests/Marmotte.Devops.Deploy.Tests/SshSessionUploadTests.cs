using Marmotte.Deploy.Unix;
using Xunit;

namespace Marmotte.Devops.Deploy.Tests;

/// <summary>
/// Uploads to a real SSH server. Skipped unless <c>MARMOTTE_SSH_HOST</c> is set; <c>MARMOTTE_SSH_USER</c>,
/// <c>MARMOTTE_SSH_PORT</c> and <c>MARMOTTE_SSH_IDENTITY</c> are optional. The key must be authorized on the server
/// and its host key known, since the connection never prompts.
/// </summary>
public sealed class SshSessionUploadTests : IDisposable
{
    private readonly PathInfo _local = Path.Combine(Path.GetTempPath(), "marmotte-upload-" + Guid.NewGuid().ToString("N"));
    private readonly string _remote = "marmotte-upload-test-" + Guid.NewGuid().ToString("N");
    private readonly SshOptions? _options = ReadOptions();

    private static readonly string[] Files = ["a.dll", "readme.txt", "sub/y.json", "sub/deep/z.json", "with space/file name.txt"];

    public SshSessionUploadTests()
    {
        foreach (var file in Files)
        {
            var path = _local / "source" / file;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"content of {file}");
        }
    }

    public void Dispose() => Directory.Delete(_local, recursive: true);

    private static SshOptions? ReadOptions()
    {
        var host = Environment.GetEnvironmentVariable("MARMOTTE_SSH_HOST");
        if (string.IsNullOrWhiteSpace(host))
            return null;

        var port = int.TryParse(Environment.GetEnvironmentVariable("MARMOTTE_SSH_PORT"), out var value) ? value : 22;
        return new SshOptions(
            Environment.GetEnvironmentVariable("MARMOTTE_SSH_USER"),
            host,
            port,
            Environment.GetEnvironmentVariable("MARMOTTE_SSH_IDENTITY") is { Length: > 0 } identity ? identity : null);
    }

    [Fact]
    public async Task Directory_tree_is_uploaded_and_can_be_downloaded_back()
    {
        Assert.SkipWhen(_options is null, "Set MARMOTTE_SSH_HOST to run against a real SSH server.");
        var session = new SshSession(_options!);
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            var upload = await session.Upload(_local / "source", $"~/{_remote}/app", cancellationToken);
            Assert.IsType<Shell.ShellExecuteSuccess>(upload.Value);

            // Uploading again replaces the files and accepts the existing directories.
            var again = await session.Upload(_local / "source" / "**" / "*.json", $"{_remote}/app", cancellationToken);
            Assert.IsType<Shell.ShellExecuteSuccess>(again.Value);

            var download = await Shell.Execute("scp",
                [.. _options!.ToScpCommandArgs(), "-r", _options.ToScpTarget(_remote), "."], _local, cancellationToken);
            Assert.IsType<Shell.ShellExecuteSuccess>(download.Value);

            foreach (var file in Files)
                Assert.Equal($"content of {file}", File.ReadAllText(_local / _remote / "app" / file));

            Assert.Equal(Files.Length, (_local / _remote / "**").GetChildren().Count(path => path.IsFile));
        }
        finally
        {
            await RemoveRemoteDirectory(cancellationToken);
        }
    }

    [Fact]
    public async Task Source_without_files_is_not_started()
    {
        var session = new SshSession(_options ?? new SshOptions(null, "unused.invalid"));

        var result = await session.Upload(_local / "source" / "*.exe", "app", TestContext.Current.CancellationToken);

        var notStarted = Assert.IsType<Shell.ShellExecuteNotStarted>(result.Value);
        Assert.Contains("*.exe", notStarted.Reason);
    }

    /// <summary>Removes the uploaded files, then their directories, deepest first.</summary>
    private async Task RemoveRemoteDirectory(CancellationToken cancellationToken)
    {
        var directories = new[] { "app/with space", "app/sub/deep", "app/sub", "app", "" };
        var commands = Files.Select(file => $"-rm \"{_remote}/app/{file}\"")
            .Concat(directories.Select(directory => $"-rmdir \"{_remote}/{directory}\"".Replace("/\"", "\"")));

        var batchFile = _local / "cleanup.sftp";
        await File.WriteAllLinesAsync(batchFile, commands, cancellationToken);
        await Shell.Execute("sftp", [.. _options!.ToScpCommandArgs(), "-b", batchFile, _options.FileTransferDestination],
            cancellationToken: cancellationToken);
    }
}
