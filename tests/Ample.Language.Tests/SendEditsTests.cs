using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The sends of a mixer lane (<see cref="SendEdits"/>) and the key input of a block (<see cref="KeyEdits"/>): how they are read, and that the edits leave a song that builds.</summary>
public sealed class SendEditsTests
{
    private const string Song = "composition \"mix\" { ample 1  tempo 100  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "drums bass at 1 for 4 {\n  pattern hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "mixer mix {\n  inputs 2\n  gains \"0 -3\"\n  from beat.audio -> audio1\n  from bass.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    [Fact]
    public void A_send_is_read_from_its_lane_and_a_second_lane_shares_the_bus()
    {
        string first = Set(Song, 1, "reverb", -12);
        AmpleDocument doc = Parse(first);
        MixerLane lane = MixerLane.Of(doc, Corpus.Spec, "mix", 1)!;
        Assert.Equal("bass", lane.Source);   // the strip is still the instrument
        Assert.Equal(["bass-send-reverb"], lane.Sends);
        Assert.Equal(("bass-send-reverb", -12), SendEdits.Of(doc, lane, "reverb"));
        Assert.Equal(("bass-send-reverb", -7.5), SendEdits.Of(Parse(SendEdits.Level(first, Context, "mix", 1, "reverb", -7.5).Text!), lane, "reverb"));   // a level with decimals is read whole
        Assert.Null(SendEdits.Of(doc, lane, "delay"));
        Assert.Equal("reverb-bus", MixerLane.Of(doc, Corpus.Spec, "mix", 2)!.Source);   // the return lane is named after the bus

        string second = Set(first, 0, "reverb", -6);
        Assert.Single(Parse(second).Blocks, b => b.Type == "bus");
        Assert.Same(Song, SendEdits.Level(Song, Context, "mix", 1, "delay", SendEdits.OffDb).Text);   // off with no send: nothing to write
    }

    [Fact]
    public void An_effect_added_after_a_send_goes_in_front_of_the_send()
    {
        string made = ChainEdits.Add(Set(Song, 1, "reverb", -12), Context, "mix", 1, "compressor").Text!;
        MixerLane lane = MixerLane.Of(Parse(made), Corpus.Spec, "mix", 1)!;
        Assert.Equal(["bass-compressor"], lane.Effects);
        Assert.Equal(["bass-send-reverb"], lane.Sends);
        Assert.Empty(Errors(made));
    }

    [Fact]
    public void A_key_is_read_with_the_blocks_that_can_drive_it()
    {
        const string More = "midi-clip tune at 1 for 1 {\n  notes \"1:0:1:60\"\n}\n\n"
            + "compressor squash {\n  from bass.audio -> audio\n  from beat.audio -> key\n}\n\n";
        string keyed = Song.Replace("mixer mix {", More + "mixer mix {", StringComparison.Ordinal);
        AmpleDocument doc = Parse(keyed);
        Assert.True(KeyEdits.Has(Corpus.Spec.Templates["compressor"]));
        Assert.False(KeyEdits.Has(Corpus.Spec.Templates["duck"]));
        Assert.Equal("beat", KeyEdits.Current(doc, "squash"));
        Assert.Null(KeyEdits.Current(doc, "mix"));
        Assert.DoesNotContain(KeyEdits.Candidates(doc, Corpus.Spec, "squash"), c => c.Block is "squash" or "tune");   // not itself, and nothing without sound
        Assert.Contains(("beat", "audio"), KeyEdits.Candidates(doc, Corpus.Spec, "squash"));
    }

    [Fact]
    public void No_shared_case_leaves_an_error_that_the_song_did_not_have()
    {
        List<string> wrong = [];
        foreach (SongEditVector v in SongEditVector.All().Where(v => v is { File: "send.json" or "key.json", Expected: not null }))
        {
            wrong.AddRange(Errors(v.Expected!).Except(Errors(v.Text)).Select(e => $"{v.Name}: {e}"));
        }

        Assert.Empty(wrong);
    }

    private static string Set(string text, int lane, string kind, int level)
    {
        SongEditResult result = SendEdits.Level(text, Context, "mix", lane, kind, level);
        Assert.Null(result.Error);
        Assert.Empty(Errors(result.Text!));
        return result.Text!;
    }

    private static List<string> Errors(string text) => [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message)];

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);
}
