namespace Ample.Serendipity.Tests;

/// <summary>M13: when a file that another program changed needs a question.</summary>
public sealed class DiskConflictsTests
{
    [Fact]
    public void A_file_that_is_what_the_studio_knows_needs_no_question()
    {
        Assert.Equal(DiskState.Same, DiskConflicts.Decide("a", "a", "a", false, null));
        Assert.Equal(DiskState.Same, DiskConflicts.Decide("a", "a", "b", true, null));   // my changes only: the file did not move
    }

    [Fact]
    public void A_changed_file_with_a_clean_editor_is_offered_to_load()
    {
        Assert.Equal(DiskState.ChangedClean, DiskConflicts.Decide("new", "old", "old", false, null));
    }

    [Fact]
    public void A_changed_file_with_my_changes_too_is_a_conflict()
    {
        Assert.Equal(DiskState.ChangedDirty, DiskConflicts.Decide("new", "old", "mine", true, null));
    }

    [Fact]
    public void The_editor_already_showing_the_file_text_is_not_a_conflict()
    {
        Assert.Equal(DiskState.Same, DiskConflicts.Decide("same", "old", "same", true, null));
    }

    [Fact]
    public void A_text_the_person_chose_to_ignore_is_not_asked_about_again_but_a_newer_one_is()
    {
        Assert.Equal(DiskState.Same, DiskConflicts.Decide("new", "old", "mine", true, "new"));
        Assert.Equal(DiskState.ChangedDirty, DiskConflicts.Decide("newer", "old", "mine", true, "new"));
    }
}
