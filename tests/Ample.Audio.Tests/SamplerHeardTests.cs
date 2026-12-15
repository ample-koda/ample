using Ample.Audio.Engine;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>#2443: a held note shaped from only the part of its sample its hit can hear gives the same samples as the whole sample.</summary>
public sealed class SamplerHeardTests
{
    private const int Rate = 8000;
    private const int N = 64_000;   // 8 s: much longer than the notes

    private static readonly EnvelopeSpec Amp = new(Release: 50);   // the hit ends 4 x 50 ms = 1600 frames after the gate

    private static short[] Long() => [.. Enumerable.Range(0, N).Select(i => (short)(((i * 37 % 4000) - 2000) * 4))];

    private static SamplerVoiceSpec Spec(double amount) => new([], new EnvDef?[8], new LfoSpec?[8], [new ModSlot("constant", "amp.pitch", amount)]);

    private static short[] Shaped(short[] from, SamplerVoiceSpec spec, long gate, ExpressionCurves? curves) =>
        SamplerVoice.Shape(from, spec, Rate, 60, 100, gate, 0, 120, 4, curves: curves);

    public static TheoryData<double, int> Bends => new()
    {
        { 1, 0 },          // the fastest read: two octaves up the whole note, the edge of the cut
        { 0, 700 },        // a curve a fifth up
        { -1, -2400 },     // far down: the note reads less than it plays
        { 0, 0 },          // no bend: the plain path
    };

    [Theory]
    [MemberData(nameof(Bends))]
    public void A_held_note_shaped_from_the_heard_part_is_the_note_shaped_from_the_whole_sample(double amount, int cents)
    {
        const long gate = 4000;
        long hit = gate + 1600;
        ExpressionCurves? curves = cents == 0 ? null : new ExpressionCurves(Pitch: [(0, 0), (1_000_000, cents)]);
        short[] whole = Long(), heard = SamplerVoice.Heard(whole, gate, Amp, Rate);
        Assert.Equal((hit * SamplerVoice.MaxReadSpeed) + 2, heard.Length);
        short[] full = Shaped(whole, Spec(amount), gate, curves), cut = Shaped(heard, Spec(amount), gate, curves);
        int heardFrames = (int)Math.Min(hit, full.Length);
        Assert.True(cut.Length >= heardFrames, $"the cut note has {cut.Length} frames, the hit plays {heardFrames}");
        for (int i = 0; i < heardFrames; i++)
        {
            if (full[i] != cut[i]) Assert.Fail($"frame {i}: {full[i]} against {cut[i]}");
        }
    }

    [Fact]
    public void A_note_that_plays_its_whole_sample_or_has_no_envelope_keeps_the_whole_sample()
    {
        short[] whole = Long();
        Assert.Same(whole, SamplerVoice.Heard(whole, long.MaxValue, Amp, Rate));
        Assert.Same(whole, SamplerVoice.Heard(whole, 4000, null, Rate));
        Assert.Same(whole, SamplerVoice.Heard(whole, 20_000, Amp, Rate));   // the hit can hear past the end of the sample
    }
}
