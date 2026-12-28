using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Storage.Takes;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 1 of plan/pulse/segments-on-demand.md: the proof of concept of a segment on demand on the chain synth -> delay -> reverse -> reverb. The song is built
/// once by Build; then one range [s, e) of the reverb's take is made from the synth's take alone, with the existing twins and the range contract of each stage
/// (delay and reverb: L, a warm-up before the range; reverse: G, the mirrored range of its whole input), and compared bit for bit with Build's take.
/// A checkpoint is emulated by running a twin from the start of its input (phase 3 adds a saved state); a shorter warm-up shows the residual.
/// </summary>
[Collection("Performance")]   // alone: it takes gigabytes
public sealed class PulseSegmentPocTests(ITestOutputHelper output)
{
    private const int Rate = 44100;
    private const int Bar = 88200;   // a bar at 120 BPM

    private static string Song(int bars) =>
        "composition \"poc\" { ample 1  tempo 120  master-seed 7 }\n"
        + $"midi-clip chords at 1 for {bars} {{\n  chords Am F C G\n}}\n"
        + $"bass synth at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
        + "reverse back {\n  from echo.audio -> audio\n}\n"
        + "reverb room {\n  from back.audio -> audio\n}\n"
        + "master master {\n  from room.audio -> audio\n}\n";

    // the block's own value, else the template's default (as FuseParameters reads it for the live chain)
    private static Func<string, string> Text(string type, params (string Name, string Value)[] own)
    {
        EngineRig.Spec.Templates.TryGetValue(type, out Ample.Language.TemplateSpec? template);
        return name => own.FirstOrDefault(p => p.Name == name).Value ?? template?.Parameters.GetValueOrDefault(name) ?? string.Empty;
    }

    // the channels of a take as Build wrote them (one for a mono take)
    private static short[][] TakeOf(EngineRig rig, BuildReport report, string block)
    {
        TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        byte[] b = ms.ToArray();
        int channels = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(22));
        int at = 12;
        while (Encoding.ASCII.GetString(b, at, 4) != "data") at += 8 + BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4));
        int frames = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4)) / (2 * channels);
        short[][] x = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) x[c][f] = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(at + 8 + (2 * ((f * channels) + c))));
        }

        return x;
    }

    // a twin run over input frames [from, to) of a take; the output of the range, per channel (frames before 0 or past the end are silence)
    private static short[][] RunTwin(string type, Func<string, string> text, short[][] input, long from, long to)
    {
        IStreamingEffect twin = StreamingEffects.Create(type, text, Rate, 2, input.Length == 1) ?? throw new InvalidOperationException("no twin for " + type);
        int n = (int)(to - from);
        int[] buffer = new int[2 * n];
        for (int f = 0; f < n; f++)
        {
            long i = from + f;
            bool inside = i >= 0 && i < input[0].Length;
            buffer[2 * f] = inside ? input[0][i] : 0;
            buffer[(2 * f) + 1] = inside ? input[^1][i] : 0;
        }

        for (int at = 0; at < n; at += 377) twin.Process(buffer.AsSpan(2 * at, 2 * Math.Min(377, n - at)), Math.Min(377, n - at));
        return [[.. Enumerable.Range(0, n).Select(f => (short)buffer[2 * f])], [.. Enumerable.Range(0, n).Select(f => (short)buffer[(2 * f) + 1])]];
    }

    private static short[][] Slice(short[][] x, long from, long to) => [.. x.Select(c => c.AsSpan((int)from, (int)(to - from)).ToArray())];

    private static short[][] Mirror(short[][] x) => [.. x.Select(c => c.Reverse().ToArray())];

    /// <summary>One range of the reverb's take, made from the synth's take through the range contracts of the chain.</summary>
    /// <returns>The range, the frames of the synth's take the twins read, and how long it took.</returns>
    private static (short[][] Range, long Read, double Ms) Segment(short[][] synth, long reverseLength, long s, long e, long warmDelay, long warmReverb)
    {
        Stopwatch clock = Stopwatch.StartNew();
        Func<string, string> delay = Text("delay", ("time", "250 ms"), ("feedback", "35 %"));
        Func<string, string> reverb = Text("reverb");
        // reverb (L): its input [s - w, e); a negative start is silence before the take, which is how Build begins too
        long rs = Math.Max(0, s - warmReverb);
        // reverse (G): its output [rs, e) is its input [N - e, N - rs) read backwards
        long ds = reverseLength - e, de = reverseLength - rs;
        // delay (L): its input [ds - w, de) of the synth's take
        long ss = Math.Max(0, ds - warmDelay);
        short[][] echoed = RunTwin("delay", delay, synth, ss, de);
        short[][] echoRange = Slice(echoed, ds - ss, de - ss);
        short[][] reverbIn = Mirror(echoRange);
        short[][] room = RunTwin("reverb", reverb, reverbIn, 0, reverbIn[0].Length);
        clock.Stop();
        return (Slice(room, s - rs, e - rs), de - ss, clock.Elapsed.TotalMilliseconds);
    }

    private static (int Differ, int Worst) Compare(short[][] got, short[][] want)
    {
        int differ = 0, worst = 0;
        for (int c = 0; c < 2; c++)
        {
            short[] g = got[Math.Min(c, got.Length - 1)], w = want[Math.Min(c, want.Length - 1)];
            for (int i = 0; i < w.Length; i++)
            {
                int d = Math.Abs(g[i] - w[i]);
                if (d == 0) continue;
                differ++;
                worst = Math.Max(worst, d);
            }
        }

        return (differ, worst);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(300)]   // ten minutes at 120 BPM
    [Trait("Speed", "Slow")]
    public async Task A_range_of_the_chain_is_the_builds_range_when_each_stage_starts_from_its_checkpoint(int bars)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Stopwatch build = Stopwatch.StartNew();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song(bars)));
        build.Stop();
        short[][] synth = TakeOf(rig, report, "synth");
        short[][] room = TakeOf(rig, report, "room");
        long reverseLength = TakeOf(rig, report, "back")[0].Length;
        Assert.Equal(reverseLength, TakeOf(rig, report, "echo")[0].Length);
        Assert.Equal(room[0].Length, reverseLength);   // H2 for this chain: every stage keeps the length of its input
        output.WriteLine($"{bars} bars: build {build.Elapsed.TotalMilliseconds:0} ms; takes {synth[0].Length} frames "
            + $"(bars x spb = {(long)bars * Bar}); synth {synth.Length} ch, room {room.Length} ch");

        long s = (bars / 2L) * Bar, e = s + Bar;   // one bar in the middle of the song
        short[][] want = Slice(room, s, e);

        // the checkpoint, emulated: every stage runs from the start of its input
        (short[][] exact, long read, double ms) = Segment(synth, reverseLength, s, e, long.MaxValue / 4, long.MaxValue / 4);
        (int differ, int worst) = Compare(exact, want);
        output.WriteLine($"  checkpoint: {differ} samples differ (worst {worst}); read {read} frames for {e - s} ({(double)read / (e - s):0.0}x), {ms:0} ms");
        Assert.Equal(0, differ);

        // a warm-up instead of a checkpoint: the residual per length
        foreach (double seconds in new[] { 0.0, 0.5, 2, 6, 12 })
        {
            long w = (long)(seconds * Rate);
            (short[][] got, long r, double t) = Segment(synth, reverseLength, s, e, w, w);
            (int d, int worst2) = Compare(got, want);
            output.WriteLine($"  warm-up {seconds,4:0.0} s: {d} samples differ (worst {worst2}); read {r} frames ({(double)r / (e - s):0.0}x), {t:0} ms");
        }
    }
}
