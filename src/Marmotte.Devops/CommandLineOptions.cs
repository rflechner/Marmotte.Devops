using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

namespace Marmotte.Devops;

/// <summary>
/// The options parsed from command-line arguments by <see cref="Args.ParseCommandLineArgs(string[])"/>, with typed
/// getters that accept aliases and fail with a readable message.
/// </summary>
/// <remarks>
/// <para>
/// It is also a read-only dictionary of the raw values, by option name including its <c>--</c> or <c>-</c> prefix,
/// where a flag has the empty string as value.
/// </para>
/// <code>
/// // deploy.cs --host server -p 2222 --timeout 1.5 --budget 19.99 --restore false -v
/// var options = Args.ParseCommandLineArgs(args);
/// var host = options.GetString("--host", "-h");                 // "server"; fails when both are missing
/// var port = options.GetIntOrDefault(["--port", "-p"], 22);     // 2222; 22 when both are missing
/// var target = options.GetStringOrDefault("--target", "Build"); // "Build"
/// var timeout = options.GetFloat("--timeout");                  // 1.5f
/// var budget = options.GetDecimal("--budget");                  // 19.99m, exactly
/// var restore = options.GetBoolOrDefault("--restore", true);    // false; true when --restore is missing
/// var verbose = options.GetBool("--verbose", "-v");             // true; false when both are missing
/// </code>
/// <para>
/// Every getter takes the names of the option: its main name, then its aliases, such as <c>"--port", "-p"</c>.
/// The first of them given on the command line is used. Each type has two getters:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <c>Get&lt;Type&gt;</c>, such as <see cref="GetInt(string[])"/>, takes the names as arguments and fails when the
/// option is missing: <c>GetInt("--port", "-p")</c>.
/// </description></item>
/// <item><description>
/// <c>Get&lt;Type&gt;OrDefault</c>, such as <see cref="GetIntOrDefault(string, int)"/>, takes a single name or a
/// collection of names, then the value to return when the option is missing: <c>GetIntOrDefault("--port", 22)</c>
/// or <c>GetIntOrDefault(["--port", "-p"], 22)</c>.
/// </description></item>
/// </list>
/// <para>
/// <see cref="GetBool(string[])"/> is the exception to the required options: a missing switch is
/// <see langword="false"/>, like <c>GetBoolOrDefault(names, false)</c>. Numbers are parsed with the invariant
/// culture, so the decimal separator is always <c>.</c>, whatever the language of the machine.
/// </para>
/// <para>
/// The getters throw a <see cref="CommandLineArgsException"/> when a required option is missing or when a value
/// has the wrong format, such as <c>-p should be an integer but value is "abc".</c>, which names the option as it was
/// given. A value that has the wrong format fails even when a default value is given.
/// </para>
/// </remarks>
public sealed class CommandLineOptions : IReadOnlyDictionary<string, string>
{
    private readonly IReadOnlyDictionary<string, string> _values;

    internal CommandLineOptions(IReadOnlyDictionary<string, string> values) => _values = values;

    /// <summary>Gets the value of a required option.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>"--target", "-t"</c>.
    /// </param>
    /// <returns>The value of the first name given; the empty string for a flag.</returns>
    /// <exception cref="CommandLineArgsException">None of the names is given.</exception>
    public string GetString(params string[] names)
        => Get(names, (_, value) => value);

    /// <summary>Gets the value of an optional option.</summary>
    /// <param name="name">The option name, including its prefix, such as <c>--target</c>.</param>
    /// <param name="defaultValue">The value to return when the option is missing.</param>
    /// <returns>The value of the option, the empty string for a flag, or <paramref name="defaultValue"/>.</returns>
    [return: NotNullIfNotNull(nameof(defaultValue))]
    public string? GetStringOrDefault(string name, string? defaultValue)
        => GetStringOrDefault([name], defaultValue);

