using System.IO;

namespace Ample.Stairway.Tests;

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
}
