using System.Text;
using System.Text.Json;
using Ample.Language;
using Ample.Server.Lite;
using Ample.Testing;
using Ample.Tracker;
using Microsoft.AspNetCore.Http;

namespace Ample.Server.Tests;

/// <summary>
/// The reading of modules for a visitor of Remix (security finding 168): it ends with its visitor, keeps to the turns, has one allowance for a whole project and is part of the time of
/// a build. Every wait is for a gate of the test.
/// </summary>
public sealed class LiteModuleChecksTests : IDisposable
{
    private static readonly SpecData Spec = Ample.Docs.SpecRoot.At(RepoRoot.Folder).LoadSpecData();
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-lite-modules-" + Guid.NewGuid().ToString("N"));
    private readonly LiteGovernor governor = new(LiteLimits.Default);

    public void Dispose()
    {
        LitePolicy.BeforeTracker.Value = null;
        governor.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task A_share_given_up_while_a_module_is_read_stops_and_is_not_made()
    {
        using CancellationTokenSource visitor = new();
        LiteChecks turns = Turns();
        int read = 0;
        LitePolicy.BeforeTracker.Value = _ =>
        {
            read++;
            visitor.Cancel();
        };

        // a single module: only the read itself can see that the visitor left
        Assert.Equal(499, StatusOf(await Share("a", [Song, Module("a.it")], turns, visitor.Token)));
        Assert.Equal(1, read);
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "a", "manifests")));

        LitePolicy.BeforeTracker.Value = null;
        Assert.Equal(200, StatusOf(await Share("b", [Song, Module("a.it")], turns, CancellationToken.None)));   // the turn was given back
    }

    [Fact]
    public async Task Two_shares_at_once_keep_to_the_turns_and_one_too_many_is_refused()
    {
        LiteChecks turns = Turns();
        using ManualResetEventSlim go = new();
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int inside = 0, most = 0, read = 0;
        LitePolicy.BeforeTracker.Value = _ =>
        {
            int now = Interlocked.Increment(ref inside);
            most = Math.Max(most, now);
            Interlocked.Increment(ref read);
            reading.TrySetResult();
            go.Wait(Patience);
            Interlocked.Decrement(ref inside);
        };
        Task<IResult> first = Task.Run(() => Share("a", [Song, Module("a.it")], turns, CancellationToken.None));
        await reading.Task.WaitAsync(Patience);
        Task<IResult> second = Task.Run(() => Share("b", [Song, Module("a.it")], turns, CancellationToken.None));
        Assert.True(SpinWait.SpinUntil(() => turns.Waiting == 1 || Volatile.Read(ref read) == 2, Patience));
        Assert.Equal(1, Volatile.Read(ref read));   // the second waits while the first reads

        IResult third = await Share("c", [Song, Module("a.it")], turns, CancellationToken.None);
        Assert.Equal(429, StatusOf(third));
        Assert.Contains("AMPL930", JsonSerializer.Serialize(((IValueHttpResult)third).Value), StringComparison.Ordinal);
        Assert.Equal(200, StatusOf(await Share("d", [Song], turns, CancellationToken.None)));   // a share without modules needs no turn

        go.Set();
        Assert.Equal(200, StatusOf(await first.WaitAsync(Patience)));
        Assert.Equal(200, StatusOf(await second.WaitAsync(Patience)));
        Assert.Equal((1, 2), (most, read));
    }

    [Fact]
    public async Task A_visitor_who_leaves_while_waiting_gives_the_place_back()
    {
        LiteChecks turns = Turns();
        using IDisposable held = await turns.EnterAsync(["held"], CancellationToken.None);
        using CancellationTokenSource visitor = new();
        Task<IResult> waits = Share("a", [Song, Module("a.it")], turns, visitor.Token);
        Assert.True(SpinWait.SpinUntil(() => turns.Waiting == 1, Patience));
        await visitor.CancelAsync();
        Assert.Equal(499, StatusOf(await waits.WaitAsync(Patience)));
        Assert.Equal(0, turns.Waiting);
    }

    [Fact]
    public async Task A_share_whose_modules_take_too_long_is_refused_and_gives_its_turn_back()
    {
        LiteChecks turns = Turns();
        LiteFile[] files = [Song, Module("a.it")];
        IResult late = await Share("a", files, turns, CancellationToken.None, LiteLimits.Default with { ShareCheckSeconds = 0 });
        Assert.Equal(413, StatusOf(late));
        Assert.Contains("AMPL950", JsonSerializer.Serialize(((IValueHttpResult)late).Value), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "a", "manifests")));
        Assert.Equal(200, StatusOf(await Share("b", files, turns, CancellationToken.None)));

        using CancellationTokenSource soon = LiteSharesApi.Within(0.05, CancellationToken.None);
        Assert.True(soon.Token.WaitHandle.WaitOne(Patience));
        Assert.True(LiteLimits.Default.ShareCheckSeconds is > 0 and <= 30);
    }

    [Theory]
    [InlineData(TrackerFormat.It, true)]
    [InlineData(TrackerFormat.It, false)]
    [InlineData(TrackerFormat.Xm, true)]   // this reader leaves a sample out and goes on; the others refuse the file
    [InlineData(TrackerFormat.Xm, false)]
    public void Modules_that_each_fit_but_not_together_are_refused(TrackerFormat format, bool samples)
    {
        LiteFile one = Module("a" + (format == TrackerFormat.Xm ? ".xm" : ".it"), format), two = one with { Path = "b" + Path.GetExtension(one.Path) };
        TrackerLimits With(long most) => samples ? TrackerLimits.Server with { MaxSampleBytes = most } : TrackerLimits.Server with { MaxCells = most };

        // the least with which the module alone is read whole
        TrackerSummary whole = Summary(one);
        long low = 0, high = 1L << 24;
        while (high - low > 1)
        {
            long middle = (low + high) / 2;
            bool fits = TrackerFormats.Read(one.Data, With(middle), CancellationToken.None).Module?.Summary == whole;
            if (fits) high = middle; else low = middle;
        }

        LitePolicy.CheckFiles("song.amplet", [Song, one], LiteLimits.Default, new LiteTrackerAllowance(With(high)), CancellationToken.None);
        LitePolicy.CheckFiles("song.amplet", [Song, two], LiteLimits.Default, new LiteTrackerAllowance(With(high)), CancellationToken.None);
        LitePolicy.CheckFiles("song.amplet", [Song, one, two], LiteLimits.Default, LiteTrackerAllowance.ForProject(), CancellationToken.None);
        LiteRejectedException refused = Assert.Throws<LiteRejectedException>(
            () => LitePolicy.CheckFiles("song.amplet", [Song, one, two], LiteLimits.Default, new LiteTrackerAllowance(With(high)), CancellationToken.None));
        Assert.Equal(("AMPL906", 413), (refused.Code, refused.Status));
        Assert.Contains(two.Path, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_texts_of_a_song_share_the_allowance_of_the_modules()
    {
        LiteFile module = Module("a.it");
        string text = TrackerSongs.Text("tiny");
        long cells = TrackerText.Parse(text, _ => new TrackerSampleBytes(default, string.Empty), TrackerLimits.Server, CancellationToken.None).Module!.Summary.Cells;
        TrackerLimits most = TrackerLimits.Server with { MaxCells = Summary(module).Cells + cells - 1 };
        Dictionary<string, string> texts = new(StringComparer.Ordinal) { ["song.amplet"] = Plain, ["t.ampletracker"] = text };
        AmpleDocument doc = Parser.Parse(Plain, Spec);
        LitePolicy.CheckSong(texts, doc, Spec, LiteLimits.Default, new LiteTrackerAllowance(most), CancellationToken.None);

        LiteTrackerAllowance both = new(most);
        LitePolicy.CheckFiles("song.amplet", [Song, module], LiteLimits.Default, both, CancellationToken.None);
        Assert.Equal("AMPL906", Assert.Throws<LiteRejectedException>(
            () => LitePolicy.CheckSong(texts, doc, Spec, LiteLimits.Default, both, CancellationToken.None)).Code);
    }

    [Fact]
    public async Task A_build_given_up_while_a_module_or_a_text_is_read_ends_and_says_nothing()
    {
        foreach (LiteFile[] files in new LiteFile[][] { [Song, Module("a.it")], [Song, Text("t.ampletracker", TrackerSongs.Text("tiny"))] })
        {
            using CancellationTokenSource visitor = new();
            int read = 0;
            LitePolicy.BeforeTracker.Value = _ =>
            {
                read++;
                visitor.Cancel();
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Build(files, LiteLimits.Default, visitor.Token));
            Assert.Equal(1, read);
        }
    }

    [Fact]
    public async Task The_modules_are_read_within_the_time_of_the_build()
    {
        int read = 0;
        LitePolicy.BeforeTracker.Value = _ => read++;
        LiteBuildResult result = await Build([Song, Module("a.it")], LiteLimits.Default with { BuildSeconds = 0 }, CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Equal("AMPL923", Assert.Single(result.Diagnostics).Code);
        Assert.Equal(0, read);
    }

    private const string Plain = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\nmidi-clip m at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "synth s at 1 for 1 {\n  from m.notes -> notes\n}\n\nmaster out {\n  from s.audio -> audio\n}\n";

    private static LiteFile Song => Text("song.amplet", Plain);

    private static LiteFile Text(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));

    // a module with patterns and with sound, so a read has work to stop and something to count
    private static LiteFile Module(string path, TrackerFormat format = TrackerFormat.It)
    {
        foreach (byte[] file in TrackerSongs.ModuleFiles())
        {
            if (TrackerFormats.Sniff(file)?.Format != format) continue;
            LiteFile found = new(path, file);
            if (TrackerFormats.Read(file, TrackerLimits.Server, CancellationToken.None).Module?.Summary is { SampleBytes: > 0, Cells: > 0 }) return found;
        }

        throw new InvalidOperationException("The corpus has no such module.");
    }

    private static TrackerSummary Summary(LiteFile file) => TrackerFormats.Read(file.Data, TrackerLimits.Server, CancellationToken.None).Module!.Summary;

    private Task<LiteBuildResult> Build(LiteFile[] files, LiteLimits limits, CancellationToken token) =>
        LiteBuilder.BuildAsync(Spec, folder, "song.amplet", files, limits, new LiteOutputs(), token);

    // one turn, and room for one more request that waits
    private static LiteChecks Turns() => new(LiteLimits.Default with { ConcurrentChecks = 1, CheckWaitSeconds = (int)Patience.TotalSeconds }, mayWait: 1);

    // the share route with the request of one visitor; each has a store of its own
    private Task<IResult> Share(string visitor, LiteFile[] files, LiteChecks turns, CancellationToken aborted, LiteLimits? limits = null)
    {
        string manifest = JsonSerializer.Serialize(new
        {
            title = "t",
            author = "a",
            description = string.Empty,
            expires = "1h",
            rights = true,
            entry = "song.amplet",
            files = files.Select(f => new { path = f.Path, sha256 = LiteBlobs.Hash(f.Data) }),
        });
        FormFileCollection parts = [];
        for (int i = 0; i < files.Length; i++) parts.Add(new FormFile(new MemoryStream(files[i].Data), 0, files[i].Data.Length, $"f{i}", files[i].Path));
        DefaultHttpContext context = new() { RequestAborted = aborted };
        context.Request.ContentType = "multipart/form-data; boundary=x";
        context.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["manifest"] = manifest }, parts);
        LiteShares store = new(Path.Combine(folder, visitor), new ShareLimits(1L << 30, 1L << 30, 1L << 30));
        return LiteSharesApi.ShareAsync(context, store, new LiteBlobs(null, 1L << 26, TimeSpan.FromMinutes(5)), (limits ?? LiteLimits.Default) with { SharesPerMinute = 100 }, governor, turns);
    }

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;
}
