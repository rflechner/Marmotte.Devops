#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:project ../../src/Marmotte.Deploy.Windows/Marmotte.Deploy.Windows.csproj
#:include devops/Ps.WindowsServices.g.cs
#:property PublishAot=false

/*
 * Run this build with:
 * dotnet run --file deploy.cs
 * from samples/PowershellDeployment
 */

using Marmotte.Deploy.Windows;
using Marmotte.Devops;
using Marmotte.Devops.Deploy;
using Spectre.Console;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This proof of concept requires Windows.");
    return 1;
}

var sampleDir = Runtime.GetScriptDirectory();
PathInfo solutionDir = Path.GetFullPath(sampleDir / ".." / "..");
var appDir = solutionDir / "artifacts" / "marmotte-worker";

using var session = RemoteSession.Local();

var workers = await session.Run(
    from service in Ps.WindowsServices.GetService()
    where service.Name == "MarmotteWorker"
    select service);

foreach (var worker in workers)
{
    AnsiConsole.WriteLine($"{worker.Name} is {worker.Status}");
}

if (workers.Count == 0)
{
    AnsiConsole.MarkupLine("MarmotteWorker is not installed.");
    AnsiConsole.MarkupLine("Installing ...");
    var createServiceResult = await Ps.WindowsServices.NewService("MarmotteWorker", binaryPathName: appDir / "MarmotteWorker.exe", displayName: "Marmotte Worker sample", startupType: Ps.WindowsServices.NewServiceStartupType.AutomaticDelayedStart).Invoke(session);
    AnsiConsole.WriteLine(createServiceResult);
    AnsiConsole.MarkupLine("Installed.");
}





// await Ps.WindowsServices.StartService(["MarmotteWorker"]).Invoke(session);
// await Ps.WindowsServices.RestartService(["MarmotteWorker"]).Invoke(session);

return 0;
