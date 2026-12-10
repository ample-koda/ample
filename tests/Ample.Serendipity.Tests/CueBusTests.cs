using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The headphone cue of Perform (PF15): the cue never leaks into the master, the blend and level, two device clocks, no allocation.</summary>
public sealed class CueBusTests
{
    private const int Rate = 48000;

    /// <summary>A deck that plays a sine (adds into the buffer, as every voice does).</summary>
    private sealed class Sine(double hz, float amplitude, int rate = Rate) : IAudioVoice
    {
        private long frame;

        public string Name => "sine";

        public bool Render(Span<float> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                float v = amplitude * (float)Math.Sin(2 * Math.PI * hz * (frame + f) / rate);
                interleaved[f * 2] += v;
                interleaved[(f * 2) + 1] += v;
            }

            frame += frames;
            return true;
        }
    }

    private static float[] Master(AudioMix mix, CueBus bus, int buffers, int frames = 480)
    {
        float[] all = new float[buffers * frames * 2];
        float[] buf = new float[frames * 2];
        for (int b = 0; b < buffers; b++)
        {
            mix.Render(buf, frames);
            bus.Commit(buf, frames, 2);
            buf.CopyTo(all, b * frames * 2);
        }

        return all;
    }

    // the master and the headphones run together, as in the app: one buffer of the master, then one read of the headphones (the bus keeps a
    // small target fill, so reading a long time after the master has written is an underrun every few buffers, which is the bus working as designed)
    private static float[] Listen(AudioMix mix, CueBus bus, int reads)
    {
        float[] phones = new float[reads * 960];
        float[] buf = new float[960];
        for (int k = 0; k < reads; k++)
        {
            mix.Render(buf, 480);
            bus.Commit(buf, 480, 2);
            bus.Read(phones.AsSpan(k * 960, 960), 480, 2, Rate);
        }

        return phones;
    }

    private static double Rms(ReadOnlySpan<float> s, int from = 0)
    {
        double sum = 0;
        for (int i = from; i < s.Length; i++) sum += s[i] * (double)s[i];
        return Math.Sqrt(sum / Math.Max(1, s.Length - from));
    }

    [Fact]
    public void The_cue_never_changes_the_master()
    {
        float[] Run(bool cue)
        {
            CueBus bus = new();
            bus.Reset(Rate);
            bus.Listening = true;
            AudioMix mix = new(Rate, 2);
            mix.Add(new DeckOutput(new Sine(440, 0.3f), bus, 2) { Cue = false, Fader = 1f });
            mix.Add(new DeckOutput(new Sine(660, 0.3f), bus, 2) { Cue = cue, Fader = 0.5f });
            return Master(mix, bus, 40);
        }

        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void A_deck_with_its_fader_down_is_silent_on_the_master_and_heard_in_the_headphones()
    {
        CueBus bus = new();
        bus.Reset(Rate);
        bus.Listening = true;
        AudioMix mix = new(Rate, 2);
        DeckOutput b = new(new Sine(500, 0.4f), bus, 2) { Cue = true, Fader = 0f };
        mix.Add(b);
        float[] master = Master(mix, bus, 40);
        Assert.Equal(0.0, Rms(master), 9);
        float[] phones = Listen(mix, bus, 20);
        Assert.InRange(Rms(phones, phones.Length / 2), 0.25, 0.3);   // the sine at 0.4 has an rms of 0.283
    }

    [Fact]
    public void The_blend_picks_cue_or_master_and_the_level_scales_both()
    {
        double Heard(float blend, float level, bool cue)
        {
            CueBus bus = new() { Blend = blend, Level = level };
            bus.Reset(Rate);
            bus.Listening = true;
            AudioMix mix = new(Rate, 2);
            mix.Add(new DeckOutput(new Sine(500, 0.4f), bus, 2) { Cue = cue, Fader = cue ? 0f : 1f });
            Master(mix, bus, 10);
            float[] phones = Listen(mix, bus, 30);
            return Rms(phones, phones.Length / 2);
        }

        Assert.InRange(Heard(0f, 1f, cue: true), 0.27, 0.29);
        Assert.Equal(0.0, Heard(1f, 1f, cue: true), 6);   // only the master: the deck is not on it
        Assert.InRange(Heard(1f, 1f, cue: false), 0.27, 0.29);
        Assert.Equal(0.0, Heard(0f, 1f, cue: false), 6);   // only the cue: nothing is cued
        Assert.InRange(Heard(0f, 0.5f, cue: true), 0.135, 0.145);
    }

    [Fact]
    public void Headphones_at_another_rate_and_a_drifting_clock_stay_in_step_without_running_dry()
    {
        CueBus bus = new() { Blend = 1f };
        bus.Reset(Rate);
        bus.Listening = true;
        AudioMix mix = new(Rate, 2);
        mix.Add(new Sine(1000, 0.5f));
        float[] master = new float[480 * 2];
        float[] phones = new float[441 * 2];
        int crossings = 0;
        float last = 0;
        double owed = 0;
        const int Seconds = 120;
        for (int k = 0; k < Seconds * 100; k++)
        {
            mix.Render(master, 480);
            bus.Commit(master, 480, 2);
            owed += 1.002;   // the headphone clock runs 0.2 % fast against the master
            while (owed >= 1)
            {
                owed -= 1;
                bus.Read(phones, 441, 2, 44100);
                if (k < Seconds * 50) continue;
                for (int f = 0; f < 441; f++)
                {
                    float v = phones[f * 2];
                    if (last < 0 && v >= 0) crossings++;
                    last = v;
                }
            }
        }

        Assert.True(bus.Underruns <= 2, $"underruns {bus.Underruns}");
        Assert.Equal(0, bus.Resyncs);
        double heardSeconds = Seconds / 2.0 * 1.002;
        Assert.InRange(crossings / heardSeconds, 995, 1005);   // the tone stays a tone, the drift is taken out by a tiny speed change
    }

    [Fact]
    public void Nothing_is_written_while_no_headphones_listen()
    {
        CueBus bus = new();
        bus.Reset(Rate);
        AudioMix mix = new(Rate, 2);
        mix.Add(new DeckOutput(new Sine(500, 0.4f), bus, 2) { Cue = true });
        Master(mix, bus, 10);
        bus.Listening = true;
        float[] phones = new float[960];
        bus.Read(phones, 480, 2, Rate);
        Assert.Equal(0.0, Rms(phones), 9);   // the ring is empty: the headphones wait to fill up
    }

    [Fact]
    public void The_cue_path_does_not_allocate()
    {
        CueBus bus = new() { Blend = 0.5f };
        bus.Reset(Rate);
        bus.Listening = true;
        AudioMix mix = new(Rate, 2);
        DeckOutput a = new(new Sine(440, 0.3f), bus, 2) { Cue = true, Fader = 0.7f };
        mix.Add(a);
        float[] master = new float[960], phones = new float[882];
        for (int k = 0; k < 50; k++)
        {
            mix.Render(master, 480);
            bus.Commit(master, 480, 2);
            bus.Read(phones, 441, 2, 44100);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 500; k++)
        {
            a.Fader = (k % 10) / 10f;
            a.Cue = k % 3 != 0;
            mix.Render(master, 480);
            bus.Commit(master, 480, 2);
            bus.Read(phones, 441, 2, 44100);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void The_headphones_are_never_the_masters_device()
    {
        (string, string)[] devices = [("dev-a", "Speakers"), ("dev-b", "Headphones")];
        Assert.Null(CueOutput.WhyNot("dev-b", "dev-a", devices));
        Assert.NotNull(CueOutput.WhyNot("dev-a", "dev-a", devices));
        Assert.NotNull(CueOutput.WhyNot("DEV-A", "dev-a", devices));
        Assert.NotNull(CueOutput.WhyNot(string.Empty, "dev-a", devices));
        Assert.NotNull(CueOutput.WhyNot("dev-c", "dev-a", devices));
    }
}
