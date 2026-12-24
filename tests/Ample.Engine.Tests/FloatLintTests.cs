using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>AMP1153 and the takes word of a block (AMP1151, AMP1154), plan/float-ample4 step 1.</summary>
public sealed class FloatLintTests
{
    private static AmpleDocument Parse(string text) => Parser.Parse(text, EngineRig.Spec);

    private const string Chain = "\nmixer m at 1 for 1 {\n}\n\nchorus c at 1 for 1 {\n  TAKES  from m.audio -> audio\n}\n";

    private static string Song(int version, string takesLine, string extra = "") =>
        $"composition \"s\" {{ ample {version}{extra}  tempo 100  master-seed 1 }}\n" + Chain.Replace("TAKES", takesLine);

    [Fact]
    public void A_block_without_a_float_path_after_a_float_block_is_named_in_ample_3()
    {
        // in ample 3 nearly every block floats; a model that answers from its service in 16 bits (ai-voice) still rounds
        string song = "composition \"s\" { ample 3  tempo 100  master-seed 1 }\nmixer m at 1 for 1 {\n}\n\nai-voice v at 1 for 1 {\n  lyrics \"la\"\n  from m.audio -> reference\n}\n";
        Diagnostic note = Assert.Single(FloatLint.Check(Parse(song)));
        Assert.Equal("AMP1153", note.Code);
        Assert.Contains("ai-voice v", note.Message, StringComparison.Ordinal);
        Assert.Empty(FloatLint.Check(Parse(Song(3, string.Empty))));   // chorus has a float path in ample 3
    }

    [Fact]
    public void A_block_that_says_takes_16_is_left_alone()
    {
        Assert.Empty(FloatLint.Check(Parse(Song(3, "takes 16\n  "))));
    }

    [Fact]
    public void A_song_with_16_bit_takes_gives_no_note()
    {
        Assert.Empty(FloatLint.Check(Parse(Song(3, string.Empty, "  takes 16"))));
        Assert.Empty(FloatLint.Check(Parse(Song(2, string.Empty))));
    }

    [Fact]
    public void The_four_blocks_of_the_legacy_word_still_float_a_mixer_and_name_the_next_block()
    {
        Diagnostic note = Assert.Single(FloatLint.Check(Parse(Song(3, string.Empty, "  takes float ample-legacy-v0.2.2"))));
        Assert.Contains("chorus c", note.Message, StringComparison.Ordinal);   // its float path is from ample 3 on, not in the legacy four
    }

    [Fact]
    public void Takes_on_a_block_needs_ample_3_and_a_known_word()
    {
        Assert.Contains(Parse(Song(2, "takes 16\n  ")).Diagnostics, d => d.Code == "AMP1151");
        Assert.DoesNotContain(Parse(Song(3, "takes 16\n  ")).Diagnostics, d => d.Code is "AMP1151" or "AMP1154");
        Assert.Contains(Parse(Song(3, "takes 24\n  ")).Diagnostics, d => d.Code == "AMP1154");
    }

    [Fact]
    public void A_block_without_an_audio_output_makes_no_16_bit_take_and_is_not_named()
    {
        // a follow makes a control from its input: no 16-bit take comes out (the report of a 7-minute song, 2026-12-19)
        AmpleDocument doc = Parse("composition \"s\" { ample 3  tempo 100  master-seed 1 }\nmixer m at 1 for 1 {\n}\n\nfollow f {\n  from m.audio -> audio\n}\n");
        Assert.Empty(FloatLint.Check(doc, EngineRig.Spec));
        Assert.Single(FloatLint.Check(doc));   // without the spec the table alone cannot tell
    }
}
