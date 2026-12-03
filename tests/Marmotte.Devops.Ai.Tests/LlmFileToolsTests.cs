using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Marmotte.Devops.Ai.Tests;

public partial class LlmTests
{
    [Fact]
    public void Public_tool_constants_match_every_builtin_registration()
    {
        using var directory = new ToolDirectory();
        var groups = new (Type Constants, LlmToolSet Tools)[]
        {
            (typeof(LlmToolNames.Dotnet), LlmTools.Dotnet(directory.Path)),
            (typeof(LlmToolNames.Shell), LlmTools.Shell(directory.Path)),
            (typeof(LlmToolNames.Git), LlmTools.Git(directory.Path)),
            (typeof(LlmToolNames.ContinuousIntegration), LlmTools.ContinuousIntegration()),
            (typeof(LlmToolNames.Files), LlmTools.Files(directory.Path)),
        };
        foreach (var (constants, tools) in groups)
        {
            var names = constants.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(field => Assert.IsType<string>(field.GetRawConstantValue())).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(names, tools.Names);
            Assert.Equal(names, tools.Only(names).Names);
        }
        Assert.Equal(11, LlmTools.Files(directory.Path).Names.Count);
    }

    [Fact]
    public async Task Read_supports_full_ranges_pagination_and_unicode_without_losing_text()
    {
        using var directory = new ToolDirectory();
        const string text = "ab😀café\r\nlast\n";
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "sample.txt"), text);
        var tools = LlmTools.Files(directory.Path, maxOutputCharacters: 3).Only(LlmToolNames.Files.Read);
        var reconstructed = new StringBuilder();
        var offset = 0;
        string? hash = null;
        while (offset < text.Length)
        {
            var page = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Read, new { path = "sample.txt", offset });
            reconstructed.Append(page.GetProperty("content").GetString());
            var next = page.GetProperty("nextOffset").GetInt32();
            Assert.True(next > offset);
            offset = next;
            hash ??= page.GetProperty("sha256").GetString();
            Assert.Equal(hash, page.GetProperty("sha256").GetString());
        }
        Assert.Equal(text, reconstructed.ToString());
        var complete = await InvokeBuiltInAsync(LlmTools.Files(directory.Path), LlmToolNames.Files.Read, new { path = "sample.txt" });
        Assert.Equal(text, complete.GetProperty("content").GetString());
        Assert.False(complete.GetProperty("hasMore").GetBoolean());
        var range = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Read, new { path = "sample.txt", offset = 4, length = 2 });
        Assert.Equal("ca", range.GetProperty("content").GetString());
        Assert.False(range.GetProperty("truncated").GetBoolean());
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Read, new { path = "sample.txt", offset = 3 });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Read, new { path = "sample.txt", offset = 2, length = 1 });
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public async Task Less_tail_and_line_edits_preserve_line_endings(string newline)
    {
        using var directory = new ToolDirectory();
        var path = System.IO.Path.Combine(directory.Path, "sample.txt");
        File.WriteAllText(path, $"first{newline}second{newline}third{newline}");
        var tools = LlmTools.Files(directory.Path);
        var page = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Less, new { path = "sample.txt", startLine = 2, lineCount = 1 });
        Assert.Equal("second" + newline, page.GetProperty("content").GetString());
        var tail = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Tail, new { path = "sample.txt", lineCount = 1 });
        Assert.Equal("third" + newline, tail.GetProperty("content").GetString());
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.EditLines, new { path = "sample.txt", startLine = 2, deleteLineCount = 1, content = "changed" + newline });
        Assert.Equal($"first{newline}changed{newline}third{newline}", File.ReadAllText(path));
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.EditLines, new { path = "sample.txt", startLine = 1, deleteLineCount = 0, content = "header" + newline });
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.EditLines, new { path = "sample.txt", startLine = 3, deleteLineCount = 1, content = "" });
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.EditLines, new { path = "sample.txt", startLine = 4, deleteLineCount = 0, content = "footer" });
        Assert.Equal($"header{newline}first{newline}third{newline}footer", File.ReadAllText(path));
        var before = File.ReadAllBytes(path);
        await AssertToolFailureAsync(tools, LlmToolNames.Files.EditLines, new { path = "sample.txt", startLine = 99, deleteLineCount = 1, content = "invalid" });
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Tail_returns_the_end_and_pages_handle_empty_files_and_long_lines()
    {
        using var directory = new ToolDirectory();
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "long.txt"), "0123456789");
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "empty.txt"), "");
        var tools = LlmTools.Files(directory.Path, maxOutputCharacters: 4);
        var tail = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Tail, new { path = "long.txt" });
        Assert.Equal("6789", tail.GetProperty("content").GetString());
        Assert.Equal(6, tail.GetProperty("offset").GetInt32());
        Assert.True(tail.GetProperty("truncated").GetBoolean());
        var page = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Less, new { path = "long.txt" });
        Assert.Equal("0123", page.GetProperty("content").GetString());
        Assert.Equal(4, page.GetProperty("nextOffset").GetInt32());
        foreach (var tool in new[] { LlmToolNames.Files.Read, LlmToolNames.Files.Less, LlmToolNames.Files.Tail })
        {
            var empty = await InvokeBuiltInAsync(tools, tool, new { path = "empty.txt" });
            Assert.Equal("", empty.GetProperty("content").GetString());
            Assert.False(empty.GetProperty("hasMore").GetBoolean());
        }
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.EditLines, new { path = "empty.txt", startLine = 1, deleteLineCount = 0, content = "new" });
        Assert.Equal("new", File.ReadAllText(System.IO.Path.Combine(directory.Path, "empty.txt")));
    }

    [Fact]
    public async Task Write_append_prepend_replace_and_delete_support_guarded_edits()
    {
        using var directory = new ToolDirectory();
        var tools = LlmTools.Files(directory.Path);
        var path = System.IO.Path.Combine(directory.Path, "nested", "sample.txt");
        var created = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Write, new { path = "nested/sample.txt", content = "middle" });
        Assert.Equal("middle", File.ReadAllText(path));
        var hash = created.GetProperty("sha256").GetString();
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Write, new { path = "nested/sample.txt", content = "overwrite" });
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.Append, new { path = "nested/sample.txt", content = " end", expectedSha256 = hash });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Prepend, new { path = "nested/sample.txt", content = "stale", expectedSha256 = hash });
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.Prepend, new { path = "nested/sample.txt", content = "start " });
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.Replace, new { path = "nested/sample.txt", oldText = "middle", newText = "edited" });
        Assert.Equal("start edited end", File.ReadAllText(path));
        var replaced = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Write, new { path = "nested/sample.txt", content = "all new", overwrite = true });
        Assert.Equal("all new", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(System.IO.Path.GetDirectoryName(path)!, ".marmotte-*.tmp"));
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Delete, new { path = "nested/sample.txt", expectedSha256 = hash });
        var deleted = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Delete, new { path = "nested/sample.txt", expectedSha256 = replaced.GetProperty("sha256").GetString() });
        Assert.True(deleted.GetProperty("deleted").GetBoolean());
        Assert.False(File.Exists(path));
        var absent = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Delete, new { path = "nested/sample.txt" });
        Assert.False(absent.GetProperty("deleted").GetBoolean());
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Delete, new { path = "nested" });
    }

    [Fact]
    public async Task Exact_replacement_rejects_ambiguous_missing_and_oversized_edits_without_mutation()
    {
        using var directory = new ToolDirectory();
        var path = System.IO.Path.Combine(directory.Path, "sample.txt");
        File.WriteAllText(path, "same same");
        var tools = LlmTools.Files(directory.Path, maxFileBytes: 16);
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Replace, new { path = "sample.txt", oldText = "same", newText = "changed" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Replace, new { path = "sample.txt", oldText = "missing", newText = "changed" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Replace, new { path = "sample.txt", oldText = "same", newText = new string('x', 20), expectedOccurrences = 2 });
        Assert.Equal("same same", File.ReadAllText(path));
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.Replace, new { path = "sample.txt", oldText = "same", newText = "", expectedOccurrences = 2 });
        Assert.Equal(" ", File.ReadAllText(path));
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.Append, new { path = "append.txt", content = "new" });
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.Prepend, new { path = "prepend.txt", content = "new" });
        Assert.Equal("new", File.ReadAllText(System.IO.Path.Combine(directory.Path, "append.txt")));
        Assert.Equal("new", File.ReadAllText(System.IO.Path.Combine(directory.Path, "prepend.txt")));
    }

    [Fact]
    public async Task Editing_preserves_utf8_bom_and_unix_mode_and_returns_the_actual_byte_hash()
    {
        using var directory = new ToolDirectory();
        var path = System.IO.Path.Combine(directory.Path, "script.txt");
        File.WriteAllText(path, "café\r\n", new UTF8Encoding(true));
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, mode);
        var result = await InvokeBuiltInAsync(LlmTools.Files(directory.Path), LlmToolNames.Files.Prepend, new { path = "script.txt", content = "😀\r\n" });
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }));
        Assert.Equal("😀\r\ncafé\r\n", File.ReadAllText(path));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), result.GetProperty("sha256").GetString());
        if (!OperatingSystem.IsWindows())
            Assert.Equal(mode, File.GetUnixFileMode(path));
    }

    [Fact]
    public async Task Grep_supports_literal_and_regex_matching_filters_and_partial_results()
    {
        using var directory = new ToolDirectory();
        Directory.CreateDirectory(System.IO.Path.Combine(directory.Path, "src"));
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "src", "a.cs"), "first\nError 42\nerror 43\n");
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "notes.txt"), "Error 99");
        File.WriteAllBytes(System.IO.Path.Combine(directory.Path, "binary.cs"), [0, 1, 2]);
        File.WriteAllBytes(System.IO.Path.Combine(directory.Path, "invalid.cs"), [0xff]);
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "large.cs"), new string('x', 101));
        Directory.CreateDirectory(System.IO.Path.Combine(directory.Path, ".git"));
        File.WriteAllText(System.IO.Path.Combine(directory.Path, ".git", "metadata.cs"), "Error private metadata");
        var tools = LlmTools.Files(directory.Path, maxFileBytes: 100);
        var result = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Grep, new { pattern = "error", filePattern = "*.cs", ignoreCase = true });
        Assert.Equal(4, result.GetProperty("filesScanned").GetInt32());
        Assert.Equal(3, result.GetProperty("filesSkipped").GetInt32());
        var matches = result.GetProperty("matches");
        Assert.Equal(2, matches.GetArrayLength());
        Assert.Equal("src/a.cs", matches[0].GetProperty("path").GetString());
        Assert.Equal(2, matches[0].GetProperty("line").GetInt32());
        Assert.Equal(1, matches[0].GetProperty("column").GetInt32());
        Assert.False(result.GetProperty("truncated").GetBoolean());
        var regex = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Grep, new { pattern = @"^Error \d+$", path = "src/a.cs", regex = true });
        Assert.Single(regex.GetProperty("matches").EnumerateArray());
        var limited = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Grep, new { pattern = "error", path = "src", ignoreCase = true, maxMatches = 1 });
        Assert.True(limited.GetProperty("truncated").GetBoolean());
        var listing = await InvokeBuiltInAsync(tools, LlmToolNames.Files.List, new { recursive = true, pattern = "*.cs", maxEntries = 1 });
        Assert.Single(listing.GetProperty("entries").EnumerateArray());
        Assert.True(listing.GetProperty("truncated").GetBoolean());
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Grep, new { pattern = "[", regex = true });
    }

    [Fact]
    public async Task File_tools_reject_parent_paths_absolute_paths_outside_root_and_links()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic link creation can require privileges on Windows.");
        using var directory = new ToolDirectory();
        using var outside = new ToolDirectory();
        var externalFile = System.IO.Path.Combine(outside.Path, "keep.txt");
        File.WriteAllText(externalFile, "untouched");
        var tools = LlmTools.Files(directory.Path);
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Read, new { path = externalFile });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Write, new { path = System.IO.Path.GetRelativePath(directory.Path, externalFile), content = "changed", overwrite = true });
        var link = System.IO.Path.Combine(directory.Path, "linked");
        var dangling = System.IO.Path.Combine(directory.Path, "dangling.txt");
        Directory.CreateSymbolicLink(link, outside.Path);
        File.CreateSymbolicLink(dangling, System.IO.Path.Combine(outside.Path, "missing.txt"));
        try
        {
            await AssertToolFailureAsync(tools, LlmToolNames.Files.Append, new { path = "linked/keep.txt", content = "changed" });
            await AssertToolFailureAsync(tools, LlmToolNames.Files.Delete, new { path = "linked/keep.txt" });
            await AssertToolFailureAsync(tools, LlmToolNames.Files.Write, new { path = "dangling.txt", content = "changed" });
            var found = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Grep, new { pattern = "untouched" });
            Assert.Empty(found.GetProperty("matches").EnumerateArray());
            Assert.Equal("untouched", File.ReadAllText(externalFile));
            Assert.False(File.Exists(System.IO.Path.Combine(outside.Path, "missing.txt")));
        }
        finally
        {
            Directory.Delete(link);
            File.Delete(dangling);
        }
    }

    [Fact]
    public async Task Invalid_encoding_and_oversized_writes_do_not_replace_existing_files()
    {
        using var directory = new ToolDirectory();
        var path = System.IO.Path.Combine(directory.Path, "sample.txt");
        File.WriteAllText(path, "keep");
        File.WriteAllBytes(System.IO.Path.Combine(directory.Path, "invalid.txt"), [0xff]);
        var tools = LlmTools.Files(directory.Path, maxFileBytes: 10);
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Read, new { path = "invalid.txt" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Write, new { path = "sample.txt", overwrite = true, content = new string('x', 11) });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Write, new { path = "sample.txt", overwrite = true, content = "binary\0text" });
        Assert.Equal("keep", File.ReadAllText(path));
        Assert.Throws<ArgumentOutOfRangeException>(() => LlmTools.Files(directory.Path, maxOutputCharacters: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LlmTools.Files(directory.Path, maxFileBytes: 0));
    }

    [Fact]
    public async Task Configured_writable_paths_apply_to_every_mutation_but_do_not_restrict_reads()
    {
        using var directory = new ToolDirectory();
        var path = System.IO.Path.Combine(directory.Path, "build.cs");
        File.WriteAllText(path, "keep source");
        var tools = LlmTools.Files(directory.Path, writablePaths: ["RELEASE_NOTES.md"]);
        await InvokeBuiltInAsync(tools, LlmToolNames.Files.Write, new { path = "RELEASE_NOTES.md", content = "# Draft" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Write, new { path = "build.cs", content = "changed", overwrite = true });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Append, new { path = "build.cs", content = "changed" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Prepend, new { path = "build.cs", content = "changed" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Replace, new { path = "build.cs", oldText = "keep", newText = "changed" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.EditLines, new { path = "build.cs", startLine = 1, deleteLineCount = 1, content = "changed" });
        await AssertToolFailureAsync(tools, LlmToolNames.Files.Delete, new { path = "build.cs" });
        var read = await InvokeBuiltInAsync(tools, LlmToolNames.Files.Read, new { path = "build.cs" });
        Assert.Equal("keep source", read.GetProperty("content").GetString());
        Assert.Equal("keep source", File.ReadAllText(path));
        await AssertToolFailureAsync(LlmTools.Files(directory.Path, writablePaths: []), LlmToolNames.Files.Write, new { path = "nothing.txt", content = "denied" });
        Assert.False(File.Exists(System.IO.Path.Combine(directory.Path, "nothing.txt")));
    }

    [Fact]
    public async Task Model_can_read_git_and_save_a_markdown_release_note_through_combined_tools()
    {
        using var directory = new ToolDirectory();
        LibGit2Sharp.Repository.Init(directory.Path);
        using (var git = Marmotte.Devops.VersionControl.Git.Open(directory.Path))
            CommitReleaseFile(git, "build.cs", "// unchanged", "feat: add build script");
        var tools = LlmTools.Combine(
            LlmTools.Git(directory.Path).Only(LlmToolNames.Git.ChangesSinceTag),
            LlmTools.Files(directory.Path, writablePaths: ["RELEASE_NOTES.md"]).Only(LlmToolNames.Files.Write));
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Responses.Enqueue(ToolCompletion(LlmToolNames.Git.ChangesSinceTag, "{}", "call_git"));
        const string markdown = "# Release notes\n\n- Added the build script.\n";
        endpoint.Handler.Responses.Enqueue(ToolCompletion(LlmToolNames.Files.Write,
            JsonSerializer.Serialize(new { path = "RELEASE_NOTES.md", content = markdown, overwrite = true }), "call_write"));
        endpoint.Handler.Responses.Enqueue(Completion("Saved RELEASE_NOTES.md."));

        var answer = await endpoint.Connection.Model("test").Ask("Read the changes and save a Markdown draft.", tools: tools,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Saved RELEASE_NOTES.md.", answer);
        Assert.Equal(markdown, File.ReadAllText(System.IO.Path.Combine(directory.Path, "RELEASE_NOTES.md")));
        Assert.Equal("// unchanged", File.ReadAllText(System.IO.Path.Combine(directory.Path, "build.cs")));
        Assert.Equal(3, endpoint.Handler.Requests.Count);
    }

    private static async Task AssertToolFailureAsync(LlmToolSet tools, string name, object arguments)
    {
        using var endpoint = new StubEndpoint();
        endpoint.Handler.Response = ToolCompletion(name, JsonSerializer.Serialize(arguments));
        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Connection.Model("test").Ask("Run.", tools: tools,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(endpoint.Handler.Requests);
    }
}
