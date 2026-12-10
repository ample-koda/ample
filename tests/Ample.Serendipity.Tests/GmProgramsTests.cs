namespace Ample.Serendipity.Tests;

/// <summary>The General MIDI programs by name (plan/native-studio-gaps.md F6).</summary>
public sealed class GmProgramsTests
{
    [Fact]
    public void There_are_128_programs_in_16_families_of_8_and_none_is_empty_or_twice()
    {
        Assert.Equal(128, GmPrograms.Names.Count);
        Assert.Equal(16, GmPrograms.Families.Count);
        Assert.All(GmPrograms.Names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
        Assert.Equal(128, GmPrograms.Names.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData(0, "Acoustic Grand Piano", "Piano")]
    [InlineData(24, "Acoustic Guitar (nylon)", "Guitar")]
    [InlineData(33, "Electric Bass (finger)", "Bass")]
    [InlineData(40, "Violin", "Strings")]
    [InlineData(73, "Flute", "Pipe")]
    [InlineData(80, "Lead 1 (square)", "Synth Lead")]
    [InlineData(127, "Gunshot", "Sound Effects")]
    public void The_known_programs_have_their_name_and_family(int program, string name, string family)
    {
        Assert.Equal(name, GmPrograms.NameOf(program));
        Assert.Equal(family, GmPrograms.FamilyOf(program));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(128)]
    [InlineData(int.MaxValue)]
    public void A_number_outside_0_to_127_has_no_name(int program)
    {
        Assert.Equal(string.Empty, GmPrograms.NameOf(program));
        Assert.Equal(string.Empty, GmPrograms.FamilyOf(program));
    }
}
