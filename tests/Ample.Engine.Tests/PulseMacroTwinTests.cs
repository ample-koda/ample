using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the macro block (Plaits): the voices of MacroRenderer, played by the notes, sample for sample as Build makes them. Every case builds the song
/// fresh and compares the twin's frames with the take, bit for bit, in odd buffer sizes, from a start in the middle, and after a restart.
/// </summary>
public sealed class PulseMacroTwinTests(ITestOutputHelper output)
{
    private const int Bars = 4;

    private static string Melody(int bars)
    {
        List<string> notes = [];
        for (int b = 1; b <= bars; b++)
        {
            if (b == 3) continue;
            notes.Add($"{b}:0:1.5:{57 + ((b * 3) % 7)}:{70 + (b * 5)}");
            notes.Add($"{b}:1:1:{60 + ((b * 5) % 9)}:100");
            notes.Add($"{b}:2.5:0.75:{55 + (b % 5)}:{60 + (b * 7)}");
        }

        return string.Join(' ', notes);
    }

    private static string Song(string macro, string extra = "") =>
        P.Header() + $"midi-clip tune at 1 for {Bars} {{\n  notes \"{Melody(Bars)}\"\n}}\n"
        + $"macro plaits at 1 for {Bars} {{\n{macro}  from tune.notes -> notes\n}}\n{extra}master master {{\n  from plaits.audio -> audio\n}}\n";

