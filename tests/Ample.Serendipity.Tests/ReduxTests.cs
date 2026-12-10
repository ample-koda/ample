using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>AMPLE Redux in the native Studio: the policy per level, the patch, the queue and its writer, and the real journal with the project slot.</summary>
public sealed class ReduxTests
{
    private sealed class FakeSink : IReduxSink
    {
        private readonly object gate = new();
        private int failures;

        public List<List<ReduxStep>> Batches { get; } = [];

        public TaskCompletionSource? Block { get; set; }

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int FailNext { get => failures; set => failures = value; }

        public IReadOnlyList<ReduxStep> All
        {
            get { lock (gate) return [.. Batches.SelectMany(b => b)]; }
        }

        public async ValueTask WriteAsync(IReadOnlyList<ReduxStep> batch, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            if (Block is { } block) await block.Task.WaitAsync(cancellationToken);
            if (failures > 0)
            {
                failures--;
                throw new IOException("the disk is full");
            }

            lock (gate) Batches.Add([.. batch]);
        }
    }

    private static ReduxStep Step(int n, ReduxKind kind = ReduxKind.Edit) =>
        new(kind, "song.amplet", "step " + n, "g" + n, n, "before " + n, "after " + n, DateTimeOffset.UtcNow);

    [Theory]
    [InlineData(ReduxLevel.Moments, ReduxKind.Save, true)]
    [InlineData(ReduxLevel.Moments, ReduxKind.Build, true)]
    [InlineData(ReduxLevel.Moments, ReduxKind.Draft, true)]
    [InlineData(ReduxLevel.Moments, ReduxKind.ReplaceAll, true)]
    [InlineData(ReduxLevel.Moments, ReduxKind.Typing, false)]
    [InlineData(ReduxLevel.Moments, ReduxKind.Edit, false)]
    [InlineData(ReduxLevel.Steps, ReduxKind.Typing, true)]
    [InlineData(ReduxLevel.Steps, ReduxKind.Edit, true)]
    [InlineData(ReduxLevel.Steps, ReduxKind.UndoRedo, false)]
    [InlineData(ReduxLevel.Steps, ReduxKind.Preview, false)]
    [InlineData(ReduxLevel.Everything, ReduxKind.UndoRedo, true)]
    [InlineData(ReduxLevel.Everything, ReduxKind.Preview, true)]
    public void A_level_records_its_kinds_and_every_level_above_it(ReduxLevel level, ReduxKind kind, bool recorded) => Assert.Equal(recorded, ReduxPolicy.Records(level, kind));

    [Fact]
    public void A_higher_level_never_records_less_than_a_lower_one()
    {
        foreach (ReduxKind kind in Enum.GetValues<ReduxKind>())
        {
            bool moments = ReduxPolicy.Records(ReduxLevel.Moments, kind), steps = ReduxPolicy.Records(ReduxLevel.Steps, kind), all = ReduxPolicy.Records(ReduxLevel.Everything, kind);
            Assert.True(!moments || steps, kind + " at Moments but not at Steps");
            Assert.True(!steps || all, kind + " at Steps but not at Everything");
        }
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("abc", "abc")]
    [InlineData("abc", "abXc")]
    [InlineData("abc", "ac")]
    [InlineData("abc", "")]
    [InlineData("", "abc")]
    [InlineData("tempo 100  tempo 100", "tempo 120  tempo 100")]
    [InlineData("aaaa", "aaaaa")]
    [InlineData("héllo 🎵 world", "héllo 🎶 world")]
    public void A_patch_turns_the_old_text_into_the_new_one_and_back_to_nothing_for_equal_texts(string before, string after)
    {
        ReduxPatch patch = ReduxPatch.Compute(before, after);
        Assert.Equal(after, patch.Apply(before));
        if (before == after) Assert.True(patch.Removed.Length == 0 && patch.Inserted.Length == 0);
    }

    [Fact]
    public void A_patch_keeps_only_what_changed_and_refuses_another_text()
    {
        ReduxPatch patch = ReduxPatch.Compute("tempo 100  master-seed 1", "tempo 120  master-seed 1");
        Assert.Equal(new ReduxPatch(7, "0", "2"), patch);
        Assert.Throws<InvalidOperationException>(() => patch.Apply("something else"));
    }

    [Fact]
    public void The_hash_is_sha256_of_the_utf8_text()
    {
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", ReduxPatch.Hash("abc"));
        Assert.Equal(ReduxPatch.Hash(string.Empty), ReduxPatch.Hash(null!));
    }

