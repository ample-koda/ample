using Ample.Audio.Streaming;

namespace Ample.Core.Tests;

/// <summary>
/// A key that is held on a synth with sections while one of its values is turned: the note glides to the new value and then plays what a note struck with that value
/// plays, sample for sample. The notes of the song keep what they started with.
/// </summary>
public sealed class SynthTwoLiveTurnTests
{
    private const int Rate = 16000;
    private const int Glide = Rate / 50;
    private const string Sine = "  osc 1 { wave sine }\n  amp { attack 2 ms  sustain 100 % }\n";

    internal static IStreamingInstrument Silent(string body) =>
        StreamingInstruments.Create(SynthTwoTwinTests.Block(body), EngineRig.Spec.Templates["synth"], null, new StreamTiming(1, 2 * Rate, Rate, Rate, 4, 2, false, false), 2, 9,
            Path.GetTempPath()) ?? throw new InvalidOperationException("no twin");

    /// <summary>The patch of <see cref="SynthTwoTwinTests"/> with other values for all that a held note takes.</summary>
    internal static string Turned(string patch) => "  gain -12 dB\n" + patch
        .Replace("level -8 dB", "level -3 dB  pan 40 %", StringComparison.Ordinal)
        .Replace("cutoff 900 Hz", "cutoff 2400 Hz  resonance 30 %", StringComparison.Ordinal)
        .Replace("cutoff 200 Hz", "cutoff 90 Hz", StringComparison.Ordinal);

    private static void Over(IStreamingInstrument to, IStreamingInstrument from) => Assert.True(((IRetunableInstrument)to).TakeOver(from));

    // apart: the steps of 16 bits by which it may differ from the note that was struck with the new value; a filter has to forget what it held before
    [Theory]
    [InlineData("  gain -6 dB\n  osc 1 { wave saw }\n", "  gain -20 dB\n  osc 1 { wave saw }\n", 1)]
    [InlineData("  osc 1 { wave saw }\n  amp { volume 100 % }\n", "  osc 1 { wave saw }\n  amp { volume 20 % }\n", 1)]
    [InlineData("  osc 1 { wave saw }\n  osc 2 { wave square  octave 1 }\n", "  osc 1 { wave saw }\n  osc 2 { wave square  octave 1  level -12 dB }\n", 1)]
    [InlineData("  osc 1 { wave saw  quality high }\n", "  osc 1 { wave saw  quality high  pan -70 % }\n", 1)]
    [InlineData("  osc 1 { wave saw }\n  filter 1 { cutoff 500 Hz }\n", "  osc 1 { wave saw }\n  filter 1 { cutoff 3000 Hz }\n", 2)]
    [InlineData("  osc 1 { wave saw }\n  filter 1 { cutoff 900 Hz }\n", "  osc 1 { wave saw }\n  filter 1 { cutoff 900 Hz  resonance 50 % }\n", 2)]
    public void A_held_note_goes_to_the_value_and_then_is_the_note_struck_with_it(string body, string turned, int apart)
    {
        IStreamingInstrument old = Silent(body), next = Silent(turned), struck = Silent(turned), left = Silent(body);
        foreach (IStreamingInstrument twin in new[] { old, struck, left }) Assert.True(twin.NoteOn(57, 100));
        const int Before = 5000;
        foreach (IStreamingInstrument twin in new[] { old, struck, left }) SynthTwoTwinTests.Play(twin, Before, () => 256);
        Over(next, old);
        (short[] l, short[] r) = SynthTwoTwinTests.Play(next, 8000, () => 256);
        (short[] wantLeft, short[] wantRight) = SynthTwoTwinTests.Play(struck, 8000, () => 256);
        (short[] wasLeft, short[] wasRight) = SynthTwoTwinTests.Play(left, 8000, () => 256);

        const int Settled = 4000;
        Assert.True(Apart(wasLeft, wantLeft, Settled) + Apart(wasRight, wantRight, Settled) > 200, "the value is not heard: this test proves nothing");
        Assert.InRange(Apart(l, wantLeft, Settled), 0, apart);
        Assert.InRange(Apart(r, wantRight, Settled), 0, apart);
    }

