using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>A merge that an earlier run of the program stopped in the middle of is named by the history routes, until the person says it was seen.</summary>
public sealed class HistoryCutOffRouteTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-cutoff-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
        try { Directory.Delete(folder + "-library", true); } catch (IOException) { }
        try { Directory.Delete(folder + "-two", true); } catch (IOException) { }
    }

    // Pins: only the health page listed it, as a record number with its JSON; the history, where the person looks after a crash, said nothing
    [Fact]
    public async Task A_merge_that_was_cut_off_is_named_by_the_history_until_it_was_seen()
    {
        PhysicalFileSystem fs = new();
        string id;
        using (OpenProject made = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None))
        {
            id = made.Manifest.Id.ToString("D");
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "composition \"x\" { ample 4  tempo 120  master-seed 7 }\n");
        long seq;
        using (Journal journal = await Journal.OpenAsync(fs, new SystemClock(), folder, id, cancellationToken: CancellationToken.None))
        {
            // the start of a merge and nothing after it: what the program leaves when it dies in the middle
            seq = (await journal.AppendAsync("ui", "history.merge", "start", "c1", "{\"from\":\"idea\",\"to\":\"garage\",\"head\":\"n1\"}")).Seq;
        }

        foreach (bool again in new[] { false, true })
        {
            await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"));
            using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
            http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
            foreach (string route in new[] { "/api/history", "/api/history/graph" })
            {
                JsonElement cut = (await http.GetFromJsonAsync<JsonElement>(route, CancellationToken.None)).GetProperty("cutOff");
                if (again)
                {
                    Assert.Equal(0, cut.GetArrayLength());   // seen in the run before: not said at the next open
                    continue;
                }

                JsonElement one = Assert.Single(cut.EnumerateArray());
                string? Of(string name) => one.GetProperty(name).GetString();
                Assert.Equal((seq, "merge", "idea", "garage"), (one.GetProperty("seq").GetInt64(), Of("kind"), Of("from"), Of("to")));
                Assert.True(one.GetProperty("at").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-5));
            }

            if (again) continue;
            using HttpResponseMessage seen = await http.PostAsJsonAsync("/api/health/recover", new { seq, action = "accept" }, CancellationToken.None);
            Assert.Equal(HttpStatusCode.OK, seen.StatusCode);
            Assert.Equal(0, (await http.GetFromJsonAsync<JsonElement>("/api/history/graph", CancellationToken.None)).GetProperty("cutOff").GetArrayLength());

            // a second window that still shows it: the answer says it is dealt with, by the code the web Studio takes for "seen"
            using HttpResponseMessage twice = await http.PostAsJsonAsync("/api/health/recover", new { seq, action = "accept" }, CancellationToken.None);
            Assert.Contains("AMP5231", await twice.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
        }
    }

    // two projects whose cut-off change has the same record number: each project has a server of its own, and "I have seen this" in one says nothing about the other
    [Fact]
    public async Task What_was_seen_in_one_project_is_still_named_in_another_with_the_same_record_number()
    {
        PhysicalFileSystem fs = new();
        List<long> seqs = [];
        foreach (string root in new[] { folder, folder + "-two" })
        {
            string id;
            using (OpenProject made = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "p", null, CancellationToken.None))
            {
                id = made.Manifest.Id.ToString("D");
            }

            using Journal journal = await Journal.OpenAsync(fs, new SystemClock(), root, id, cancellationToken: CancellationToken.None);
            seqs.Add((await journal.AppendAsync("ui", "history.merge", "start", "c1", "{\"from\":\"idea\",\"to\":\"garage\"}")).Seq);
        }

        Assert.Equal(seqs[0], seqs[1]);
        await using RunningServer one = await AmpleServer.StartAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"));
        await using RunningServer two = await AmpleServer.StartAsync(new ServerOptions(folder + "-two", RepoRoot.Folder, LibraryHome: folder + "-library"));
        using HttpClient first = new() { BaseAddress = new Uri(one.Url) }, second = new() { BaseAddress = new Uri(two.Url) };
        first.DefaultRequestHeaders.Add("X-Ample-Token", one.Token);
        second.DefaultRequestHeaders.Add("X-Ample-Token", two.Token);
        using HttpResponseMessage seen = await first.PostAsJsonAsync("/api/health/recover", new { seq = seqs[0], action = "accept" }, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, seen.StatusCode);

        Assert.Equal(0, (await first.GetFromJsonAsync<JsonElement>("/api/history", CancellationToken.None)).GetProperty("cutOff").GetArrayLength());
        Assert.Equal(1, (await second.GetFromJsonAsync<JsonElement>("/api/history", CancellationToken.None)).GetProperty("cutOff").GetArrayLength());
    }
}
