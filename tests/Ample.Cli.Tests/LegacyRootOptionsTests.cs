using Ample.Docs;

namespace Ample.Cli.Tests;

public sealed class LegacyRootOptionsTests
{
    private static IEnumerable<(string Path, CliCommandInfo Command)> All(CliCommandInfo command, string path)
    {
        yield return (path, command);
        foreach (CliCommandInfo child in command.Subcommands)
        {
            foreach ((string, CliCommandInfo) item in All(child, path + " " + child.Name)) yield return item;
        }
    }

    [Fact]
    public void Every_command_that_has_the_old_root_name_also_has_app_spec_and_docs()
    {
        List<string> missing = [];
        int legacy = 0;
        foreach ((string path, CliCommandInfo command) in All(CliApplication.Describe(), "ample"))
        {
            if (!command.Options.Any(o => o.StartsWith("--root:", StringComparison.Ordinal) && o.Contains("--app", StringComparison.Ordinal))) continue;
            legacy++;
            foreach (string option in new[] { "--app", "--spec", "--docs" })
            {
                if (!command.Options.Any(o => o.StartsWith(option + ":", StringComparison.Ordinal))) missing.Add($"{path}: {option}");
            }
        }

        Assert.True(legacy >= 20, "the scan found only " + legacy + " commands with the old --root");
        Assert.Empty(missing);
    }

    [Fact]
    public void Docs_check_and_build_accept_app()
    {
        string repo = AppContext.BaseDirectory;
        using StringWriter output = new();
        int code = CliApplication.Run(["docs", "check", "--app", repo], output);
        Assert.DoesNotContain("was not matched", output.ToString(), StringComparison.Ordinal);
        Assert.NotEqual(2, code);
    }
}
