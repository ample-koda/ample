using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A key that is held on a bass, a piano, a sampler or a macro while its gain changes: the note glides in 20 ms from the old level to the new one, along a straight
/// line, and is then the note struck with that gain. What it is compared with is the note at 0 dB, times the level worked out here.
/// </summary>
public sealed class HeldGainTests : IDisposable
{
    private const int Rate = 48000;
    private const int Glide = 960;
    private const int Before = 3000;
    private readonly string root = Directory.CreateTempSubdirectory("ample-held-gain").FullName;

    public HeldGainTests()
    {
        short[] tone = [.. Enumerable.Range(0, Rate * 2).Select(i => (short)Math.Round(12000 * Math.Sin(2 * Math.PI * 220 * i / Rate)))];
        File.WriteAllBytes(Path.Combine(root, "tone.wav"), Ample.Audio.Engine.Wav.Encode(tone, Rate));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static string Body(string type) => type == "sampler" ? "  file tone.wav\n" : string.Empty;

    private IStreamingInstrument Twin(string type, string gain, string more = "")
    {
        AmpleDocument doc = EngineRig.Parse(
            "composition \"g\" { ample 4  tempo 120  master-seed 7 }\n" + type + " inst at 1 for 4 {\n" + Body(type) + "  gain " + gain + " dB\n" + more + "}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        IStreamingInstrument made = StreamingInstruments.Create(
            doc.Blocks.Single(b => b.Name == "inst"), EngineRig.Spec.Templates[type], "{\"notes\":[]}"u8.ToArray(),
            new StreamTiming(1, 2 * Rate, Rate, Rate, 4, 4, false, false), 4, 9, root) ?? throw new InvalidOperationException("no twin for " + type);
        return StreamingInstruments.ByHand(made);
    }

    private static void Over(IStreamingInstrument to, IStreamingInstrument from) => Assert.True(Assert.IsAssignableFrom<IRetunableInstrument>(to).TakeOver(from));

    private static short[] Play(IStreamingInstrument twin, int frames, int size = 256) => SynthTwoTwinTests.Play(twin, frames, () => size).Left;

    private static double Level(double db) => Math.Pow(10, db / 20);

    // apart: the steps of 16 bits it may be off. A sampler has its gain in the note, so a soft note that is turned up shows its own steps ten times as large
    [Theory]
    [InlineData("bass", "0", "-20", 2)]
    [InlineData("bass", "-20", "0", 2)]
    [InlineData("piano", "0", "-20", 2)]
    [InlineData("piano", "-20", "0", 2)]
    [InlineData("sampler", "0", "-20", 3)]
    [InlineData("sampler", "-20", "0", 14)]
    [InlineData("macro", "0", "-20", 2)]
    [InlineData("macro", "-20", "0", 2)]
    public void A_held_note_glides_to_the_gain_and_then_is_the_note_struck_with_it(string type, string gain, string turned, int apart)
    {
        IStreamingInstrument whole = Twin(type, "0"), old = Twin(type, gain), next = Twin(type, turned);
        Assert.True(whole.NoteOn(48, 100) && old.NoteOn(48, 100));
        Play(whole, Before);
        Play(old, Before);
        Over(next, old);
        short[] full = Play(whole, 4 * Glide), heard = Play(next, 4 * Glide);
        double from = Level(double.Parse(gain, System.Globalization.CultureInfo.InvariantCulture)), to = Level(double.Parse(turned, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(full[..Glide].Max(s => Math.Abs((int)s)) > 1000 && full[Glide..].Max(s => Math.Abs((int)s)) > 1000, "the note is too soft: this test proves nothing");
        for (int i = 0; i < full.Length; i++)
        {
            double want = full[i] * (from + ((to - from) * Math.Min(i, Glide) / Glide));
            Assert.True(Math.Abs(heard[i] - want) <= apart, $"frame {i}: {heard[i]} and not {want:0.0}");
        }
    }

    // a knob that is dragged: each turn begins where the one before was, also when that one was not done
    [Theory]
    [InlineData("bass")]
    [InlineData("sampler")]
    [InlineData("macro")]
    public void Turns_during_a_glide_go_on_from_where_the_note_is(string type)
    {
        IStreamingInstrument whole = Twin(type, "0"), playing = Twin(type, "-6");
        Assert.True(whole.NoteOn(48, 100) && playing.NoteOn(48, 100));
        Play(whole, Before);
        Play(playing, Before);
        double level = Level(-6);
        const int Part = Glide / 4;
        foreach (int gain in new[] { -20, -3, -12 })
        {
            IStreamingInstrument next = Twin(type, gain.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Over(next, playing);
            playing = next;
            short[] full = Play(whole, Part, 60), heard = Play(playing, Part, 60);
            double to = Level(gain), from = level;
            for (int i = 0; i < Part; i++)
            {
                double want = full[i] * (from + ((to - from) * i / Glide));
                Assert.True(Math.Abs(heard[i] - want) <= 4, $"{gain} dB, frame {i}: {heard[i]} and not {want:0.0}");
            }

            level = from + ((to - from) * Part / Glide);
        }
    }

    // the note struck after the turn has the new gain from its first frame, beside one that still glides
    [Theory]
    [InlineData("bass")]
    [InlineData("sampler")]
    public void A_note_struck_after_the_turn_has_the_new_gain_at_once(string type)
    {
        IStreamingInstrument old = Twin(type, "0"), next = Twin(type, "-20"), alone = Twin(type, "0"), struck = Twin(type, "-20");
        Assert.True(old.NoteOn(48, 100) && alone.NoteOn(48, 100));
        Play(old, Before);
        Play(alone, Before);
        Over(next, old);
        Assert.True(next.NoteOn(55, 100) && struck.NoteOn(55, 100));
        short[] both = Play(next, Glide), held = Play(alone, Glide), second = Play(struck, Glide);
        double to = Level(-20);
        for (int i = 0; i < Glide; i++)
        {
            double want = (held[i] * (1 + ((to - 1) * i / Glide))) + second[i];
            Assert.True(Math.Abs(both[i] - want) <= 4, $"frame {i}: {both[i]} and not {want:0.0}");
        }
    }

    // a key let go after the turn still ends, and the twin of before does not sound in the new one a second time
    [Theory]
    [InlineData("bass")]
    [InlineData("sampler")]
    [InlineData("macro")]
    public void A_key_that_goes_up_after_the_turn_ends_the_note(string type)
    {
        IStreamingInstrument old = Twin(type, "0"), next = Twin(type, "-6"), struck = Twin(type, "-6");
        Assert.True(old.NoteOn(48, 100) && struck.NoteOn(48, 100));
        Play(old, Before);
        Play(struck, Before);
        Over(next, old);
        Play(next, 2 * Glide);
        Play(struck, 2 * Glide);
        next.NoteOff(48);
        struck.NoteOff(48);
        short[] heard = Play(next, Rate), want = Play(struck, Rate);
        Assert.InRange(Enumerable.Range(0, Rate).Max(i => Math.Abs(heard[i] - want[i])), 0, 2);
    }

    // a macro whose voices would sound otherwise does not take over: its keys stay on the twin they began on
    [Fact]
    public void A_macro_takes_over_for_its_gain_only()
    {
        IStreamingInstrument old = Twin("macro", "0");
        Assert.True(old.NoteOn(48, 100));
        Play(old, Before);
        Assert.False(Assert.IsAssignableFrom<IRetunableInstrument>(Twin("macro", "0", "  timbre 90\n")).TakeOver(old));
        Over(Twin("macro", "-3"), old);
    }

    [Theory]
    [InlineData("sampler")]
    [InlineData("macro")]
    public void A_turn_of_the_gain_allocates_nothing(string type)
    {
        int[] buffer = new int[2 * 480];
        IStreamingInstrument Sounding()
        {
            IStreamingInstrument old = Twin(type, "0");
            Assert.True(old.NoteOn(48, 100));
            for (int i = 0; i < 10; i++) old.Render(buffer, 480, 2);
            return old;
        }

        // the first run of each path (the JIT) is not counted
        IStreamingInstrument warm = Twin(type, "-12");
        Over(warm, Sounding());
        for (int i = 0; i < 20; i++) warm.Render(buffer, 480, 2);
        Assert.Null(AudioThreadBytes.Measure(() =>
        {
            IStreamingInstrument old = Sounding(), fresh = Twin(type, "-12");
            IRetunableInstrument twin = (IRetunableInstrument)fresh;
            return () =>
            {
                List<(long Frame, long Bytes)> counted = [];
                long was = GC.GetAllocatedBytesForCurrentThread();
                bool taken = twin.TakeOver(old);
                for (int i = 0; i < 5; i++) fresh.Render(buffer, 480, 2);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - was;
                Assert.True(taken);
                if (bytes != 0) counted.Add((0, bytes));
                return new AudioThreadBytes.Pass(counted, string.Empty);
            };
        }));
    }
}
