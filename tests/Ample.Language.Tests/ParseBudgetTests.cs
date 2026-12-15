using System.Diagnostics;

namespace Ample.Language.Tests;

[CollectionDefinition(ParseBudgetTests.Alone, DisableParallelization = true)]
public sealed class ParseBudgetGroup
{
}

/// <summary>
/// The parse time of a 5,000-line song (issue 2661): a wall-clock limit on what the editor waits for, so it runs alone (no other test class
/// beside it) and is tagged Performance, which the quick suite leaves out and the nightly run keeps; a full parallel Language run on a busy
/// server pushed it past its limit (1010 ms against 1000 ms) without any change in the parser. What the parse reads is checked in the quick
/// suite by RobustnessTests.A_five_thousand_line_song_parses_into_all_its_blocks.
/// </summary>
[Collection(Alone)]
[Trait("Category", "Performance")]
public sealed class ParseBudgetTests
{
    public const string Alone = "Parse budgets (measured alone)";

    /// <summary>400 times a drums, piano, midi-clip and bass block: 1,600 blocks on more than 5,000 lines.</summary>
    internal static string FiveThousandLineSong(int ample)
    {
        List<string> parts = ["composition \"big\" { ample " + ample + "  tempo 100  master-seed 1 }"];
        for (int i = 0; i < 400; i++)
        {
            parts.Add($"drums d{i} at 1 for 16 {{\n  kit kit/tape\n  pattern beat-A\n  bars 16\n  from p{i}.audio -> trigger\n}}\n"
                + $"piano p{i} pinned@2.0 {{\n  set felt-piano\n  velocity natural\n}}\n"
                + $"midi-clip c{i} {{\n  chords Am F C G\n}}\nbass b{i} {{\n  from c{i}.notes -> notes\n}}\n");
        }

        return string.Join('\n', parts);
    }

    // an ample 1 song is parsed twice: the quick fix "Migrate to ample 2" parses the migrated song to check that it reads as the old one
    [Theory]
    [InlineData(2, 1000)]
    [InlineData(1, 2000)]
    public void A_five_thousand_line_song_parses_quickly(int ample, int limitMs)
    {
        string text = FiveThousandLineSong(ample);
        Parser.Parse(text, Corpus.Spec);   // warm-up: the first parse also loads and compiles what the parser uses
        Stopwatch sw = Stopwatch.StartNew();
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec);
        sw.Stop();
        Console.WriteLine($"parse+analyse of {doc.Lines.Count} lines / {doc.Blocks.Count} blocks: {sw.ElapsedMilliseconds} ms");
        Assert.Equal(1600, doc.Blocks.Count);
        Assert.True(sw.ElapsedMilliseconds < limitMs, $"parse took {sw.ElapsedMilliseconds} ms");
    }
}
