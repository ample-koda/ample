using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The completion of a one-line note in a midi-clip: the next note, the pitches of the clip and the fields not written yet (owner, 2026-12-17).</summary>
public sealed class NoteLineCompletionTests
{
    private const string Head = "composition \"demo\" { ample 3  tempo 128  master-seed 1 }\nmidi-clip clip {\n  notes {\n"
        + "    note C2  at 34:2  len 0.35  vel 120\n    note E2  at 34:3  len 0.35  vel 110\n";

    private static IReadOnlyList<CompletionItem> At(string line) =>
        Queries.CompletionAt(Parser.Parse(Head + line + "\n  }\n}\n", EngineRig.Spec), EngineRig.Spec, 6, line.Length + 1);

    [Fact]
    public void An_empty_line_proposes_the_next_note_one_step_after_the_note_above()
    {
        CompletionItem note = Assert.Single(At("    n"));
        Assert.Equal("note E2  at 35:0  len 0.35  vel 110", note.Insert);
        Assert.Equal("note E2  at 35:0  len 0.35  vel 110", Assert.Single(At("    ")).Insert);
    }

    [Fact]
    public void The_pitch_proposes_the_pitches_of_the_clip_the_nearest_first()
    {
        Assert.Equal(["E2", "C2"], At("    note C").Select(i => i.Label));
    }

    [Fact]
    public void After_the_pitch_the_fields_not_written_come_with_the_values_of_the_note_above()
    {
        Assert.Equal(["at 35:0", "len 0.35", "vel 110"], At("    note C2 ").Select(i => i.Insert));
        Assert.Equal(["len 0.35", "vel 110"], At("    note C2  at 35:1  l").Select(i => i.Insert));
        Assert.Equal("35:0", Assert.Single(At("    note C2  at ")).Label);
        Assert.Empty(At("    note C2  at 35:1  len 0.35  vel 100 "));
    }

    [Fact]
    public void A_line_outside_a_notes_section_keeps_the_parameters_of_the_clip()
    {
        const string Song = "composition \"demo\" { ample 3  tempo 128  master-seed 1 }\nmidi-clip clip {\n  \n}\n";
        IReadOnlyList<CompletionItem> items = Queries.CompletionAt(Parser.Parse(Song, EngineRig.Spec), EngineRig.Spec, 3, 3);
        Assert.Contains(items, i => i.Label == "notes");
    }
}
