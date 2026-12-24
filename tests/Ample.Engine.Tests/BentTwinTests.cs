using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A bend of the notes on a live instrument (<see cref="BentInstrument"/>): Build bends the whole take of the block after it is rendered, and the live twin gives the same samples
/// while it plays, for a note in one bar, a note over the bar line and the bend curve of a clip.
/// </summary>
public sealed class BentTwinTests
{
    private const int Bars = 3;

    // a glide in one bar, one over the bar line (one bend from ample 4 on), a straight note and a glide down
    private const string Notes = "1:0:1.5:60:100;bend=300 1:3:1:64:90;bend=200;tie=1 2:0:1:64:90;bend=200;tie=1 2:2:1:67:110 3:0:2:55:80;bend=-700";

    private static string Song(string type, string body, string clip = "", int version = 4) =>
        $"composition \"plan\" {{ ample {version}{(version > 2 ? "  takes 16" : "")}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip tune at 1 for {Bars} {{\n{clip}  notes \"{Notes}\"\n}}\n"
        + $"{type} keys at 1 for {Bars} {{\n{body}  from tune.notes -> notes\n}}\n"
        + "master master {\n  from keys.audio -> audio\n}\n";

    private static string InMeter(string type, string meter, int bars, string notes, string line = "") =>
        $"composition \"plan\" {{ ample 4  takes 16  tempo 120  {meter}  master-seed 7 }}\n"
        + $"midi-clip tune at 1 for {bars} {{\n{line}  notes \"{notes}\"\n}}\n"
        + $"{type} keys at 1 for {bars} {{\n{(type == "synth" ? "  wave saw\n" : "")}  from tune.notes -> notes\n}}\n"
        + "master master {\n  from keys.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, byte[] Notes, short[][] Keys);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(AmpleVersions.ForBuild(doc), P.NotesOf(rig, report, "tune"), P.Take(rig, report, "keys"));
    }

    private static IStreamingInstrument Twin(Built built, int bars = Bars, double beats = 4)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "keys");
        StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, (int)(P.Bar * beats / 4), P.Rate, P.Rate) with { AmpleVersion = 4, BeatsPerBar = beats };
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], built.Notes, timing, bars,
            BuildEngine.RenderSeed(built.Doc, node), string.Empty) ?? throw new InvalidOperationException("no twin");
    }

    private static short[][] Play(IStreamingInstrument twin, long frames, int buffer = 777)
    {
        short[][] y = [new short[frames], new short[frames]];
        int[] chunk = new int[2 * buffer];
        for (long at = 0; at < frames; at += buffer)
        {
            int n = (int)Math.Min(buffer, frames - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++) (y[0][at + f], y[1][at + f]) = ((short)chunk[2 * f], (short)chunk[(2 * f) + 1]);
        }

        return y;
    }

    [Theory]
    [InlineData("synth", "  wave saw\n")]
    [InlineData("synth", "  osc 1 { wave saw }\n")]
    [InlineData("bass", "")]
    [InlineData("piano", "")]
    [InlineData("modal", "")]
    [InlineData("macro", "")]
    [InlineData("physical", "")]
    [InlineData("miauw", "")]
    [InlineData("mda-piano", "")]
    [InlineData("mda-epiano", "")]
    [InlineData("mda-dx10", "")]
    [InlineData("opl", "")]
    public async Task A_live_instrument_bends_its_notes_as_the_take_is_bent(string type, string body)
    {
        Built built = await BuildAsync(Song(type, body));
        long length = built.Keys[0].LongLength;
        IStreamingInstrument twin = Twin(built);
        Assert.Equal(type, twin.BlockType);
        Assert.Equal(length, twin.LengthFrames);
        Assert.Equal(0, P.Differ(Play(twin, length), built.Keys, 0, length));
        twin.Restart();
        Assert.Equal(0, P.Differ(Play(twin, 60_000, 64), built.Keys, 0, 60_000));   // a lap later, in other buffers
        Assert.Contains(built.Keys[0], v => v != 0);
    }

    [Theory]
    [InlineData("  bend auto(1:0, 2:100, 4:-50)\n  bend_range 3\n", 4)]   // the curve of the whole clip beside the bends of the notes
    [InlineData("", 3)]                                                     // an older song: the bend begins again after the bar line
    public async Task The_curve_of_the_clip_and_the_reading_of_an_older_song_are_followed_too(string clip, int version)
    {
        Built built = await BuildAsync(Song("synth", "  wave saw\n", clip, version));
        long length = built.Keys[0].LongLength;
        Assert.Equal(0, P.Differ(Play(Twin(built), length), built.Keys, 0, length));
    }

    // the same music in bars of another length: every note and every bend stand at the same moment, so the sound is the same
    [Theory]
    [InlineData("synth", "meter 3/4", 4, 3, "1:1:1:60:100;bend=300 2:2:1:64:90;bend=-200 3:0:2:67:90;bend=500", "1:1:1:60:100;bend=300 2:1:1:64:90;bend=-200 2:2:2:67:90;bend=500", 3)]
    [InlineData("mda-piano", "meter 3/4", 4, 3, "1:1:1:60:100;bend=300 2:2:1:64:90;bend=-200", "1:1:1:60:100;bend=300 2:1:1:64:90;bend=-200", 3)]
    [InlineData("synth", "meter 7/8", 8, 3.5, "1:1:1:60:100;bend=300 2:1.5:1:64:90;bend=-200 3:1:2:67:90;bend=500", "1:1:1:60:100;bend=300 2:1:1:64:90;bend=-200 3:0:2:67:90;bend=500", 7)]
    [InlineData("synth", "meter 4/4  meter 3/4 at 2", 5, 0, "1:1:1:60:100;bend=300 2:1:1:64:90;bend=-200 3:1:2:67:90;bend=500",
        "1:1:1:60:100;bend=300 2:1:1:64:90;bend=-200 3:0:2:67:90;bend=500", 4)]
    public async Task A_bend_lies_on_its_note_in_every_meter(string type, string meter, int bars, double beats, string notes, string inFour, int fourBars)
    {
        Built other = await BuildAsync(InMeter(type, meter, bars, notes)), four = await BuildAsync(InMeter(type, "meter 4/4", fourBars, inFour));
        long length = four.Keys[0].LongLength;
        Assert.Equal(length, other.Keys[0].LongLength);
        Assert.Equal(0, P.Differ(other.Keys, four.Keys, 0, length));
        if (beats > 0) Assert.Equal(0, P.Differ(Play(Twin(other, bars, beats), length), other.Keys, 0, length));   // with later meters the live side plays the take
    }

    [Fact]
    public async Task The_old_word_keeps_the_old_place_and_the_live_twin_follows_it()
    {
        const string Notes34 = "1:1:1:60:100;bend=300 2:2:1:64:90;bend=-200";
        Built now = await BuildAsync(InMeter("synth", "meter 3/4", 4, Notes34)), old = await BuildAsync(InMeter("synth", "meter 3/4", 4, Notes34, "  bends ample-legacy-v0.3.1\n"));
        long length = old.Keys[0].LongLength;
        Assert.NotEqual(0, P.Differ(now.Keys, old.Keys, 0, length));
        Assert.Equal(0, P.Differ(Play(Twin(old, 4, 3), length), old.Keys, 0, length));
    }

    [Theory]
    [InlineData("synth", "  wave saw\n  cutoff 900\n")]
    [InlineData("mda-epiano", "")]
    public async Task A_start_in_the_middle_from_the_saved_state_is_the_take(string type, string body)
    {
        Built built = await BuildAsync(Song(type, body));
        foreach (long place in new[] { 0L, 100, P.Bar - 301, P.Bar + 6400, (2 * P.Bar) + 40_001 })
        {
            ISeekableInstrument one = (ISeekableInstrument)Twin(built), two = (ISeekableInstrument)Twin(built), again = (ISeekableInstrument)Twin(built);
            Play(one, place, 1000);
            Play(two, place, 313);
            long[] state = one.SaveState();
            Assert.Equal(state, two.SaveState());   // the buffers are no part of it
            if (!again.SkipTo(place)) again.RestoreState(state);
            Assert.Equal(place, again.Position);
            Assert.Equal(0, P.Differ(Play(again, 30_000, 513), built.Keys, place, place + 30_000));
        }
    }

    [Fact]
    public async Task A_note_that_is_played_live_is_not_bent_by_the_clip()
    {
        Built built = await BuildAsync(Song("synth", "  wave saw\n"));
        IStreamingInstrument twin = Twin(built), plain = Twin(built with { Notes = "{\"ppq\":1000000,\"notes\":[]}"u8.ToArray() });
        Assert.True(twin.NoteOn(72, 100));
        Assert.True(plain.NoteOn(72, 100));
        int[] both = new int[2 * 4000], alone = new int[2 * 4000];
        twin.Render(both, 4000, 2);
        plain.Render(alone, 4000, 2);
        for (int f = 0; f < 4000; f++) Assert.Equal(built.Keys[0][f] + alone[2 * f], both[2 * f]);
        Assert.Contains(alone, v => v != 0);
    }
}
