using Marmotte.Devops.DotnetCli;
using Xunit;
using static Marmotte.Devops.Shell;

namespace Marmotte.Devops.Build.Tests;

public sealed class VisualStudioTests
{
    [Fact]
    public void Vswhere_finds_msbuild_in_the_latest_installation_build_tools_included()
    {
        Assert.Equal(
            ["-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-find", @"MSBuild\**\Bin\MSBuild.exe"],
            VisualStudio.VswhereArguments);
    }

    [Fact]
    public void First_path_printed_by_vswhere_is_used()
    {
        var output = "\r\nC:\\VS\\18\\MSBuild\\Current\\Bin\\MSBuild.exe  \r\nC:\\VS\\17\\MSBuild\\Current\\Bin\\MSBuild.exe\r\n";

        Assert.Equal(new PathInfo(@"C:\VS\18\MSBuild\Current\Bin\MSBuild.exe"), VisualStudio.ParseVswhereOutput(output));
    }

    [Fact]
    public void No_path_printed_by_vswhere_is_not_found()
    {
        Assert.Null(VisualStudio.ParseVswhereOutput("  \r\n"));
    }

    [Fact]
    public async Task Missing_vswhere_is_not_found()
    {
        var vswhere = (PathInfo)Path.GetTempPath() / ("missing-" + Guid.NewGuid().ToString("N")) / "vswhere.exe";

        Assert.Null(await VisualStudio.FindMSBuildAsync(vswhere, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MSBuild_runs_when_visual_studio_is_installed()
    {
        var msbuild = await VisualStudio.FindMSBuild(TestContext.Current.CancellationToken);

        if (msbuild is null)
        {
            var notFound = await VisualStudio.MSBuild(cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(VisualStudio.MSBuildNotFoundReason, Assert.IsType<ShellExecuteNotStarted>(notFound.Value).Reason);
            return;
        }

        Assert.True(msbuild.IsFile);
        var result = await VisualStudio.MSBuild(o => o with { NoLogo = true, AdditionalArguments = ["-version"] },
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.IsType<ShellExecuteSuccess>(result.Value);
    }
}
