#!/usr/bin/env dotnet
#:property TargetFramework=net11.0
#:property AssemblyName=WinRmPlanTests
#:property PublishAot=false
#:project ../src/Marmotte.Deploy.Windows/Marmotte.Deploy.Windows.csproj
#:project ../src/Marmotte.Deploy.Unix/Marmotte.Deploy.Unix.csproj

using Marmotte.Deploy.Unix;
using Marmotte.Deploy.Windows;
using Marmotte.Devops.Deploy;

var package = new ServicePackage("Worker", @"C:\Apps\Worker", "Worker.exe", "missing.zip");
var plan = Deploy.ShowPlan(() =>
    from _ in Remote.Step<int>("probe", 0, _ => throw new Exception("Unexpected connection"))
    from name in WindowsService.Install(package, () => throw new Exception("Credential read"),
        () => throw new Exception("Settings read"))
    select name);
Check(plan.StartsWith("1. probe") && plan.Contains("SHA-256") && plan.Contains("If missing"));

var calls = new List<int>();
Remote<int> Step(int number, bool failUndo = false) =>
    Remote.Step($"run {number}", 0, _ => { calls.Add(number); return number; },
        (_, value) =>
        {
            calls.Add(-value);
            if (failUndo) throw new IOException("undo");
        });

// The synthetic steps ignore the session. No network or credentials are involved.
T Run<T>(Remote<T> program) => Deploy.Run(() => new SshSession(new(null, "unused.invalid")), () => program);
var program = from x in Step(1) from y in Step(x + 1) select x + y;
Check(calls.Count == 0);
Check(Run(program) == 3 && calls.SequenceEqual([1, 2]));

calls.Clear();
try
{
    Run(from x in Step(1)
        from y in Step(2, failUndo: true)
        from z in Remote.Step<int>("fail", 0, _ => throw new InvalidOperationException("apply"))
        select z);
    throw new Exception("Expected deployment failure");
}
catch (AggregateException error)
{
    Check(error.InnerExceptions is [InvalidOperationException, IOException]);
    Check(calls.SequenceEqual([1, 2, -2, -1]));
}

Check(Run(Remote.Return(42)) == 42);
Console.WriteLine("Offline deployment checks passed.");

static void Check(bool condition)
{
    if (!condition) throw new Exception("Deployment assertion failed.");
}
