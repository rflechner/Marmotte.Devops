using Xunit;

namespace Marmotte.Devops.Build.Tests;

public class ArgsTests
{
    [Fact]
    public void Option_takes_the_next_argument_as_value()
    {
        var options = Args.ParseCommandLineArgs(["--version", "1.2.3", "--target", "Pack"]);

        Assert.Equal(new Dictionary<string, string> { ["--version"] = "1.2.3", ["--target"] = "Pack" }, options.ToDictionary());
    }

    [Fact]
    public void Option_followed_by_another_option_is_a_flag()
    {
        var options = Args.ParseCommandLineArgs(["--publish", "--target", "Pack"]);

        Assert.Equal("", options["--publish"]);
        Assert.Equal("Pack", options["--target"]);
    }

    [Fact]
    public void Last_option_without_value_is_a_flag()
    {
        var options = Args.ParseCommandLineArgs(["--target", "Pack", "--publish"]);

        Assert.Equal("", options["--publish"]);
    }

    [Fact]
    public void Positional_arguments_are_ignored()
    {
        var options = Args.ParseCommandLineArgs(["/path/to/deploy-ssh.dll", "user@host", "--port", "2222", "extra"]);

        Assert.Equal(new Dictionary<string, string> { ["--port"] = "2222" }, options.ToDictionary());
    }

    [Fact]
    public void Slash_paths_remain_values_by_default()
    {
        var options = Args.ParseCommandLineArgs(["--output", "/tmp", "/uninstall"]);

        Assert.Equal("/tmp", options.GetString("--output"));
        Assert.False(options.GetBool("/uninstall"));
    }

    [Theory]
    [InlineData("--uninstall")]
    [InlineData("-u")]
    [InlineData("/uninstall")]
    public void Slash_options_can_be_enabled_alongside_long_and_short_aliases(string flag)
    {
        var options = Args.ParseCommandLineArgs(["--verbose", flag], allowSlashOptions: true);

        Assert.True(options.GetBool("--verbose"));
        Assert.True(options.GetBool("--uninstall", "-u", "/uninstall"));
        Assert.True(options.ContainsKey(flag));
    }

    [Fact]
    public void Slash_options_follow_the_same_value_rules_as_short_options()
    {
        var options = Args.ParseCommandLineArgs(["/output=/tmp", "/offset", "-5", "/verbose=false"], allowSlashOptions: true);

        Assert.Equal("/tmp", options.GetString("/output"));
        Assert.Equal(-5, options.GetInt("/offset"));
        Assert.False(options.GetBool("/verbose"));
    }

    [Fact]
    public void Negative_numbers_and_a_lone_dash_are_values()
    {
        var options = Args.ParseCommandLineArgs(["--offset", "-5", "--ratio", "-0.25", "--start", "-.5", "--input", "-"]);

        Assert.Equal(new Dictionary<string, string>
        {
            ["--offset"] = "-5",
            ["--ratio"] = "-0.25",
            ["--start"] = "-.5",
            ["--input"] = "-",
        }, options.ToDictionary());
    }

    [Fact]
    public void Short_option_takes_the_next_argument_as_value()
    {
        var options = Args.ParseCommandLineArgs(["-p", "2222", "-i", "~/.ssh/id_ed25519"]);

        Assert.Equal(new Dictionary<string, string> { ["-p"] = "2222", ["-i"] = "~/.ssh/id_ed25519" }, options.ToDictionary());
    }

    [Fact]
    public void Short_option_can_be_a_flag()
    {
        var options = Args.ParseCommandLineArgs(["-v", "--target", "Pack", "-q"]);

        Assert.Equal("", options["-v"]);
        Assert.Equal("Pack", options["--target"]);
        Assert.Equal("", options["-q"]);
    }

    [Fact]
    public void Option_followed_by_a_short_option_is_a_flag()
    {
        var options = Args.ParseCommandLineArgs(["--publish", "-v"]);

        Assert.Equal("", options["--publish"]);
        Assert.Equal("", options["-v"]);
    }

