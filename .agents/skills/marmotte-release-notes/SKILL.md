---
name: marmotte-release-notes
description: Draft or revise English GitHub release notes for a Marmotte.Devops version from its Git changes, merged PRs and shipped assets. Use when preparing a release or writing notes de version for this repository.
---

# Marmotte.Devops release notes

Prepare the Markdown body consumed by `.github/workflows/publish-nuget.yml`. Drafting notes alone never creates a tag or publishes a release.

## Identify the changes

- Use the requested version and release commit or branch. For an upcoming release, default to the current HEAD and state that assumption. If the version is unknown, provide a draft in chat and ask for the version before naming the file.
- Prefer the user's baseline. Otherwise inspect `git tag --merged <target> --sort=-version:refname` and choose the previous reachable release tag, excluding the target itself. For stable releases, compare with the previous stable release when available. If there is no suitable tag, explain the baseline used.
- Compare `git log --oneline <previous>..<target>` with `git diff --stat <previous> <target>`. Check relevant code, guides and merged PRs before claiming a feature. A merge can bring in commits already present in the previous beta. Exclude unrelated working tree changes.
- Read the tagged version of `extensions/vscode/package.json` for the VSIX version and `build.cs` for the published packages. The extension version is independent of the NuGet version.

## Write for users

Lead with the most useful change and a short example. Group related changes by user task. Include migration steps for verified breaking changes and link relevant PRs or guides using absolute GitHub URLs. Omit empty sections, internal commit lists and unsupported claims.

Mention how to install the attached VSIX with `code --install-extension <filename>` when relevant. Distinguish GitHub Packages from the separate manual promotion to nuget.org. Avoid claiming Marketplace or nuget.org availability without verifying it.

## Hand off

Save the body in `.github/release-notes/<version>.md`, stripping only the leading lowercase `v` and keeping prerelease suffixes. The workflow supplies the title. Preserve useful manual edits when revising a file. Check the rendered Markdown, filenames and links. Report the comparison range, notes path and any unresolved facts. The file must be committed before tagging. For an existing tag, explain that editing a later commit will not update the published release.
