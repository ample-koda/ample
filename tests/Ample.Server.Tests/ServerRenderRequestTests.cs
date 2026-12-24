using System.Text.RegularExpressions;

namespace Ample.Server.Tests;

/// <summary>A route that renders a block by itself finds the sound packs where a build of the project finds them: beside the AMPLE of the server too.
/// The audition of a General MIDI sound left that folder out, so a server with its packs only there answered AMP5311 and played nothing.</summary>
public sealed partial class ServerRenderRequestTests
{
    [GeneratedRegex(@"RenderRequest \w+ = new\(|new RenderRequest\(")]
    private static partial Regex Made();

    [Fact]
    public void Every_render_request_the_server_makes_names_the_folder_of_ample()
    {
        int found = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            string text = File.ReadAllText(file);
            foreach (Match match in Made().Matches(text))
            {
                found++;
                Assert.True(Statement(text, match.Index).Contains("AmpleRoot = s.AmpleRoot", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)}: a RenderRequest without AmpleRoot: {match.Value}");
            }
        }

        Assert.True(found >= 3, $"{found} render requests found: does the pattern still fit?");
    }

    // from the start to the ; outside every bracket: the arguments and the initializer
    private static string Statement(string text, int start)
    {
        int depth = 0;
        for (int at = start; at < text.Length; at++)
        {
            if (text[at] is '(' or '{' or '[') depth++;
            else if (text[at] is ')' or '}' or ']') depth--;
            else if (text[at] == ';' && depth == 0) return text[start..at];
        }

        return text[start..];
    }
}
