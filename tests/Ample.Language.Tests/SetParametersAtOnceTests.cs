namespace Ample.Language.Tests;

/// <summary>
/// Several values of one block in one edit (D4, issue 2525): <see cref="Edits.WithParameters"/> writes byte for byte what <see cref="Edits.SetParameter"/> one value
/// after the other writes (with a parse between them), but parses the song only when the values cannot be written at once, and never after the last value.
/// </summary>
public sealed class SetParametersAtOnceTests
{
    private static SpecData Spec => Corpus.Spec;

    private const string Head = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";

    // a voicebox with sections, a drums block with an expanded pattern and choke rules, a synth with a few plain values and a block with nothing set
    private const string Song = Head + """
        midi-clip melody at 1 for 4 {
          notes 1:0:4:60:110
        }

        synth lead {
          level -6 dB
          pan 10
          from melody.notes -> notes
        }

        voicebox box {
          # a comment
          voice kick { preset 808  decay 900ms }
          voice snare {
            tone 200
          }
          level 1
        }

        drums d {
          kit ample-circuit
          choke open: self, hat
          swing 10
          pattern {
            kick   x... .... x... ....
          }
        }

        peq p {
          band 1 { slope 24 }
          band 3 { gain 2 dB }
        }

        synth empty {
        }

        master final {
          from lead.audio -> audio
        }

        """;

    // every case: the block and the values; each is checked against one value after the other
    public static TheoryData<string, string> Cases => new()
    {
        { "lead", "level=-3 dB|pan=-20" },   // two values written: at once
        { "lead", "pan=-20|level=-3 dB" },
        { "lead", "level=-3 dB|attack=5 ms|release=300 ms" },   // a value and two new lines after the last one
        { "lead", "attack=5 ms|release=300 ms" },   // two new lines at one place: in order
        { "lead", "release=300 ms|attack=5 ms" },
        { "lead", "pan=|attack=5 ms" },   // a value taken away and a new line
        { "lead", "level=|attack=5 ms" },
        { "lead", "level=|pan=" },
        { "empty", "attack=5 ms|release=300 ms|level=-1 dB" },   // a block with nothing set: the lines after its header, in order
        { "box", "voice.kick.decay=1.5 s|voice.snare.tone=300|level=2" },
        { "box", "voice.snare.noise=on|voice.snare.tone=250" },
        { "box", "voice.snare.noise=on|voice.snare.decay=100ms" },   // two new options in one section: one after the other
        { "box", "voice.kick.preset=|level=3" },
        { "p", "band7.hz=5000 Hz|band7.gain=3 dB" },   // a section the song does not have yet, then an option of it
        { "p", "band8.hz=5000 Hz|band7.hz=4000 Hz" },
        { "p", "band1.slope=12|band3.gain=-1 dB" },
        { "d", "swing=20|choke=open:hat;crash:crash" },
        { "d", "choke=|swing=" },
        { "d", "steps=12|pattern=kick:x..x..x..x.." },   // the expanded pattern is written with the steps: one after the other
        { "d", "pattern=kick:x...x...x...x...|swing=5" },
        { "melody", "notes=1:0:2:62:100|bars=8" },
        { "lead", "level=-3 dB|level=-4 dB" },   // a name twice: one after the other, the last wins
        { "nowhere", "level=1|pan=2" },   // refused: no such block
        { "lead", "level=1|voice.kick.decay=2" },   // refused at the second value
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Values_written_at_once_are_what_one_value_after_the_other_writes(string block, string values)
    {
        AmpleDocument doc = Parse(Song);
        IReadOnlyList<(string Name, string Value)> changes = Changes(values);
        (string? expected, string? refused) = OneAfterTheOther(doc, Song, block, changes);
        (string? text, string? error) = Edits.WithParameters(doc, Song, block, changes, Parse, Spec);
        Assert.Equal(refused, error);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void Values_that_do_not_touch_are_written_without_a_parse()
    {
        AmpleDocument doc = Parse(Song);
        int parses = 0;
        (string? text, string? error) = Edits.WithParameters(doc, Song, "lead", Changes("level=-3 dB|pan=-20|attack=5 ms|release=300 ms"), t => { parses++; return Parse(t); }, Spec);
        Assert.Null(error);
        Assert.Equal(0, parses);
        Assert.Equal(OneAfterTheOther(doc, Song, "lead", Changes("level=-3 dB|pan=-20|attack=5 ms|release=300 ms")).Text, text);
        Assert.Contains("  level -3 dB\n  pan -20\n  attack 5 ms\n  release 300 ms\n", text, StringComparison.Ordinal);   // the new lines after the last parameter, in order
    }

    [Fact]
    public void Values_that_depend_on_each_other_parse_between_them_but_not_after_the_last()
    {
        AmpleDocument doc = Parse(Song);
        int parses = 0;
        (string? text, string? error) = Edits.WithParameters(doc, Song, "d", Changes("steps=12|swing=5|pattern=kick:x..x..x..x.."), t => { parses++; return Parse(t); }, Spec);
        Assert.Null(error);
        Assert.Equal(2, parses);   // three values: two parses (before the old code's fix: three, the last one unused)
        Assert.Contains("  steps 12", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Ten_values_of_a_block_in_a_song_of_three_hundred_blocks_take_no_parse()
    {
        // the budget of the issue: a 10-value edit costs about one parse (the one of the last check, which ApplyEdit reuses), not ten
        System.Text.StringBuilder big = new(Head);
        for (int i = 0; i < 300; i++) big.Append("synth s").Append(i).Append(" {\n  level -6 dB\n  pan 0\n}\n\n");
        string text = big.ToString();
        AmpleDocument doc = Parse(text);
        Assert.Equal(300, doc.Blocks.Count);
        string[] names = ["level", "pan", "attack", "decay", "sustain", "release", "cutoff", "resonance", "glide", "detune"];
        IReadOnlyList<(string Name, string Value)> changes = [.. names.Select((n, i) => (n, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)))];
        int parses = 0;
        (string? once, string? error) = Edits.WithParameters(doc, text, "s150", changes, t => { parses++; return Parse(t); }, Spec);
        Assert.Null(error);
        Assert.Equal(0, parses);
        Assert.Equal(OneAfterTheOther(doc, text, "s150", changes).Text, once);
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec);

    private static IReadOnlyList<(string Name, string Value)> Changes(string values) =>
        [.. values.Split('|').Select(v => (v[..v.IndexOf('=', StringComparison.Ordinal)], v[(v.IndexOf('=', StringComparison.Ordinal) + 1)..]))];

    // what the Studio wrote before: one value after the other, with a parse after each
    private static (string? Text, string? Error) OneAfterTheOther(AmpleDocument doc, string text, string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        string next = text;
        AmpleDocument model = doc;
        foreach ((string name, string value) in changes)
        {
            EditResult one = Edits.SetParameter(model, block, name, value, Spec);
            if (!one.Ok) return (null, one.Error);
            next = Edits.Apply(next, one.Edits);
            model = Parse(next);
        }

        return (next, null);
    }
}
