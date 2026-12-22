namespace Marmotte.Devops;

/// <summary>
/// Reads <c>--name value</c> and <c>--name=value</c> options, short options such as <c>-p 2222</c>, and
/// <c>--flag</c> switches from command-line arguments.
/// </summary>
/// <remarks>
/// <para>
/// An argument is an option name when it starts with <c>--</c>, or with a single <c>-</c> followed by a letter, such
/// as <c>-p</c> or <c>-v</c>. The next argument is its value, unless it is also an option name or there is none: the
/// option is then a flag, and its value is the empty string. <c>-5</c>, <c>-0.25</c> and <c>-</c> are not option
/// names, so they can be values.
/// </para>
/// <para>
/// An option can also carry its value after an <c>=</c>, in the same argument: <c>--version=1.2.3</c>. The name
/// ends at the first <c>=</c>, so the value can contain more of them (<c>--property=Version=1.2.3</c>) or be
/// empty (<c>--suffix=</c>), and it can start with <c>--</c>. The next argument is then not read as a value.
/// </para>
/// <code>
/// // build.cs --version 1.2.3 --publish -t Pack --retries 3
/// var options = Args.ParseCommandLineArgs(args);
/// var version = options.GetString("--version");                         // "1.2.3"
/// var publish = options.GetBool("--publish");                           // true
/// var target = options.GetStringOrDefault(["--target", "-t"], "Build"); // "Pack"
/// var retries = options.GetInt("--retries", "-r");                      // 3
/// </code>
/// <para>
/// See <see cref="CommandLineOptions"/> for the typed getters, the aliases and the errors.
/// </para>
/// <para>
/// Option names keep their prefix and are compared case-sensitively, so <c>-p</c> and
/// <c>-P</c> are different options. A short option is a single name: <c>-abc</c> is the option <c>-abc</c>, not
/// <c>-a -b -c</c>. When an option is given several times, the last value wins. Arguments that are neither an option
/// name nor its value, such as the positional <c>user@host</c> of <c>deploy-ssh.cs user@host --port 2222</c>, are
/// ignored. Use <c>--name=value</c> for a value that looks like an option name, such as <c>--forward=-v</c>.
/// </para>
/// </remarks>
public static class Args
{
    private static readonly Lazy<CommandLineOptions> CurrentCommandLineArgs =
        new(() => ParseCommandLineArgs(Environment.GetCommandLineArgs()));

    /// <summary>
    /// The options of the current process, parsed once from <see cref="Environment.GetCommandLineArgs"/> with
    /// <see cref="ParseCommandLineArgs(string[])"/>.
    /// </summary>
    /// <remarks>
    /// The first command-line argument, the path of the program, is not an option and is ignored.
    /// </remarks>
    public static CommandLineOptions CommandLineArgs => CurrentCommandLineArgs.Value;

    /// <summary>
    /// Parses <c>--name value</c> and <c>--name=value</c> options, short options such as <c>-p 2222</c>, and
    /// <c>--flag</c> switches. See <see cref="Args"/> for the rules.
    /// </summary>
    /// <param name="args">The command-line arguments, such as the <c>args</c> of a file-based app.</param>
    /// <returns>
    /// The value of each option, by option name including its <c>--</c> or <c>-</c> prefix; the empty string for a
    /// flag.
    /// </returns>
    public static CommandLineOptions ParseCommandLineArgs(string[] args)
        => ParseCommandLineArgs(args, allowSlashOptions: false);

    /// <summary>
    /// Parses command-line arguments and optionally recognizes Windows-style options such as <c>/uninstall</c>.
    /// </summary>
    /// <param name="args">The command-line arguments passed to the script.</param>
    /// <param name="allowSlashOptions">
    /// When enabled, a slash followed by a letter introduces an option. To pass an absolute path
    /// such as <c>/tmp</c> as a value in this mode, use <c>--output=/tmp</c>.
    /// </param>
    /// <returns>Options keyed by their original names, including the prefix.</returns>
    public static CommandLineOptions ParseCommandLineArgs(string[] args, bool allowSlashOptions)
    {
        ArgumentNullException.ThrowIfNull(args);

        var commandLineArgs = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 0; i < args.Length; i++)
        {
            // Positional arguments are skipped. Values never reach this check: they are consumed with their name.
            if (!IsOptionName(args[i], allowSlashOptions))
                continue;

            // --name=value or -n=value: the value is everything after the first '=', and the next argument is not consumed.
            var separator = args[i].IndexOf('=');
            if (separator >= 0)
            {
                commandLineArgs[args[i][..separator]] = args[i][(separator + 1)..];
                continue;
            }

            var hasValue = i + 1 < args.Length && !IsOptionName(args[i + 1], allowSlashOptions);
            commandLineArgs[args[i]] = hasValue ? args[++i] : string.Empty;
        }

        return new CommandLineOptions(commandLineArgs);
    }

    /// <summary>
    /// A single dash or an enabled slash prefix must precede a letter so negative numbers remain values.
    /// </summary>
    private static bool IsOptionName(string argument, bool allowSlashOptions)
        => argument.StartsWith("--", StringComparison.Ordinal)
           || (argument.Length > 1 && (argument[0] == '-' || (allowSlashOptions && argument[0] == '/'))
               && char.IsLetter(argument[1]));
}
