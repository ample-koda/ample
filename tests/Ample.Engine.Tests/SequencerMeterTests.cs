using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Tests.Instruments;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The bar a sequencer counts in (<see cref="SequencerMeter"/>, SQ-01 to SQ-09 of plan/tracker): in an ample 4 song that is not in 4/4 the notes, bends and formula
/// rows fall on the beats of the bar; an older song and the legacy words keep four quarters squeezed into every bar. The cases are spec-tests/sequencer-meter, which
/// the browser twin reads too.
/// </summary>
[Trait("Category", "Sequencer")]
public sealed class SequencerMeterTests
{
    private const int Rate = 44100;

    private static string Corpus => Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "sequencer-meter", "cases.json");

    public static TheoryData<string> Cases()
    {
        TheoryData<string> data = [];
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Corpus));
        foreach (JsonElement c in json.RootElement.GetProperty("cases").EnumerateArray()) data.Add(c.GetProperty("name").GetString()!);
        return data;
    }

    private static RenderRequest Request(string folder, int ample, string meter, string sequence, string word = "", int bars = 2)
    {
        string indented = string.Join('\n', sequence.TrimEnd('\n').Split('\n').Select(l => "    " + l));
        string song = $"composition \"t\" {{ ample {ample}  tempo 120  meter {meter}  master-seed 7 }}\n\nsequencer s at 1 for {bars} {{\n"
            + (word.Length > 0 ? $"  meter {word}\n" : string.Empty) + $"  sequence {{\n{indented}\n  }}\n}}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        double beats = doc.Project!.BeatsPerBar;
        int perBar = FixedAudio.SamplesPerBar(Rate, 120_000, doc.Project.MeterNumerator, doc.Project.MeterDenominator);
        return new RenderRequest(
            doc.Blocks.Single(b => b.Name == "s"), EngineRig.Spec.Templates["sequencer"], Rate, perBar, 1, bars, Enumerable.Range(1, bars).ToHashSet(),
            new Dictionary<string, byte[]>(), 7, folder)
        {
            AmpleVersion = ample,
            BeatsPerBar = beats,
        };
    }

    private static async Task<short[]> Mix(RenderRequest request)
    {
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "sequencer").RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "mix").Data).Buffer.Left;
    }

    // the frame before the first sound: the attack of a tone starts at zero, so its first frame is silent
    private static int FirstNote(short[] samples) => Array.FindIndex(samples, s => s != 0) - 1;

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Tracker", "SQ-01")]
    [Trait("Tracker", "SQ-02")]
    [Trait("Tracker", "SQ-03")]
    [Trait("Tracker", "SQ-09")]
    public async Task A_tone_starts_at_the_frame_of_its_beat(string name)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Corpus));
        JsonElement c = json.RootElement.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        string word = c.TryGetProperty("word", out JsonElement w) ? w.GetString()! : string.Empty;
        string text = $"sequencer 1\nchannel lead notes wave=square\npattern p bars=1\n  lead {c.GetProperty("row").GetString()}\nplaylist\n  clip p track=1 at=1 for=1\n";
        RenderRequest request = Request(Path.GetTempPath(), c.GetProperty("ample").GetInt32(), c.GetProperty("meter").GetString()!, text, word);
        Assert.Equal(c.GetProperty("samplesPerBar").GetInt32(), request.SamplesPerBar);
        Assert.Equal(c.GetProperty("frame").GetInt32(), FirstNote(await Mix(request)));

        // the live twin of Pulse gathers the same notes
        IStreamingInstrument? twin = SequencerRenderer.TwinOf(request, 0, null);
        Assert.NotNull(twin);
        int[] block = new int[request.BarCount * request.SamplesPerBar * twin!.Channels];
        twin.Render(block, request.BarCount * request.SamplesPerBar, twin.Channels);
        int first = Array.FindIndex(block, v => v != 0) / twin.Channels;
        Assert.InRange(first, c.GetProperty("frame").GetInt32(), c.GetProperty("frame").GetInt32() + 1);
    }

    [Theory]
    [Trait("Tracker", "SQ-04")]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public async Task A_gm_channel_and_a_tone_channel_of_one_pattern_start_together_from_ample_4_on(int ample, bool together)
    {
        string folder = Directory.CreateTempSubdirectory("ample-seq-meter-").FullName;
        try
        {
            File.WriteAllBytes(
                Path.Combine(folder, "tiny.sf2"),
                Sf2Fixture.Build(
                    [("saw", 100, (10u, 90u), 60)],
                    [("lead", [new Sf2Fixture.Zone((Sf2Fixture.SampleId, 0))])],
                    [("Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])]));
            const string Gm = "sequencer 1\nchannel g gm file=tiny.sf2 program=5\npattern p bars=1\n  g 1:1:1:60:100\nplaylist\n  clip p track=1 at=1 for=1\n";
            const string Tone = "sequencer 1\nchannel g notes wave=square\npattern p bars=1\n  g 1:1:1:60:100\nplaylist\n  clip p track=1 at=1 for=1\n";
            int gm = FirstNote(await Mix(Request(folder, ample, "3/4", Gm))), tone = FirstNote(await Mix(Request(folder, ample, "3/4", Tone)));
            Assert.InRange(gm, 22050 - 2, 22050 + 64);   // the attack of the font starts near zero
            Assert.Equal(together ? 22050 : 16537, tone);
            // the bend of the gm note begins with the note: before the note nothing differs from the unbent take
            short[] bent = await Mix(Request(folder, ample, "3/4", Gm.Replace(":60:100", ":60:100;bend=1200", StringComparison.Ordinal)));
            Assert.InRange(FirstNote(bent), 22050 - 2048, 22050 + 64);   // the shift works in frames of a spectrum, which reach a little to both sides of a start
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    [Trait("Tracker", "SQ-05")]
    public void A_formula_row_sees_the_tempo_of_the_song_and_bars_of_its_meter()
    {
        // the tempo the renderer hands on is 60 x quarters x rate / samples per bar: 120 in 3/4, where the old reading gave 160
        int perBar = FixedAudio.SamplesPerBar(Rate, 120_000, 3, 4);
        Assert.Equal(120.0, 60.0 * 3 * Rate / perBar, 6);
        Assert.Equal(160.0, 240.0 * Rate / perBar, 6);
        Assert.True(SequenceRows.TryRead("= 1:0:0.5:60:100 |> repeat(3)", 1_000_000, "120", 3m, out IReadOnlyList<StructuredMidiNote> notes, out string error), error);
        Assert.Equal(3, notes.Count);
        Assert.All(notes, n => Assert.InRange(n.BeatMicrobeats, 0, 2_999_999));
    }

    [Theory]
    [Trait("Tracker", "SQ-06")]
    [InlineData("song")]
    [InlineData("ample-legacy-v0.3.0")]
    [InlineData("ample-legacy-v0.2.2")]
    [Trait("Speed", "Slow")]
    public async Task In_four_quarters_every_word_gives_the_same_bytes(string word)
    {
        const string Text = "sequencer 1\nchannel a notes wave=saw\nchannel b bass\npattern p bars=2\n  a 1:0.333333:1.25:60:100 2:3.5:0.5:64:90;bend=200\n  b 1:0:4:36:100\nplaylist\n"
            + "  clip p track=1 at=1 for=2\n";
        for (int ample = 1; ample <= 4; ample++)
        {
            Assert.Equal(await Mix(Request(Path.GetTempPath(), ample, "4/4", Text)), await Mix(Request(Path.GetTempPath(), ample, "4/4", Text, word)));
        }
    }

    [Theory]
    [Trait("Tracker", "SQ-07")]
    [InlineData(1, SequencerMeter.Legacy)]
    [InlineData(2, SequencerMeter.Legacy)]
    [InlineData(3, SequencerMeter.Legacy030)]
    public void A_migrated_song_keeps_the_bar_of_its_version(int from, string word)
    {
        BlockNode block = new() { Type = "sequencer", Name = "s" };
        SongFacts waltz = new(3.0, [block]), four = new(4.0, [block]);
        BlockNode carried = block, plain = block;
        foreach (UpgradeStep step in AmpleVersions.Steps.Where(s => s.From >= from && s.TouchedTypes.Contains("sequencer")))
        {
            carried = step.Song?.Invoke(carried, waltz) ?? step.Block(carried);
            plain = step.Song?.Invoke(plain, four) ?? step.Block(plain);
        }

        Assert.Equal(word, carried.Parameters.Single(p => p.Name == "meter").Value);
        Assert.False(SequencerMeter.FollowsSong(carried, AmpleVersions.Current));
        Assert.DoesNotContain(plain.Parameters, p => p.Name == "meter");
        Assert.Equal(word == SequencerMeter.Legacy, SequencerMeter.GmLegacy(carried));
    }

    [Theory]
    [Trait("Tracker", "SQ-07")]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("Speed", "Slow")]
    public async Task The_word_a_migration_writes_gives_the_bytes_of_the_old_version(int from)
    {
        const string Text = "sequencer 1\nchannel a notes wave=saw\npattern p bars=2\n  a 1:0.5:1.25:60:100 2:2.5:0.5:64:90;bend=200\nplaylist\n  clip p track=1 at=1 for=2\n";
        short[] old = await Mix(Request(Path.GetTempPath(), from, "3/4", Text));
        string word = from == 3 ? SequencerMeter.Legacy030 : SequencerMeter.Legacy;
        Assert.Equal(old, await Mix(Request(Path.GetTempPath(), from, "3/4", Text, word)));
        Assert.NotEqual(old, await Mix(Request(Path.GetTempPath(), from, "3/4", Text, "song")));
    }

    [Theory]
    [Trait("Tracker", "SQ-08")]
    [InlineData("3/4")]
    [InlineData("7/8")]
    public async Task A_drum_grid_does_not_move(string meter)
    {
        string folder = Directory.CreateTempSubdirectory("ample-seq-meter-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "hit.wav"), Wav.Encode([30000, 0, 0, 0], Rate));
            const string Text = "sequencer 1\nchannel k drum sample=hit.wav\npattern p bars=1\n  k x.x.x.x.x.x.x.x.\nplaylist\n  clip p track=1 at=1 for=1\n";
            Assert.Equal(await Mix(Request(folder, 4, meter, Text, "ample-legacy-v0.3.0")), await Mix(Request(folder, 4, meter, Text)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_migration_dialog_lists_a_sequencer_with_notes_outside_four_quarters()
    {
        static AmpleDocument Song(string meter, string channel, string row) => EngineRig.Parse(
            $"composition \"t\" {{ ample 3  tempo 120  meter {meter}  master-seed 7 }}\nsequencer s at 1 for 1 {{\n  sequence {{\n    sequencer 1\n    channel c {channel}\n"
            + $"    pattern p bars=1\n      c {row}\n    playlist\n      clip p track=1 at=1 for=1\n  }}\n}}\n");
        static int Hits(AmpleDocument doc) => SoundChanges.Rows(doc, 4).Count(r => r.Change.Key == "SequencerMeter.SongFrom");
        Assert.Equal(1, Hits(Song("3/4", "notes", "1:0:1:60:100")));
        Assert.Equal(0, Hits(Song("4/4", "notes", "1:0:1:60:100")));
        Assert.Equal(0, Hits(Song("3/4", "drum sample=hit.wav", "x...x...x...")));
    }
}
