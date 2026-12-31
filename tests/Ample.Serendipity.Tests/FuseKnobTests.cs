using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A knob turned while a chain plays: how soon it is heard and whether the echo that rang goes on. With AMPLE_KNOB_OUT set (a folder), the two ways are
/// written as wav files to listen to: a new twin (as before) and the retuned one.
/// </summary>
public sealed class FuseKnobTests(ITestOutputHelper output)
{
    private const int Rate = 44100, Buffer = 441, Seconds = 6;

    private static IStreamingEffect Echo(string feedback) =>
        StreamingEffects.Create("delay", n => n switch { "time" => "300 ms", "feedback" => feedback, _ => string.Empty }, Rate, 2)!;

    private static IStreamingEffect Level(string gain) => StreamingEffects.Create("volume", n => n == "gain" ? gain : string.Empty, Rate, 2)!;

    // one short pluck at the start, then silence: what is heard later is the echo alone
    private static TakeStream Pluck()
    {
        MemoryStream bytes = new();
        using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(bytes), new WaveFormat(Rate, 16, 2)))
        {
            short[] pcm = new short[Rate * Seconds * 2];
            for (int f = 0; f < Rate / 8; f++)
            {
                short s = (short)(16000 * Math.Exp(-f / 1500.0) * Math.Sin(2 * Math.PI * 440 * f / Rate));
                pcm[2 * f] = pcm[(2 * f) + 1] = s;
            }

            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        bytes.Position = 0;
        return new TakeStream(new WaveFileReader(bytes), Rate, 2);
    }

    // the frames of the run; at buffer `at` the knob is turned by `turn`
    private static float[] Run(int at, Action<FuseChainVoice>? turn, bool mono = false)
    {
        using TakeStream take = Pluck();
        IStreamingEffect echo = mono ? ChannelFold.Wrap(Echo("60 %"), "mono", 2) : Echo("60 %");   // channels mono: the twin is folded (a float twin stays one)
        FuseChainVoice voice = new(take, [("echo", echo, new BlockMeter()), ("level", Level("0"), new BlockMeter())]);
        try
        {
            float[] all = new float[Rate * (Seconds - 1) * 2], buffer = new float[Buffer * 2];
            for (int k = 0; (k + 1) * Buffer * 2 <= all.Length; k++)
            {
                if (k == at) turn?.Invoke(voice);
                // after the turn: a jump drops what was read ahead
                for (int wait = 0; !ChainWait.Holds(voice, Buffer) && wait < 2000; wait++) Thread.Sleep(1);   // test-pattern-ok: the take is fed by a thread of its own
                Assert.True(ChainWait.Holds(voice, Buffer), "the take was not read in time");
                Array.Clear(buffer);
                voice.Render(buffer, Buffer);
                buffer.CopyTo(all, k * Buffer * 2);
            }

            return all;
        }
        finally
        {
            voice.RetireAll();
        }
    }

    private static int FirstDifference(float[] a, float[] b)
    {
        for (int i = 0; i < a.Length; i++)
        {
            if (Math.Abs(a[i] - b[i]) > 1f / 32768) return i / 2;
        }

        return -1;
    }

    private static double Peak(float[] x, double from, double to) => x.Skip((int)(from * Rate) * 2).Take((int)((to - from) * Rate) * 2).Max(Math.Abs);

    private static void Save(string name, float[] x)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_KNOB_OUT") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        using WaveFileWriter w = new(Path.Combine(folder, name + ".wav"), new WaveFormat(Rate, 16, 2));
        short[] pcm = [.. x.Select(v => (short)Math.Clamp(v * 32767, short.MinValue, short.MaxValue))];
        w.WriteSamples(pcm, 0, pcm.Length);
    }

    // a branch that comes in later gets what was turned before its first frame: a glide from the old value would be heard as a tick when it comes in
    [Theory]
    [InlineData("level", false)]
    [InlineData("level", true)]
    [InlineData("echo", false)]
    [InlineData("echo", true)]
    public void A_value_that_is_given_before_the_first_frame_has_no_way_to_go(string block, bool sought)
    {
        IStreamingEffect Fresh() => block == "level" ? Level("-36")
            : StreamingEffects.Create("delay", n => n switch { "time" => "2 ms", "mix" => "100 %", _ => string.Empty }, Rate, 2)!;   // heard after 88 frames
        int at = sought ? 5 : 0;   // a jump back while the pluck sounds: the blocks have given frames, and begin again
        float[] With(Action<FuseChainVoice>? turn) => Run(at, v =>
        {
            turn?.Invoke(v);
            if (sought) v.SeekTo(0);
        });
        float[] made = With(v => Assert.True(v.Replace(block, Fresh())));
        float[] turned = With(v => Assert.True(v.Retune(block, Fresh())));
        int heard = FirstDifference(With(null), made) - (at * Buffer);
        Assert.True(heard is >= 0 and < 256, $"the values sound the same at the start ({heard}): this test proves nothing");
        Assert.Equal(-1, FirstDifference(made, turned));
    }

    [Theory]
    [InlineData("")]
    [InlineData("the mixer mutes it")]
    [InlineData("its line is silent")]
    public void A_mixer_input_that_is_silent_before_the_first_frame_is_not_heard(string why)
    {
        BlockNode Mixer(string mutes)
        {
            BlockNode made = new() { Type = "mixer", Name = "mix" };
            made.Parameters.Add(new Parameter("inputs", "1", 0));
            made.Parameters.Add(new Parameter("mutes", mutes, 0));
            return made;
        }

        using TakeStream take = Pluck();
        SilentPorts line = new();
        MixSource mix = new(Mixer("off"), new Dictionary<string, FuseChainVoice> { ["in1"] = new(take, []) }, silent: line);
        FuseChainVoice voice = new(mix, []);
        try
        {
            if (why.StartsWith("the mixer", StringComparison.Ordinal)) mix.Turn(Mixer("on"));
            else if (why.Length > 0) line.Now = SilentSet.None.With(1);
            for (int wait = 0; !voice.Ready() && wait < 2000; wait++) Thread.Sleep(1);   // test-pattern-ok: the take is fed by a thread of its own, as in Run
            int[] got = new int[Buffer * 2];
            Assert.Equal(Buffer, voice.Pull(got, Buffer));
            Assert.Equal(why.Length > 0, got.All(s => s == 0));
        }
        finally
        {
            voice.RetireAll();
        }
    }

    [Theory]
    [InlineData("echo-meer-feedback")]
    [InlineData("volume-omlaag")]
    public void A_turned_knob_is_heard_in_the_next_buffer_and_the_echo_goes_on(string knob)
    {
        int at = 100;   // one second in: the echo rings, the pluck is long over
        bool echo = knob.StartsWith("echo", StringComparison.Ordinal);
        (string block, Func<IStreamingEffect> fresh) = echo ? ("echo", (Func<IStreamingEffect>)(() => Echo("85 %"))) : ("level", () => Level("-12"));
        float[] still = Run(at, null);
        float[] replaced = Run(at, v => Assert.True(v.Replace(block, fresh())));
        float[] retuned = Run(at, v => Assert.True(v.Retune(block, fresh())));
        Save(knob + "-1-niet-gedraaid", still);
        Save(knob + "-2-zoals-voorheen", replaced);
        Save(knob + "-3-nieuw", retuned);
        int heard = FirstDifference(still, retuned) - (at * Buffer);
        output.WriteLine($"{knob}: first changed frame {heard} frames ({heard * 1000.0 / Rate:0.0} ms) after the turn; echo peak 1.2-2.0 s: "
            + $"untouched {Peak(still, 1.2, 2):0.0000}, as before {Peak(replaced, 1.2, 2):0.0000}, retuned {Peak(retuned, 1.2, 2):0.0000}");
        Assert.InRange(heard, 0, Rate / 3);   // the echo repeats every 300 ms: a feedback change is heard at its next repeat at the latest
        Assert.True(Peak(retuned, 1.2, 2) > 0.001, "the echo stopped");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_twin_made_again_fades_in_beside_the_old_one_over_ten_ms(bool mono)
    {
        // a 16-bit chain: a delay has a float path, but it runs on 16-bit samples here, so it fades (also folded to mono)
        // P1c of plan/pulse-live: another echo time is another ring, so the delay is made again (it cannot retune); it starts empty and the old twin
        // fades out over 10 ms (441 frames here) instead of cutting the echo at once
        int at = 100, fade = Rate / 100;
        IStreamingEffect Longer()
        {
            IStreamingEffect delay = StreamingEffects.Create("delay", n => n switch { "time" => "450 ms", "feedback" => "60 %", _ => string.Empty }, Rate, 2)!;
            return mono ? ChannelFold.Wrap(delay, "mono", 2) : delay;
        }

        float[] still = Run(at, null, mono);
        float[] cut = Run(at, v => Assert.True(v.Replace("echo", Longer())), mono);
        float[] faded = Run(at, v => Assert.True(v.Retune("echo", Longer())), mono);
        int turn = at * Buffer * 2;
        Assert.Equal(still[turn], faded[turn]);   // the first frame is the old twin alone
        Assert.True(Enumerable.Range(turn, fade * 2).Any(i => faded[i] != cut[i]), "no fade: the new twin was heard at once");
        Assert.Equal(cut[(turn + (fade * 2))..], faded[(turn + (fade * 2))..]);   // after the fade only the new twin
    }
}
