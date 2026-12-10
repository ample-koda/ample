using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The talkbox in Pulse: the segment planner plays it with the twin and the take of its modulator as the key, bit for bit with Build for any range; with level
/// matched the planner measures the level of the whole voice on the modulator's take (as Build does) first. The live twin without that measurement (level matched,
/// an approximation) estimates the level from the voice heard so far: its residual is measured here and stated in the matrix.
/// </summary>
public sealed class PulseTalkBoxTwinTests(ITestOutputHelper output)
{
    private const int Bar = P.Bar, Bars = 6;
    private const string Chords = "Am F C G Dm E";

    // carrier: a synth; voice: a piano that plays the same chords, quiet in the first bars and loud later (the level of the whole voice is not the level of its start)
    private static string Song(string extra) => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords {Chords}\n}}\n"
        + "midi-clip soft at 1 for 3 {\n  notes \"1:0:4:57:30 2:0:4:60:30 3:0:4:64:30\"\n}\n"
        + "midi-clip loud at 4 for 3 {\n  notes \"1:0:4:57:120 2:0:2:60:120 2:2:2:67:110 3:0:4:64:127\"\n}\n"
        + $"synth lead at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "piano talk1 at 1 for 3 {\n  from soft.notes -> notes\n}\n"
        + "piano talk2 at 4 for 3 {\n  from loud.notes -> notes\n}\n"
        + "mixer voice {\n  from talk1.audio -> audio1\n  from talk2.audio -> audio2\n}\n"
        + $"talkbox box {{\n{extra}  from lead.audio -> audio\n  from voice.audio -> modulator\n}}\n"
        + "master master {\n  from box.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Box, short[][] Carrier, short[][] Voice, short[][] Master);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        foreach (string clip in new[] { "chords", "soft", "loud" }) notes[clip] = P.NotesOf(rig, report, clip);
        return new Built(doc, notes, P.Take(rig, report, "box"), P.Take(rig, report, "lead"), P.Take(rig, report, "voice"), P.Take(rig, report, "master"));
    }

    private static Func<string, string> TextOf(Built built)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "box");
        TemplateSpec template = EngineRig.Spec.Templates["talkbox"];
        return n => node.Parameters.LastOrDefault(p => p.Name == n)?.Value ?? template.Parameters.GetValueOrDefault(n) ?? string.Empty;
    }

    // the twin over the take in buffers of an odd size, the voice as its key at the same frames
    private static short[][] Play(IStreamingEffect twin, Built built, long from, long to, int buffer = 777)
    {
        short[][] y = [new short[to - from], new short[to - from]];
        int[] chunk = new int[2 * buffer], key = new int[2 * buffer];
        ((IKeyedStreamingEffect)twin).KeyFrames = built.Voice[0].LongLength;
        for (long at = from; at < to; at += buffer)
        {
            int n = (int)Math.Min(buffer, to - at);
            for (int f = 0; f < n; f++)
            {
                for (int c = 0; c < 2; c++)
                {
                    chunk[(2 * f) + c] = built.Carrier[c][at + f];
                    key[(2 * f) + c] = at + f < built.Voice[c].Length ? built.Voice[c][at + f] : 0;
                }
            }

            ((IKeyedStreamingEffect)twin).Process(chunk.AsSpan(0, 2 * n), key.AsSpan(0, 2 * n), n, at);
            for (int f = 0; f < n; f++)
            {
                y[0][at - from + f] = (short)chunk[2 * f];
                y[1][at - from + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    private static float? BuildGain(Built built)
    {
        float[] mono = new float[built.Voice[0].Length];
        for (int i = 0; i < mono.Length; i++) mono[i] = (float)(VocoderRenderer.VoiceOf(built.Voice[0][i], built.Voice[1][i], true) / 32768.0);
        return TalkBox.MatchGain(mono, P.Rate);
    }

    public static TheoryData<string> Shapes => new()
    {
        string.Empty,
        "  level raw\n",
        "  level raw\n  limit on\n  ceiling 6 dB\n",
        "  swap on\n  quality 60%\n  gain -3 dB\n",
        "  wet 70%\n  dry 30%\n  limit on\n",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task The_planner_plays_a_talkbox_bit_for_bit_for_any_range(string extra)
    {
        Built built = await BuildAsync(Song(extra));
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart);
        long length = built.Box[0].LongLength;
        Assert.Equal(length, planner.Length("box"));
        Assert.Equal(0, P.Differ(planner.Range("box", 0, length), built.Box, 0, length));
        (long A, long B)[] ranges = [(Bar * 3 + 1234, Bar * 4 + 1234), (Bar * 2 - 5, Bar * 2 + 7), (Bar * 5, length)];
        foreach ((long a, long b) in ranges) Assert.Equal(0, P.Differ(planner.Range("box", a, b), built.Box, a, b));
        Assert.Equal(0, P.Differ(planner.Range("master", Bar * 3, Bar * 5), built.Master, Bar * 3, Bar * 5));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task The_measured_twin_is_the_take_and_a_raw_twin_needs_no_measurement(string extra)
    {
        Built built = await BuildAsync(Song(extra));
        Func<string, string> text = TextOf(built);
        long length = built.Box[0].LongLength;
        IStreamingEffect measured = StreamingEffects.TalkBoxMeasured(text, P.Rate, 2, BuildGain(built))!;
        Assert.True(measured.Exact);
        Assert.Equal(0, P.Differ(Play(measured, built, 0, length), built.Box, 0, length));
        IStreamingEffect? plain = StreamingEffects.Create("talkbox", text, P.Rate, 2, keyed: true);
        bool raw = extra.Contains("level raw", StringComparison.Ordinal);
        Assert.Equal(raw, plain is not null);   // level matched without a measurement: no exact twin
        if (plain is not null) Assert.Equal(0, P.Differ(Play(plain, built, 0, length, 1001), built.Box, 0, length));
        Assert.Null(StreamingEffects.Create("talkbox", text, P.Rate, 2, keyed: false));   // no voice: Build refuses the block
    }

    [Fact]
    public async Task The_estimated_level_is_an_approximation_whose_residual_is_stated()
    {
        Built built = await BuildAsync(Song(string.Empty));
        Func<string, string> text = TextOf(built);
        long length = built.Box[0].LongLength;
        IStreamingEffect estimate = StreamingEffects.Create("talkbox", text, P.Rate, 2, keyed: true, approximate: true)!;
        Assert.False(estimate.Exact);
        short[][] got = Play(estimate, built, 0, length);

        // the level per bar against Build's, in dB: the soft first bars are brought up by their own level, not by the level of the whole voice
        double worst = 0;
        for (int bar = 0; bar < Bars; bar++)
        {
            double want = 0, have = 0;
            for (long i = (long)bar * Bar; i < Math.Min(length, (bar + 1L) * Bar); i++)
            {
                want += (double)built.Box[0][i] * built.Box[0][i];
                have += (double)got[0][i] * got[0][i];
            }

            double db = 10 * Math.Log10((have + 1) / (want + 1));
            output.WriteLine($"bar {bar + 1}: estimated level {db:+0.00;-0.00} dB against Build");
            worst = Math.Max(worst, Math.Abs(db));
        }

        Assert.InRange(worst, 0.01, 12);   // it differs (it is an estimate) and stays within the bound the matrix states
    }

    [Fact]
    public async Task The_twin_makes_no_garbage_while_it_plays()
    {
        Built built = await BuildAsync(Song(string.Empty));
        Func<string, string> text = TextOf(built);
        foreach (IStreamingEffect twin in new[]
        {
            StreamingEffects.TalkBoxMeasured(text, P.Rate, 2, BuildGain(built))!,
            StreamingEffects.Create("talkbox", text, P.Rate, 2, keyed: true, approximate: true)!,
        })
        {
            int[] chunk = new int[2 * 512], key = new int[2 * 512];
            for (int i = 0; i < key.Length; i++) key[i] = built.Voice[i & 1][(Bar * 4) + (i / 2)];
            IKeyedStreamingEffect keyed = (IKeyedStreamingEffect)twin;
            keyed.Process(chunk, key, 512, 0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 1; k < 200; k++) keyed.Process(chunk, key, 512, k * 512L);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("  level raw\n  limit on\n")]
    public async Task A_saved_state_put_into_a_new_twin_goes_on_bit_for_bit(string extra)
    {
        // Pulse checkpoints: the twin saved in the middle of a note and restored into a fresh twin of the same values continues as the first one
        Built built = await BuildAsync(Song(extra));
        Func<string, string> text = TextOf(built);
        long length = built.Box[0].LongLength, cut = (Bar * 4) + 777;
        float? gain = BuildGain(built);
        foreach (bool estimate in new[] { false, true })
        {
            IStreamingEffect Make() => estimate
                ? StreamingEffects.Create("talkbox", text, P.Rate, 2, keyed: true, approximate: true)!
                : StreamingEffects.TalkBoxMeasured(text, P.Rate, 2, gain)!;
            if (estimate && extra.Length > 0) continue;   // a raw level has no estimate
            IStreamingEffect first = Make();
            short[][] whole = Play(first, built, 0, length);
            IStreamingEffect saved = Make();
            Play(saved, built, 0, cut);
            long[] state = ((IStatefulEffect)saved).SaveState();
            IStreamingEffect fresh = Make();
            ((IStatefulEffect)fresh).RestoreState(state);
            Assert.Equal(0, P.Differ(Play(fresh, built, cut, length), whole, cut, length));
        }
    }
}
