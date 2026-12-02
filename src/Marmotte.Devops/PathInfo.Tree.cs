using Spectre.Console;

namespace Marmotte.Devops;

public partial record PathInfo
{
    /// <summary>
    /// Creates a Spectre.Console tree of this path and its descendants.
    /// Display it with <c>AnsiConsole.Write(path.ToTree())</c>.
    /// </summary>
    /// <param name="maxDepth">
    /// The maximum number of levels below this path; <c>0</c> shows only the root,
    /// <c>1</c> includes its direct children, and <see langword="null"/> includes all levels.
    /// </param>
    /// <returns>A tree that can be customized or embedded in another Spectre.Console renderable.</returns>
    /// <remarks>
    /// Reads the file system immediately. Directories are colored aqua and appear before files;
    /// each group is sorted by name using ordinal comparison. Hidden entries are included,
    /// inaccessible directories are skipped, and directory links are shown but never traversed,
    /// including when this path itself is a link. Files and missing paths produce a root-only tree.
    /// The root label is this path's value; descendant labels are entry names, rendered as literal text.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDepth"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">This path is a glob pattern.</exception>
    public Tree ToTree(int? maxDepth = null)
    {
        if (maxDepth < 0)
            throw new ArgumentOutOfRangeException(nameof(maxDepth), maxDepth, "The maximum depth cannot be negative.");
        if (IsGlob)
            throw new InvalidOperationException("A tree requires a literal path. Enumerate glob matches with GetChildren() first.");

        var isDirectory = IsDirectory;
        var tree = new Tree(new Text(Value, isDirectory ? new Style(Color.Aqua) : Style.Plain));
        if (isDirectory)
            AddTreeChildren(tree, new DirectoryInfo(Value), maxDepth);

        return tree;
    }

    private static void AddTreeChildren(IHasTreeNodes parent, DirectoryInfo directory, int? remainingDepth)
    {
        if (remainingDepth == 0 || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            return;

        var entries = directory.EnumerateFileSystemInfos("*", MatchOptions)
            .OrderByDescending(entry => (entry.Attributes & FileAttributes.Directory) != 0)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            var isDirectory = (entry.Attributes & FileAttributes.Directory) != 0;
            var node = parent.AddNode(new Text(entry.Name, isDirectory ? new Style(Color.Aqua) : Style.Plain));
            if (isDirectory)
                AddTreeChildren(node, (DirectoryInfo)entry, remainingDepth - 1);
        }
    }
}
