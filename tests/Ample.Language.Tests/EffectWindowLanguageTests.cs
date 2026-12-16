namespace Ample.Language.Tests;

/// <summary>The window of an effect after a mixer (issue 2480): the rule, its crop word, the note and the types it belongs to.</summary>
public sealed class EffectWindowLanguageTests
{
    private const string Body = "midi-clip n at 1 for 4 {\n  bars 1\n  notes 1:0:4:60:100\n}\n\nsynth s {\n  from n.notes -> notes\n}\n\n"
        + "mixer band {\n  inputs 1\n  from s.audio -> audio1\n}\n\nvolume fx at 3 for 1 {\n  from band.audio -> audio\n}\n";

    private static string Head(int ample) => $"composition \"x\" {{ ample {ample}  tempo 100  master-seed 1 }}\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    [Fact]
    public void Every_type_has_the_crop_line_and_every_effect_that_reads_audio_is_a_type()
    {
        foreach (string type in EffectWindow.Types)
        {
            TemplateSpec template = Corpus.Spec.Templates[type];
            Assert.Contains(template.Inputs, i => i.Type == "audio");
            Assert.True(template.Parameters.ContainsKey("crop"), type);
            Assert.Equal(EffectWindow.Own, template.Parameters["crop"]);
        }

        // plugin-effect has no window yet (its render covers latency and tail itself)
        // the vocoder reads a modulator and a carrier, not "in": the arranged rule does not follow them, so it has no window and no crop line
        Assert.False(Corpus.Spec.Templates["vocoder"].Parameters.ContainsKey("crop"));
        foreach (TemplateSpec template in Corpus.Spec.Templates.Values.Where(t => t.Category == "Effects" && t.Id is not ("vocoder" or "plugin-effect") && t.Inputs.Any(i => i.Type == "audio")))
        {
            Assert.Contains(template.Id, EffectWindow.Types);
        }
    }

    [Fact]
    public void An_effect_with_a_placement_after_a_mixer_has_a_window_from_ample_3_and_not_before()
    {
        BlockNode Fx(int ample) => Parse(Head(ample) + Body).Blocks.Single(b => b.Name == "fx");
        AmpleDocument three = Parse(Head(3) + Body);
        Assert.Equal((3, 1), EffectWindow.Of(Fx(3), three.Blocks, 3));
        Assert.Null(EffectWindow.Of(Fx(2), Parse(Head(2) + Body).Blocks, 2));
        Assert.Null(EffectWindow.Of(Fx(1), Parse(Head(1) + Body).Blocks, 1));
    }

    [Fact]
    public void The_crop_word_of_the_block_decides_and_the_default_equals_no_word()
    {
        const string Open = "volume fx at 3 for 1 {\n";
        BlockNode Fx(string crop, int ample) =>
            Parse(Head(ample) + Body.Replace(Open, Open + crop, StringComparison.Ordinal)).Blocks.Single(b => b.Name == "fx");
        Assert.True(EffectWindow.IsLegacy(Fx("  crop " + EffectWindow.Legacy + "\n", 3), 3));
        Assert.False(EffectWindow.IsLegacy(Fx("  crop own\n", 2), 2));
        Assert.Equal(EffectWindow.IsLegacy(Fx("", 3), 3), EffectWindow.IsLegacy(Fx("  crop own\n", 3), 3));
        Assert.True(EffectWindow.IsLegacy("ample-legacy-v0.2.2  # the old sound", 3));
    }

    [Fact]
    public void An_effect_after_a_block_that_is_not_arranged_has_no_window_of_this_kind()
    {
        // the placed effect of 2026-12-09 reads its bars by BuildEngine.InputShift; the window is only for an arranged input
        string text = Head(3) + Body.Replace("from band.audio -> audio\n}\n", "from s.audio -> audio\n}\n", StringComparison.Ordinal);
        AmpleDocument doc = Parse(text);
        Assert.Null(EffectWindow.Of(doc.Blocks.Single(b => b.Name == "fx"), doc.Blocks, 3));
    }

    [Fact]
    public void The_migration_writes_the_old_reading_into_that_effect_only_and_the_song_gets_the_note()
    {
        string text = Head(2) + Body;
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec);
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(EffectWindow.Legacy, after.Blocks.Single(b => b.Name == "fx").Parameters.Single(p => p.Name == "crop").Value);
        Assert.DoesNotContain(after.Blocks.Where(b => b.Name != "fx"), b => b.Parameters.Any(p => p.Name == "crop"));
        Assert.Null(EffectWindow.Of(after.Blocks.Single(b => b.Name == "fx"), after.Blocks, 3));   // the migrated song keeps the old reading
        Diagnostic note = Assert.Single(Parse(text).Diagnostics, d => d.Code == "AMP1150");
        Assert.Equal(Severity.Info, note.Severity);
        Assert.Contains("crop " + EffectWindow.Legacy, note.Fix!.Text, StringComparison.Ordinal);
        // an effect after an instrument, and a song of ample 3, get nothing
        Assert.DoesNotContain(Parse(Head(2) + Body.Replace("from band.audio -> audio\n}\n", "from s.audio -> audio\n}\n", StringComparison.Ordinal)).Diagnostics, d => d.Code == "AMP1150");
        Assert.DoesNotContain(Parse(Head(3) + Body).Diagnostics, d => d.Code is "AMP1150" or "AMP1133");
    }
}
