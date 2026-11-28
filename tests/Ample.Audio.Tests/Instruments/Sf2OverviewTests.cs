using Ample.Audio.Instruments;
using Ample.Core.Abstractions;

namespace Ample.Core.Tests.Instruments;

/// <summary>V5: the read-only overview of a SoundFont that the Studio's viewer shows, read with the bounds-checked Sf2Reader.</summary>
public sealed class Sf2OverviewTests
{
    [Fact]
    public void The_overview_lists_the_presets_and_the_samples_of_the_file()
    {
        Sf2Overview overview = Sf2Overview.Read(Sf2Fixture.Tiny());

        Assert.Equal("Tiny", overview.Name);
        Assert.Equal("2.01", overview.Version);
        Sf2PresetInfo preset = Assert.Single(overview.Presets);
        Assert.Equal((0, 5, "Tiny Lead", 1), (preset.Bank, preset.Program, preset.Name, preset.Zones));
        Assert.Equal(2, overview.Samples.Count);
        Assert.Equal(("saw", 100L, 44100, 60, "mono"), (overview.Samples[0].Name, overview.Samples[0].Frames, overview.Samples[0].Rate, overview.Samples[0].OriginalPitch, overview.Samples[0].Kind));
        Assert.Equal(1, overview.InstrumentCount);
    }

    [Fact]
    public void A_damaged_file_is_refused_with_AMP5311_and_never_crashes()
    {
        byte[] font = Sf2Fixture.Tiny();
        AmpleException truncated = Assert.Throws<AmpleException>(() => Sf2Overview.Read(font[..(font.Length / 2)]));
        Assert.Equal("AMP5311", truncated.DiagnosticCode);
        Assert.DoesNotContain("AMP5311:", truncated.Message, StringComparison.Ordinal);   // the code once, not again inside the text (bytes as for a file)
        string path = Path.Combine(Path.GetTempPath(), "ample-sf2-" + Guid.NewGuid().ToString("N") + ".sf2");
        File.WriteAllBytes(path, font[..(font.Length / 2)]);
        try
        {
            Assert.Equal(truncated.Message, Assert.Throws<AmpleException>(() => Sf2Overview.Read(path)).Message);
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Throws<AmpleException>(() => Sf2Overview.Read("not a soundfont"u8.ToArray()));
    }

    [Theory]
    [InlineData("Piano\0\0\0", "Piano")]
    [InlineData("a\r\nb", "a  b")]
    [InlineData(null, "")]
    public void A_name_from_the_file_is_cleaned_to_text(string? name, string expected) => Assert.Equal(expected, Sf2Overview.Clean(name));
}
