namespace Ample.Serendipity.Tests;

/// <summary>Koda and the list of conversations: what Koda takes along from another one, the way to the panel, and a draft that waits.</summary>
public sealed class KodaPastTests
{
    private const string Before = "aaaaaaaaaaaa";
    private static readonly AssistantRecord Record = new()
    {
        Id = Before,
        Title = "Sends",
        Lines = [new AssistantLine(1, "user", "What does a send do?"), new AssistantLine(2, "tool", "ample_lookup"), new AssistantLine(3, "assistant", "It copies the sound.")],
    };

    private static void OnTheWindow(Action check) => WpfThread.Run(() =>
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try { check(); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    });

    private static void Wait(Task task)
    {
        WpfThread.PumpUntil(() => task.IsCompleted, leastMs: 0);
        task.GetAwaiter().GetResult();
    }

    private static AssistantTask Ready(string id, params AssistantChange[] changes) => new(id, "ready", "prompt", string.Empty, "An answer.", string.Empty, true, [], changes, [], 0);

    private static (KodaLayer Koda, KodaAskingTests.Stand Way) Made(KodaAskingTests.Stand? way = null)
    {
        way ??= new KodaAskingTests.Stand();
        KodaLayer koda = new() { Backend = way, Subject = () => KodaSubject.Of("song.amplet", [KodaItems.Block("bass", "synth")], pointed: true), ProjectRoot = System.IO.Path.GetTempPath };
        koda.SetShown(true);
        return (koda, way);
    }

    [Fact]
    public void The_next_question_takes_along_what_was_said_and_names_where_it_came_from() => OnTheWindow(() =>
    {
        (KodaLayer koda, KodaAskingTests.Stand way) = Made();
        Assert.Null(koda.ContinueFrom(Record));
        Assert.Contains("Sends", koda.AnswerShown, StringComparison.Ordinal);
        Assert.Empty(way.Started);
        koda.QuestionText = "And a return?";
        Wait(koda.SendAsync());
        AssistantRequest request = Assert.Single(way.Started);
        Assert.Contains("Assistant: It copies the sound.", request.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("ample_lookup", request.Prompt, StringComparison.Ordinal);
        Assert.Equal(("And a return?", Before), (request.Said!.Text, request.Said.From));
        Assert.Equal(["bass"], request.Said.Looked!);
        koda.SetShown(false);
    });

    [Fact]
    public void While_Koda_works_nothing_takes_its_place() => OnTheWindow(() =>
    {
        (KodaLayer koda, _) = Made();
        koda.QuestionText = "first";
        Wait(koda.SendAsync());
        Assert.NotNull(koda.ContinueFrom(Record));
        Task<string?> draft = koda.ShowDraftAgainAsync(Before);
        Wait(draft);
        Assert.NotNull(draft.Result);
        koda.SetShown(false);
    });

    [Fact]
    public void A_conversation_of_Koda_can_be_opened_in_the_panel_after_its_answer() => OnTheWindow(() =>
    {
        (KodaLayer koda, KodaAskingTests.Stand way) = Made();
        List<string> opened = [];
        koda.OpenInAssistant += opened.Add;
        koda.QuestionText = "Is it loud?";
        Wait(koda.SendAsync());
        Assert.False(koda.CanOpenInAssistant);   // while it works
        way.Now = Ready("t1");
        Wait(koda.PollAsync());
        Assert.True(koda.CanOpenInAssistant);
        koda.OpenNowInAssistant();
        Assert.Equal(["t1"], opened);
        koda.SetShown(false);
    });

    [Fact]
    public void A_draft_that_was_not_decided_is_offered_again_and_dropped_only_when_asked() => OnTheWindow(() =>
    {
        Resting way = new();
        (KodaLayer koda, _) = Made(way);
        AssistantTask? shown = null;
        koda.DraftShown += t => shown = t;
        Task<string?> back = koda.ShowDraftAgainAsync(Before);
        Wait(back);
        Assert.Null(back.Result);
        Assert.Equal(Before, shown?.Id);
        Assert.NotNull(koda.ContinueFrom(Record));   // a draft that waits is not thrown away by another conversation
        Assert.Empty(way.Rejected);
        Assert.Empty(way.Accepted);
        Wait(koda.DropConversationAsync(Before));
        WpfThread.PumpUntil(() => { lock (way.Rejected) return way.Rejected.Count > 0; }, leastMs: 0);
        Assert.Equal([Before], way.Rejected);
        koda.SetShown(false);
    });

    private sealed class Resting : KodaAskingTests.Stand, IAssistantSessions
    {
        public IReadOnlyList<AssistantTask> Saved() => [];

        public Task<AssistantTask> ResumeAsync(string id, CancellationToken cancellationToken) => Task.FromResult(Now = Ready(id, KodaAskingTests.Change("song.amplet")));

        public Task PauseAsync(string id) => Task.CompletedTask;

        public IReadOnlyList<AssistantStanding> Standing() => [new(Before, "interrupted", 1)];
    }
}
