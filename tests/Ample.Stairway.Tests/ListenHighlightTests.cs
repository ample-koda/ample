using System.Diagnostics;
using System.IO;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Tests;

/// <summary>What lights up while Live Preview plays (J1.1): the same marks as the web's <c>web/lib/listen-highlight.mjs</c> (compared by node) and the heard time mapped back to the take.</summary>
public sealed class ListenHighlightTests
{
    private static readonly string Song = string.Join("\n",
        "composition \"t\" { ample 1 tempo 120 }",
        "midi-clip lead at 1 for 2 {",
        "  notes \"1:0:1:60:90 1:1:2:62:90 2:0:4:64:90\"",
        "}",
        "piano keys {",
        "  chords Am F.G C",
        "  melody mf c4:1 r:1 e4:2 g4:4",
        "}",
        string.Empty);

    [Theory]
    [InlineData("lead", 1.0)]
    [InlineData("lead", 1.3)]
    [InlineData("lead", 2.5)]
    [InlineData("keys", 1.1)]
    [InlineData("keys", 2.6)]
    [InlineData("keys", 3.9)]
    public void The_marks_are_the_ones_the_web_lights(string block, double bar)
    {
        IReadOnlyList<ListenMark> mine = ListenHighlight.Marks(Song, block, bar);
        Assert.Contains(mine, m => !m.Now);   // the block itself
        string web = Path.Combine(StudioSession.FindAmpleRoot(), "web", "lib", "listen-highlight.mjs");
        if (!File.Exists(web)) return;
        string script = $"import {{ blockSpan, notesLines, soundingTokens, chordMarks, melodyMarks }} from {System.Text.Json.JsonSerializer.Serialize(new Uri(web).AbsoluteUri)};\n"
            + $"const text = {System.Text.Json.JsonSerializer.Serialize(Song)}; const span = blockSpan(text, {System.Text.Json.JsonSerializer.Serialize(block)});\n"
            + $"const bar = {bar.ToString(System.Globalization.CultureInfo.InvariantCulture)};\n"
            + "const out = [[span.from, span.to]];\n"
            + "for (const l of notesLines(text, span).filter((l) => l.literal)) for (const m of soundingTokens(text, l, bar)) out.push([m.from, m.to]);\n"
            + "for (const m of [...chordMarks(text, span, bar), ...melodyMarks(text, span, bar, 1)]) out.push([m.from, m.to]);\n"
            + "console.log(JSON.stringify(out));";
        string file = Path.Combine(Path.GetTempPath(), "listen-hl-" + Guid.NewGuid().ToString("N")[..8] + ".mjs");
        File.WriteAllText(file, script);
        try
        {
            ProcessStartInfo start = new("node") { RedirectStandardOutput = true, UseShellExecute = false };
            start.ArgumentList.Add(file);
            using Process node = Process.Start(start)!;
            int[][] theirs = System.Text.Json.JsonSerializer.Deserialize<int[][]>(node.StandardOutput.ReadToEnd())!;
            node.WaitForExit(30000);
            Assert.Equal(theirs.Select(p => (p[0], p[1])), mine.Select(m => (m.From, m.To)));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void The_note_that_sounds_is_lit_and_the_chord_of_a_shared_bar_changes_half_way()
    {
        string Lit(string block, double bar) => string.Join(",", ListenHighlight.Marks(Song, block, bar).Where(m => m.Now).Select(m => Song[m.From..m.To]));
        Assert.Equal("1:1:2:62:90", Lit("lead", 1.3));
        Assert.Equal("2:0:4:64:90", Lit("lead", 2.5));
        Assert.StartsWith("F", Lit("keys", 2.4), StringComparison.Ordinal);   // the first half of bar 2 is F
        Assert.StartsWith("G", Lit("keys", 2.6), StringComparison.Ordinal);
        Assert.Empty(ListenHighlight.Marks(Song, "nope", 1));
    }

    [Fact]
    public void A_time_in_the_heard_loop_maps_back_to_the_take()
    {
        (double, double)[] heard = [(1, 2), (5, 6)];
        Assert.Equal(1.5, ListenSegments.TakeTimeAt(heard, 0.5), 9);
        Assert.Equal(5.25, ListenSegments.TakeTimeAt(heard, 1.25), 9);
        Assert.Equal(1.5, ListenSegments.TakeTimeAt(heard, 2.5), 9);   // wrapped
    }
}
