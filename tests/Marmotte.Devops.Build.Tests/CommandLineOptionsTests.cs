using System.Globalization;
using Xunit;

namespace Marmotte.Devops.Build.Tests;

public class CommandLineOptionsTests
{
    private static CommandLineOptions Parse(params string[] args) => Args.ParseCommandLineArgs(args);

    [Theory]
    [InlineData("2222", 2222)]
    [InlineData("-5", -5)]
    [InlineData("+7", 7)]
    [InlineData("0", 0)]
    public void GetInt_parses_an_integer(string value, int expected)
    {
        Assert.Equal(expected, Parse("--port", value).GetInt("--port"));
    }

    [Fact]
    public void GetInt_reads_the_equals_sign_syntax()
    {
        Assert.Equal(2222, Parse("--port=2222").GetInt("--port"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("1,5")]
    [InlineData("99999999999")]
    [InlineData(" 22")]
    [InlineData("0x16")]
    public void GetInt_with_a_value_that_is_not_an_integer_fails_with_the_value(string value)
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse($"--port={value}").GetInt("--port"));

        Assert.Equal($"--port should be an integer but value is \"{value}\".", exception.Message);
    }

    [Fact]
    public void GetInt_of_a_flag_fails_because_there_is_no_value()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse("--port", "--verbose").GetInt("--port"));

        Assert.Equal("--port should be an integer but no value was given.", exception.Message);
    }

    [Fact]
    public void GetInt_of_a_missing_option_fails()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse("--host", "server").GetInt("--port"));

        Assert.Equal("--port is required but was not given.", exception.Message);
    }

    [Fact]
    public void GetInt_with_a_default_returns_the_default_for_a_missing_option()
    {
        Assert.Equal(22, Parse("--host", "server").GetIntOrDefault("--port", 22));
    }

    [Fact]
    public void GetInt_with_a_default_returns_the_given_value()
    {
        Assert.Equal(2222, Parse("--port", "2222").GetIntOrDefault("--port", 22));
    }

    [Fact]
    public void GetInt_with_a_default_still_fails_for_an_invalid_value()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse("--port", "abc").GetIntOrDefault("--port", 22));

        Assert.Equal("--port should be an integer but value is \"abc\".", exception.Message);
    }

    [Fact]
    public void GetBool_of_a_flag_is_true()
    {
        Assert.True(Parse("--publish", "--target", "Pack").GetBool("--publish"));
    }

    [Fact]
    public void GetBool_of_a_missing_option_is_false()
    {
        Assert.False(Parse("--target", "Pack").GetBool("--publish"));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("TRUE", true)]
    [InlineData("false", false)]
    [InlineData("False", false)]
    public void GetBool_parses_true_or_false_ignoring_case(string value, bool expected)
    {
        Assert.Equal(expected, Parse("--publish", value).GetBool("--publish"));
        Assert.Equal(expected, Parse($"--publish={value}").GetBool("--publish"));
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData(" true")]
    [InlineData("user@host")]
    public void GetBool_with_a_value_that_is_not_true_or_false_fails_with_the_value(string value)
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse($"--publish={value}").GetBool("--publish"));

        Assert.Equal($"--publish should be true or false but value is \"{value}\".", exception.Message);
    }

    [Fact]
    public void GetBool_with_a_default_returns_the_default_for_a_missing_option()
    {
        Assert.True(Parse().GetBoolOrDefault("--restore", true));
        Assert.False(Parse().GetBoolOrDefault("--restore", false));
    }

    [Fact]
    public void GetBool_with_a_default_reads_the_given_value()
    {
        Assert.False(Parse("--restore", "false").GetBoolOrDefault("--restore", true));
        Assert.True(Parse("--restore").GetBoolOrDefault("--restore", false));
    }

    [Fact]
    public void GetBool_with_a_default_still_fails_for_an_invalid_value()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse("--restore", "no").GetBoolOrDefault("--restore", true));

        Assert.Equal("--restore should be true or false but value is \"no\".", exception.Message);
    }

    [Theory]
    [InlineData("1.5", 1.5f)]
    [InlineData("-0.25", -0.25f)]
    [InlineData("+3", 3f)]
    [InlineData("42", 42f)]
    [InlineData("2e3", 2000f)]
    [InlineData(".5", 0.5f)]
    public void GetFloat_parses_a_number(string value, float expected)
    {
        Assert.Equal(expected, Parse($"--ratio={value}").GetFloat("--ratio"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1,5")]
    [InlineData("1.5.2")]
    [InlineData(" 1.5")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e39")]
    public void GetFloat_with_a_value_that_is_not_a_finite_number_fails_with_the_value(string value)
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse($"--ratio={value}").GetFloat("--ratio"));

        Assert.Equal($"--ratio should be a number but value is \"{value}\".", exception.Message);
    }

    [Fact]
    public void GetFloat_of_a_flag_fails_because_there_is_no_value()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse("--ratio").GetFloat("--ratio"));

        Assert.Equal("--ratio should be a number but no value was given.", exception.Message);
    }

    [Fact]
    public void GetFloat_of_a_missing_option_fails()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse().GetFloat("--ratio"));

        Assert.Equal("--ratio is required but was not given.", exception.Message);
    }

    [Fact]
    public void GetFloat_with_a_default_returns_the_default_or_the_value()
    {
        Assert.Equal(0.5f, Parse().GetFloatOrDefault("--ratio", 0.5f));
        Assert.Equal(1.5f, Parse("--ratio", "1.5").GetFloatOrDefault("--ratio", 0.5f));
        Assert.Throws<CommandLineArgsException>(() => Parse("--ratio", "abc").GetFloatOrDefault("--ratio", 0.5f));
    }

    [Fact]
    public void GetFloat_ignores_the_culture_of_the_machine()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            Assert.Equal(1.5f, Parse("--ratio", "1.5").GetFloat("--ratio"));
            Assert.Throws<CommandLineArgsException>(() => Parse("--ratio", "1,5").GetFloat("--ratio"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("19.99")]
    [InlineData("-0.1")]
    [InlineData("+3")]
    [InlineData("0.30000000000000000000000000001")]
    public void GetDecimal_parses_a_number_exactly(string value)
    {
        Assert.Equal(decimal.Parse(value, CultureInfo.InvariantCulture), Parse($"--price={value}").GetDecimal("--price"));
    }

    [Fact]
    public void GetDecimal_has_no_rounding_errors()
    {
        var options = Parse("--a", "0.1", "--b", "0.2");

        Assert.Equal(0.3m, options.GetDecimal("--a") + options.GetDecimal("--b"));
    }

    [Fact]
    public void GetDecimal_reads_an_exponent()
    {
        Assert.Equal(1500m, Parse("--price", "1.5e3").GetDecimal("--price"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1,5")]
    [InlineData("NaN")]
    [InlineData("1e30")]
    [InlineData("99999999999999999999999999999")]
    public void GetDecimal_with_a_value_that_is_not_a_decimal_fails_with_the_value(string value)
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse($"--price={value}").GetDecimal("--price"));

        Assert.Equal($"--price should be a number but value is \"{value}\".", exception.Message);
    }

    [Fact]
    public void GetDecimal_of_a_flag_or_a_missing_option_fails()
    {
        Assert.Equal("--price should be a number but no value was given.",
            Assert.Throws<CommandLineArgsException>(() => Parse("--price").GetDecimal("--price")).Message);
        Assert.Equal("--price is required but was not given.",
            Assert.Throws<CommandLineArgsException>(() => Parse().GetDecimal("--price")).Message);
    }

    [Fact]
    public void GetDecimal_with_a_default_returns_the_default_or_the_value()
    {
        Assert.Equal(9.99m, Parse().GetDecimalOrDefault("--price", 9.99m));
        Assert.Equal(19.99m, Parse("--price", "19.99").GetDecimalOrDefault("--price", 9.99m));
        Assert.Throws<CommandLineArgsException>(() => Parse("--price", "abc").GetDecimalOrDefault("--price", 9.99m));
    }

    [Fact]
    public void GetString_returns_the_value()
    {
        Assert.Equal("Pack", Parse("--target", "Pack").GetString("--target"));
    }

    [Fact]
    public void GetString_of_a_flag_is_empty()
    {
        Assert.Equal("", Parse("--publish").GetString("--publish"));
    }

    [Fact]
    public void GetString_of_a_missing_option_fails()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse().GetString("--target"));

        Assert.Equal("--target is required but was not given.", exception.Message);
    }

    [Fact]
    public void GetString_with_a_default_returns_the_default_for_a_missing_option()
    {
        var options = Parse("--target", "Pack");

        Assert.Equal("Build", options.GetStringOrDefault("--configuration", "Build"));
        Assert.Null(options.GetStringOrDefault("--version", null));
        Assert.Equal("Pack", options.GetStringOrDefault("--target", "Build"));
    }

    [Fact]
    public void Options_can_still_be_read_as_a_dictionary()
    {
        IReadOnlyDictionary<string, string> options = Parse("--target", "Pack", "--publish");

        Assert.Equal(2, options.Count);
        Assert.Equal("Pack", options["--target"]);
        Assert.True(options.ContainsKey("--publish"));
        Assert.Equal("1.2.3", options.GetValueOrDefault("--version", "1.2.3"));
        Assert.Equal(["--target", "--publish"], options.Keys.Order(StringComparer.Ordinal).Reverse());
    }

    [Theory]
    [InlineData("--port")]
    [InlineData("-p")]
    public void Alias_reads_the_same_option(string given)
    {
        var options = Parse(given, "2222");

        Assert.Equal(2222, options.GetInt("--port", "-p"));
        Assert.Equal(2222, options.GetIntOrDefault(["--port", "-p"], 22));
        Assert.Equal("2222", options.GetString("--port", "-p"));
        Assert.Equal("2222", options.GetStringOrDefault(["--port", "-p"], "22"));
        Assert.Equal(2222f, options.GetFloat("--port", "-p"));
        Assert.Equal(2222m, options.GetDecimalOrDefault(["--port", "-p"], 22m));
    }

    [Fact]
    public void Any_number_of_aliases_can_be_given()
    {
        Assert.Equal("Pack", Parse("-T", "Pack").GetString("--target", "-t", "-T"));
    }

    [Fact]
    public void First_name_given_wins_when_several_aliases_are_given()
    {
        var options = Parse("-p", "1", "--port", "2");

        Assert.Equal(2, options.GetInt("--port", "-p"));
        Assert.Equal(1, options.GetInt("-p", "--port"));
    }

    [Fact]
    public void Alias_of_a_switch()
    {
        Assert.True(Parse("-v").GetBool("--verbose", "-v"));
        Assert.False(Parse().GetBool("--verbose", "-v"));
        Assert.False(Parse("-r", "false").GetBoolOrDefault(["--restore", "-r"], true));
        Assert.True(Parse().GetBoolOrDefault(["--restore", "-r"], true));
    }

    [Fact]
    public void Alias_with_a_default_returns_the_default_when_no_name_is_given()
    {
        var options = Parse("--host", "server");

        Assert.Equal(22, options.GetIntOrDefault(["--port", "-p"], 22));
        Assert.Equal("Build", options.GetStringOrDefault(["--target", "-t"], "Build"));
        Assert.Equal(0.5f, options.GetFloatOrDefault(["--ratio", "-r"], 0.5f));
        Assert.Equal(9.99m, options.GetDecimalOrDefault(["--price"], 9.99m));
    }

    [Fact]
    public void Missing_option_with_aliases_names_all_of_them()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse().GetInt("--port", "-p", "-P"));

        Assert.Equal("--port (or -p, -P) is required but was not given.", exception.Message);
    }

    [Fact]
    public void Invalid_value_names_the_option_as_it_was_given()
    {
        var exception = Assert.Throws<CommandLineArgsException>(() => Parse("-p", "abc").GetIntOrDefault(["--port", "-p"], 22));

        Assert.Equal("-p should be an integer but value is \"abc\".", exception.Message);
    }

    [Fact]
    public void At_least_one_name_is_required()
    {
        Assert.Throws<ArgumentException>(() => Parse("--port", "22").GetInt());
        Assert.Throws<ArgumentException>(() => Parse("--port", "22").GetStringOrDefault([], "22"));
    }

    [Fact]
    public void Empty_or_null_names_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Parse("--port", "22").GetInt("--port", ""));
        Assert.Throws<ArgumentException>(() => Parse().GetString("--version", null!));
    }
}
