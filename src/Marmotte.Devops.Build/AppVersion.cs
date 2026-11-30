using Marmotte.Devops.ContinuousIntegration;
using Marmotte.Devops.VersionControl;
using Spectre.Console;

namespace Marmotte.Devops.Build;

/// <summary>
/// Provides methods for resolving application versions from command-line arguments or GitHub Actions tag references.
/// </summary>
public class AppVersion
{
    /// <summary>
    /// Gets the application version from the specified command-line argument, or from the GitHub Actions tag reference when available.
    /// </summary>
    /// <param name="consoleArgumentName">The name of the command-line argument that contains the application version.</param>
    /// <param name="versionSuffix">Version suffix to append to the version.</param>
    /// <param name="useGitTag">Use the git tag as the application version when available.</param>
    /// <returns>The resolved application version, or <see langword="null" /> when no valid version is available.</returns>
    public static string? GetAppVersion(string consoleArgumentName, string? versionSuffix = null, bool useGitTag = false)
    {
        var version = Args.CommandLineArgs.GetStringOrDefault(consoleArgumentName, string.Empty);
        if (!string.IsNullOrWhiteSpace(version)) return version;

        if (useGitTag)
        {
            version = Git.CurrentRepository.LatestTag?.Name;
            if (version?.StartsWith('v') == true)
                version = version[1..];
        }
        
        if (!string.IsNullOrWhiteSpace(version))
        {
            var versionAlreadyContainSuffix = !version.Contains('-');
            
            if (versionAlreadyContainSuffix)
                AnsiConsole.MarkupLine($"[blue]Version already contains a suffix:[/] {version}");
            
            if (!string.IsNullOrWhiteSpace(versionSuffix) && versionAlreadyContainSuffix)
                version += "-" + versionSuffix;
            return version;
        }
        
        Console.Error.WriteLine("GITHUB_REF_NAME must contain a NuGet version when GITHUB_REF_TYPE is tag.");
        
        return null;
    }
    
    public static string? GetVersionSuffixFromBranchName(Func<string, string>? branchNameTransformer = null)
    {
        var branch = Git.CurrentRepository.Branch;
        AnsiConsole.MarkupLine($"[blue]Current branch:[/] {branch}");
        
        if (string.IsNullOrWhiteSpace(branch))
            return null;
        
        if (branchNameTransformer != null)
            return branchNameTransformer(branch);
        
        if (branch.Equals("develop", StringComparison.OrdinalIgnoreCase))
            return "beta";
        
        if (branch.Equals("main", StringComparison.OrdinalIgnoreCase) || branch.Equals("master", StringComparison.OrdinalIgnoreCase))
            return null;

        if (branch.StartsWith("release/"))
            return "rc";
        
        if (branch.StartsWith("feature/") ||branch.StartsWith("feat/"))
            return "alpha";

        if (branch.StartsWith("bugfix/"))
            return "patch";

        return null;
    }
}