using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the modal block (plan/pulse-live P3): Elements stepped a module block at a time, the resampler over a ring, the low cut and the
/// gain as Build applies them. Every case builds the song and compares the twin's frames with the take, bit for bit (same machine: the module is float,
/// machine-exact as Build), at odd buffer sizes; a loop, a restored place, a knob that does not move and the refusal of the audio inputs.
/// </summary>
public sealed class PulseModalTwinTests
{
    private const int Bars = 3;

    // notes that overlap (voices cycle), a gap (the voices sleep), a note over a bar line, odd lengths, a fine pitch and velocities that move
    private const string Melody = "1:0:1.5:57:70 1:1:1:64:110 1:2.5:0.75:60:40;fine=25 1:3:1:67:127 3:0.25:0.5:52:90 3:2:2:55:100";

    private static string Song(string modal, string extra = "") =>
        P.Header()
        + $"midi-clip tune at 1 for {Bars} {{\n  notes \"{Melody}\"\n}}\n"
        + $"modal bell at 1 for {Bars} {{\n{modal}  from tune.notes -> notes\n{extra}}}\n"
        + "master master {\n  from bell.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, byte[] Notes, short[][] Take);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(doc, P.NotesOf(rig, report, "tune"), P.Take(rig, report, "bell"));
    }

    private static IStreamingInstrument? TwinOf(AmpleDocument doc, byte[] notes)
    {
        BlockNode node = doc.Blocks.Single(b => b.Name == "bell");
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], notes, Ample.Testing.TwinTimings.Sixteen(1, P.Bar, P.Rate, P.Rate), Bars,
            BuildEngine.SongSeed(doc, node), string.Empty);
    }

    private static IStreamingInstrument Twin(Built built) => TwinOf(AmpleVersions.ForBuild(built.Doc), built.Notes) ?? throw new InvalidOperationException("no twin");

    // frames [from, to) in buffers of an odd size
    private static short[][] Play(IStreamingInstrument twin, long from, long to, int buffer = 777)
    {
        short[][] y = [new short[to - from], new short[to - from]];
        int[] chunk = new int[2 * buffer];
        for (long at = from; at < to; at += buffer)
        {
            int n = (int)Math.Min(buffer, to - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at - from + f] = (short)chunk[2 * f];
                y[1][at - from + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    public static TheoryData<string> Shapes => new()
    {
        string.Empty,
        "  model string\n  voices 3\n  brightness 80%\n  space 120%\n  gain -6 dB\n",
        "  model strings\n  voices 2\n  legato on\n  bow 60%\n  strike 20%\n  low-cut 80 Hz\n",
        "  model ominous\n  voices 4\n  blow 50%\n  flow 70%\n  serial 1234\n  bow-speak 40%\n  velocity 30%\n",
        "  voices 8\n  geometry 70%\n  damping 60%\n  position 10%\n  space 0%\n  low-cut 30 Hz\n  gain 6 dB\n",
        "  enabled off\n",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_plays_the_take_bit_for_bit_in_any_buffer_size(string modal)
    {
        Built built = await BuildAsync(Song(modal));
        long length = built.Take[0].LongLength;
        Assert.Equal((long)Bars * P.Bar, length);
        if (!modal.Contains("enabled off", StringComparison.Ordinal)) Assert.Contains(built.Take[0], v => v != 0);
        foreach (int buffer in new[] { 777, 1, 4410 })
        {
            IStreamingInstrument twin = Twin(built);
            Assert.Equal(length, twin.LengthFrames);
            Assert.Equal(2, twin.Channels);
            long to = buffer == 1 ? 20000 : length;
            Assert.Equal(0, P.Differ(Play(twin, 0, to, buffer), built.Take, 0, to));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_loop_plays_the_take_again_and_a_restored_place_goes_on_exactly()
    {
        Built built = await BuildAsync(Song("  voices 3\n  low-cut 50 Hz\n"));
        long length = built.Take[0].LongLength;
        IStreamingInstrument twin = Twin(built);
        Play(twin, 0, length);
        twin.Restart();
        Assert.Equal(0, P.Differ(Play(twin, 0, length, 1001), built.Take, 0, length));

        // a place inside the take: SkipTo alone is approximate (false), the saved place restores the take's state
        ISeekableInstrument seek = (ISeekableInstrument)Twin(built);
        long place = P.Bar + 12345;
        Play(seek, 0, place);
        long[] state = seek.SaveState();
        ISeekableInstrument other = (ISeekableInstrument)Twin(built);
        Assert.False(other.SkipTo(place));
        Assert.True(other.SkipTo(0));
        other.SkipTo(place);
        other.RestoreState(state);
        Assert.Equal(place, other.Position);
        Assert.Equal(0, P.Differ(Play(other, place, length), built.Take, place, length));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_knob_that_does_not_move_keeps_the_take_and_a_moved_knob_reaches_the_sounding_voices()
    {
        Built built = await BuildAsync(Song("  voices 2\n  brightness 40%\n"));
        long length = built.Take[0].LongLength, turn = (2 * P.Bar) + (P.Bar / 16) + 1000;   // just after the note of bar 3 starts
        IStreamingInstrument playing = Twin(built);
        Play(playing, 0, turn);
        IRetunableInstrument same = (IRetunableInstrument)Twin(built);
        Assert.True(same.TakeOver(playing));
        Assert.Equal(turn, same.Position);
        Assert.Equal(0, P.Differ(Play(same, turn, length), built.Take, turn, length));

        // brightness 90%: the note that sounds at the turn changes at once (the module reads its knobs per block); another voice count cannot take over
        Built bright = await BuildAsync(Song("  voices 2\n  brightness 90%\n"));
        IStreamingInstrument before = Twin(built);
        Play(before, 0, turn);
        IRetunableInstrument moved = (IRetunableInstrument)Twin(bright);
        Assert.True(moved.TakeOver(before));
        short[][] heard = Play(moved, turn, turn + 4000);
        Assert.True(heard[0].Max(x => Math.Abs((int)x)) > 100, "the turn must fall where a note sounds");
        Assert.NotEqual(0, P.Differ(heard, built.Take, turn, turn + 4000));
        Built three = await BuildAsync(Song("  voices 3\n  brightness 40%\n"));
        IStreamingInstrument other = Twin(built);
        Play(other, 0, turn);
        Assert.False(((IRetunableInstrument)Twin(three)).TakeOver(other));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_live_note_sounds_beside_the_take()
    {
        Built built = await BuildAsync(Song("  voices 4\n"));
        IStreamingInstrument twin = Twin(built);
        long gap = (2 * P.Bar) + 100;   // bar 2 is empty in the take, the tail of bar 1 is quiet by then
        twin.Render(new int[2 * 4096], 1, 2);
        ((ISeekableInstrument)twin).SkipTo(gap);
        Assert.True(twin.NoteOn(72, 120));
        short[][] y = Play(twin, gap, gap + 8000);
        Assert.Contains(y[1], v => Math.Abs((int)v) > 500);
        twin.NoteOff(72);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_modal_that_reads_an_audio_input_plays_its_take_with_the_reason()
    {
        string song = P.Header()
            + $"midi-clip tune at 1 for {Bars} {{\n  notes \"{Melody}\"\n}}\n"
            + $"synth breath at 1 for {Bars} {{\n  from tune.notes -> notes\n}}\n"
            + $"modal bell at 1 for {Bars} {{\n  from tune.notes -> notes\n  from breath.audio -> blow-in\n}}\n"
            + "master master {\n  from bell.audio -> audio\n}\n";
        Built built = await BuildAsync(song);
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "bell");
        Assert.Null(TwinOf(built.Doc, built.Notes));
        Assert.Equal("its blow-in, strike-in or fm-in is not read live", StreamingInstruments.TakeReason(node, null));

        // without the input it is live; the segment modes play its take until its key is audited
        BlockNode plain = EngineRig.Parse(Song(string.Empty)).Blocks.Single(b => b.Name == "bell");
        Assert.Null(StreamingInstruments.TakeReason(plain, null));
        Assert.Equal("the exact key of a modal is not audited", Ample.Engine.Segments.SegmentPlanner.TakeReason(plain, null));
    }

    [Fact]
    public void Model_modal_with_more_than_one_voice_plays_its_take_live_and_the_other_models_do_not()
    {
        string? Why(string extra) => StreamingInstruments.LiveLoadReason(EngineRig.Parse(Song(extra)).Blocks.Single(b => b.Name == "bell"));
        Assert.Null(Why(string.Empty));   // the default: model modal, 1 voice
        Assert.Null(Why("  voices 1\n"));
        Assert.Contains("2 voices", Why("  voices 2\n"), StringComparison.Ordinal);
        Assert.NotNull(Why("  model modal\n  voices 8\n"));
        foreach (string model in new[] { "string", "strings", "ominous" }) Assert.Null(Why($"  model {model}\n  voices 8\n"));
        Assert.Null(StreamingInstruments.TakeReason(EngineRig.Parse(Song("  voices 4\n")).Blocks.Single(b => b.Name == "bell"), "."));   // the segments still play it
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_twin_makes_no_garbage_once_it_plays()
    {
        Built built = await BuildAsync(Song("  voices 3\n  low-cut 50 Hz\n  space 80%\n"));
        IStreamingInstrument twin = Twin(built);
        int[] work = new int[2 * 480];
        for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);   // the first second: tables and voices are made
        Assert.Null(AudioThreadBytes.Steady(200, _ => twin.Render(work, 480, 2)));
    }
}
