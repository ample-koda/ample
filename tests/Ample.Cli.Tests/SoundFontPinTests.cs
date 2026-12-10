using System.Text.RegularExpressions;
using Ample.Engine.Library;

namespace Ample.Cli.Tests;

/// <summary>The SHA-256 of the General MIDI SoundFont is pinned in three places; they must say the same, or one installer would refuse what another accepts.</summary>
public sealed class SoundFontPinTests
{
    private static string Root()
    {
        string root = Environment.GetEnvironmentVariable("AMPLE_REPO_ROOT") ?? AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "src", "Ample.Cli", "Ample.Cli.csproj")))
        {
            root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? throw new DirectoryNotFoundException("the AMPLE folder was not found");
        }

        return root;
    }

    private static string PinIn(string relative, string pattern)
    {
        string text = File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));
        Match match = Regex.Match(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(2));
        Assert.True(match.Success, relative + " has no pinned SHA-256 in the expected form");
        return match.Groups[1].Value;
    }

    [Fact]
    public void The_command_line_the_node_tool_and_the_serendipity_script_pin_the_same_digest()
    {
        string cli = PackInstall.Sha256;
        Assert.Matches("^[0-9a-f]{64}$", cli);
        Assert.Equal(cli, PinIn("tools/fetch-gm-soundfont.mjs", "EXPECTED_SHA256 = '([0-9a-f]{64})'"));
        Assert.Equal(cli, PinIn("src/Ample.Serendipity/package/install-soundfont.ps1", "\\$sha256 = '([0-9a-f]{64})'"));
    }
}
