using System.Globalization;
using System.Text;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// A note of the macro block starts on its own sample: the trigger goes into the voice the delay it really has ahead (4 blocks, the delay line
/// is read after its write), and the block before a note ends where the note starts, also between the 12-sample blocks of the module.
/// </summary>
public sealed class MacroOnsetTests
{
    // the engines with no attack of their own: chiptune, the three drums of the module and the hi-hat
    private static readonly int[] Hits = [7, 20, 21, 22, 23];

    // a start on the module's block grid and two between its blocks
    public static TheoryData<int, long> Starts => new() { { 48000, 0 }, { 48000, 5 }, { 48000, 11 }, { 44100, 0 }, { 44100, 5 }, { 44100, 7 } };

    [Theory]
    [MemberData(nameof(Starts))]
    [Trait("Speed", "Slow")]
    public void No_engine_sounds_before_the_note_and_a_hit_starts_on_its_sample(int rate, long offset)
    {
        StringBuilder wrong = new();
        for (int engine = 0; engine < 24; engine++)
        {
            // speech: the module lets part of it through between notes (the voice hashes of engine 15 with a gate match the C++), so there is no
            // silence for its start to leave
            if (engine == 15) continue;
            (float[] l, long start, float idle, float peak) = Play(engine, rate, offset);
            int first = FirstOver(l, rate * 3 / 4, (idle * 2) + 1e-7f) - (int)start;
            float before = PeakBefore(l, start, rate) / peak;

            // at 48 kHz the module is the take: nothing before the start, and a hit (no attack of its own) starts on its sample. At 44.1 kHz the
            // resampler (a linear-phase windowed sinc) rings ahead of a sharp onset: a band-limited step rings about 9 % on each side (Gibbs),
            // the full-level square of chiptune reaches 10.5 %, the drums less
            bool late = rate == 48000 && Hits.Contains(engine) && first > 1;
            if ((rate == 48000 && first < 0) || late || (rate != 48000 && before > 0.12f))
            {
                wrong.Append(CultureInfo.InvariantCulture, $"engine {engine}: first {first}, before {before:P1} of the peak\n");
            }
        }

        Assert.True(wrong.Length == 0, wrong.ToString());
    }

    [Theory]
    [InlineData(44100, 0)]
    [InlineData(44100, 5)]
    public void A_kick_at_44_1_kHz_is_loud_on_its_own_sample(int rate, long offset)
    {
        // the report: a kick at sample 882000 was heard from 881989 (one block of the module early)
        (float[] l, long start, _, float peak) = Play(21, rate, offset);
        Assert.InRange(FirstOver(l, rate * 3 / 4, 0.1f * peak) - start, 0, 1);
    }

    private static (float[] Left, long Start, float Idle, float Peak) Play(int engine, int rate, long offset)
    {
        MacroRenderer.Knobs k = MacroRenderer.Knobs.Default with { Engine = engine };
        long start = rate + offset;
        float[] l = new float[rate * 2], r = new float[rate * 2];
        MacroRenderer.Render(k, [new MacroRenderer.Note(start, rate / 4, 48.0f, 100)], rate, 0, l, r);
        float idle = 0, peak = 0;
        for (int i = rate / 2; i < rate * 3 / 4; i++) idle = Math.Max(idle, Math.Abs(l[i]));
        for (long i = start; i < start + (rate / 4); i++) peak = Math.Max(peak, Math.Abs(l[i]));
        return (l, start, idle, peak);
    }

    private static int FirstOver(float[] l, int from, float threshold) => Array.FindIndex(l, from, x => Math.Abs(x) > threshold);

    private static float PeakBefore(float[] l, long start, int rate)
    {
        float peak = 0;
        for (long i = rate * 3 / 4; i < start; i++) peak = Math.Max(peak, Math.Abs(l[i]));
        return peak;
    }
}
