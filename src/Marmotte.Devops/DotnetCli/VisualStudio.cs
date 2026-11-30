namespace Marmotte.Devops.DotnetCli;

/// <summary>
/// Runs the MSBuild of Visual Studio (<c>MSBuild.exe</c>, on .NET Framework) instead of the MSBuild of the .NET SDK.
/// </summary>
/// <remarks>
/// <para>
/// Some projects cannot be built by <c>dotnet build</c> or <c>dotnet msbuild</c> because their targets or tasks
/// only ship with Visual Studio and run on .NET Framework, such as the legacy SQL Server Database Projects
/// (<c>.sqlproj</c>) of SSDT. <see cref="MSBuild"/> finds the <c>MSBuild.exe</c> of the latest Visual Studio or
/// Build Tools installation with <see href="https://github.com/microsoft/vswhere">vswhere</see>, then runs it with
/// the same options as <see cref="Dotnet.MSBuild"/>:
/// </para>
/// <code>
/// await VisualStudio.MSBuild(o => o with
/// {
///     Project = root / "Database" / "Database.sqlproj",
///     Targets = ["Build"],
/// }.WithProperty("Configuration", "Release"));
/// </code>
/// <para>
/// Windows only: the machine needs Visual Studio or the Visual Studio Build Tools, with the workloads that the
/// project requires, such as SSDT for a <c>.sqlproj</c>.
/// </para>
/// </remarks>
public static class VisualStudio
{
    /// <summary>
    /// The path of <c>vswhere.exe</c>, which the Visual Studio Installer always installs at this location.
    /// </summary>
    private static PathInfo VswherePath => (PathInfo)Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        / "Microsoft Visual Studio" / "Installer" / "vswhere.exe";

    /// <summary>
    /// Runs <c>MSBuild.exe</c> from the latest Visual Studio or Build Tools installation, with the output forwarded
    /// to the console.
    /// </summary>
    /// <param name="configure">
    /// Customizes the options, starting from <see cref="Dotnet.MSBuildOptions.Default"/>. When omitted, the options
    /// are used as they are.
    /// </param>
    /// <param name="workingDirectory">
    /// The directory to run in, or <see langword="null"/> for the current directory.
    /// </param>
    /// <param name="cancellationToken">Kills the MSBuild process and its child processes when canceled.</param>
    /// <returns>
    /// The result of MSBuild, or a <see cref="Shell.ShellExecuteNotStarted"/> when no <c>MSBuild.exe</c> was found,
    /// including on an operating system other than Windows.
    /// </returns>
    public static async Task<Shell.ShellExecuteResult> MSBuild(
        Func<Dotnet.MSBuildOptions, Dotnet.MSBuildOptions>? configure = null,
        PathInfo? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var msbuild = await FindMSBuild(cancellationToken);
        if (msbuild is null)
            return new Shell.ShellExecuteNotStarted("MSBuild.exe", MSBuildNotFoundReason);

        var options = configure is null ? Dotnet.MSBuildOptions.Default : configure(Dotnet.MSBuildOptions.Default);
        return await Shell.Execute(msbuild, options.ToArguments(), workingDirectory, cancellationToken, forwardOutput: true);
    }

    /// <summary>
    /// Finds the <c>MSBuild.exe</c> of the latest Visual Studio or Build Tools installation, prereleases excluded.
    /// </summary>
    /// <param name="cancellationToken">Kills vswhere when canceled.</param>
    /// <returns>
    /// The path of <c>MSBuild.exe</c>, or <see langword="null"/> when Visual Studio is not installed or the operating
    /// system is not Windows.
    /// </returns>
    public static Task<PathInfo?> FindMSBuild(CancellationToken cancellationToken = default)
        => OperatingSystem.IsWindows()
            ? FindMSBuildAsync(VswherePath, cancellationToken)
            : Task.FromResult<PathInfo?>(null);

    internal const string MSBuildNotFoundReason =
        "No MSBuild.exe found. Install Visual Studio or the Visual Studio Build Tools (Windows only), "
        + "with the workloads the project needs.";

    /// <summary>
    /// The arguments of vswhere that print the path of <c>MSBuild.exe</c> in the latest installation, Build Tools
    /// included.
    /// </summary>
    internal static IReadOnlyList<string> VswhereArguments { get; } =
        ["-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-find", @"MSBuild\**\Bin\MSBuild.exe"];

    internal static async Task<PathInfo?> FindMSBuildAsync(PathInfo vswhere, CancellationToken cancellationToken)
    {
        if (!vswhere.IsFile)
            return null;

        var result = await Shell.Execute(vswhere, VswhereArguments, cancellationToken: cancellationToken);
        return result is Shell.ShellExecuteSuccess success ? ParseVswhereOutput(success.StandardOutput) : null;
    }

    /// <summary>The first path printed by vswhere, or <see langword="null"/> when it printed none.</summary>
    internal static PathInfo? ParseVswhereOutput(string output)
        => output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() is { } path
            ? new PathInfo(path)
            : null;
}
