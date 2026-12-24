using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Storage.Projects;
using Ample.Testing;
using Microsoft.AspNetCore.Http;

namespace Ample.Server.Tests;

/// <summary>The check of a song with a tracker ends with the request that asked for it: a page that is closed or asks again leaves no reading of modules and samples behind.</summary>
public sealed class TrackerRequestEndTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-tracker-end-" + Guid.NewGuid().ToString("N"));
    private ProjectSession session = null!;

    public async Task InitializeAsync()
    {
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        TrackerSongs.CopyTo(folder, "tiny");
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), TrackerSongs.Song("tiny", more: "master m {\n  from t.audio -> audio\n}\n"));
        // a text of this test alone, so no cache has it and its samples are really read
        await File.AppendAllTextAsync(Path.Combine(folder, "trackers", "tiny.ampletracker"), "# " + Guid.NewGuid().ToString("N") + "\n");
        session = await ProjectSession.OpenAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"), new EventBus(), CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await session.DisposeAsync();
        foreach (string path in new[] { folder, folder + "-library" })
        {
            try { Directory.Delete(path, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [Theory]
    [Trait("Tracker", "L-07")]
    [InlineData("doc")]
    [InlineData("expanded")]
    [InlineData("inputs")]
    public async Task A_check_ends_with_its_request_and_the_next_request_gets_its_answer(string route)
    {
        using CancellationTokenSource request = new();
        using ManualResetEventSlim answered = new();
        List<string> read = [];
        // it goes with the load of this request alone: the second request below has none
        TrackerFileReader.BeforeBytes.Value = full =>
        {
            if (!full.EndsWith(".wav", StringComparison.Ordinal)) return;
            lock (read) read.Add(Path.GetFileName(full));
            request.Cancel();   // the page goes away while the first sample is read
            answered.Wait(TimeSpan.FromSeconds(20));   // a check that does not end with its request waits here, and then reads on
        };
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ask(route, request.Token));
        }
        finally
        {
            answered.Set();
            TrackerFileReader.BeforeBytes.Value = null;
        }

        Assert.NotNull(await Ask(route, CancellationToken.None));
        lock (read) Assert.Single(read);   // tiny has three samples
    }

    private Task<IResult> Ask(string route, CancellationToken aborted)
    {
        DefaultHttpContext context = new() { RequestAborted = aborted };
        context.Request.QueryString = new QueryString("?path=song.amplet");
        return route switch
        {
            "doc" => DocumentsApi.Open(session, new EventBus(), context),
            "expanded" => DocumentsApi.Expanded(session, context),
            _ => DocumentsApi.Inputs(session, context),
        };
    }
}
