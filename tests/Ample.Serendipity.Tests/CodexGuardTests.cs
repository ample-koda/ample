using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Finding 79: a Codex task of the Studio gets none of the person's own tools.</summary>
public sealed class CodexGuardTests
{
    [Fact]
    public void The_computer_the_browser_the_apps_and_every_own_server_are_off()
    {
        string home = Path.Combine(Path.GetTempPath(), "ample-codexguard-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(home);
        try
        {
            File.WriteAllText(
                Path.Combine(home, "config.toml"),
                "[mcp_servers.simple-ssh]\ncommand = \"x\"\n[mcp_servers.simple-ssh.tools.open_bridge]\n[mcp_servers.node_repl.env]\n[mcp_servers.ample]\n[other]\n");
            string[] arguments = CodexGuard.Arguments(home);
            foreach (string expected in (string[])["features.apps=false", "features.plugins=false", "features.computer_use=false", "features.browser_use=false",
                "mcp_servers.simple-ssh.enabled=false", "mcp_servers.node_repl.enabled=false"])
            {
                Assert.Contains(expected, arguments);
            }

            Assert.Equal(1, arguments.Count(a => a == "mcp_servers.simple-ssh.enabled=false"));
            Assert.DoesNotContain("mcp_servers.ample.enabled=false", arguments);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void A_server_with_a_quoted_name_is_switched_off_with_a_quoted_key()
    {
        string home = Home("[mcp_servers.\"my server\"]\ncommand = \"x\"\n[mcp_servers.'other one'.env]\n# [mcp_servers.commented]\n");
        try
        {
            string[] arguments = CodexGuard.Arguments(home);
            Assert.Contains("mcp_servers.\"my server\".enabled=false", arguments);
            Assert.Contains("mcp_servers.\"other one\".enabled=false", arguments);
            Assert.DoesNotContain(arguments, a => a.Contains("commented", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void A_word_inside_a_value_or_a_comment_is_not_a_form_that_stops_the_task()
    {
        string home = Home("[tools.x]\ncommand = \"--mcp_servers\"\n# mcp_servers = { a = 1 }\nargs = [\"mcp_servers.y\"]\n[mcp_servers.real]\n");
        try
        {
            string[] arguments = CodexGuard.Arguments(home);
            Assert.Contains("mcp_servers.real.enabled=false", arguments);
            Assert.DoesNotContain(arguments, a => a.Contains("mcp_servers.y", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Theory]
    [InlineData("mcp_servers.sneaky.command = \"x\"\n")]   // a dotted key instead of a section
    [InlineData("[mcp_servers]\nsneaky = { command = \"x\" }\n")]   // a table of inline tables
    [InlineData("mcp_servers = { sneaky = { command = \"x\" } }\n")]   // an inline table
    public void A_form_of_the_configuration_that_is_not_read_stops_the_task_and_never_leaves_a_server_on(string config)
    {
        string home = Home(config);
        try
        {
            Assert.Throws<AssistantException>(() => CodexGuard.Arguments(home));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    private static string Home(string config)
    {
        string home = Path.Combine(Path.GetTempPath(), "ample-codexguard-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, "config.toml"), config);
        return home;
    }
}
