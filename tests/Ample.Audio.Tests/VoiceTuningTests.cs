using System.Globalization;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>A Scala file as the pitch of the keys (FN-08). The twin is tested in web/lib/test/voice-tuning.test.mjs with the same numbers.</summary>
[Trait("Tracker", "FN-08")]
public sealed class VoiceTuningTests
{
    private static string Equal(int steps) => $"! equal.scl\n!\n{steps} equal steps\n {steps}\n!\n"
        + string.Concat(Enumerable.Range(1, steps).Select(i => " " + (1200.0 * i / steps).ToString("F5", CultureInfo.InvariantCulture) + "\n"));

    [Fact]
    public void Nineteen_steps_give_every_key_its_place_and_the_root_keeps_its_own()
    {
        VoiceTuning tuning = VoiceTuning.Parse("b", "19.scl", Equal(19), 60);
        Assert.Equal(0, tuning.Cents(60));
        foreach (int key in new[] { 0, 41, 59, 61, 72, 79, 127 }) Assert.Equal(((key - 60) * 1200.0 / 19) - (100 * (key - 60)), tuning.Cents(key), 0.01);
        Assert.Equal(tuning.Cents(127), tuning.Cents(140));
        Assert.Equal(tuning.Cents(0), tuning.Cents(-3));
        Assert.Equal(0, VoiceTuning.Parse("b", "19.scl", Equal(19), 69).Cents(69));
    }

    [Fact]
    public void Twelve_equal_steps_change_nothing()
    {
        VoiceTuning tuning = VoiceTuning.Parse("b", "12.scl", Equal(12), 60);
        for (int key = 0; key < 128; key++) Assert.Equal(0, tuning.Cents(key), 1e-6);
    }

    [Fact]
    public void A_bad_line_is_refused_with_its_number()
    {
        string text = Equal(12).Replace(" 300.00000\n", " three hundred\n", StringComparison.Ordinal);
        AmpleException refused = Assert.Throws<AmpleException>(() => VoiceTuning.Parse("lead", "12.scl", text, 60));
        Assert.Equal("AMP5351", refused.DiagnosticCode);
        Assert.Contains("lead: the tuning 12.scl, line 8:", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_outside_the_project_a_missing_one_and_no_file()
    {
        string folder = Directory.CreateTempSubdirectory("ample-scale-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "19.scl"), Equal(19));
            Assert.Null(VoiceTuning.Load(folder, "b", string.Empty, 60));
            Assert.Equal((1200.0 / 19) - 100, VoiceTuning.Load(folder, "b", "19.scl", 60)!.Cents(61), 0.01);
            Assert.Throws<AmpleException>(() => VoiceTuning.Load(folder, "b", "none.scl", 60));
            Assert.Throws<AmpleException>(() => VoiceTuning.Load(folder, "b", "../19.scl", 60));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