    /// <summary>Gets the value of an optional option.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>["--target", "-t"]</c>.
    /// </param>
    /// <param name="defaultValue">The value to return when none of the names is given.</param>
    /// <returns>The value of the first name given, the empty string for a flag, or <paramref name="defaultValue"/>.</returns>
    [return: NotNullIfNotNull(nameof(defaultValue))]
    public string? GetStringOrDefault(IReadOnlyList<string> names, string? defaultValue)
        => TryFind(names, out _, out var value) ? value : defaultValue;

    /// <summary>Gets the value of a required option as an integer.</summary>
    /// <param name="names">The option name and its aliases, including their prefix, such as <c>"--port", "-p"</c>.</param>
    /// <returns>The value, parsed with the invariant culture: digits with an optional leading sign.</returns>
    /// <exception cref="CommandLineArgsException">
    /// None of the names is given, the option has no value, or its value is not an integer.
    /// </exception>
    public int GetInt(params string[] names)
        => Get(names, ParseInt);

    /// <summary>Gets the value of an optional option as an integer.</summary>
    /// <param name="name">The option name, including its prefix, such as <c>--port</c>.</param>
    /// <param name="defaultValue">The value to return when the option is missing.</param>
    /// <returns>The value, parsed as by <see cref="GetInt(string[])"/>, or <paramref name="defaultValue"/>.</returns>
    /// <exception cref="CommandLineArgsException">The option has no value, or its value is not an integer.</exception>
    public int GetIntOrDefault(string name, int defaultValue)
        => GetIntOrDefault([name], defaultValue);

    /// <summary>Gets the value of an optional option as an integer.</summary>
    /// <param name="names">The option name and its aliases, including their prefix, such as <c>["--port", "-p"]</c>.</param>
    /// <param name="defaultValue">The value to return when none of the names is given.</param>
    /// <returns>The value, parsed as by <see cref="GetInt(string[])"/>, or <paramref name="defaultValue"/>.</returns>
    /// <exception cref="CommandLineArgsException">The option has no value, or its value is not an integer.</exception>
    public int GetIntOrDefault(IReadOnlyList<string> names, int defaultValue)
        => Get(names, defaultValue, ParseInt);

    /// <summary>Gets a switch: <see langword="true"/> when the option is given as a flag or with a true value.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>"--verbose", "-v"</c>.
    /// </param>
    /// <returns>
    /// <see langword="false"/> when none of the names is given, <see langword="true"/> for a flag such as
    /// <c>--verbose</c>, otherwise the value: <c>true</c> or <c>false</c>, ignoring case.
    /// </returns>
    /// <exception cref="CommandLineArgsException">The value is neither <c>true</c> nor <c>false</c>.</exception>
    /// <remarks>
    /// Unlike the other getters without a default value, a missing option is not an error: it is an unset switch.
    /// A flag takes the next argument as its value when it is not an option name, so put flags after the positional
    /// arguments, or write <c>--verbose=true</c>.
    /// </remarks>
    public bool GetBool(params string[] names)
        => GetBoolOrDefault(names, defaultValue: false);

    /// <summary>Gets a switch, with a value to use when the option is missing.</summary>
    /// <param name="name">The option name, including its prefix, such as <c>--restore</c>.</param>
    /// <param name="defaultValue">
    /// The value to return when the option is missing, such as <see langword="true"/> for an option turned off with
    /// <c>--restore false</c>.
    /// </param>
    /// <returns>
    /// <paramref name="defaultValue"/> when the option is missing, otherwise the value as by
    /// <see cref="GetBool(string[])"/>.
    /// </returns>
    /// <exception cref="CommandLineArgsException">The value is neither <c>true</c> nor <c>false</c>.</exception>
    public bool GetBoolOrDefault(string name, bool defaultValue)
        => GetBoolOrDefault([name], defaultValue);