    [Fact]
    public async Task Steps_are_written_in_the_order_they_were_recorded_with_their_document_and_revision()
    {
        FakeSink sink = new();
        await using StudioRedux redux = new(sink, batchWait: TimeSpan.Zero) { Level = ReduxLevel.Everything };
        for (int i = 0; i < 30; i++) Assert.Equal(ReduxRecordResult.Queued, redux.Record(Step(i)));
        Assert.True(await redux.FlushAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(Enumerable.Range(0, 30).Select(n => (long)n), sink.All.Select(s => s.Revision));
        Assert.All(sink.All, s => Assert.Equal("song.amplet", s.Path));
        Assert.Equal(30, redux.Written);
        Assert.Equal(0, redux.Pending);
    }

    [Fact]
    public async Task Steps_that_follow_each_other_go_in_batches_of_at_most_the_batch_size()
    {
        FakeSink sink = new();
        await using StudioRedux redux = new(sink, batchSize: 20, batchWait: TimeSpan.FromMilliseconds(50));
        for (int i = 0; i < 100; i++) redux.Record(Step(i));
        Assert.True(await redux.FlushAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(100, sink.All.Count);
        Assert.All(sink.Batches, b => Assert.True(b.Count <= 20));
        Assert.True(sink.Batches.Count >= 5);
    }

    [Fact]
    public async Task The_level_decides_what_is_queued_and_a_lowered_level_only_records_less_from_then_on()
    {
        FakeSink sink = new();
        await using StudioRedux redux = new(sink, batchWait: TimeSpan.Zero) { Level = ReduxLevel.Steps };
        Assert.Equal(ReduxRecordResult.Queued, redux.Record(Step(1, ReduxKind.Typing)));
        redux.Level = ReduxLevel.Moments;
        Assert.Equal(ReduxRecordResult.SkippedByLevel, redux.Record(Step(2, ReduxKind.Typing)));
        Assert.Equal(ReduxRecordResult.Queued, redux.Record(Step(3, ReduxKind.Save)));
        Assert.True(await redux.FlushAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal([1L, 3L], sink.All.Select(s => s.Revision));   // the step kept before the level was lowered is still written
    }

    [Fact]
    public async Task A_full_queue_says_so_and_counts_what_it_could_not_keep()
    {
        FakeSink sink = new() { Block = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using StudioRedux redux = new(sink, capacity: 3, batchSize: 1, batchWait: TimeSpan.Zero) { Level = ReduxLevel.Everything };
        Assert.Equal(ReduxRecordResult.Queued, redux.Record(Step(0)));
        await sink.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));   // the writer holds step 0 in the blocked sink
        for (int i = 1; i <= 3; i++) Assert.Equal(ReduxRecordResult.Queued, redux.Record(Step(i)));
        Assert.Equal(ReduxRecordResult.QueueFull, redux.Record(Step(4)));
        Assert.Equal(1, redux.Dropped);
        sink.Block.SetResult();
        Assert.True(await redux.FlushAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(4, sink.All.Count);
    }

    [Fact]
    public async Task A_journal_that_cannot_be_written_is_tried_again_and_nothing_is_lost()
    {
        FakeSink sink = new() { FailNext = 2 };
        List<string?> problems = [];
        await using StudioRedux redux = new(sink, batchWait: TimeSpan.Zero, retryWait: TimeSpan.FromMilliseconds(20));
        redux.ProblemChanged += p => { lock (problems) problems.Add(p); };
        for (int i = 0; i < 5; i++) redux.Record(Step(i));
        Assert.True(await redux.FlushAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(5, sink.All.Count);
        Assert.Null(redux.LastError);
        lock (problems)
        {
            Assert.Contains("the disk is full", problems);
            Assert.Null(problems[^1]);   // the problem was reported and then cleared
        }
    }

    [Fact]
    public async Task Recording_never_waits_for_the_writer()
    {
        FakeSink sink = new() { Block = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using StudioRedux redux = new(sink, capacity: 20_000, batchWait: TimeSpan.Zero);
        redux.Record(Step(0));
        await sink.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Stopwatch clock = Stopwatch.StartNew();
        for (int i = 1; i <= 10_000; i++) redux.Record(Step(i));
        long ms = clock.ElapsedMilliseconds;
        sink.Block.SetResult();
        Assert.True(ms < 500, $"10,000 records took {ms} ms while the sink was blocked (about 0.01 ms each is expected)");
    }

    [Fact]
    public async Task Disposing_writes_what_is_queued()
    {
        FakeSink sink = new();
        StudioRedux redux = new(sink, batchWait: TimeSpan.FromMilliseconds(100));
        for (int i = 0; i < 3; i++) redux.Record(Step(i));
        await redux.DisposeAsync();
        Assert.Equal(3, sink.All.Count);
        Assert.Equal(ReduxRecordResult.Closed, redux.Record(Step(9)));
    }

    [Fact]
    public void The_journal_record_has_the_hashes_and_the_small_change_not_the_whole_text()
    {
        ReduxStep step = new(ReduxKind.Edit, "a/song.amplet", "Moved riff", "g1", 4, "x tempo 100 y", "x tempo 120 y", DateTimeOffset.UnixEpoch);
        using JsonDocument json = JsonDocument.Parse(JournalReduxSink.Payload(step));
        JsonElement root = json.RootElement;
        Assert.Equal("a/song.amplet", root.GetProperty("path").GetString());
        Assert.Equal("Moved riff", root.GetProperty("description").GetString());
        Assert.Equal(4, root.GetProperty("revision").GetInt64());
        Assert.Equal(ReduxPatch.Hash("x tempo 100 y"), root.GetProperty("beforeHash").GetString());
        Assert.Equal(ReduxPatch.Hash("x tempo 120 y"), root.GetProperty("afterHash").GetString());
        Assert.Equal("2", root.GetProperty("patch").GetProperty("inserted").GetString());
        Assert.False(root.TryGetProperty("text", out _));
    }

    [Fact]
    public void A_step_with_only_an_after_text_keeps_it_and_a_huge_change_keeps_only_hashes()
    {
        using JsonDocument first = JsonDocument.Parse(JournalReduxSink.Payload(new ReduxStep(ReduxKind.Draft, "s.amplet", "draft", "g", 1, null, "the draft text", DateTimeOffset.UtcNow)));
        Assert.Equal("the draft text", first.RootElement.GetProperty("text").GetString());
        string huge = new('x', JournalReduxSink.InlineLimit + 10);
        using JsonDocument second = JsonDocument.Parse(JournalReduxSink.Payload(new ReduxStep(ReduxKind.Edit, "s.amplet", "big", "g", 2, "a", huge, DateTimeOffset.UtcNow)));
        Assert.True(second.RootElement.GetProperty("tooLarge").GetBoolean());
        Assert.False(second.RootElement.TryGetProperty("patch", out _));
        Assert.True(second.RootElement.TryGetProperty("afterHash", out _));
    }

    private static string ScratchProject() => Path.Combine(Path.GetTempPath(), "ample-redux-test-" + Guid.NewGuid().ToString("N"));

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static async Task<IReadOnlyList<JournalRecord>> ReadStepsAsync(string project)
    {
        PhysicalFileSystem fs = new();
        SystemClock clock = new();
        using OpenProject open = await ProjectStore.OpenAsync(fs, clock, project, readOnly: false, CancellationToken.None);
        using Journal journal = await Journal.OpenAsync(fs, clock, project, open.Manifest.Id.ToString("D"));
        return [.. (await journal.ReadAllAsync()).Where(r => r.Kind.StartsWith("studio.step.", StringComparison.Ordinal))];
    }

    [Fact]
    public async Task Steps_reach_the_black_box_journal_of_a_real_project()
    {
        string project = ScratchProject();
        try
        {
            using (StudioSession session = await StudioSession.OpenAsync(project, RepoRoot()))
            {
                session.Redux.Record(new ReduxStep(ReduxKind.Edit, "song.amplet", "Moved riff", "g1", 7, "a", "b", DateTimeOffset.UtcNow));
                Assert.True(await session.Redux.FlushAsync(TimeSpan.FromSeconds(20)), session.Redux.LastError);
            }

            IReadOnlyList<JournalRecord> steps = await ReadStepsAsync(project);
            JournalRecord record = Assert.Single(steps);
            Assert.Equal("studio.step.edit", record.Kind);
            Assert.Equal("g1", record.Correlation);
            Assert.Contains("Moved riff", record.PayloadJson, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(project)) Directory.Delete(project, recursive: true);
        }
    }

    [Fact]
    public async Task A_batch_waits_for_the_project_slot_instead_of_failing_a_build_that_has_the_project_open()
    {
        string project = ScratchProject();
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, RepoRoot());
            using (IDisposable slot = await session.LockProjectAsync(CancellationToken.None))
            {
                session.Redux.Record(new ReduxStep(ReduxKind.Edit, "song.amplet", "while a build runs", "g2", 1, "a", "b", DateTimeOffset.UtcNow));
                await Task.Delay(1500);   // the writer is ready and waits for the slot: nothing is written and nothing fails
                Assert.Equal(0, session.Redux.Written);
                Assert.Equal(1, session.Redux.Pending);
            }

            Assert.True(await session.Redux.FlushAsync(TimeSpan.FromSeconds(20)), session.Redux.LastError);
            Assert.Equal(1, session.Redux.Written);
        }
        finally
        {
            await Task.Delay(300);
            if (Directory.Exists(project)) Directory.Delete(project, recursive: true);
        }
    }
}
