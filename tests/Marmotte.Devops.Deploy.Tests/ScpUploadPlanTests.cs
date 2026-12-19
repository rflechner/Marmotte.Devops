using Marmotte.Deploy.Unix;
using Xunit;

namespace Marmotte.Devops.Deploy.Tests;

public sealed class ScpUploadPlanTests : IDisposable
{
    private readonly PathInfo _root = Path.Combine(Path.GetTempPath(), "marmotte-plan-" + Guid.NewGuid().ToString("N"));

    public ScpUploadPlanTests()
    {
        foreach (var file in new[] { "a.dll", "b.dll", "readme.txt", "x.json", "sub/y.json", "sub/deep/z.json", "sub/deep/z.txt" })
        {
            var path = _root / file;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file);
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static Dictionary<string, string[]> FilesByRemoteDirectory(ScpUploadPlan plan)
        => plan.Batches.GroupBy(batch => batch.RemoteDirectory)
            .ToDictionary(group => group.Key, group => group.SelectMany(batch => batch.LocalFiles).ToArray());

    [Fact]
    public void Glob_uploads_the_matching_files_from_the_directory_before_the_wildcard()
    {
        var plan = ScpUploadPlan.Create(_root / "*.dll", "app");

        Assert.Equal(Path.GetFullPath(_root), plan.LocalDirectory.Value);
        Assert.Equal(new Dictionary<string, string[]> { ["app"] = ["./a.dll", "./b.dll"] }, FilesByRemoteDirectory(plan));
        Assert.Equal(["app"], plan.RemoteDirectories);
    }

    [Fact]
    public void Recursive_glob_keeps_the_directories_of_the_files()
    {
        var plan = ScpUploadPlan.Create(_root / "**" / "*.json", "app");

        Assert.Equal(new Dictionary<string, string[]>
        {
            ["app"] = ["./x.json"],
            ["app/sub"] = ["./sub/y.json"],
            ["app/sub/deep"] = ["./sub/deep/z.json"],
        }, FilesByRemoteDirectory(plan));
        Assert.Equal(["app", "app/sub", "app/sub/deep"], plan.RemoteDirectories);
    }

    [Fact]
    public void Directory_uploads_its_whole_tree_but_not_itself()
    {
        var plan = ScpUploadPlan.Create(_root, "app");

        Assert.Equal(Path.GetFullPath(_root), plan.LocalDirectory.Value);
        Assert.Equal(new Dictionary<string, string[]>
        {
            ["app"] = ["./a.dll", "./b.dll", "./readme.txt", "./x.json"],
            ["app/sub"] = ["./sub/y.json"],
            ["app/sub/deep"] = ["./sub/deep/z.json", "./sub/deep/z.txt"],
        }, FilesByRemoteDirectory(plan));
    }

    [Fact]
    public void File_is_uploaded_directly_into_the_remote_directory()
    {
        var plan = ScpUploadPlan.Create(_root / "sub" / "y.json", "app");

        Assert.Equal(Path.GetFullPath(_root / "sub"), plan.LocalDirectory.Value);
        Assert.Equal(new Dictionary<string, string[]> { ["app"] = ["./y.json"] }, FilesByRemoteDirectory(plan));
    }

    [Fact]
    public void Nothing_to_upload_when_no_file_matches()
    {
        Assert.Empty(ScpUploadPlan.Create(_root / "*.exe", "app").Batches);
        Assert.Empty(ScpUploadPlan.Create(_root / "missing", "app").Batches);
        Assert.Empty(ScpUploadPlan.Create(_root / "missing" / "**", "app").Batches);
    }

    [Fact]
    public void Glob_ignores_matching_directories()
    {
        var plan = ScpUploadPlan.Create(_root / "s*", "app");

        Assert.Empty(plan.Batches);
    }

    [Theory]
    [InlineData("apps/api", "apps/api")]
    [InlineData("apps/api/", "apps/api")]
    [InlineData("~/apps/api", "apps/api")]
    [InlineData(@"apps\api", "apps/api")]
    [InlineData("/opt/api", "/opt/api")]
    public void Remote_directory_is_normalized(string remoteDirectory, string expected)
    {
        var plan = ScpUploadPlan.Create(_root / "a.dll", remoteDirectory);

        Assert.Equal(expected, Assert.Single(plan.Batches).RemoteDirectory);
    }

    [Fact]
    public void Windows_drive_is_not_a_directory_to_create()
    {
        var plan = ScpUploadPlan.Create(_root / "a.dll", @"D:\Apps\Worker");
        Assert.Equal(["D:/Apps", "D:/Apps/Worker"], plan.RemoteDirectories);
        Assert.Equal("D:/Apps/Worker", Assert.Single(plan.Batches).RemoteDirectory);
        Assert.Empty(ScpUploadPlan.Create(_root / "a.dll", @"D:\").RemoteDirectories);
    }

    [Fact]
    public void Every_level_of_the_remote_directory_is_created_parents_first()
    {
        Assert.Equal(["apps", "apps/api"], ScpUploadPlan.Create(_root / "a.dll", "~/apps/api").RemoteDirectories);
        Assert.Equal(["/opt", "/opt/api", "/opt/api/sub"], ScpUploadPlan.Create(_root / "**" / "y.json", "/opt/api").RemoteDirectories);
    }

    [Theory]
    [InlineData("~")]
    [InlineData("~/")]
    [InlineData("")]
    [InlineData(".")]
    public void Home_directory_is_the_remote_root(string remoteDirectory)
    {
        var plan = ScpUploadPlan.Create(_root / "**" / "y.json", remoteDirectory);

        Assert.Equal(new Dictionary<string, string[]> { ["sub"] = ["./sub/y.json"] }, FilesByRemoteDirectory(plan));
        Assert.Equal(["sub"], plan.RemoteDirectories);
    }

    [Fact]
    public void Files_are_split_into_commands_that_fit_the_command_line()
    {
        var plan = ScpUploadPlan.Create(_root, "app", maximumArgumentsLength: 20);

        var batches = plan.Batches.Where(batch => batch.RemoteDirectory == "app").ToList();
        Assert.True(batches.Count > 1);
        Assert.All(batches, batch => Assert.True(batch.LocalFiles.Sum(file => file.Length + 1) <= 20 || batch.LocalFiles.Count == 1));
        Assert.Equal(["./a.dll", "./b.dll", "./readme.txt", "./x.json"], batches.SelectMany(batch => batch.LocalFiles));
    }
}
