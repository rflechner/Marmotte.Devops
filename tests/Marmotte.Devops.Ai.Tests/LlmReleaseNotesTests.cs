using LibGit2Sharp;
using Marmotte.Devops.VersionControl;
using Xunit;

namespace Marmotte.Devops.Ai.Tests;

public partial class LlmTests
{
    [Fact]
    public async Task Release_range_uses_a_reachable_tag_and_excludes_tagged_history_and_local_changes()
    {
        using var directory = new ToolDirectory();
        Repository.Init(directory.Path);
        using var git = Git.Open(directory.Path);
        var identity = new GitIdentity("Release Test", "test@example.com");
        var baseline = CommitReleaseFile(git, "base.txt", "baseline", "feat: already released");
        git.CreateTag("v1.0.0", "First release", identity);
        var branch = git.Branch!;

        Commands.Checkout(git.Repository, git.Repository.CreateBranch("unrelated"));
        CommitReleaseFile(git, "unrelated.txt", "other branch", "feat: unrelated change");
        git.CreateTag("v99.0.0");
        Commands.Checkout(git.Repository, branch);

        var feature = CommitReleaseFile(git, "feature.txt", "feature", "feat: add a feature");
        var fix = CommitReleaseFile(git, "fix.txt", "fix", "fix: handle an error");
        File.AppendAllText(git.RootDirectory / "base.txt", "local edit");
        File.WriteAllText(git.RootDirectory / "staged-only.txt", "staged edit");
        git.Stage("staged-only.txt");
        File.WriteAllText(git.RootDirectory / "untracked.txt", "untracked edit");
        var tools = LlmTools.Git(directory.Path).Only("git_changes_since_tag");

        var result = await InvokeBuiltInAsync(tools, "git_changes_since_tag", new { });

        Assert.Equal(branch, result.GetProperty("branch").GetString());
        Assert.Equal(fix.Sha, result.GetProperty("head").GetString());
        Assert.Equal("v1.0.0", result.GetProperty("tag").GetString());
        Assert.Equal(baseline.Sha, result.GetProperty("tagCommit").GetString());
        Assert.Equal(new[] { fix.Sha, feature.Sha }, result.GetProperty("commits").EnumerateArray().Select(commit => commit.GetProperty("sha").GetString()));
        Assert.Equal(new[] { "feature.txt", "fix.txt" }, result.GetProperty("changes").EnumerateArray().Select(change => change.GetProperty("path").GetString()).Order());
        Assert.False(result.GetProperty("commitsTruncated").GetBoolean());
        Assert.False(result.GetProperty("changesTruncated").GetBoolean());
        Assert.False(result.GetProperty("isShallow").GetBoolean());
        Assert.DoesNotContain("unrelated change", result.ToString());

        git.CreateTag("v2.0.0");
        var released = await InvokeBuiltInAsync(tools, "git_changes_since_tag", new { });
        Assert.Equal("v2.0.0", released.GetProperty("tag").GetString());
        Assert.Empty(released.GetProperty("commits").EnumerateArray());
        Assert.Empty(released.GetProperty("changes").EnumerateArray());
        Assert.True(git.IsDirty);
    }

    [Fact]
    public async Task Release_range_handles_empty_untagged_detached_and_truncated_history()
    {
        using var directory = new ToolDirectory();
        Repository.Init(directory.Path);
        using var git = Git.Open(directory.Path);
        var tools = LlmTools.Git(directory.Path).Only("git_changes_since_tag");

        var empty = await InvokeBuiltInAsync(tools, "git_changes_since_tag", new { });
        Assert.False(empty.TryGetProperty("head", out _));
        Assert.False(empty.TryGetProperty("tag", out _));
        Assert.Empty(empty.GetProperty("commits").EnumerateArray());
        Assert.Empty(empty.GetProperty("changes").EnumerateArray());

        CommitReleaseFile(git, "first.txt", "first", "feat: first");
        var head = CommitReleaseFile(git, "second.txt", "second", "feat: second");
        Commands.Checkout(git.Repository, head.Sha);
        var result = await InvokeBuiltInAsync(tools, "git_changes_since_tag", new { count = 1 });

        Assert.False(result.TryGetProperty("branch", out _));
        Assert.False(result.TryGetProperty("tag", out _));
        Assert.Equal(head.Sha, result.GetProperty("head").GetString());
        Assert.Single(result.GetProperty("commits").EnumerateArray());
        Assert.True(result.GetProperty("commitsTruncated").GetBoolean());
        Assert.Equal(2, result.GetProperty("changes").GetArrayLength());
        var complete = await InvokeBuiltInAsync(tools, "git_changes_since_tag", new { count = 2 });
        Assert.Equal(2, complete.GetProperty("commits").GetArrayLength());
        Assert.False(complete.GetProperty("commitsTruncated").GetBoolean());
    }

    [Fact]
    public async Task Release_range_marks_truncated_files_and_shallow_history()
    {
        using var directory = new ToolDirectory();
        Repository.Init(directory.Path);
        using var git = Git.Open(directory.Path);
        CommitReleaseFile(git, "base.txt", "base", "feat: base");
        for (var index = 0; index < 101; index++)
            File.WriteAllText(git.RootDirectory / $"file-{index}.txt", "content");
        git.StageAll();
        var head = git.Commit("feat: many files", new GitIdentity("Release Test", "test@example.com"));
        // Mark this tip as a shallow boundary, as a shallow clone would.
        File.WriteAllText(System.IO.Path.Combine(git.Repository.Info.Path, "shallow"), head.Sha + "\n");

        var result = await InvokeBuiltInAsync(LlmTools.Git(directory.Path), "git_changes_since_tag", new { });

        Assert.True(result.GetProperty("isShallow").GetBoolean());
        Assert.Equal(100, result.GetProperty("changes").GetArrayLength());
        Assert.True(result.GetProperty("changesTruncated").GetBoolean());
    }

    private static GitCommit CommitReleaseFile(Git git, string path, string content, string message)
    {
        File.WriteAllText(git.RootDirectory / path, content);
        git.Stage(path);
        return git.Commit(message, new GitIdentity("Release Test", "test@example.com"));
    }
}
