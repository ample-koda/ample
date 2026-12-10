using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The fix buttons of the sound check and their plain words (Z10, Z22): the edit the server makes, refused for anything else.</summary>
public sealed class SoundFixesTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private const string Song = "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "reverb lead {\n  mix 25\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    [Theory]
    [InlineData("normalize", "Add normalize")]
    [InlineData("volume:-3", "Add volume -3 dB")]
    public void The_button_says_what_it_adds(string fix, string label) => Assert.Equal(label, SoundFixes.Label(fix));

    [Theory]
    [InlineData("volume:-3", "Suggested: set the volume 3 dB lower.")]
    [InlineData("volume:-1.5", "Suggested: set the volume 1.5 dB lower.")]
    [InlineData("volume:2", "Suggested: set the volume 2 dB higher.")]
    [InlineData("normalize", "Suggested: bring its level up evenly, to a peak of -3 dB.")]
    public void The_suggestion_is_in_plain_words_not_in_song_syntax(string fix, string words)
    {
        Assert.Equal(words, SoundFixes.Plain(fix));
        Assert.DoesNotContain("volume:", SoundFixes.Plain(fix), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "1 block has no take yet: build the song for a full check.")]
    [InlineData(3, "3 blocks have no take yet: build the song for a full check.")]
    public void The_blocks_without_a_take_are_counted_in_singular_or_plural(int count, string text) => Assert.Equal(text, SoundFixes.NotBuilt(count));

    [Fact]
    public void A_volume_fix_puts_a_volume_block_after_the_block_and_the_master_reads_it()
    {
        (string? text, string? error) = SoundFixes.Apply(Song, Spec, "lead", "volume:-3");
        Assert.Null(error);
        AmpleDocument doc = Parse(text!);
        BlockNode lower = Assert.Single(doc.Blocks, b => b.Name == "lead-lower");
        Assert.Equal("volume", lower.Type);
        Assert.Contains(lower.Parameters, p => p.Name == "gain" && p.Value == "-3");
        Assert.Contains(doc.Blocks.Single(b => b.Name == "out").Froms, f => f.Block == "lead-lower");
    }

    [Fact]
    public void A_normalize_fix_puts_a_normalize_block_with_a_peak_of_minus_three()
    {
        (string? text, string? error) = SoundFixes.Apply(Song, Spec, "lead", "normalize");
        Assert.Null(error);
        BlockNode added = Assert.Single(Parse(text!).Blocks, b => b.Name == "lead-normalize");
        Assert.Equal("normalize", added.Type);
        Assert.Contains(added.Parameters, p => p.Name == "peak" && p.Value == "-3");
    }

    [Theory]
    [InlineData("louder")]
    [InlineData("volume:")]
    [InlineData("volume:-3\nmaster evil {")]
    [InlineData("volume:abc")]
    public void Anything_but_the_two_fixes_with_a_number_is_refused_and_the_song_stays(string fix)
    {
        (string? text, string? error) = SoundFixes.Apply(Song, Spec, "lead", fix);
        Assert.Null(text);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
