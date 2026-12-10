namespace Ample.Serendipity.Tests;

/// <summary>Rebuilding an older text of a file from the text now and its Redux steps: exactly right, or not at all.</summary>
public sealed class ReduxHistoryTests
{
    private static long seq;

    // a step as the sink writes it (payload through the real writer)
    private static ReduxTextStep Step(ReduxKind kind, string? before, string? after) =>
        ReduxTextStep.From(++seq, JournalReduxSink.Payload(new ReduxStep(kind, "a.amplet", "x", "g", 1, before, after, DateTimeOffset.UnixEpoch)));

    [Fact]
    public void Every_older_text_of_a_chain_of_steps_is_rebuilt_exactly()
    {
        string[] texts = ["tempo 100", "tempo 120", "tempo 120\nsq", "tempo 124\nsq", "tempo 124\nsq\nmix"];
        List<ReduxTextStep> steps = [];
        for (int i = 1; i < texts.Length; i++) steps.Add(Step(ReduxKind.Typing, texts[i - 1], texts[i]));
        IEnumerable<ReduxTextStep> newest = Enumerable.Reverse(steps);
        for (int i = 0; i < steps.Count; i++)
        {
            ReduxVersion? v = ReduxHistory.At(texts[^1], newest, steps[i].Seq, out string? problem);
            Assert.Null(problem);
            Assert.Equal(texts[i], v!.Before);
            Assert.Equal(texts[i + 1], v.After);
        }
    }

    [Fact]
    public void A_text_that_changed_outside_the_studio_gives_no_version_and_says_why()
    {
        ReduxTextStep a = Step(ReduxKind.Typing, "one", "two");
        ReduxTextStep b = Step(ReduxKind.Typing, "two", "three");
        Assert.Null(ReduxHistory.At("changed elsewhere", [b, a], a.Seq, out string? problem));
        Assert.Contains("not complete", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_build_marker_with_the_whole_text_is_a_fresh_start()
    {
        ReduxTextStep a = Step(ReduxKind.Typing, "one", "two");
        ReduxTextStep build = Step(ReduxKind.Build, null, "two");
        ReduxTextStep c = Step(ReduxKind.Typing, "two", "two!");
        ReduxVersion? v = ReduxHistory.At("two!", [c, build, a], a.Seq, out _);
        Assert.Equal(("one", "two"), (v!.Before, v.After));
        ReduxVersion? atBuild = ReduxHistory.At("two!", [c, build, a], build.Seq, out _);
        Assert.Equal(("two", "two"), (atBuild!.Before, atBuild.After));
    }

    [Fact]
    public void A_change_that_was_closed_without_saving_is_read_forward_and_the_chain_goes_on()
    {
        ReduxTextStep a = Step(ReduxKind.Typing, "saved v1", "saved v2");
        ReduxTextStep typed = Step(ReduxKind.Typing, "saved v2", "saved v2 lost words");
        ReduxTextStep closed = Step(ReduxKind.CloseWithChanges, "saved v2", "saved v2 lost words");
        ReduxTextStep later = Step(ReduxKind.Typing, "saved v2", "saved v3");
        List<ReduxTextStep> newest = [later, closed, typed, a];
        ReduxVersion? lost = ReduxHistory.At("saved v3", newest, closed.Seq, out _);
        Assert.Equal("saved v2 lost words", lost!.After);   // the words that were thrown away can be found again
        ReduxVersion? typedVersion = ReduxHistory.At("saved v3", newest, typed.Seq, out _);
        Assert.Equal(("saved v2", "saved v2 lost words"), (typedVersion!.Before, typedVersion.After));
        ReduxVersion? first = ReduxHistory.At("saved v3", newest, a.Seq, out string? problem);
        Assert.Null(problem);
        Assert.Equal(("saved v1", "saved v2"), (first!.Before, first.After));
    }

    [Fact]
    public void A_damaged_or_missing_record_gives_no_version()
    {
        Assert.Null(ReduxHistory.At("x", [ReduxTextStep.From(++seq, "{not json")], seq, out string? problem));
        Assert.NotNull(problem);
        Assert.Null(ReduxHistory.At("x", [], 12345, out problem));
        Assert.Contains("not found", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_patch_that_does_not_fit_the_text_is_never_applied()
    {
        ReduxTextStep wrong = new(++seq, ReduxPatch.Hash("before"), ReduxPatch.Hash("ab"), new ReduxPatch(5, "x", "zzzz"), null);
        ReduxVersion? v = ReduxHistory.At("ab", [wrong], wrong.Seq, out _);
        Assert.Null(v!.Before);   // the after text is known (its hash matches), the one before cannot be made
        Assert.Equal("ab", v.After);
    }
}