    private static int Apart(short[] a, short[] b, int from) => Enumerable.Range(from, a.Length - from).Max(i => Math.Abs(a[i] - b[i]));

    // a sine moves by a small step per frame: a level that jumps shows as a big one, wherever in the wave it comes
    [Theory]
    [InlineData("  gain -6 dB\n", "  gain -26 dB\n")]
    [InlineData("  gain -26 dB\n", "  gain -6 dB\n")]
    public void The_level_glides_without_a_step(string gain, string turned)
    {
        for (int more = 0; more < 80; more += 9)
        {
            IStreamingInstrument playing = Silent(gain + Sine);
            Assert.True(playing.NoteOn(57, 100));
            short[] before = SynthTwoTwinTests.Play(playing, 5000 + more, () => 256).Left[4000..];
            IStreamingInstrument next = Silent(turned + Sine);
            Over(next, playing);
            short[] after = SynthTwoTwinTests.Play(next, 2000, () => 256).Left;
            int steady = Math.Max(Step(before), Step(after[1000..]));
            Assert.InRange(Step([before[^1], .. after]), 0, steady + (steady / 5) + 2);
        }
    }

    private static int Step(short[] s) => Enumerable.Range(1, s.Length - 1).Max(i => Math.Abs(s[i] - s[i - 1]));

    // a knob that is dragged: the next value comes while the note still glides to the one before
    [Fact]
    public void A_turn_during_a_glide_goes_on_from_where_it_is()
    {
        IStreamingInstrument playing = Silent("  gain -6 dB\n" + Sine), struck = Silent("  gain -12 dB\n" + Sine);
        Assert.True(playing.NoteOn(57, 100) && struck.NoteOn(57, 100));
        int steady = Step(SynthTwoTwinTests.Play(playing, 5000, () => 256).Left[4000..]);
        SynthTwoTwinTests.Play(struck, 5000, () => 256);
        List<short> heard = [];
        foreach (int gain in new[] { -20, -8, -30, -12 })
        {
            IStreamingInstrument next = Silent($"  gain {gain} dB\n" + Sine);
            Over(next, playing);
            playing = next;
            heard.AddRange(SynthTwoTwinTests.Play(playing, Glide / 3, () => 64).Left);
        }

        heard.AddRange(SynthTwoTwinTests.Play(playing, 4000, () => 256).Left);
        short[] all = [.. heard], want = SynthTwoTwinTests.Play(struck, all.Length, () => 256).Left;
        Assert.InRange(Step(all), 0, steady + (steady / 5) + 2);
        Assert.InRange(Apart(all, want, 2000), 0, 1);
    }

    [Fact]
    public void The_chains_of_the_song_that_sound_keep_their_values()
    {
        string turned = Turned(SynthTwoTwinTests.Patch);
        IStreamingInstrument whole = SynthTwoTwinTests.Twin(SynthTwoTwinTests.Block(SynthTwoTwinTests.Patch)), old = SynthTwoTwinTests.Twin(SynthTwoTwinTests.Block(SynthTwoTwinTests.Patch));
        const int Place = 9600, Until = 23000;   // two notes sound; the next one starts at beat 3, frame 24000
        SynthTwoTwinTests.Play(whole, Place, () => 256);
        SynthTwoTwinTests.Play(old, Place, () => 256);
        IStreamingInstrument next = SynthTwoTwinTests.Twin(SynthTwoTwinTests.Block(turned));
        Over(next, old);
        (short[] l, short[] r) = SynthTwoTwinTests.Play(next, Until - Place, () => 256);
        (short[] wantLeft, short[] wantRight) = SynthTwoTwinTests.Play(whole, Until - Place, () => 256);
        Assert.Contains(wantLeft, s => Math.Abs(s) > 100);
        Assert.Equal(wantLeft, l);
        Assert.Equal(wantRight, r);
    }
}