    private sealed record Built(AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Take);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["tune"] = P.NotesOf(rig, report, "tune") }, P.Take(rig, report, "plaits"));
    }

    private static IStreamingInstrument? Twin(Built built)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "plaits");
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], built.Notes["tune"], Ample.Testing.TwinTimings.Sixteen(1, P.Bar, P.Rate, P.Rate), Bars,
            BuildEngine.SongSeed(built.Doc, node), string.Empty);
    }

    private static short[][] Play(IStreamingInstrument twin, long from, long to, int buffer)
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
        "  engine fm\n  mode gate\n  harmonics 30%\n  gain -6 dB\n",
        "  engine chords\n  voices 4\n  mode ping\n  morph auto(1:10, 3:90)\n",
        "  engine swarm\n  voices 3\n  mode gate\n  timbre lfo(2, 20, 80)\n  tune 25 cents\n  octave 1\n",
        "  engine bass-drum\n  mode ping\n  pitch-env 40%\n  decay 70%\n",
        "  engine string-machine\n  voices 8\n  mode drone\n",
        "  engine analog\n  mode free\n  voices 2\n",
        "  enabled off\n",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task The_twin_plays_the_take_of_the_block_bit_for_bit_in_any_buffer_size(string macro)
    {
        Built built = await BuildAsync(Song(macro));
        long length = built.Take[0].LongLength;
        Assert.Equal((long)Bars * P.Bar, length);
        foreach (int buffer in new[] { 777, 1, 4410 })
        {
            IStreamingInstrument twin = Twin(built) ?? throw new InvalidOperationException("no twin");
            Assert.Equal(length, twin.LengthFrames);
            long to = buffer == 1 ? 3000 : length;
            Assert.Equal(0, P.Differ(Play(twin, 0, to, buffer), built.Take, 0, to));
        }

        if (!macro.Contains("enabled off", StringComparison.Ordinal)) Assert.Contains(built.Take[0], v => v != 0);
    }

    [Fact]
    public async Task A_start_in_the_middle_and_a_restart_play_the_take()
    {
        Built built = await BuildAsync(Song("  engine chords\n  voices 4\n  mode gate\n"));
        long length = built.Take[0].LongLength;
        ISeekableInstrument twin = (ISeekableInstrument)(Twin(built) ?? throw new InvalidOperationException("no twin"));
        Assert.True(twin.SkipTo((2 * P.Bar) + 123));
        Assert.Equal(0, P.Differ(Play(twin, (2 * P.Bar) + 123, length, 777), built.Take, (2 * P.Bar) + 123, length));
        twin.Restart();
        Assert.Equal(0, P.Differ(Play(twin, 0, P.Bar, 480), built.Take, 0, P.Bar));
    }

    // a far jump plays the voices at once up to a little before the place (StreamingMacro.Ahead): the take bit for bit near the start (no jump ahead), in the
    // middle and just before the end, with 4 and 8 voices
    [Theory]
    [InlineData("  engine chords\n  voices 4\n  mode gate\n")]
    [InlineData("  engine string-machine\n  voices 8\n  mode drone\n")]
    public async Task A_far_jump_with_the_voices_at_once_plays_the_take(string macro)
    {
        Built built = await BuildAsync(Song(macro));
        long length = built.Take[0].LongLength;
        foreach (long at in new[] { 50L, (P.Bar / 7) + 3, (3 * P.Bar) + 4321, length - 900 })
        {
            ISeekableInstrument twin = (ISeekableInstrument)(Twin(built) ?? throw new InvalidOperationException("no twin"));
            Assert.True(twin.SkipTo(at));
            long to = Math.Min(length, at + P.Bar);
            Assert.Equal(0, P.Differ(Play(twin, at, to, 777), built.Take, at, to));
        }
    }

    [Fact]
    public async Task A_cv_input_or_a_user_data_file_plays_the_take()
    {
        Built built = await BuildAsync(Song(string.Empty));
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "plaits");
        output.WriteLine(StreamingInstruments.TakeReason(node, null) ?? "(twin)");
        Assert.Null(StreamingInstruments.TakeReason(node, null));
        AmpleDocument cv = EngineRig.Parse(P.Header() + $"midi-clip tune at 1 for {Bars} {{\n  notes \"1:0:1:60:100\"\n}}\n"
            + "macro mod at 1 for 4 {\n  from tune.notes -> notes\n}\n"
            + "macro plaits at 1 for 4 {\n  from tune.notes -> notes\n  from mod.audio -> fm-in\n}\nmaster master {\n  from plaits.audio -> audio\n}\n");
        Assert.NotNull(StreamingInstruments.TakeReason(cv.Blocks.Single(b => b.Name == "plaits"), null));
        Assert.Null(StreamingInstruments.TakeReason(cv.Blocks.Single(b => b.Name == "mod"), null));
    }

    // notes of sixteenths on 1..4 voices from bar 1: new notes keep arriving while the twin plays
    private static byte[] Arpeggio(int count)
    {
        System.Text.StringBuilder text = new("{\"notes\":[");
        for (int i = 0; i < count; i++)
        {
            string comma = i == 0 ? string.Empty : ",";
            decimal beat = i % 16 * 0.25m;
            text.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"{comma}{{\"bar\":{1 + (i / 16)},\"beat\":{beat},\"beats\":1,\"pitch\":{48 + (i * 5 % 17)},\"velocity\":{80 + (i % 40)}}}");
        }

        return System.Text.Encoding.UTF8.GetBytes(text.Append("]}").ToString());
    }

    [Theory]
    [InlineData("analog", 1, 44100)]
    [InlineData("fm", 4, 44100)]
    [InlineData("chords", 4, 48000)]
    [InlineData("swarm", 8, 44100)]
    [InlineData("wavetable", 8, 48000)]
    [InlineData("string", 3, 44100)]
    public void The_twin_allocates_nothing_while_it_plays_after_the_first_second(string engine, int voices, int rate)
    {
        BlockNode node = EngineRig.Parse(P.Header() + $"macro inst at 1 for 6 {{\n  engine {engine}\n  mode gate\n  voices {voices}\n}}\n").Blocks.Single(b => b.Name == "inst");
        StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, rate * 2, rate, rate);
        IStreamingInstrument twin = StreamingInstruments.Create(node, EngineRig.Spec.Templates["macro"], Arpeggio(80), timing, 6, 1, string.Empty)
            ?? throw new InvalidOperationException("no twin");
        int[] block = new int[2 * 480];
        for (int i = 0; i < rate / 480 + 2; i++) twin.Render(block, 480, 2);   // the first second: the engines make their tables once
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3 * rate / 480; i++) twin.Render(block, 480, 2);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"{engine} {voices} voices {rate} Hz: {bytes} bytes in 3 s");
        Assert.Equal(0, bytes);
    }
}
