using System.ComponentModel;
using LibGit2Sharp;
using Marmotte.Devops.VersionControl;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

internal sealed record GitFileChange(string Path, string State);
internal sealed record GitStatusResult(string? Branch, string? Head, bool IsDirty, GitFileChange[] Changes, bool Truncated);
internal sealed record GitDiffResult(string Patch, bool Truncated);
internal sealed record GitLogEntry(string Sha, string Message, string Author, DateTimeOffset Date);
internal sealed record GitReleaseChanges(string? Branch, string? Head, string? Tag, string? TagCommit, bool IsShallow,
    GitLogEntry[] Commits, bool CommitsTruncated, GitFileChange[] Changes, bool ChangesTruncated);

[McpServerToolType]
internal sealed class GitTools
{
    private readonly PathInfo _directory;
    private readonly GitIdentity? _identity;
    private readonly int _maxOutputCharacters;

    internal GitTools(PathInfo directory, GitIdentity? identity, int maxOutputCharacters)
    {
        _directory = ToolExecution.ResolveDirectory(directory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputCharacters);
        _maxOutputCharacters = maxOutputCharacters;
        _identity = identity;
    }

    [McpServerTool(Name = LlmToolNames.Git.Status, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read the local repository branch, HEAD, dirty state and changed file paths, including untracked files. Returns at most 100 paths.")]
    public GitStatusResult Status()
    {
        using var git = Git.Open(_directory);
        var changes = git.Repository.RetrieveStatus();
        var files = changes.Take(101).ToArray();
        return new(git.Branch, git.Repository.Head.Tip?.Sha, changes.IsDirty,
            files.Take(100).Select(file => new GitFileChange(file.FilePath, file.State.ToString())).ToArray(), files.Length > 100);
    }

    [McpServerTool(Name = LlmToolNames.Git.Diff, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read tracked-file changes. By default compare the working tree against the index; staged=true compares the index against HEAD. Untracked file contents are not included.")]
    public GitDiffResult Diff(bool staged = false)
    {
        using var git = Git.Open(_directory);
        using var patch = staged
            ? git.Repository.Diff.Compare<Patch>(git.Repository.Head.Tip?.Tree, DiffTargets.Index)
            : git.Repository.Diff.Compare<Patch>();
        return new(ToolExecution.Tail(patch.Content, _maxOutputCharacters), patch.Content.Length > _maxOutputCharacters);
    }

    [McpServerTool(Name = LlmToolNames.Git.Log, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read recent commits reachable from HEAD. Count must be between 1 and 100. Commit subjects are limited to 500 characters.")]
    public GitLogEntry[] Log(int count = 10)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 100);
        using var git = Git.Open(_directory);
        return git.Repository.Commits.Take(count).Select(commit => new GitLogEntry(commit.Sha,
            commit.MessageShort.Length > 500 ? commit.MessageShort[..500] : commit.MessageShort,
            commit.Author.Name, commit.Author.When)).ToArray();
    }

    [McpServerTool(Name = LlmToolNames.Git.ChangesSinceTag, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read the current branch, HEAD, latest reachable tag, commits after that tag, and committed file changes from the tag to HEAD. Uses Git.LatestTag; tags on unrelated branches are excluded. Without a tag, returns available history and changes from an empty tree. Excludes uncommitted changes: use git_status and git_diff for those. Count is 1–100; file changes are limited to 100. Check truncation flags and isShallow before claiming completeness.")]
    public GitReleaseChanges ChangesSinceTag(int count = 50)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 100);
        using var git = Git.Open(_directory);
        var head = git.Repository.Head.Tip;
        if (head is null)
            return new(git.Branch, null, null, null, git.Repository.Info.IsShallow, [], false, [], false);

        var tag = git.LatestTag;
        var commits = git.Repository.Commits.QueryBy(new CommitFilter
        {
            IncludeReachableFrom = head,
            ExcludeReachableFrom = tag?.Sha,
            SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time,
        }).Take(count + 1).ToArray();
        var baseline = tag is null ? null : git.Repository.Lookup<Commit>(tag.Sha)!.Tree;
        using var changes = git.Repository.Diff.Compare<TreeChanges>(baseline, head.Tree);
        var files = changes.Take(101).ToArray();

        return new(git.Branch, head.Sha, tag?.Name, tag?.Sha, git.Repository.Info.IsShallow,
            commits.Take(count).Select(commit => new GitLogEntry(commit.Sha,
                commit.MessageShort.Length > 500 ? commit.MessageShort[..500] : commit.MessageShort,
                commit.Author.Name, commit.Author.When)).ToArray(), commits.Length > count,
            files.Take(100).Select(file => new GitFileChange(file.Path, file.Status.ToString())).ToArray(), files.Length > 100);
    }

    [McpServerTool(Name = LlmToolNames.Git.Stage, Destructive = true, OpenWorld = false)]
    [Description("Stage specified paths or patterns for a local commit using Git.Stage. Paths are relative to the repository root. Does not commit or push.")]
    public string Stage([Description("Paths or patterns to stage; at least one is required.")] string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (var path in paths)
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var git = Git.Open(_directory);
        git.Stage(paths.Select(path => new PathInfo(path)).ToArray());
        return "Paths staged.";
    }

    [McpServerTool(Name = LlmToolNames.Git.Commit, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Commit already staged changes locally using Git.Commit and the configured identity. Does not stage files or push.")]
    public GitCommit Commit(string message)
    {
        using var git = Git.Open(_directory);
        return git.Commit(message, _identity);
    }

    [McpServerTool(Name = LlmToolNames.Git.CreateTag, Destructive = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Create a local tag on HEAD. Supply a message for an annotated tag. Existing tags are not replaced; tags are not pushed.")]
    public GitTag CreateTag(string name, string? message = null)
    {
        using var git = Git.Open(_directory);
        return git.CreateTag(name, message, _identity);
    }
}
