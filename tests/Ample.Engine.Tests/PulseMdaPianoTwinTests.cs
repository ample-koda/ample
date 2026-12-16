using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the mda-piano block (plan/pulse-live P3): the stepper Build runs, a buffer at a time, then the gain as Build applies it. Every
/// case builds the song and compares the twin's frames with the take, bit for bit (the arithmetic is single-precision float in the same order, and exp and
/// the logarithm are DeterministicMath), at odd buffer sizes; a loop, a restored place, a knob that does not move and one that does, and a live note.
/// </summary>
public sealed class PulseMdaPianoTwinTests
{
    private const int Bars = 3;

    // notes that overlap, a gap (the voices fade below the silence level and go), low and high notes (no release from 94), odd lengths, velocities that move
    private const string Melody = "1:0:1.5:33:70 1:1:1:64:110 1:2.5:0.75:60:20 1:3:1:96:127 1:3:1:40:50 3:0.25:0.5:52:90 3:2:2:79:100";

    private static string Song(string piano, string extra = "") =>
        P.Header()
        + $"midi-clip tune at 1 for {Bars} {{\n  notes \"{Melody}\"\n}}\n"
        + $"mda-piano bell at 1 for {Bars} {{\n{piano}  from tune.notes -> notes\n{extra}}}\n"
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

    private static IStreamingInstrument Twin(Built built) => TwinOf(built.Doc, built.Notes) ?? throw new InvalidOperationException("no twin");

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
        "  decay 90 %\n  release 80 %\n  hardness 20 %\n  muffle 30 %\n  gain -6 dB\n",
        "  polyphony 0 %\n  velocity-hardness 90 %\n  velocity-muffle 80 %\n  sensitivity 10 %\n  width 100 %\n",
        "  tune 23 cents\n  detune 80 %\n  stretch 90 %\n  rounding nearest\n  gain 6 dB\n",
        "  enabled off\n",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task The_twin_plays_the_take_bit_for_bit_in_any_buffer_size(string piano)
    {
        Built built = await BuildAsync(Song(piano));
        long length = built.Take[0].LongLength;
        Assert.Equal((long)Bars * P.Bar, length);
        if (!piano.Contains("enabled off", StringComparison.Ordinal)) Assert.Contains(built.Take[0], v => v != 0);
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
    public async Task A_loop_plays_the_take_again_and_a_restored_place_goes_on_exactly()
    {
        Built built = await BuildAsync(Song("  decay 70 %\n  width 80 %\n"));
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
    public async Task A_knob_that_does_not_move_keeps_the_take_and_a_moved_knob_reaches_the_next_notes()
    {
        Built built = await BuildAsync(Song("  release 40 %\n"));
        long length = built.Take[0].LongLength, turn = P.Bar / 2;
        IStreamingInstrument playing = Twin(built);
        Play(playing, 0, turn);
        IRetunableInstrument same = (IRetunableInstrument)Twin(built);
        Assert.True(same.TakeOver(playing));
        Assert.Equal(turn, same.Position);
        Assert.Equal(0, P.Differ(Play(same, turn, length), built.Take, turn, length));

        // release 95 %: the notes released after the turn ring shorter; the piano that sounds is taken over, not started again
        Built moved = await BuildAsync(Song("  release 95 %\n"));
        IStreamingInstrument before = Twin(built);
        Play(before, 0, turn);
        IRetunableInstrument after = (IRetunableInstrument)Twin(moved);
        Assert.True(after.TakeOver(before));
        short[][] heard = Play(after, turn, length);
        Assert.NotEqual(0, P.Differ(heard, built.Take, turn, length));
    }

    [Fact]
    public async Task A_live_note_sounds_beside_the_take()
    {
        Built built = await BuildAsync(Song(string.Empty));
        long gap = (2 * P.Bar) + 100;
        IStreamingInstrument quiet = Twin(built);
        ((ISeekableInstrument)quiet).SkipTo(gap);
        short[][] without = Play(quiet, gap, gap + 8000);
        IStreamingInstrument twin = Twin(built);
        ((ISeekableInstrument)twin).SkipTo(gap);
        Assert.True(twin.NoteOn(72, 120));
        short[][] y = Play(twin, gap, gap + 8000);
        Assert.Contains(y[1], v => Math.Abs((int)v) > 500);
        Assert.NotEqual(0, P.Differ(y, without, 0, 8000));
        twin.NoteOff(72);
        Assert.Null(StreamingInstruments.TakeReason(built.Doc.Blocks.Single(b => b.Name == "bell"), null));
    }

    [Fact]
    public async Task The_twin_makes_no_garbage_once_it_plays()
    {
        Built built = await BuildAsync(Song(string.Empty));
        IStreamingInstrument twin = Twin(built);
        int[] work = new int[2 * 480];
        for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 200; k++) twin.Render(work, 480, 2);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