    [Fact]
    public void Short_option_takes_a_negative_number_as_value()
    {
        var options = Args.ParseCommandLineArgs(["-n", "-5"]);

        Assert.Equal("-5", options["-n"]);
    }

    [Fact]
    public void Short_option_accepts_the_equals_sign_syntax()
    {
        var options = Args.ParseCommandLineArgs(["-p=2222", "user@host"]);

        Assert.Equal(new Dictionary<string, string> { ["-p"] = "2222" }, options.ToDictionary());
    }

    [Fact]
    public void Short_options_are_not_combined_and_are_case_sensitive()
    {
        var options = Args.ParseCommandLineArgs(["-abc", "-P", "22"]);

        Assert.Equal(new Dictionary<string, string> { ["-abc"] = "", ["-P"] = "22" }, options.ToDictionary());
    }

    [Fact]
    public void Value_that_looks_like_an_option_needs_the_equals_sign()
    {
        var options = Args.ParseCommandLineArgs(["--forward=-v"]);

        Assert.Equal("-v", options["--forward"]);
    }

    [Fact]
    public void Value_keeps_spaces()
    {
        var options = Args.ParseCommandLineArgs(["--message", "Release 1.2.3"]);

        Assert.Equal("Release 1.2.3", options["--message"]);
    }

    [Fact]
    public void Last_value_of_a_repeated_option_wins()
    {
        var options = Args.ParseCommandLineArgs(["--target", "Build", "--target", "Pack"]);

        Assert.Equal("Pack", options["--target"]);
    }

    [Fact]
    public void Option_names_are_case_sensitive()
    {
        var options = Args.ParseCommandLineArgs(["--Target", "Pack"]);

        Assert.False(options.ContainsKey("--target"));
        Assert.Equal("Pack", options["--Target"]);
    }

    [Fact]
    public void Equals_sign_separates_name_and_value()
    {
        var options = Args.ParseCommandLineArgs(["--version=1.2.3", "--target", "Pack"]);

        Assert.Equal(new Dictionary<string, string> { ["--version"] = "1.2.3", ["--target"] = "Pack" }, options.ToDictionary());
    }

    [Fact]
    public void Value_after_equals_sign_does_not_consume_the_next_argument()
    {
        var options = Args.ParseCommandLineArgs(["--target=Pack", "user@host"]);

        Assert.Equal(new Dictionary<string, string> { ["--target"] = "Pack" }, options.ToDictionary());
    }

    [Fact]
    public void Name_ends_at_the_first_equals_sign()
    {
        var options = Args.ParseCommandLineArgs(["--property=Version=1.2.3"]);

        Assert.Equal("Version=1.2.3", options["--property"]);
    }

    [Fact]
    public void Value_after_equals_sign_can_be_empty_or_start_with_two_dashes()
    {
        var options = Args.ParseCommandLineArgs(["--suffix=", "--forward=--verbose"]);

        Assert.Equal("", options["--suffix"]);
        Assert.Equal("--verbose", options["--forward"]);
    }

    [Fact]
    public void Option_followed_by_an_option_with_equals_sign_is_a_flag()
    {
        var options = Args.ParseCommandLineArgs(["--publish", "--target=Pack"]);

        Assert.Equal("", options["--publish"]);
        Assert.Equal("Pack", options["--target"]);
    }

    [Fact]
    public void Both_syntaxes_set_the_same_option()
    {
        var options = Args.ParseCommandLineArgs(["--target", "Build", "--target=Pack"]);

        Assert.Equal("Pack", options["--target"]);
    }

    [Fact]
    public void Equals_sign_in_a_separate_value_is_kept()
    {
        var options = Args.ParseCommandLineArgs(["--property", "Version=1.2.3"]);

        Assert.Equal("Version=1.2.3", options["--property"]);
    }

    [Fact]
    public void No_arguments_give_no_options()
    {
        Assert.Empty(Args.ParseCommandLineArgs([]));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => Args.ParseCommandLineArgs(null!));
    }

    [Fact]
    public void Current_process_arguments_skip_the_program_path()
    {
        var program = Environment.GetCommandLineArgs()[0];

        Assert.False(Args.CommandLineArgs.ContainsKey(program));
    }
}
