namespace Ample.Stairway.Tests;

/// <summary>An option row of a section edits the block it was made for, and a text is sent once (Enter and the focus loss that follows are one step of Undo).</summary>
public sealed class SectionCommitTests
{
    [Fact]
    public void Enter_and_the_focus_loss_after_it_send_the_text_once()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        SectionCommit row = new(song, 0, "lead", "osc1.level", "0", sent.Add);
        row.Commit(" -6 ");   // Enter
        row.Commit("-6");     // the focus loss when the panel is rebuilt
        OwnedPropertyEdit<SongDocument> edit = Assert.Single(sent);
        Assert.Equal(("lead", "osc1.level", "-6"), (edit.Block, edit.Parameter, edit.Value));
    }

    [Fact]
    public void A_row_keeps_the_block_and_the_song_it_was_made_for()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument first = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        SectionCommit row = new(first, 0, "lead", "osc1.level", "0", sent.Add);
        // the panel now shows another block of another song: nothing of it can reach this row, which still has its own
        row.Commit("-6");
        Assert.Same(first, Assert.Single(sent).Owner);
        Assert.Equal("lead", sent[0].Block);
    }

    [Fact]
    public void The_text_the_row_already_has_and_a_missing_song_send_nothing()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        new SectionCommit(song, 0, "lead", "osc1.level", "-6", sent.Add).Commit("-6");
        new SectionCommit(null, 0, "lead", "osc1.level", "0", sent.Add).Commit("-6");
        Assert.Empty(sent);
    }

    [Fact]
    public void A_changed_text_after_the_first_is_sent_again()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        SectionCommit row = new(song, 0, "lead", "osc1.level", "0", sent.Add);
        row.Commit("-6");
        row.Commit("-9");
        Assert.Equal(["-6", "-9"], sent.Select(e => e.Value));
    }
}
