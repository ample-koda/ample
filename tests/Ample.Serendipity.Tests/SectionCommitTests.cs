namespace Ample.Serendipity.Tests;

/// <summary>An option row of a section edits the block it was made for, and a text is sent once (Enter and the focus loss that follows are one step of Undo).</summary>
public sealed class SectionCommitTests
{
    [Fact]
    public void Enter_and_the_focus_loss_after_it_send_the_text_once()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        SectionCommit row = new(song, () => 0, "lead", "osc1.level", "0", sent.Add);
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
        SectionCommit row = new(first, () => 0, "lead", "osc1.level", "0", sent.Add);
        // the panel now shows another block of another song: nothing of it can reach this row, which still has its own
        row.Commit("-6");
        Assert.Same(first, Assert.Single(sent).Owner);
        Assert.Equal("lead", sent[0].Block);
    }

    [Fact]
    public void The_edit_carries_the_revision_the_row_was_made_at_not_the_one_of_the_song_now()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        Assert.NotEqual(5, song.Revision);
        new SectionCommit(song, () => 5, "lead", "osc1.level", "0", sent.Add).Commit("-6");
        Assert.Equal(5, Assert.Single(sent).Revision);
    }

    [Fact]
    public void A_refused_edit_is_sent_again_when_the_panel_has_moved_on_to_the_new_revision()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        long stamp = 5;   // the revision of the panel; a kept panel moves it on
        SectionCommit row = new(song, () => stamp, "lead", "osc1.level", "0", sent.Add);
        row.Commit("-6");   // refused later: the song is at revision 6 by now
        row.Commit("-6");   // the same text at the same revision is still one edit
        Assert.Single(sent);
        stamp = 6;
        row.Commit("-6");   // the retry after the panel moved on
        Assert.Equal([5L, 6L], sent.Select(e => e.Revision));
        row.Commit("-9");
        Assert.Equal(6, sent[^1].Revision);
    }

    [Fact]
    public void The_text_the_row_already_has_and_a_missing_song_send_nothing()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        new SectionCommit(song, () => 0, "lead", "osc1.level", "-6", sent.Add).Commit("-6");
        new SectionCommit(null, () => 0, "lead", "osc1.level", "0", sent.Add).Commit("-6");
        Assert.Empty(sent);
    }

    [Fact]
    public void A_changed_text_after_the_first_is_sent_again()
    {
        List<OwnedPropertyEdit<SongDocument>> sent = [];
        SongDocument song = (SongDocument)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SongDocument));
        SectionCommit row = new(song, () => 0, "lead", "osc1.level", "0", sent.Add);
        row.Commit("-6");
        row.Commit("-9");
        Assert.Equal(["-6", "-9"], sent.Select(e => e.Value));
    }
}
