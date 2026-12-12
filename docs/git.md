# Git

`Git` reads and updates the repository with [LibGit2Sharp](https://github.com/libgit2/libgit2sharp), so it does not need the `git` executable.

```csharp
#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:package Marmotte.Devops.Build@*-*

using Marmotte.Devops;
using Marmotte.Devops.VersionControl;

using var git = Git.Open(PathInfo.CurrentDirectory);

Console.WriteLine($"{git.Branch ?? "detached HEAD"} at {git.Head.ShortSha} ({git.Describe()})");

if (git.LatestTag is { } tag)
    Console.WriteLine($"Latest tag: {tag.Name}");

if (git.IsDirty)
{
    git.StageAll();
    git.Commit("chore: update generated files");
}

git.CreateTag("v1.2.3", message: "Release 1.2.3");
```

Open the repository once and dispose it at the end of the script. Properties read the repository on each access, so they reflect the commits and tags created in the meantime.

`Git.CurrentRepository` is a shared instance for the repository containing the current directory, opened on first use and never disposed: convenient to read the branch or tag at the top of a build script.

## Members

| Member | Behavior |
| --- | --- |
| `Git.Open(path)` | Opens the repository containing `path`, or the current directory, searching parent directories. Fails outside a repository. |
| `Git.CurrentRepository` | The repository containing the current directory, opened once. |
| `RootDirectory` | The root of the working directory. |
| `Branch` | The checked-out branch, or `null` when HEAD is detached, as in many CI builds of tags and pull requests. |
| `Head` | The HEAD commit: `Sha`, `ShortSha`, `Message`, `MessageShort`, author and date. Fails before the first commit. |
| `IsDirty` | `true` when staged, modified or untracked files differ from HEAD. Ignored files do not count. |
| `Tags`, `TagsAtHead` | All tags, or the tags on HEAD, sorted by name. A tag's `Sha` is the commit it points to, even for an annotated tag. |
| `LatestTag` | The tag on the closest commit reachable from HEAD, or `null`. When several tags share that commit, the first by name wins. |
| `Describe()` | Like `git describe --tags`: `v1.2.3`, `v1.2.3-4-gabc1234`, or the short commit identifier when no tag is reachable. |
| `Stage(paths)`, `StageAll()` | Like `git add`, including deleted files. Paths are relative to `RootDirectory` or absolute, and accept patterns such as `src/*.cs`. |
| `Commit(message, author)` | Commits the staged changes and returns the new HEAD. Without `author`, uses `user.name` and `user.email` from the Git configuration. Fails when nothing is staged. |
| `CreateTag(name, message, tagger)` | Tags HEAD: a lightweight tag without `message`, an annotated tag with it. Fails when the tag already exists. |
| `Repository` | The LibGit2Sharp `Repository`, for anything else. |

## In CI

CI runners usually have no Git identity: pass one, such as `git.Commit("chore: bump version", new GitIdentity("Build Bot", "bot@example.com"))`.

By default, `actions/checkout` fetches a single commit without tags; set `fetch-depth: 0` so `LatestTag` and `Describe()` can find them.

## Push and fetch

Pushing and fetching are not wrapped: they need credentials, and LibGit2Sharp does not support SSH remotes. Run the Git CLI instead:

```csharp
(await Shell.Execute("git", ["push", "origin", "v1.2.3"], workingDirectory: git.RootDirectory)).ThrowIfNotFailed();
```
