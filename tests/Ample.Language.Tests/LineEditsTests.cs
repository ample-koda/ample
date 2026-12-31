using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The edits of the lines and clips of the Playlist (<see cref="LineEdits"/>, <see cref="ClipEdits"/>) that their shared cases do not show:
/// what they leave, and that a way there leads back.</summary>
public sealed class LineEditsTests
{
    private const string Song = "composition \"lines\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "eq \"beat eq\" {\n  low 2 dB   # warm\n  from beat.audio -> audio\n}\n\n"
        + "volume level {\n  gain -3 dB\n  from \"beat eq\".audio -> audio\n}\n\n"
        + "bus mix {\n  from level.audio -> audio1\n}\n\n"
        + "bus other {\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    private const string Head = "composition \"lines\" { ample 3  tempo 120  master-seed 1 }\n\n";

    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    [Fact]
    public void No_shared_case_leaves_an_error_that_the_song_did_not_have()
    {
        List<string> wrong = [];
        foreach (SongEditVector v in SongEditVector.All().Where(v => v is { File: "line.json" or "clip.json", Expected: not null }))
        {
            wrong.AddRange(Errors(v.Expected!).Except(Errors(v.Text)).Select(e => $"{v.Name}: {e}"));
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void An_effect_that_moves_up_and_down_again_gives_the_song_as_it_was()
    {
        string[] chain = ["beat eq", "level"];
        string up = Made(LineEdits.MoveEffect(Song, Context, chain, "level", -1));
        Assert.Contains("volume level {\n  gain -3 dB\n  from beat.audio -> audio\n}", up, StringComparison.Ordinal);
        Assert.Contains("low 2 dB   # warm\n  from level.audio -> audio", up, StringComparison.Ordinal);
        Assert.Equal(Song, Made(LineEdits.MoveEffect(up, Context, ["level", "beat eq"], "level", 1)));
    }

    [Fact]
    public void A_line_that_goes_to_another_bus_and_back_gives_the_song_as_it_was()
    {
        string there = Made(LineEdits.Route(Song, Context, "level", ("mix", "in1"), "other"));
        Assert.Equal(Song, Made(LineEdits.Route(there, Context, "level", ("other", "in1"), "mix")));
    }

    [Fact]
    public void A_new_line_can_be_taken_away_again_with_everything_that_was_made_for_it()
    {
        string made = Made(LineEdits.Add(Song, Context, "synth", "mix", 4));
        string gone = Made(LineEdits.Remove(made, Context, ["synth", "synth-bus", "synth-notes"], ("mix", "in2")));
        Assert.Equal(Song, gone);
    }

    // #3227: a bus that leads to the master is a way out as good as a mixer; a mixer comes first when both do
    [Theory]
    [InlineData("bus mix {\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n", "mix")]
    [InlineData("bus near {\n  from far.audio -> audio1\n}\n\nbus far {\n}\n\nmaster out {\n  from near.audio -> audio\n}\n", "near")]
    [InlineData("bus near {\n  from console.audio -> audio1\n}\n\nmixer console {\n}\n\nmaster out {\n  from near.audio -> audio\n}\n", "console")]
    [InlineData("mixer loose {\n}\n\nbus mix {\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n", "mix")]
    public void A_new_line_goes_where_the_master_hears_it(string rest, string into)
    {
        SongEditResult made = LineEdits.Add(Head + rest, Context, "synth", null, 4);
        Assert.Contains(Parse(Made(made)).Blocks.Single(b => b.Name == into).Froms, f => f.Block == "synth-bus");
        Assert.Null(made.Summary);
    }

    // #3229: nothing leads to the master. The outer mixer of what is there takes the line, and the person hears that it is silent until that mixer is connected
    [Theory]
    [InlineData("mixer inner {\n}\n\nmixer outer {\n  from inner.audio -> audio1\n}\n\nmaster out {\n}\n")]
    [InlineData("mixer outer {\n  from inner.audio -> audio1\n}\n\nmixer inner {\n}\n")]
    public void Without_a_way_to_the_master_the_mixer_that_nothing_hears_takes_the_line_and_says_so(string rest)
    {
        SongEditResult made = LineEdits.Add(Head + rest, Context, "synth", null, 4);
        Assert.Contains(Parse(Made(made)).Blocks.Single(b => b.Name == "outer").Froms, f => f.Block == "synth-bus");
        Assert.Equal("Made synth. It plays into outer, but outer does not lead to the master yet: connect it to hear the line.", made.Summary);
    }

    [Theory]
    [InlineData("master out {\n}\n", "Made synth. It is not connected yet: the song has no bus for it.")]
    [InlineData("bus loose {\n}\n\nmaster out {\n}\n", "Made synth. It is not connected yet: no bus of the song leads to the master. Connect one, then route the line to it.")]
    public void A_line_that_is_not_connected_says_why(string rest, string said)
    {
        SongEditResult made = LineEdits.Add(Head + rest, Context, "synth", null, 4);
        Assert.DoesNotContain(Parse(Made(made)).Blocks, b => b.Froms.Any(f => f.Block == "synth-bus"));
        Assert.Equal(said, made.Summary);
    }

    private static string Made(SongEditResult result)
    {
        Assert.Null(result.Error);
        Assert.Empty(Errors(result.Text!));
        return result.Text!;
    }

    private static List<string> Errors(string text) => [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message)];

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);
}
