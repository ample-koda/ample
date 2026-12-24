using System.Globalization;
using System.Text;

namespace Ample.Language.Tests;

/// <summary>
/// The walks of the parser over the block graph (the length of the notes that feed a block, the cycle check, "reaches the master", the clip controllers
/// that only gm plays) come from the text of a song: their work must not grow faster than the graph, and their depth must not end the process (issue 2557).
/// </summary>
public sealed class BlockGraphWalkTests
{
    private const string Head = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "midi-clip m at 1 for auto {\n  notes walk(C, minor, steps=16, step=0.5beat, octave=5, seed=7)\n  modwheel 50\n}\n\n";

    // k levels of two note blocks; each block of a level takes the notes of both blocks of the level before (the second from line is AMP2008, the parse goes on)
    private static string Diamonds(int levels, bool backToTheStart = false)
    {
        StringBuilder sb = new(Head);
        sb.Append("transpose a0 {\n  from m.notes -> notes\n").Append(backToTheStart ? $"  from a{levels}.notes -> notes\n" : string.Empty).Append("}\n\n");
        sb.Append("transpose b0 {\n  from m.notes -> notes\n}\n\n");
        for (int i = 1; i <= levels; i++)
        {
            foreach (string side in new[] { "a", "b" })
            {
                sb.Append(CultureInfo.InvariantCulture, $"transpose {side}{i} {{\n  from a{i - 1}.notes -> notes\n  from b{i - 1}.notes -> notes\n}}\n\n");
            }
        }

        sb.Append(CultureInfo.InvariantCulture, $"gm play at 1 for auto {{\n  file pack:musescore-general\n  from a{levels}.notes -> notes\n}}\n");
        return sb.ToString();
    }

    // clip -> n note blocks -> bass -> n volume blocks -> master: a chain as deep as the song is long
    private static string Chain(int n)
    {
        StringBuilder sb = new(Head);
        for (int i = 1; i <= n; i++)
        {
            string before = i == 1 ? "m" : "t" + (i - 1).ToString(CultureInfo.InvariantCulture);
            sb.Append(CultureInfo.InvariantCulture, $"transpose t{i} {{\n  from {before}.notes -> notes\n}}\n\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"bass play at 1 for auto {{\n  from t{n}.notes -> notes\n}}\n\n");
        for (int i = 1; i <= n; i++)
        {
            string before = i == 1 ? "play" : "v" + (i - 1).ToString(CultureInfo.InvariantCulture);
            sb.Append(CultureInfo.InvariantCulture, $"volume v{i} {{\n  from {before}.audio -> audio\n}}\n\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"master master {{\n  from v{n}.audio -> audio\n}}\n");
        return sb.ToString();
    }

    private static int PlayLength(AmpleDocument doc) => doc.Blocks.Single(b => b.Name == "play").Parts.Single().Length;

    [Fact]
    public void A_ladder_of_forty_note_diamonds_is_walked_once_per_block_and_gets_the_length_of_its_notes()
    {
        AmpleDocument one = Parser.Parse(Diamonds(1), Corpus.Spec);
        AmpleDocument forty = Parser.Parse(Diamonds(40), Corpus.Spec);

        Assert.Equal(2, PlayLength(one));   // 16 steps of half a beat: 2 bars
        Assert.Equal(2, PlayLength(forty));
        Assert.DoesNotContain(forty.Diagnostics, d => d.Code is "AMP2017" or "AMP2010" or "AMP2036");
        Assert.Contains(forty.Diagnostics, d => d.Code == "AMP2008");   // the second from line of each block is still reported
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_tangled_graph_with_a_loop_stops_at_the_walk_limit_with_one_AMP2017_instead_of_running_for_hours()
    {
        AmpleDocument doc = Parser.Parse(Diamonds(30, backToTheStart: true), Corpus.Spec);

        Diagnostic limit = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2017");
        Assert.Equal(Severity.Warning, limit.Severity);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP2010");   // the loop itself is still the error it was
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP2036");   // play gets no length from its notes: 1 bar, as for any unknown span
        Assert.Equal(1, PlayLength(doc));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_chain_of_five_thousand_blocks_parses_on_a_one_megabyte_stack()
    {
        AmpleDocument? doc = null;
        Exception? failed = null;
        Thread parse = new(() =>
        {
            try { doc = Parser.Parse(Chain(2500), Corpus.Spec); }
            catch (Exception ex) { failed = ex; }
        }, 1024 * 1024);
        parse.Start();
        parse.Join();

        Assert.Null(failed);
        Assert.NotNull(doc);
        Assert.Equal(2, PlayLength(doc));
        Assert.Contains(doc.Diagnostics, d => d.Code == "L012" && d.Message.Contains("\"play\"", StringComparison.Ordinal));   // modwheel reaches the bass through 2500 note blocks
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code is "AMP2010" or "AMP2017" or "L007");   // no loop, and the bass reaches the master through 2500 volumes
    }

    [Fact]
    public void A_cycle_is_reported_with_its_path_as_before()
    {
        const string song = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
            + "transpose a {\n  from c.notes -> notes\n}\n\ntranspose b {\n  from a.notes -> notes\n}\n\ntranspose c {\n  from b.notes -> notes\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);

        Diagnostic cycle = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2010");
        Assert.Equal("Cycle: a → c → b → a", cycle.Message);
        Assert.Equal(Severity.Error, cycle.Severity);
    }
}
