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

PowerShellCommand getService = Ps.WindowsServices.GetService();
AnsiConsole.WriteLine(await getService.Invoke(session));


// await Ps.WindowsServices.StartService(["MarmotteWorker"]).Invoke(session);
// await Ps.WindowsServices.RestartService(["MarmotteWorker"]).Invoke(session);

return 0;
