#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:project ../../src/Marmotte.Deploy.Windows/Marmotte.Deploy.Windows.csproj
#:include devops/Ps.WindowsServices.g.cs
#:property PublishAot=false

using Marmotte.Deploy.Windows;
using Marmotte.Devops.Deploy;
using Spectre.Console;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This proof of concept requires Windows.");
    return 1;
}

using var session = RemoteSession.Local();

var workers = await session.Run(
    from service in Ps.WindowsServices.GetService()
    where service.Name == "MarmotteWorker"
    select service);

if (workers.Count == 0) AnsiConsole.WriteLine("MarmotteWorker is not installed.");
foreach (var worker in workers)
    AnsiConsole.WriteLine($"{worker.Name} is {worker.Status}");

// await Ps.WindowsServices.StartService(["MarmotteWorker"]).Invoke(session);
// await Ps.WindowsServices.RestartService(["MarmotteWorker"]).Invoke(session);

return 0;
