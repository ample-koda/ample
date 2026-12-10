using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// Pins what auto(...), lfo(...) and env(...) give today (a checksum of the per-sample curve) so that the segment shapes (plan ID13) cannot change a text written
/// without a shape. The same texts and checksums are pinned in the browser twin (web/lib/test/automation-pin.test.mjs).
/// </summary>
public sealed class AutomationPinTests
{
    private const int Rate = 44100;
    private const int SamplesPerBar = 8820;   // a short bar keeps the pins small; the arithmetic is the same

    /// <summary>The pinned texts with their scale (1 whole numbers, 100 hundredths) and the FNV-1a checksum of the curve over 6 bars.</summary>
    public static readonly (string Text, int Scale, uint Checksum)[] Pins =
    [
        ("auto(1:0, 3:100)", 1, 2537985901u),
        ("auto(1:-60, 5:0, 33:0)", 1, 2338495005u),
        ("auto(2:50, 1:0)", 1, 3540437411u),
        ("auto(1:0, 2.5:80, 4:20)", 1, 988321585u),
        ("auto(0.5s:0, 1.2s:100)", 1, 2968443057u),
        ("auto(1:-6.5 dB, 3:0)", 100, 1277231201u),
        ("lfo(4, -12, 0)", 1, 1387715469u),
        ("env(1, 2, 2, 2, -40, 0)", 1, 3026047197u),
        ("auto(3:7)", 1, 425962909u),
    ];

    /// <summary>The FNV-1a checksum of the per-sample curve of a text.</summary>
    /// <param name="text">The automation text.</param>
    /// <param name="scale">The scale of the values.</param>
    /// <returns>The checksum.</returns>
    public static uint Checksum(string text, int scale)
    {
        int[] curve = Automation.CurveAt(Automation.ParseSamples(text, SamplesPerBar, Rate, scale), 1, SamplesPerBar, 6 * SamplesPerBar, v => v);
        uint hash = 2166136261;
        foreach (int v in curve) hash = unchecked((hash ^ (uint)v) * 16777619);
        return hash;
    }

    [Fact]
    public void The_texts_written_without_a_shape_give_the_curve_they_always_gave()
    {
        string[] wrong = [.. Pins.Where(p => Checksum(p.Text, p.Scale) != p.Checksum).Select(p => $"(\"{p.Text}\", {p.Scale}, {Checksum(p.Text, p.Scale)}u)")];
        Assert.True(wrong.Length == 0, string.Join(" | ", wrong));
    }
}
