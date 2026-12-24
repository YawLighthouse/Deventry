using Deventry.Core.Processes;

namespace Deventry.Core.Tests.Processes;

/// <summary>An agent's extra arguments, written as one line in Settings (DESIGN.md §14), as the program gets them.</summary>
public sealed class CommandLineArgumentsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_is_no_arguments(string? line)
    {
        Assert.Empty(CommandLineArguments.Split(line));
    }

    [Fact]
    public void Spaces_tabs_and_new_lines_separate_them()
    {
        Assert.Equal(["--verbose", "--add-dir", "../shared", "-c", "x=1"], CommandLineArguments.Split("  --verbose   --add-dir ../shared\t-c\nx=1 "));
    }

    [Fact]
    public void Text_in_double_quotes_stays_together_without_its_quotes()
    {
        Assert.Equal(["--add-dir", @"C:\My projects\shared", "--verbose"], CommandLineArguments.Split(@"--add-dir ""C:\My projects\shared"" --verbose"));
    }

    [Fact]
    public void Quoted_text_joins_what_is_beside_it()
    {
        Assert.Equal(["--name=a b", "x"], CommandLineArguments.Split(@"--name=""a b"" x"));
    }

    [Theory]
    [InlineData("""--settings {"permissions":{"allow":["Read"]}} --verbose""", """{"permissions":{"allow":["Read"]}}""")]
    [InlineData("""--settings {"model":"my model"} --verbose""", """{"model":"my model"}""")]
    [InlineData("""-c writable_roots=["C:/My projects/shared"] --verbose""", """writable_roots=["C:/My projects/shared"]""")]
    public void Json_and_a_config_list_keep_their_quotes(string line, string value)
    {
        var arguments = CommandLineArguments.Split(line);

        Assert.Equal((3, value, "--verbose"), (arguments.Count, arguments[1], arguments[2]));
    }

    [Fact]
    public void Empty_quotes_are_an_empty_argument()
    {
        Assert.Equal(["--prompt", "", "--verbose"], CommandLineArguments.Split(@"--prompt """" --verbose"));
    }

    [Fact]
    public void A_quote_left_open_runs_to_the_end()
    {
        Assert.Equal(["--add-dir", "my folder "], CommandLineArguments.Split(@"--add-dir ""my folder "));
    }
}