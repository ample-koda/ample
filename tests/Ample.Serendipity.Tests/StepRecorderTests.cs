namespace Ample.Serendipity.Tests;

/// <summary>What one document hands to Redux: typing in groups, edits one by one, undo and redo, and never a step for a change that is not one.</summary>
public sealed class StepRecorderTests
{
    private readonly List<ReduxStep> steps = [];

    private StepRecorder Make() => new("songs/a.amplet", s => { steps.Add(s); return ReduxRecordResult.Queued; }, () => DateTimeOffset.UnixEpoch);

    [Fact]
    public void Typing_in_a_row_is_one_step_from_the_text_before_the_first_key_to_the_text_now()
    {
        StepRecorder recorder = Make();
        recorder.Typed("tempo 10", "tempo 100", 1);
        recorder.Typed("tempo 100", "tempo 1000", 2);
        recorder.Typed("tempo 1000", "tempo 120", 3);
        Assert.Empty(steps);   // nothing until the group ends
        Assert.True(recorder.HasPendingTyping);
        recorder.FlushTyping();
        ReduxStep step = Assert.Single(steps);
        Assert.Equal(ReduxKind.Typing, step.Kind);
        Assert.Equal("tempo 10", step.Before);
        Assert.Equal("tempo 120", step.After);
        Assert.Equal(3, step.Revision);
        Assert.Equal("songs/a.amplet", step.Path);
        Assert.False(recorder.HasPendingTyping);
    }

    [Fact]
    public void Typing_that_ends_with_the_same_text_leaves_no_step()
    {
        StepRecorder recorder = Make();
        recorder.Typed("abc", "abcd", 1);
        recorder.Typed("abcd", "abc", 2);
        recorder.FlushTyping();
        Assert.Empty(steps);
        Assert.False(recorder.HasPendingTyping);
    }

    [Fact]
    public void Flushing_twice_or_with_nothing_typed_makes_no_step()
    {
        StepRecorder recorder = Make();
        recorder.FlushTyping();
        recorder.Typed("a", "ab", 1);
        recorder.FlushTyping();
        recorder.FlushTyping();
        Assert.Single(steps);
    }

    [Fact]
    public void A_graphical_edit_ends_the_typing_group_first_so_the_order_is_right()
    {
        StepRecorder recorder = Make();
        recorder.Typed("a", "ab", 1);
        recorder.Edit("Moved riff.", "ab", "ab\nlayout riff 10 20", 2);
        Assert.Equal([ReduxKind.Typing, ReduxKind.Edit], steps.Select(s => s.Kind));
        Assert.Equal("Moved riff", steps[1].Description);   // the closing full stop is not part of the description
        Assert.Equal("ab", steps[1].Before);
        Assert.NotEqual(steps[0].GroupId, steps[1].GroupId);
    }

    [Fact]
    public void An_edit_that_changes_nothing_makes_no_step()
    {
        StepRecorder recorder = Make();
        recorder.Edit("Moved riff.", "same", "same", 1);
        Assert.Empty(steps);
    }

    [Fact]
    public void Undo_and_redo_are_steps_of_the_undo_kind()
    {
        StepRecorder recorder = Make();
        recorder.Navigated("Undone.", "b", "a", 5);
        recorder.Navigated("Redone.", "a", "b", 6);
        Assert.Equal([ReduxKind.UndoRedo, ReduxKind.UndoRedo], steps.Select(s => s.Kind));
        Assert.Equal(["Undone", "Redone"], steps.Select(s => s.Description));
    }

    [Theory]
    [InlineData("a\nb\nc", "a\nbX\nc", "Typed at line 2 (+1 characters)")]
    [InlineData("abc", "abcdef", "Typed at line 1 (+3 characters)")]
    [InlineData("abcdef", "abc", "Typed at line 1 (-3 characters)")]
    [InlineData("one\ntwo\nthree", "one\ntwo\nXX", "Typed at line 3 (+2 -5 characters)")]
    public void A_typing_group_is_described_by_its_line_and_its_size(string before, string after, string expected) => Assert.Equal(expected, StepRecorder.DescribeTyping(before, after));

    [Fact]
    public void A_queue_that_is_full_does_not_make_the_recorder_fail()
    {
        StepRecorder recorder = new("a.amplet", _ => ReduxRecordResult.QueueFull);
        recorder.Typed("a", "b", 1);
        recorder.FlushTyping();   // the step could not be kept: the recorder carries on and does not keep the group
        Assert.False(recorder.HasPendingTyping);
    }

    [Fact]
    public void A_paste_after_typing_ends_the_typing_and_is_a_step_of_its_own()
    {
        StepRecorder recorder = Make();
        recorder.Typed("a", "ab", 1);
        recorder.Moment(ReduxKind.Paste, "Pasted 8 lines", "ab", "ab-pasted", 2);
        Assert.Equal([ReduxKind.Typing, ReduxKind.Paste], steps.Select(st => st.Kind));
        Assert.Equal(("ab", "ab-pasted"), (steps[1].Before, steps[1].After));
        Assert.Equal("Pasted 8 lines", steps[1].Description);
    }

    [Fact]
    public void A_build_is_a_marker_with_the_built_text_even_when_nothing_changed()
    {
        StepRecorder recorder = Make();
        recorder.Typed("a", "ab", 1);
        recorder.Marker(ReduxKind.Build, "Built", "ab", 1);
        recorder.Marker(ReduxKind.Build, "Built", "ab", 1);
        Assert.Equal([ReduxKind.Typing, ReduxKind.Build, ReduxKind.Build], steps.Select(st => st.Kind));
        Assert.Null(steps[1].Before);
        Assert.Equal("ab", steps[1].After);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("one", 1)]
    [InlineData("a\nb\nc\nd\ne", 5)]
    [InlineData("a\r\nb\r\nc\r\nd\r\ne\r\nf\r\n", 6)]
    public void Pasted_lines_are_counted_without_the_last_line_end(string text, int lines) => Assert.Equal(lines, CodeEditor.PasteLines(text));
}
