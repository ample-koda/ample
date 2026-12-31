namespace Ample.Language.Tests;

/// <summary>The two styles of a song of patterns: a split and a gathering play the same notes, and what cannot go along is named and left.</summary>
public sealed class SequenceSplitTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n";

    private const string Band = "sequencer band at 1 for 8 {\n  tint blue\n  swing 20\n  sequence {\n    sequencer 1\n    channel low bass vol=-6\n    channel high notes\n"
        + "    pattern a bars=4\n      low 1:0:1:33:110\n      high 1:0:1:69:90\n    pattern b bars=4\n      high 2:0:1:72:90\n"
        + "    playlist\n      clip a track=1 at=1 for=4\n      clip b track=2 at=5 for=4\n  }\n}\n";

    private const string Out = "mixer console {\n  inputs 4\n  gains \"0 0 0 0\"\n  from band.audio -> audio1\n}\nmaster out {\n  from console.audio -> audio\n}\n";

    private static SongEditContext Context { get; } = new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());

    private static SequenceFile SequenceOf(string text, string block) =>
        SequenceFile.Parse(EmbeddedSequence.Read(text, Parser.Parse(text, Corpus.Spec).Blocks.Single(b => b.Name == block).Line)!);

    [Fact]
    public void A_split_gives_every_channel_a_line_and_the_old_name_stays_connected()
    {
        SongEditResult made = SequenceSplit.Split(Head + Band + Out, Context, "band");
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parser.Parse(made.Text!, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(["band-low", "band-high"], doc.Blocks.Where(b => b.Type == "sequencer").Select(b => b.Name));
        Assert.Equal("mixer", doc.Blocks.Single(b => b.Name == "band").Type);
        Assert.Equal("band", doc.Blocks.Single(b => b.Name == "console").Froms.Single().Block);
        Assert.All(doc.Blocks.Where(b => b.Type == "sequencer"), b =>
        {
            Assert.Equal((1, 8), (b.Parts.Single().At, b.Parts.Single().Length));
            Assert.Equal("20", b.Parameters.Single(p => p.Name == "swing").Value);
        });
        SequenceFile low = SequenceOf(made.Text!, "band-low"), high = SequenceOf(made.Text!, "band-high");
        Assert.Equal(["a"], low.Clips.Select(c => c.Pattern));
        Assert.Equal(["a", "b"], high.Clips.Select(c => c.Pattern));
        Assert.Equal("2:0:1:72:90", high.Patterns.Single(p => p.Name == "b").Rows["high"]);
    }

    [Fact]
    public void A_solo_becomes_a_mute_of_the_others()
    {
        SongEditResult made = SequenceSplit.Split((Head + Band + Out).Replace("channel high notes", "channel high notes solo=on", StringComparison.Ordinal), Context, "band");
        Assert.True(made.Ok, made.Error);
        Assert.Equal("on", SequenceOf(made.Text!, "band-low").Channels[0].Get("mute"));
        Assert.Equal(string.Empty, SequenceOf(made.Text!, "band-high").Channels[0].Get("mute"));
        Assert.Equal(string.Empty, SequenceOf(made.Text!, "band-high").Channels[0].Get("solo"));
    }

    [Fact]
    public void A_lane_that_is_connected_and_a_sequence_in_a_file_are_refused_with_a_reason()
    {
        SongEditResult lane = SequenceSplit.Split((Head + Band + Out).Replace("band.audio", "band.lane1", StringComparison.Ordinal), Context, "band");
        Assert.Contains("lane", lane.Error, StringComparison.Ordinal);
        SongEditResult file = SequenceSplit.Split(Head + "sequencer band at 1 for 8 {\n  file sequences/x.ampleseq\n}\n" + Out, Context, "band");
        Assert.Contains("file", file.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Gathering_what_was_split_gives_the_same_patterns_on_the_same_bars()
    {
        string song = Head + Band + Out;
        SongEditResult split = SequenceSplit.Split(song, Context, "band");
        SongEditResult made = SequenceSplit.Gather(split.Text!, Context, "band-low");
        Assert.True(made.Ok, made.Error);
        SequenceFile before = SequenceOf(song, "band"), after = SequenceOf(made.Text!, "band-low");
        Assert.Equal(before.Channels.Select(c => c.Name), after.Channels.Select(c => c.Name));

        // what each channel plays, by the bar its clip begins at
        static IEnumerable<string> Played(SequenceFile seq) => seq.Clips
            .SelectMany(c => seq.RowsOf(seq.Patterns.Single(p => p.Name == c.Pattern)).Select(r => $"{c.At} {c.Bars} {r.Key} {r.Value}")).Order(StringComparer.Ordinal);
        Assert.Equal(Played(before), Played(after));
        Assert.Single(Parser.Parse(made.Text!, Corpus.Spec).Blocks, b => b.Type == "sequencer");
    }

    [Fact]
    public void Gathering_names_what_stays()
    {
        string split = SequenceSplit.Split(Head + Band + Out, Context, "band").Text!;
        string third = split.Replace("sequencer band-high ", "sequencer third at 9 for 4 {\n  swing 20\n  sequence {\n    sequencer 1\n    channel x notes\n    pattern p bars=1\n      x 1:0:1:60:90\n"
            + "    playlist\n      clip p track=1 at=1 for=1\n  }\n}\nsequencer band-high ", StringComparison.Ordinal)
            .Replace("inputs 2\n  gains \"0 0\"\n", "inputs 3\n  gains \"0 0 0\"\n  from third.audio -> audio3\n", StringComparison.Ordinal);
        SongEditResult made = SequenceSplit.Gather(third, Context, "band-low");
        Assert.True(made.Ok, made.Error);
        Assert.Contains("third (it plays other bars)", made.Summary, StringComparison.Ordinal);
        Assert.Contains("sequencer third at 9 for 4", made.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void All_tracks_are_written_at_once_with_one_line_for_a_block_and_one_for_a_clip_that_lies_elsewhere()
    {
        string song = Head + Band + Out + "\nview {\n  track 1 \"Old\"\n  on 9 gone\n  on 2 band 5\n}\n";
        SongEditResult made = ViewEdits.ClipTracks(song, [new ViewPlace(3, "bass", 1), new ViewPlace(3, "bass", 5), new ViewPlace(4, "bass", 9)]);
        Assert.True(made.Ok, made.Error);
        ViewData view = ViewLines.Parse(made.Text!);
        Assert.Equal([new ViewPlace(3, "bass", null), new ViewPlace(4, "bass", 9)], view.Places);
        Assert.Equal("Old", view.Tracks["1"]);
        SongEditResult names = ViewEdits.TrackNames(made.Text!, new Dictionary<int, string> { [2] = "Low" });
        Assert.Equal(["2"], ViewLines.Parse(names.Text!).Tracks.Keys.ToArray());
        Assert.False(ViewEdits.ClipTracks(song, [new ViewPlace(501, "bass", 1)]).Ok);
    }
}
