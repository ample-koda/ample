using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>
/// A vocoder whose carrier or voice has no take yet (Pulse's stand-in, #2564): it is never measured on silence, plays the dry part of its mix, and takes the
/// measured scales on the next bar line once both takes landed; from there it is the vocoder made from the measured input, sample for sample.
/// </summary>
public sealed class VocoderLaterTests
{
    private const int Rate = 44100;
    private const int Bar = 8_000;   // samples of a bar
    private const int Frames = 3 * Bar;
    private static readonly StreamTiming Timing = Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate);

    private static string Values(string name) => name == "mix" ? "60" : string.Empty;

    private static short[] Tone(double hz, int length, double level) =>
        [.. Enumerable.Range(0, length).Select(i => (short)Math.Round(level * Math.Sin(2 * Math.PI * hz * i / Rate)))];

    private static readonly short[] Carrier = Tone(110.3, Frames, 9000);
    private static readonly short[] Voice = [.. Tone(310.7, Frames, 7000).Select((v, i) => (short)(v * ((i / 2000) % 2)))];   // a voice that talks and pauses

    private static VocoderInput Measured() => VocoderInput.Measure([Voice], [Carrier, Carrier], Rate, Values, 0);

    // the stream run over the whole take in buffers of 512 frames, starting at take frame 0; the measurement lands after `landAt` frames
    // (a jump: Reset at `resetAt`)
    private static int[] Run(IStreamingEffect effect, NormalizeLater? later = null, int landAt = -1, int resetAt = -1)
    {
        IKeyedStreamingEffect keyed = Assert.IsAssignableFrom<IKeyedStreamingEffect>(effect);
        int[] output = new int[Frames * 2];
        for (int at = 0; at < Frames; at += 512)
        {
            if (at == landAt) later!.Land(new NormalizeAnalysis(0, null) { Vocoder = Measured() });
            if (at == resetAt) keyed.Reset();

            int n = Math.Min(512, Frames - at);
            int[] buffer = new int[n * 2], key = new int[n * 2];
            for (int f = 0; f < n; f++)
            {
                buffer[2 * f] = buffer[(2 * f) + 1] = Carrier[at + f];
                key[2 * f] = key[(2 * f) + 1] = Voice[at + f];
            }

            keyed.Process(buffer, key, n, at);
            buffer.CopyTo(output, at * 2);
        }

        return output;
    }

    [Fact]
    public void A_provisional_vocoder_plays_the_dry_part_and_is_the_measured_vocoder_from_the_bar_line_after_the_takes_landed()
    {
        NormalizeLater later = new();
        IStreamingEffect provisional = StreamingEffects.Vocoder(Values, VocoderInput.Provisional(Values, 0, Rate), 2, Timing, later)!;
        Assert.False(provisional.Exact);
        int[] heard = Run(provisional, later, landAt: 4_608);   // the takes land in the middle of bar 1
        Assert.True(provisional.Exact);
        int[] measured = Run(StreamingEffects.Vocoder(Values, Measured(), 2, Timing)!);

        for (int f = 0; f < Bar; f++)
        {
            Assert.Equal((int)Engine.Vocoder.Limited(Carrier[f] * 0.4), heard[2 * f]);   // up to the bar line: the dry 40 % of the mix, never a scale measured on silence
        }

        Assert.Equal(measured.AsSpan(2 * Bar).ToArray(), heard.AsSpan(2 * Bar).ToArray());   // from the bar line: the measured vocoder
        Assert.NotEqual(measured.AsSpan(0, 2 * Bar).ToArray(), heard.AsSpan(0, 2 * Bar).ToArray());   // control: the two differ before it
    }

    [Fact]
    public void A_jump_after_the_takes_landed_plays_the_measured_scales_at_once()
    {
        NormalizeLater later = new();
        IStreamingEffect provisional = StreamingEffects.Vocoder(Values, VocoderInput.Provisional(Values, 0, Rate), 2, Timing, later)!;
        int[] heard = Run(provisional, later, landAt: 4_608, resetAt: 5_120);
        int[] measured = Run(StreamingEffects.Vocoder(Values, Measured(), 2, Timing)!, resetAt: 5_120);
        Assert.Equal(measured.AsSpan(2 * 5_120).ToArray(), heard.AsSpan(2 * 5_120).ToArray());   // from the jump on, not from the bar line at 8000
    }

    [Fact]
    public void A_vocoder_made_after_the_takes_landed_plays_the_measured_scales_from_its_first_frame()
    {
        NormalizeLater later = new();
        NormalizeAnalysis provisional = NormalizeAnalysis.Provisional(later) with { Vocoder = VocoderInput.Provisional(Values, 0, Rate) };
        later.Land(new NormalizeAnalysis(0, null) { Vocoder = Measured() });
        int[] late = Run(StreamingEffects.Vocoder(Values, provisional.Vocoder!, 2, null, provisional.Later)!);
        int[] measured = Run(StreamingEffects.Vocoder(Values, Measured(), 2, Timing)!);
        Assert.Equal(measured, late);
    }

    [Fact]
    public void The_move_to_the_measured_scales_makes_no_garbage_on_the_audio_thread()
    {
        NormalizeLater later = new();
        IKeyedStreamingEffect stream = (IKeyedStreamingEffect)StreamingEffects.Vocoder(Values, VocoderInput.Provisional(Values, 0, Rate), 2, Timing, later)!;
        int[] buffer = new int[512 * 2], key = new int[512 * 2];
        stream.Process(buffer, key, 512, 0);
        later.Land(new NormalizeAnalysis(0, null) { Vocoder = Measured() });
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i < 40; i++) stream.Process(buffer, key, 512, i * 512L);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
