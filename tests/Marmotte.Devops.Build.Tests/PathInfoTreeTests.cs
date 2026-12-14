using Spectre.Console;
using Xunit;

namespace Marmotte.Devops.Build.Tests;

public sealed class PathInfoTreeTests : IDisposable
{
    private readonly PathInfo _root = Path.Combine(Path.GetTempPath(), "marmotte-tree-" + Guid.NewGuid().ToString("N"));

    public PathInfoTreeTests()
    {
        Directory.CreateDirectory(_root / "src" / "lib");
        Directory.CreateDirectory(_root / "empty");
        foreach (var file in new[] { "z.txt", "a.cs", ".hidden", "src/c.cs", "src/lib/d.cs" })
            File.WriteAllText(_root / file, "");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Tree_renders_nested_entries_with_sorted_directories_before_files()
    {
        Assert.Equal($"""
            {_root}
            ├── empty
            ├── src
            │   ├── lib
            │   │   └── d.cs
            │   └── c.cs
            ├── .hidden
            ├── a.cs
            └── z.txt
            """, Render(_root.ToTree()), ignoreLineEndingDifferences: true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Depth_limits_the_number_of_levels_below_the_root(int depth)
    {
        var output = Render(_root.ToTree(maxDepth: depth));

        Assert.Contains(_root.Value, output);
        Assert.Equal(depth >= 1, output.Contains("src", StringComparison.Ordinal));
        Assert.Equal(depth >= 2, output.Contains("lib", StringComparison.Ordinal));
        Assert.DoesNotContain("d.cs", output);
    }

    [Theory]
    [InlineData("a.cs")]
    [InlineData("empty")]
    [InlineData("missing")]
    public void Files_empty_directories_and_missing_paths_render_only_the_root(string name)
    {
        var path = _root / name;

        Assert.Equal(path.Value, Render(path.ToTree()));
    }

    [Fact]
    public void File_system_root_keeps_its_label()
    {
        PathInfo path = Path.GetPathRoot(_root)!;

        Assert.Equal(path.Value, Render(path.ToTree(maxDepth: 0)));
    }

    [Fact]
    public void Labels_are_literal_even_when_they_contain_Spectre_markup()
    {
        var path = _root / "[red]";
        Directory.CreateDirectory(path / "[blue]");
        File.WriteAllText(path / "[blue]" / "[green].txt", "");

        Assert.Equal($"""
            {path}
            └── [blue]
                └── [green].txt
            """, Render(path.ToTree()), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void Directory_links_are_shown_without_following_cycles_or_link_roots()
    {
        const int privilegeNotHeld = unchecked((int)0x80070522); // HRESULT_FROM_WIN32(ERROR_PRIVILEGE_NOT_HELD)
        var link = _root / "src" / "loop";
        try
        {
            Directory.CreateSymbolicLink(link, _root);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException ||
            (OperatingSystem.IsWindows() && ex is IOException { HResult: privilegeNotHeld }))
        {
            Assert.Skip("Creating symbolic links requires permission on this system.");
        }

        try
        {
            Assert.Equal($"""
                {_root / "src"}
                ├── lib
                │   └── d.cs
                ├── loop
                └── c.cs
                """, Render((_root / "src").ToTree()), ignoreLineEndingDifferences: true);
            Assert.Equal(link.Value, Render(link.ToTree()));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public void Negative_depth_is_rejected()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => _root.ToTree(maxDepth: -1));

        Assert.Equal("maxDepth", exception.ParamName);
    }

    [Fact]
    public void Glob_patterns_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => (_root / "**" / "*.cs").ToTree());
    }

    private static string Render(Tree tree)
    {
        using var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors, Interactive = InteractionSupport.No,
            Enrichment = new() { UseDefaultEnrichers = false },
        });
        console.Profile.Width = 240;
        console.Profile.Capabilities.Unicode = true;
        console.Write(tree);
        return output.ToString().TrimEnd('\r', '\n');
    }
}