    /// <summary>Gets a switch, with a value to use when the option is missing.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>["--restore", "-r"]</c>.
    /// </param>
    /// <param name="defaultValue">The value to return when none of the names is given.</param>
    /// <returns>
    /// <paramref name="defaultValue"/> when none of the names is given, otherwise the value as by
    /// <see cref="GetBool(string[])"/>.
    /// </returns>
    /// <exception cref="CommandLineArgsException">The value is neither <c>true</c> nor <c>false</c>.</exception>
    public bool GetBoolOrDefault(IReadOnlyList<string> names, bool defaultValue)
        => Get(names, defaultValue, ParseBool);

    /// <summary>Gets the value of a required option as a single-precision number.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>"--ratio", "-r"</c>.
    /// </param>
    /// <returns>
    /// The value, parsed with the invariant culture: an optional sign, digits with an optional <c>.</c> decimal
    /// separator, and an optional exponent, such as <c>-1.5</c> or <c>2e3</c>.
    /// </returns>
    /// <exception cref="CommandLineArgsException">
    /// None of the names is given, the option has no value, or its value is not a finite number.
    /// </exception>
    public float GetFloat(params string[] names)
        => Get(names, ParseNumber<float>);

    /// <summary>Gets the value of an optional option as a single-precision number.</summary>
    /// <param name="name">The option name, including its prefix, such as <c>--ratio</c>.</param>
    /// <param name="defaultValue">The value to return when the option is missing.</param>
    /// <returns>The value, parsed as by <see cref="GetFloat(string[])"/>, or <paramref name="defaultValue"/>.</returns>
    /// <exception cref="CommandLineArgsException">
    /// The option has no value, or its value is not a finite number.
    /// </exception>
    public float GetFloatOrDefault(string name, float defaultValue)
        => GetFloatOrDefault([name], defaultValue);

    /// <summary>Gets the value of an optional option as a single-precision number.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>["--ratio", "-r"]</c>.
    /// </param>
    /// <param name="defaultValue">The value to return when none of the names is given.</param>
    /// <returns>The value, parsed as by <see cref="GetFloat(string[])"/>, or <paramref name="defaultValue"/>.</returns>
    /// <exception cref="CommandLineArgsException">
    /// The option has no value, or its value is not a finite number.
    /// </exception>
    public float GetFloatOrDefault(IReadOnlyList<string> names, float defaultValue)
        => Get(names, defaultValue, ParseNumber<float>);

    /// <summary>Gets the value of a required option as a decimal number, without rounding errors.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>"--price", "-p"</c>.
    /// </param>
    /// <returns>
    /// The value, parsed with the invariant culture: an optional sign, digits with an optional <c>.</c> decimal
    /// separator, and an optional exponent, such as <c>-1.5</c> or <c>2e3</c>.
    /// </returns>
    /// <exception cref="CommandLineArgsException">
    /// None of the names is given, the option has no value, or its value is not a number in the range of
    /// <see cref="decimal"/>.
    /// </exception>
    public decimal GetDecimal(params string[] names)
        => Get(names, ParseNumber<decimal>);

    /// <summary>Gets the value of an optional option as a decimal number, without rounding errors.</summary>
    /// <param name="name">The option name, including its prefix, such as <c>--price</c>.</param>
    /// <param name="defaultValue">The value to return when the option is missing.</param>
    /// <returns>The value, parsed as by <see cref="GetDecimal(string[])"/>, or <paramref name="defaultValue"/>.</returns>
    /// <exception cref="CommandLineArgsException">
    /// The option has no value, or its value is not a number in the range of <see cref="decimal"/>.
    /// </exception>
    public decimal GetDecimalOrDefault(string name, decimal defaultValue)
        => GetDecimalOrDefault([name], defaultValue);

    /// <summary>Gets the value of an optional option as a decimal number, without rounding errors.</summary>
    /// <param name="names">
    /// The option name and its aliases, including their prefix, such as <c>["--price", "-p"]</c>.
    /// </param>
    /// <param name="defaultValue">The value to return when none of the names is given.</param>
    /// <returns>The value, parsed as by <see cref="GetDecimal(string[])"/>, or <paramref name="defaultValue"/>.</returns>
    /// <exception cref="CommandLineArgsException">
    /// The option has no value, or its value is not a number in the range of <see cref="decimal"/>.
    /// </exception>
    public decimal GetDecimalOrDefault(IReadOnlyList<string> names, decimal defaultValue)
        => Get(names, defaultValue, ParseNumber<decimal>);

