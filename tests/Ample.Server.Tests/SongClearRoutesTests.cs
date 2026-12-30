using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>Build > Clear the takes of this song in the web Studio: the same plan and clean routes as the clean-up, with a song.</summary>
public sealed class SongClearRoutesTests : IAsyncLifetime, IDisposable
{
    private static readonly string[] Voices = ["pinned", "checked", "chosen", "free"];
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    // four voices that each make their own take; the two songs are the same, so they share those takes
    private static string Song(string name, string note = "") =>
        $$"""
        composition "{{name}}" { ample 4  tempo 120  master-seed 3 }
        {{note}}
        midi-clip np at 1 for 1 {
          notes 1:0:1:60:100
        }
        midi-clip nc at 1 for 1 {
          notes 1:0:1:62:100
        }
        midi-clip ns at 1 for 1 {
          notes 1:0:1:64:100
        }
        midi-clip nf at 1 for 1 {
          notes 1:0:1:65:100
        }
        synth pinned {
          from np.notes -> notes
        }
        synth checked {
          from nc.notes -> notes
        }
        synth chosen {
          from ns.notes -> notes
        }
        synth free {
          from nf.notes -> notes
        }
        mixer desk {
          inputs 4
          from pinned.audio -> audio1
          from checked.audio -> audio2
          from chosen.audio -> audio3
          from free.audio -> audio4
        }
        master out {
          from desk.audio -> audio
        }
        """;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-songclear-" + Guid.NewGuid().ToString("N"));
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "a.amplet"), Song("a"));
        await File.WriteAllTextAsync(Path.Combine(folder, "b.amplet"), Song("b"));
        server = await AmpleServer.StartAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        http.Dispose();
        await server.DisposeAsync();
        try { Directory.Delete(folder, true); } catch (IOException) { }
        try { Directory.Delete(folder + "-library", true); } catch (IOException) { }
    }

    private async Task<JsonElement> Post(string url, object body)
    {
        HttpResponseMessage answer = await http.PostAsJsonAsync(url, body);
        string text = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.IsSuccessStatusCode, url + " " + text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<Dictionary<string, string>> Build(string song)
    {
        JsonElement report = await Post("/api/build", new { path = song });
        return report.GetProperty("blocks").EnumerateArray()
            .Where(b => b.TryGetProperty("takeId", out JsonElement t) && t.ValueKind == JsonValueKind.String)
            .ToDictionary(b => b.GetProperty("block").GetString()!, b => b.GetProperty("takeId").GetString()!);
    }

    private async Task<HashSet<string>> Takes() =>
        [.. JsonDocument.Parse(await http.GetStringAsync("/api/takes")).RootElement.EnumerateArray()
            .Where(t => !t.GetProperty("tombstoned").GetBoolean()).Select(t => t.GetProperty("takeId").GetString()!)];

    private async Task Finished()
    {
        for (int i = 0; i < 200; i++)
        {
            string state = JsonDocument.Parse(await http.GetStringAsync("/api/storage/status")).RootElement.GetProperty("state").GetString()!;
            if (state != "running")
            {
                Assert.Equal("done", state);
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("The clean-up did not end.");
    }

    [Fact]
    public async Task Clearing_one_song_keeps_what_is_pinned_chosen_or_in_a_checkpoint_and_the_next_build_makes_the_rest_again()
    {
        Dictionary<string, string> a = await Build("a.amplet");
        Dictionary<string, string> b = await Build("b.amplet");
        Assert.All(Voices, block => Assert.Equal(a[block], b[block]));   // shared by the two songs

        // one take stands only in a checkpoint of song a, one is named in song b now, one is chosen
        await File.WriteAllTextAsync(Path.Combine(folder, "a.amplet"), Song("a", "# " + a["checked"]));
        await Post("/api/history/checkpoint", new { name = "with a take" });
        await File.WriteAllTextAsync(Path.Combine(folder, "a.amplet"), Song("a"));
        await File.WriteAllTextAsync(Path.Combine(folder, "b.amplet"), Song("b", "# " + a["pinned"]));
        await Post("/api/control/select", new { block = "chosen", take = a["chosen"] });

        JsonElement plan = (await Post("/api/storage/plan", new { song = "a.amplet" })).GetProperty("plan");
        Assert.Equal("a.amplet", plan.GetProperty("song").GetString());
        Assert.True(plan.GetProperty("takes").GetInt32() > 0);
        Assert.True(plan.GetProperty("bytes").GetInt64() > 0);
        Assert.Contains("free", plan.GetProperty("byBlock").EnumerateArray().Select(l => l.GetProperty("name").GetString()));

        await Post("/api/storage/clean", new { song = "a.amplet", fingerprint = plan.GetProperty("fingerprint").GetString() });
        await Finished();

        HashSet<string> left = await Takes();
        Assert.Contains(a["pinned"], left);
        Assert.Contains(a["checked"], left);
        Assert.Contains(a["chosen"], left);
        Assert.DoesNotContain(a["free"], left);
        Assert.Equal(a["free"], (await Build("a.amplet"))["free"]);
        Assert.Contains(a["free"], await Takes());   // live again, not rendered and dropped at every build
    }

    [Fact]
    public async Task A_plan_that_is_no_longer_what_was_shown_is_refused_and_nothing_goes()
    {
        await Build("a.amplet");
        string shown = (await Post("/api/storage/plan", new { song = "a.amplet" })).GetProperty("plan").GetProperty("fingerprint").GetString()!;
        await File.WriteAllTextAsync(Path.Combine(folder, "c.amplet"), Song("c").Replace("1:0:1:65:100", "1:0:1:72:100", StringComparison.Ordinal));
        await Build("c.amplet");   // the block names of song a have one take more now
        HashSet<string> before = await Takes();

        HttpResponseMessage answer = await http.PostAsJsonAsync("/api/storage/clean", new { song = "a.amplet", fingerprint = shown });

        Assert.False(answer.IsSuccessStatusCode);
        Assert.Contains("AMP5602", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(before, await Takes());
    }

    [Theory]
    [InlineData(".ample/x.amplet")]
    [InlineData("./.ample/x.amplet")]
    [InlineData("a/../.ample/x.amplet")]
    [InlineData(".AMPLE/x.amplet")]
    [InlineData(".ample\\x.amplet")]
    [InlineData("../a.amplet")]
    [InlineData("/etc/x.amplet")]
    [InlineData("missing.amplet")]
    [InlineData("")]
    public async Task A_song_outside_the_project_or_in_the_private_folder_is_refused(string song)
    {
        Directory.CreateDirectory(Path.Combine(folder, ".ample"));
        await File.WriteAllTextAsync(Path.Combine(folder, ".ample", "x.amplet"), Song("x"));
        foreach (string url in new[] { "/api/storage/plan", "/api/storage/clean" })
        {
            HttpResponseMessage answer = await http.PostAsJsonAsync(url, new { song, fingerprint = "0000000000000000" });

            Assert.False(answer.IsSuccessStatusCode, url + " " + song);
            Assert.InRange((int)answer.StatusCode, 400, 499);
        }
    }

    [Fact]
    public async Task Without_the_token_neither_step_answers()
    {
        using HttpClient stranger = new() { BaseAddress = new Uri(server.Url) };
        foreach (string url in new[] { "/api/storage/plan", "/api/storage/clean" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsJsonAsync(url, new { song = "a.amplet" })).StatusCode);
        }
    }
}
