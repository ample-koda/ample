using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The chain of effects of a mixer lane: how it is read (<see cref="MixerLane"/>) and that the edits of <see cref="ChainEdits"/> leave a song that builds.</summary>
public sealed class ChainEditsTests
{
    private const string Song = "composition \"mix\" { ample 1  tempo 100  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums bass at 1 for 4 {\n  pattern hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "mixer mix {\n  inputs 2\n  from beat.audio -> audio1\n  from bass.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    [Fact]
    public void A_lane_keeps_its_source_while_effects_come_move_and_go()
    {
        MixerLane lane = Lane(Song, 1);
        Assert.Equal(("mix", "audio2", "bass", "mix", "audio2"), (lane.Mixer, lane.Input, lane.Source, lane.Into, lane.IntoInput));
        Assert.Empty(lane.Sends);
        Assert.Empty(lane.Effects);

        string one = Made(ChainEdits.Add(Song, Context, "mix", 1, "compressor"));
        Assert.Equal("bass", Lane(one, 1).Source);   // the lane is still the instrument, not the effect
        string two = Made(ChainEdits.Add(one, Context, "mix", 1, "reverb"));
        Assert.Equal(["bass-compressor", "bass-reverb"], Lane(two, 1).Effects);
        string moved = Made(ChainEdits.Move(two, Context, "mix", 1, "bass-reverb", -1));
        Assert.Equal(["bass-reverb", "bass-compressor"], Lane(moved, 1).Effects);
        string removed = Made(ChainEdits.Remove(moved, Context, "mix", 1, "bass-reverb"));
        Assert.Equal(["bass-compressor"], Lane(removed, 1).Effects);
        Assert.Empty(Lane(removed, 0).Effects);   // the other lane is untouched
    }

    [Fact]
    public void A_lane_that_reads_a_send_starts_at_the_send_and_an_empty_input_has_no_lane()
    {
        string sent = Song.Replace(
            "master out {",
            "send tap {\n  from beat.audio -> audio1\n}\n\nbus hall {\n  from tap.send -> audio1\n}\n\nmaster out {",
            StringComparison.Ordinal);
        MixerLane lane = MixerLane.Of(Parse(sent), Corpus.Spec, "hall", 0)!;
        Assert.Equal(("tap", "hall"), (lane.Source, lane.Into));
        Assert.Null(MixerLane.Of(Parse(sent), Corpus.Spec, "hall", 1));
        Assert.Null(MixerLane.Of(Parse(sent), Corpus.Spec, "no-such", 0));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_bypass_that_is_put_on_and_taken_off_gives_the_same_text_back(string end)
    {
        string song = Made(ChainEdits.Add(Song, Context, "mix", 1, "reverb")).Replace("  enabled on\n", string.Empty, StringComparison.Ordinal)
            .Replace("\n", end, StringComparison.Ordinal);
        string off = Made(ChainEdits.Enable(song, Context, "bass-reverb", on: false));
        Assert.Contains("enabled off", off, StringComparison.Ordinal);
        Assert.Equal(song, Made(ChainEdits.Enable(off, Context, "bass-reverb", on: true)));
    }

    [Fact]
    public void No_shared_case_of_a_chain_leaves_an_error_that_the_song_did_not_have()
    {
        List<string> wrong = [];
        foreach (SongEditVector v in SongEditVector.All().Where(v => v is { File: "chain.json", Expected: not null }))
        {
            List<string> before = Errors(v.Text), after = Errors(v.Expected!);
            wrong.AddRange(after.Except(before).Select(e => $"{v.Name}: {e}"));
        }

        Assert.Empty(wrong);
    }

    private static List<string> Errors(string text) => [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message)];

    private static MixerLane Lane(string text, int lane) => MixerLane.Of(Parse(text), Corpus.Spec, "mix", lane)!;

    private static string Made(SongEditResult result)
    {
        Assert.Null(result.Error);
        Assert.Empty(Errors(result.Text!));
        return result.Text!;
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);
}
