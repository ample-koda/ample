namespace Ample.Serendipity.Tests;

/// <summary>A row of the list says how a conversation stands now, also after a restart and for the assistant that is not in use.</summary>
public sealed class ConversationRowTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Local);

    private static AssistantRecord Record(string id, string state, int proposed = 0, string provider = "codex", string origin = "assistant", int minutes = 0) =>
        new() { Id = id, Title = id, State = state, Proposed = proposed, Provider = provider, Origin = origin, Updated = Now.AddMinutes(-minutes).ToUniversalTime() };

    [Theory]
    [InlineData("running", 0, null, 0, "stopped", false)]          // the Studio ended while it worked
    [InlineData("running", 0, "running", 0, "working", false)]
    [InlineData("answered", 0, "waiting-approval", 0, "waits for your answer", false)]
    [InlineData("ready", 0, "ready", 2, "2 files proposed", true)]
    [InlineData("ready", 0, "ready", 0, "answered", false)]
    [InlineData("interrupted", 1, "interrupted", 0, "paused · 1 file proposed", true)]
    [InlineData("interrupted", 0, "interrupted", 0, "paused", false)]
    [InlineData("interrupted", 3, null, 0, "answered", false)]     // its copy is gone: nothing to decide
    [InlineData("accepted", 0, "accepted", 0, "accepted", false)]
    [InlineData("answered", 0, "rejected", 0, "answered", false)]  // a question that ended with its answer was not thrown away
    [InlineData("cancelled", 0, null, 0, "stopped", false)]
    [InlineData("failed", 0, null, 0, "failed", false)]
    public void The_word_is_how_it_stands(string kept, int proposed, string? live, int files, string word, bool undecided)
    {
        AssistantStanding[] standing = live is null ? [] : [new AssistantStanding("a", live, files)];
        ConversationRow row = ConversationRow.Of(Record("a", kept, proposed), standing, "codex", Now);
        Assert.Equal((word, undecided), (row.Word, row.Undecided));
    }

    [Fact]
    public void A_proposal_of_the_other_assistant_stays_named_and_cannot_be_resumed_here()
    {
        ConversationRow row = ConversationRow.Of(Record("a", "interrupted", 2, "claude"), [], "codex", Now);
        Assert.Equal(("paused · 2 files proposed", false, false), (row.Word, row.Held, row.CanResume));
        Assert.Contains("Claude", row.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Codex", ConversationRow.Of(Record("b", "answered"), [], "codex", Now).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_a_conversation_of_the_panel_that_rests_can_be_resumed()
    {
        AssistantStanding[] rests = [new("a", "interrupted", 0)];
        Assert.True(ConversationRow.Of(Record("a", "interrupted"), rests, "codex", Now).CanResume);
        Assert.False(ConversationRow.Of(Record("a", "interrupted", origin: "koda"), rests, "codex", Now).CanResume);
    }

    [Fact]
    public void What_works_comes_first_and_then_the_newest()
    {
        IReadOnlyList<ConversationRow> rows = ConversationRow.All(
            [Record("old", "answered", minutes: 50), Record("busy", "running", minutes: 90), Record("new", "answered", minutes: 1)],
            [new AssistantStanding("busy", "running", 0)], "codex", Now);
        Assert.Equal(["busy", "new", "old"], rows.Select(r => r.Id));
    }
}
