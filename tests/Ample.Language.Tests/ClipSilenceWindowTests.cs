
namespace Ample.Language.Tests;

/// <summary>A clip that hides bars at its start and has its notes as text: the notes are written that many bars later than they are heard.</summary>
public sealed class ClipSilenceWindowTests
{
    // four bars are hidden, the notes stand in the written bars 5 to 8, so they are heard in bars 1 to 4
    private const string Notes = "  offset -4bars\n  notes 5:0:1:60:96 6:0:1:62:96 7:0:1:64:96 8:0:1:65:96\n";

    // a clip in ticks is not in the note flow, so the warning is worked out from its text
    [Fact]
    public void Notes_behind_the_hidden_bars_are_not_called_silent()
    {
        AmpleDocument doc = Parser.Parse(
            "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4 {\n  ppq 480\n"
            + Notes.Replace(":1:", ":480:", StringComparison.Ordinal) + "}\n\nsynth lead at 1 for 4 {\n  from riff.notes -> notes\n}\n",
            Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2270");
    }

    // the note that is heard in bar 2, where the synth has no clip, is written in bar 6: the older song played it, so the step to ample 4 writes the word that keeps it
    [Fact]
    public void A_note_behind_the_hidden_bars_in_a_gap_is_kept_by_the_step_to_ample_4()
    {
        const string Old = "composition \"t\" { ample 3  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4 {\n" + Notes + "}\n\n"
            + "synth lead at 1 for 1, 3 for 1 {\n  from riff.notes -> notes\n}\n";
        Assert.Contains("gap-notes ample-legacy-v0.3.2", AmpleMigration.Plan(Old, Corpus.Spec).Text, StringComparison.Ordinal);
    }
}
