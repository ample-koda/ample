using Ample.Audio.Engine;
using Ample.Testing;

namespace Ample.Audio.Tests;

/// <summary>The one table of the take format of every block type (plan/float-ample4, D).</summary>
public sealed class TakePrecisionTests
{
    private static string[] SpecTypes() =>
    [
        .. Directory.GetFiles(Path.Combine(RepoRoot.Folder, "spec", "templates"), "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.Ordinal),
    ];

    [Fact]
    public void Every_block_type_of_the_spec_has_an_entry_and_the_table_has_no_other()
    {
        string[] spec = SpecTypes();
        Assert.NotEmpty(spec);
        string[] table = [.. TakePrecision.Types.Order(StringComparer.Ordinal)];
        Assert.Equal<IEnumerable<string>>(spec, table);
    }

    [Theory]
    [InlineData("mixer", false, FloatMode.Legacy, true)]
    [InlineData("bus", false, FloatMode.All, true)]
    [InlineData("volume", false, FloatMode.None, false)]
    [InlineData("synth", false, FloatMode.Legacy, false)]
    [InlineData("synth", false, FloatMode.All, true)]
    [InlineData("compressor", true, FloatMode.All, true)]
    [InlineData("compressor", false, FloatMode.All, true)]
    [InlineData("limiter", true, FloatMode.Legacy, false)]
    [InlineData("gate", false, FloatMode.All, true)]
    [InlineData("physical", false, FloatMode.All, true)]
    [InlineData("physical", false, FloatMode.Legacy, false)]
    [InlineData("synth", true, FloatMode.Legacy, true)]
    [InlineData("synth", true, FloatMode.All, true)]
    [InlineData("synth", true, FloatMode.None, false)]
    [InlineData("reverse", false, FloatMode.All, true)]
    [InlineData("reverse", false, FloatMode.Legacy, false)]
    [InlineData("cut", true, FloatMode.All, true)]
    [InlineData("join", false, FloatMode.None, false)]
    [InlineData("reverb", true, FloatMode.All, true)]
    [InlineData("plugin-effect", true, FloatMode.All, true)]
    [InlineData("choir", true, FloatMode.All, false)]
    [InlineData("eq", true, FloatMode.Legacy, false)]
    [InlineData("no-such-block", true, FloatMode.All, false)]
    public void Makes_answers_per_type_sections_and_mode(string type, bool sections, FloatMode mode, bool expected) =>
        Assert.Equal(expected, TakePrecision.Makes(type, sections, mode));

    [Fact]
    public void The_four_block_answer_of_ample_2_and_3_is_the_legacy_mode_for_every_type()
    {
        foreach (string type in SpecTypes())
        {
            foreach (bool sections in new[] { false, true })
            {
                Assert.Equal(FloatTake.Makes(type, sections, true), TakePrecision.Makes(type, sections, FloatMode.Legacy));
                Assert.False(FloatTake.Makes(type, sections, false));
            }
        }
    }

    [Theory]
    [InlineData(false, false, FloatMode.None)]
    [InlineData(true, false, FloatMode.Legacy)]
    [InlineData(true, true, FloatMode.All)]
    public void The_mode_follows_the_two_flags_of_the_composition_line(bool floatTakes, bool floatAll, FloatMode mode) =>
        Assert.Equal(mode, TakePrecision.ModeOf(floatTakes, floatAll));

    [Fact]
    public void A_float_chain_names_the_first_block_that_rounds_to_16_bit()
    {
        Assert.Equal("choir", TakePrecision.FirstRounding(["volume", "choir", "mixer"], FloatMode.All));
        Assert.Null(TakePrecision.FirstRounding(["choir", "choir"], FloatMode.All));   // no float block before them
        Assert.Null(TakePrecision.FirstRounding(["volume", "mixer", "bus"], FloatMode.All));
        Assert.Null(TakePrecision.FirstRounding(["volume", "plugin-effect"], FloatMode.None));
    }

    [Theory]
    [InlineData(FloatMode.All, "16", FloatMode.None)]
    [InlineData(FloatMode.None, "float", FloatMode.All)]
    [InlineData(FloatMode.Legacy, null, FloatMode.Legacy)]
    [InlineData(FloatMode.All, "\"16\"", FloatMode.None)]
    [InlineData(FloatMode.All, "other", FloatMode.All)]
    public void A_block_word_replaces_the_mode_of_the_song_for_that_block(FloatMode song, string? word, FloatMode expected) =>
        Assert.Equal(expected, TakePrecision.BlockMode(song, word));
}