    /// <inheritdoc/>
    public string this[string key] => _values[key];

    /// <inheritdoc/>
    public IEnumerable<string> Keys => _values.Keys;

    /// <inheritdoc/>
    public IEnumerable<string> Values => _values.Values;

    /// <inheritdoc/>
    public int Count => _values.Count;

    /// <inheritdoc/>
    public bool ContainsKey(string key) => _values.ContainsKey(key);

    /// <inheritdoc/>
    public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value) => _values.TryGetValue(key, out value);

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Parses the value of the first name given, or fails when none is given.</summary>
    private T Get<T>(IReadOnlyList<string> names, Func<string, string, T> parse)
        => TryFind(names, out var name, out var value) ? parse(name, value) : throw Missing(names);

    /// <summary>Parses the value of the first name given, or returns the default value when none is given.</summary>
    private T Get<T>(IReadOnlyList<string> names, T defaultValue, Func<string, string, T> parse)
        => TryFind(names, out var name, out var value) ? parse(name, value) : defaultValue;

    /// <summary>Finds the first of <paramref name="names"/> given on the command line.</summary>
    private bool TryFind(IReadOnlyList<string> names, out string name, [MaybeNullWhen(false)] out string value)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0)
            throw new ArgumentException("At least one option name is required.", nameof(names));

        // Checked before searching, so a bad name fails whatever is given on the command line.
        if (names.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Option names cannot be empty.", nameof(names));

        foreach (var candidate in names)
        {
            if (_values.TryGetValue(candidate, out value))
            {
                name = candidate;
                return true;
            }
        }

        name = names[0];
        value = null;
        return false;
    }

    private static int ParseInt(string name, string value)
    {
        if (value.Length == 0)
            throw new CommandLineArgsException($"{name} should be an integer but no value was given.");

        return int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new CommandLineArgsException($"{name} should be an integer but value is \"{value}\".");
    }

    /// <summary>A flag is <see langword="true"/>; otherwise the value must be <c>true</c> or <c>false</c>.</summary>
    private static bool ParseBool(string name, string value)
    {
        if (value.Length == 0)
            return true;

        return bool.TryParse(value, out var result) && value.Trim().Length == value.Length
            ? result
            : throw new CommandLineArgsException($"{name} should be true or false but value is \"{value}\".");
    }

    /// <summary>
    /// Parses a <see cref="float"/> or a <see cref="decimal"/>. Infinity and NaN are rejected, including a float
    /// too large to be represented, which <see cref="float.TryParse(string, NumberStyles, IFormatProvider, out float)"/>
    /// turns into infinity.
    /// </summary>
    private static T ParseNumber<T>(string name, string value)
        where T : INumber<T>
    {
        const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

        if (value.Length == 0)
            throw new CommandLineArgsException($"{name} should be a number but no value was given.");

        return T.TryParse(value, styles, CultureInfo.InvariantCulture, out var result) && T.IsFinite(result)
            ? result
            : throw new CommandLineArgsException($"{name} should be a number but value is \"{value}\".");
    }

    /// <summary>The error for a required option: <c>--port (or -p) is required but was not given.</c></summary>
    private static CommandLineArgsException Missing(IReadOnlyList<string> names)
    {
        var aliases = names.Count > 1 ? $" (or {string.Join(", ", names.Skip(1))})" : "";
        return new($"{names[0]}{aliases} is required but was not given.");
    }
}

/// <summary>
/// A command-line option is missing or has an invalid value. The message is meant to be shown to the user as is.
/// </summary>
public sealed class CommandLineArgsException(string message) : Exception(message);
