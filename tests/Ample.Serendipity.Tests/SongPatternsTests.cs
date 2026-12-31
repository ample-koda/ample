using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What the menus write for the patterns of a drums block and for the notes of an instrument that has none.</summary>
public sealed class SongPatternsTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private const string Song =
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\ndrums beat at 3 for 8 {\n  pattern kick:x...x...x...x... hat:..x...x...x...x.\n  patterns fill=snare:xxxxxxxxxxxxxxxx\n"
        + "  song pattern*3 fill pattern*3 fill\n}\nsynth lead at 5 for 12 {\n  wave saw\n}\nmixer mix {\n  inputs 2\n  from beat.audio -> audio1\n  from lead.audio -> audio2\n}\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    private static SongEditContext Context => new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());

    [Theory]
    [InlineData(3, 2, 1, 0)]
    [InlineData(3, 0, -1, 2)]
    [InlineData(3, -1, 1, 0)]
    [InlineData(0, -1, 1, -1)]
    public void The_wheel_goes_round_the_patterns(int count, int now, int by, int next) => Assert.Equal(next, SongDocument.Stepped(count, now, by));

    [Fact]
    public void A_new_pattern_has_the_voices_of_the_one_that_is_shown_and_no_steps()
    {
        SongEditResult made = SongDocument.WithDrumPattern(Song, Context, "beat", "break", null, DrumPatternSet.Main, out string name);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("break", name);
        Assert.Contains("break=kick:................ hat:................", made.Text, StringComparison.Ordinal);
        NoErrors(made.Text!);
    }

    [Fact]
    public void A_copy_has_the_steps_and_a_free_name()
    {
        SongEditResult made = SongDocument.WithDrumPattern(Song, Context, "beat", "fill", "fill", "fill", out string name);
        Assert.NotEqual("fill", name);
        Assert.Contains($"{name}=snare:xxxxxxxxxxxxxxxx", made.Text, StringComparison.Ordinal);
        NoErrors(made.Text!);
    }

    [Fact]
    public void A_pattern_that_goes_leaves_rest_so_nothing_after_it_moves()
    {
        SongEditResult made = SongDocument.WithoutDrumPattern(Song, Context, "beat", "fill");
        Assert.True(made.Ok, made.Error);
        Assert.Contains("song pattern*3 rest pattern*3 rest", made.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("patterns", made.Text, StringComparison.Ordinal);
        NoErrors(made.Text!);
    }

    [Fact]
    public void An_instrument_without_notes_gets_a_clip_on_its_bars_that_it_reads()
    {
        SongEditResult made = SongDocument.WithNotesFor(Song, Context, "lead", out string clip);
        Assert.True(made.Ok, made.Error);
        Assert.Equal("lead_n", clip);
        AmpleDocument doc = NoErrors(made.Text!);
        Assert.Contains("midi-clip lead_n at 5 for 12 {", made.Text, StringComparison.Ordinal);
        Assert.Contains(doc.Blocks.Single(b => b.Name == "lead").Froms, f => f.Block == "lead_n");
        Assert.False(SongDocument.WithNotesFor(Song, Context, "mix", out _).Ok);
    }

    [Fact]
    public void Every_sound_stands_once_in_the_menu_to_add_one()
    {
        string[] all = [.. InstrumentGroups.Of(Spec).SelectMany(g => g.Types).Select(t => t.Type)];
        Assert.Equal(PlaylistChoices.SourceTypes(Spec).Order(StringComparer.Ordinal), all.Order(StringComparer.Ordinal));
        Assert.Equal("Drums", InstrumentGroups.Of(Spec)[0].Name);
    }

    private static AmpleDocument NoErrors(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }
}
