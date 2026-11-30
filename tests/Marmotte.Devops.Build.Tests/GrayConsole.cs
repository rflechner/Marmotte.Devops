using System.Runtime.CompilerServices;
using System.Text;
using Spectre.Console;

namespace Marmotte.Devops.Tests;

/// <summary>
/// Writes everything the code under test prints to the console in gray, so it stands apart from the results
/// reported by the test runner.
/// </summary>
/// <remarks>
/// Spectre.Console is set to write plain text, otherwise its own colors would replace the gray.
/// Nothing changes when the <c>NO_COLOR</c> environment variable is set.
/// </remarks>
internal static class GrayConsole
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        // https://no-color.org: leave the console untouched when colors are turned off.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")))
            return;

        Console.SetOut(new GrayWriter(Console.Out));
        Console.SetError(new GrayWriter(Console.Error));

        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(Console.Out),
        });
    }

    /// <summary>Surrounds every write with the ANSI escape codes for gray text and reset.</summary>
    private sealed class GrayWriter(TextWriter inner) : TextWriter
    {
        private const string Gray = "\e[90m";
        private const string Reset = "\e[0m";

        public override Encoding Encoding => inner.Encoding;

        public override void Write(char value) => Write(value.ToString());

        public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

        public override void Write(string? value)
        {
            if (!string.IsNullOrEmpty(value))
                inner.Write(Gray + value + Reset);
        }

        public override void Flush() => inner.Flush();
    }
}
