using System.Security.Cryptography;
using System.Text;

namespace Ample.Language.Tests;

/// <summary>
/// The guard of the nested sections (plan instrument-depth D1, "nothing breaks"): every song of the repository parses to the same blocks and diagnostics as before
/// the section model. spec-tests/sections/golden-parse.tsv holds a digest per song, made by the parser before the change; AMPLE_WRITE_SECTIONS_GOLDEN set to a
/// file with one path per line (git ls-files '*.amplet', leaving out the songs under plan/, as the private plans never go into a public file) 
/// writes it again (only when a change of the parse is meant).
/// </summary>
public sealed class SectionsGoldenTests
{
    private static string Digest(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec);
        StringBuilder sb = new();
        foreach (BlockNode b in doc.Blocks)
        {
            sb.Append("block ").Append(b.Type).Append(' ').Append(b.Name).Append(' ').Append(b.Class).Append('@').Append(b.Version)
                .Append(' ').Append(b.Line).Append('-').Append(b.CloseLine).Append('\n');
            foreach (Parameter p in b.Parameters) sb.Append("  ").Append(p.Name).Append('=').Append(p.Value).Append('@').Append(p.Line).Append('\n');
            foreach (FromLine f in b.Froms) sb.Append("  from ").Append(f.Block).Append('.').Append(f.Output).Append("->").Append(f.Input).Append('\n');
            foreach (Part part in b.Parts) sb.Append("  part ").Append(part).Append('\n');
        }

        foreach (Diagnostic d in doc.Diagnostics) sb.Append(d.Code).Append(' ').Append(d.Line).Append(':').Append(d.Col).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_song_of_the_repository_parses_as_before_the_sections()
    {
        string golden = Path.Combine(Corpus.Root, "spec-tests", "sections", "golden-parse.tsv");
        if (Environment.GetEnvironmentVariable("AMPLE_WRITE_SECTIONS_GOLDEN") is { Length: > 0 } list)
        {
            // the songs under plan/, music/ and made/ never go public, so their paths never go into this public file
            string[] privateFolders = ["plan/", "music/", "made/"];
            IEnumerable<string> rows = File.ReadAllLines(list)
                .Where(l => l.EndsWith(".amplet", StringComparison.Ordinal) && !privateFolders.Any(d => l.StartsWith(d, StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal)
                .Select(p => p + "\t" + Digest(File.ReadAllText(Path.Combine(Corpus.Root, p))));
            File.WriteAllText(golden, string.Join('\n', rows) + "\n");
        }

        string[] lines = File.ReadAllLines(golden).Where(l => l.Length > 0).ToArray();
        Assert.True(lines.Length > 400, "the golden list holds every song of the repository");
        List<string> changed = [];
        foreach (string row in lines)
        {
            string[] parts = row.Split('\t');
            string file = Path.Combine(Corpus.Root, parts[0]);
            if (!File.Exists(file)) continue;   // a song removed later is not a change of the parse
            if (Digest(File.ReadAllText(file)) != parts[1]) changed.Add(parts[0]);
        }

        Assert.Empty(changed);
    }
}
