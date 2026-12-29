using System.IO;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>Several voices or channels of the rack that are chosen together: which ones, and what is done with them is one change.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class RackManyTests
{
    private const string Song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\n}\n\n"
        + "sequencer sq at 1 for 4 {\n  sequence {\n    sequencer 1\n    channel one drum sample=samples/a.wav\n    channel two drum sample=samples/b.wav\n"
        + "    channel three drum sample=samples/c.wav\n    pattern a bars=1\n      one x...x...x...x...\n      two ....x.......x...\n      three x.......x.......\n"
        + "    playlist\n      clip a track=1 at=1 for=4\n  }\n}\n\n"
        + "mixer console {\n  inputs 4\n  from beat.audio -> audio1\n  from sq.audio -> audio2\n}\n\nmaster out {\n  from console.audio -> audio\n}\n";

    private static async Task Run(Action<SongDocument, SongDocument.SongRackPanel> body)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-many-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "many.amplet"), Song);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                SongDocument.SongRackPanel rack = new(doc);
                rack.Draw();
                body(doc, rack);
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }

    private static int At(SongRackView view, string name) => view.Rows.ToList().FindIndex(r => r.Name == name);

    private static void Choose(SongRackView view, string from, string to)
    {
        view.Focus(At(view, from));
        view.Pick(At(view, to), one: false);
    }

    [Fact]
    public Task Shift_takes_the_rows_between_and_Ctrl_Shift_one_more_or_less_of_the_same_block() => Run((_, rack) =>
    {
        SongRackView view = rack.View;
        Choose(view, "hat", "kick");
        Assert.Equal(["kick", "snare", "hat"], view.Picked.Select(r => r.Name));
        view.Pick(At(view, "snare"), one: true);
        Assert.Equal(["kick", "hat"], view.Picked.Select(r => r.Name));
        view.Pick(At(view, "two"), one: true);   // of another block: a new choice
        Assert.Equal(["two"], view.Picked.Select(r => r.Name));
    });

    [Fact]
    public Task The_Edit_menu_deletes_only_rows_that_are_drawn_as_chosen() => Run((doc, rack) =>
    {
        IEditView edit = rack.View;
        Assert.False(edit.CanEdit(EditAct.Delete));   // the first row has the keys, but the rack has no keyboard: nothing looks chosen
        Assert.False(edit.CanEdit(EditAct.Duplicate));
        rack.View.Pick(At(rack.View, "two"), one: true);
        Assert.True(edit.CanEdit(EditAct.Delete));
        edit.Edit(EditAct.Delete);
        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        Assert.Equal(-1, At(rack.View, "two"));   // that one, not the row that has the keys
        Assert.NotEqual(-1, At(rack.View, "kick"));
    });

    [Fact]
    public Task Voices_are_muted_turned_and_deleted_in_one_step_of_Undo() => Run((doc, rack) =>
    {
        Choose(rack.View, "kick", "snare");
        rack.Many(rack.View.Picked, RackMany.Mute);
        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        Assert.Equal([true, true, false], rack.View.Rows.Where(r => r.Kind == RackRowKind.Voice).Select(r => r.Mute));
        doc.Undo();
        Assert.Equal(Song, doc.Text);

        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        rack.View.Do("rack-right");
        Assert.Contains("kick:.x...x...x...x.. snare:.....x.......x.. hat:x.x.x.x.x.x.x.x.", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(Song, doc.Text);

        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        rack.Many(rack.View.Picked, RackMany.Delete);
        Assert.Contains("pattern hat:x.x.x.x.x.x.x.x.", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task All_voices_cannot_go() => Run((doc, rack) =>
    {
        Choose(rack.View, "kick", "hat");
        rack.Many(rack.View.Picked, RackMany.Delete);
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task Channels_are_copied_cleared_and_deleted_in_one_step_of_Undo() => Run((doc, rack) =>
    {
        Choose(rack.View, "one", "two");
        rack.View.Do("rack-clone");
        Assert.Contains("channel one-copy", doc.Text, StringComparison.Ordinal);
        Assert.Contains("channel two-copy", doc.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("three-copy", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(Song, doc.Text);

        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        rack.Many(rack.View.Picked, RackMany.Clear);
        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        int Hits(string name) => rack.View.Rows.First(r => r.Name == name).Steps!.Count(c => c.Value != '.');
        Assert.Equal((0, 0, 2), (Hits("one"), Hits("two"), Hits("three")));
        doc.Undo();
        Assert.Equal(Song, doc.Text);

        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        rack.Many(rack.View.Picked, RackMany.Delete);
        Assert.DoesNotContain("channel one", doc.Text, StringComparison.Ordinal);
        Assert.Contains("channel three", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Theory]
    [InlineData("kick", "snare", "hat")]
    [InlineData("one", "two", "three")]
    public Task Chosen_rows_get_one_swing_and_the_others_keep_that_of_the_block(string from, string to, string other) => Run((doc, rack) =>
    {
        Choose(rack.View, from, to);
        rack.SwingMany(rack.View.Picked, 30);
        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        double? Of(string name) => rack.View.Rows.First(r => r.Name == name).Swing;
        Assert.Equal((30.0, 30.0), (Of(from), Of(to)));
        Assert.NotEqual(30.0, Of(other));
        rack.SwingMany(rack.View.Picked, null);
        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        Assert.Equal(Of(other), Of(from));
        doc.Undo();
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task The_menu_of_channels_has_Duplicate_and_that_of_voices_has_not() => Run((_, rack) =>
    {
        static string[] Heads(ContextMenu menu) => [.. menu.Items.OfType<MenuItem>().Select(i => i.Header.ToString()!)];
        ContextMenu voices = new(), channels = new();
        Choose(rack.View, "kick", "snare");
        rack.FillManyMenu(rack.View.Picked, voices);
        Choose(rack.View, "one", "two");
        rack.FillManyMenu(rack.View.Picked, channels);
        Assert.DoesNotContain(Heads(voices), h => h.StartsWith("Duplicate", StringComparison.Ordinal));
        Assert.Contains(Heads(channels), h => h.StartsWith("Duplicate", StringComparison.Ordinal));
        Assert.Contains("Delete 2 rows", Heads(voices));
    });

    [Fact]
    public void Ctrl_Enter_reaches_the_command_that_plays_a_row()
    {
        KeyChord chord = KeyMap.FromPress(Key.Enter, Key.None, ModifierKeys.Control)!.Value;
        Assert.Equal("rack-hear", KeyMap.ViewCommandFor(null, "rack", chord)?.Id);
    }
}
