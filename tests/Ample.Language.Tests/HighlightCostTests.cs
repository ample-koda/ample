using Ample.Language.Highlighting;

namespace Ample.Language.Tests;

/// <summary>What colouring costs: a line of plugin state makes no copies, and a key in a long song costs its line. Counted in bytes and lines, never on a clock.</summary>
public class HighlightCostTests
{
    private const string Header = "blob \"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\" {";

    private static readonly string[] Edits =
        ["/*", "*/", "\n", "x", "  // a /* b", "\"", "# c", "synth s {", "}", "{", "\n\n", ";", "text \"\"\"", "notes \"", Header, "\n  AbC-_9\n", "->", "("];

    [Fact]
    public void A_long_line_of_plugin_state_is_coloured_without_a_copy_of_it()
    {
        List<HighlightPiece> pieces = [];
        HighlightState inside = AmpleHighlighter.TokenizeLine(Header, default, pieces);
        string data = "  " + new string('A', 4_000_000);
        AmpleHighlighter.TokenizeLine(data[..100], inside, pieces);   // the list and the statics are made
        long before = GC.GetAllocatedBytesForCurrentThread();
        HighlightState after = AmpleHighlighter.TokenizeLine(data, inside, pieces);
        long made = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(inside, after);
        Assert.Equal([new HighlightPiece(2, 4_000_000, HighlightKind.Text)], pieces);
        Assert.InRange(made, 0, 10_000);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_kept_states_are_those_of_a_whole_read_after_any_edit()
    {
        Random random = new(11);
        string text = "synth s {\n  gain 5 dB\n}\n" + Header + "\n  AbCd\n}\nfrom s.audio->audio\n";
        HighlightStates kept = new();
        string[] lines = text.Split('\n');
        kept.Reset(lines.Length, n => lines[n - 1]);
        for (int step = 0; step < 3000; step++)
        {
            int at = random.Next(text.Length + 1);
            int gone = random.Next(3) == 0 ? Math.Min(random.Next(20), text.Length - at) : 0;
            string added = random.Next(4) == 0 ? "" : Edits[random.Next(Edits.Length)];
            int first = 1 + text[..at].Count(c => c == '\n');
            text = text[..at] + added + text[(at + gone)..];
            lines = text.Split('\n');
            kept.Change(first, first + added.Count(c => c == '\n'), lines.Length, n => lines[n - 1]);

            HighlightStates whole = new();
            whole.Reset(lines.Length, n => lines[n - 1]);
            for (int line = 1; line <= lines.Length; line++)
            {
                Assert.True(whole.StateAt(line) == kept.StateAt(line), $"step {step}, line {line}: {text.Replace("\n", "\\n")}");
            }
        }
    }

    [Fact]
    public void A_key_costs_its_line_in_a_long_song_and_in_plugin_state()
    {
        string[] lines = [.. Enumerable.Repeat("synth s {\n  gain 5 dB\n}", 20_000).SelectMany(b => b.Split('\n')), Header, .. Enumerable.Repeat("  AbCdEf-_09", 40_000), "}"];
        HighlightStates states = new();
        states.Reset(lines.Length, n => lines[n - 1]);
        foreach (int line in new[] { 2, 30_002, 60_002, 80_000 })
        {
            long before = states.LinesTokenized;
            lines[line - 1] += "x";
            Assert.Equal(line, states.Change(line, line, lines.Length, n => lines[n - 1]));
            Assert.Equal(1, states.LinesTokenized - before);
        }
    }
}
