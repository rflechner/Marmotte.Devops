using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Marmotte.VisualStudio;

// Run inside Visual Studio's pseudo-console so dotnet inherits its input, colors and window size.
if (args.Length != 1) return 1;
Console.OutputEncoding = new UTF8Encoding(false);
var command = BuildCommand.Decode(args[0]);
int code = 1;
try
{
    var info = command.Prepare();
    File.WriteAllText(command.StatusFile, "running");
    Console.WriteLine($"> dotnet {info.Arguments}");
    Console.CancelKeyPress += (_, e) => e.Cancel = true;
    using var process = Process.Start(info);
    process.WaitForExit();
    code = process.ExitCode;
}
catch (Exception ex) { Console.Error.WriteLine(ex.Message); }

File.WriteAllText(command.StatusFile, code.ToString(CultureInfo.InvariantCulture));
Console.WriteLine($"\nExit code {code}. Press any key to close this terminal.");
if (!Console.IsInputRedirected) Console.ReadKey(intercept: true);
return code;
