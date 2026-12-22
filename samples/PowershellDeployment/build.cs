#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:property PublishAot=false
#:project ../../src/Marmotte.Devops/Marmotte.Devops.csproj
#:project ../../src/Marmotte.Devops.Build/Marmotte.Devops.Build.csproj

/*
 * Run this build with:
 * dotnet run --file build.cs
 * from samples/PowershellDeployment
 */

using Marmotte.Devops;
using Marmotte.Devops.DotnetCli;
using static Marmotte.Devops.Build.Targets;

Banner.Show();

var sampleDir = Runtime.GetScriptDirectory();
PathInfo solutionDir = Path.GetFullPath(sampleDir / ".." / "..");

Target("Publish", ct => Dotnet.Publish(o => o with
{
    Project = sampleDir / "PowershellDeploymentSample" / "PowershellDeploymentSample.csproj",
    Configuration = "Release",
    Runtime = "win-x64",
    SelfContained = true,
    Output = solutionDir / "artifacts" / "marmotte-worker"
}, workingDirectory: solutionDir, cancellationToken: ct));

return await RunTarget(args, "Publish");
