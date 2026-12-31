using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>The block clipboard of the web Studio (POST /api/text/blocks): the rules of Serendipity on texts the page holds, and nothing written.</summary>
public sealed class BlockClipRoutesTests : IAsyncLifetime, IDisposable
{
    private const string Song = "composition \"p\" { ample 3  tempo 100  master-seed 3 }\n\nmidi-clip riff at 1 for 4 {\n  notes 1:0:1:45:96\n}\n\n"
        + "midi-clip twice at 1 for 8 {\n  notes riff.notes |> shift(0bars) |> merge(riff.notes |> shift(4bars))\n}\n";

    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-blockclip-" + Guid.NewGuid().ToString("N"));
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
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

    [Fact]
    public async Task A_paste_of_two_blocks_links_the_copies_to_each_other()
    {
        string[] blocks = ["riff", "twice"];
        JsonElement copy = await Ok(new { action = "copy", song = Song, blocks });
        Assert.Contains("midi-clip twice", copy.GetProperty("clipboard").GetString(), StringComparison.Ordinal);

        JsonElement paste = await Ok(new { action = "paste", song = Song, from = new { song = Song, blocks, same = true } });
        string text = paste.GetProperty("text").GetString()!;
        string added = text[Song.TrimEnd().Length..];
        string riff = paste.GetProperty("names")[0].GetString()!;
        Assert.Contains($"merge({riff}.notes", added, StringComparison.Ordinal);
        Assert.DoesNotContain("riff.notes", added, StringComparison.Ordinal);
        Assert.Equal(Song, await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
    }

    [Fact]
    public async Task A_cut_takes_the_blocks_out_and_their_paste_puts_the_song_back()
    {
        string[] blocks = ["riff", "twice"];
        JsonElement cut = await Ok(new { action = "cut", song = Song, blocks });
        string after = cut.GetProperty("text").GetString()!;
        Assert.DoesNotContain("midi-clip", after, StringComparison.Ordinal);
        JsonElement paste = await Ok(new { action = "paste", song = after, from = new { song = Song, blocks, same = true, afterCut = after } });
        Assert.Contains("notes riff.notes", paste.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    private const string Coded = "helper up(Notes n) -> Notes { n |> transpose(12st) }\n\nmidi-clip high at 1 for 4 {\n  notes 1:0:1:45:96 |> up()\n}\n";

    [Fact]
    public async Task Text_that_brings_code_is_shown_first_and_written_when_the_window_asks_for_it()
    {
        JsonElement asked = await Ok(new { action = "paste", song = Song, text = Coded });
        Assert.True(asked.GetProperty("special").GetBoolean());
        Assert.False(asked.TryGetProperty("text", out _));

        JsonElement shown = await Ok(new { action = "special", song = Song, text = Coded });
        string preview = string.Join('\n', shown.GetProperty("preview").EnumerateArray().Select(l => l.GetString()));
        Assert.Contains("helper up(Notes n)", preview, StringComparison.Ordinal);
        Assert.Contains("midi-clip high", preview, StringComparison.Ordinal);

        (HttpStatusCode refused, JsonElement why) = await Send(new { action = "paste", song = Song, text = Coded, choices = new { } });
        Assert.Equal(HttpStatusCode.BadRequest, refused);   // choices of a window that showed nothing
        Assert.Contains("not what the window showed", why.GetProperty("detail").GetString(), StringComparison.Ordinal);

        JsonElement written = await Ok(new { action = "paste", song = Song, text = Coded, choices = new { confirm = shown.GetProperty("confirm").GetString() } });
        Assert.Contains("helper up(Notes n)", written.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    // one server answers several tabs: before, a box cleared in one tab was cleared in the window of every other tab, and in what that tab then pasted
    [Fact]
    public async Task What_one_tab_clears_does_not_change_what_another_tab_is_shown_or_pastes()
    {
        string[] blocks = ["twice"];
        const string Mine = "composition \"q\" { ample 3  tempo 100  master-seed 3 }\n";
        var from = new { song = Song, blocks, same = false };
        JsonElement first = await Ok(new { action = "special", song = Mine, from });
        await Ok(new { action = "special", song = Mine, from, choices = new { blocks = new { notes = false } } });   // another tab clears a box
        JsonElement again = await Ok(new { action = "special", song = Mine, from });
        Assert.Contains(again.GetProperty("rows").EnumerateArray(), r => r.GetProperty("id").GetString() == "notes" && r.GetProperty("on").GetBoolean());
        Assert.Equal(first.GetProperty("confirm").GetString(), again.GetProperty("confirm").GetString());

        JsonElement written = await Ok(new { action = "paste", song = Mine, from, choices = new { confirm = first.GetProperty("confirm").GetString() } });
        Assert.Contains("midi-clip riff", written.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    // what is written is what was shown: when the song or the copy changed between the window and Paste, nothing is written and the window is asked again
    [Fact]
    public async Task A_paste_whose_window_showed_something_else_is_refused()
    {
        string[] blocks = ["twice"];
        const string Mine = "composition \"q\" { ample 3  tempo 100  master-seed 3 }\n";
        var from = new { song = Song, blocks, same = false };
        JsonElement shown = await Ok(new { action = "special", song = Mine, from });
        string confirm = shown.GetProperty("confirm").GetString()!;
        Assert.Matches("^[0-9a-f]{64}$", confirm);

        // the song changed under the window
        (HttpStatusCode status, JsonElement why) = await Send(new { action = "paste", song = Mine + "\nlfo wobble {\n}\n", from, choices = new { confirm } });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("AMP5286", why.GetProperty("code").GetString());
        Assert.Contains("not what the window showed", why.GetProperty("detail").GetString(), StringComparison.Ordinal);
        // other choices than the ones that were shown
        (status, _) = await Send(new { action = "paste", song = Mine, from, choices = new { confirm, blocks = new { notes = false } } });
        Assert.Equal(HttpStatusCode.BadRequest, status);

        await Ok(new { action = "paste", song = Mine, from, choices = new { confirm } });
    }

    [Fact]
    public async Task The_window_shows_what_goes_along_and_a_cleared_box_stays_behind()
    {
        string[] blocks = ["twice"];
        var from = new { song = Song, blocks, same = false };
        JsonElement shown = await Ok(new { action = "special", song = "composition \"q\" { ample 3  tempo 100  master-seed 3 }\n", from });
        Assert.Contains(shown.GetProperty("rows").EnumerateArray(), r => r.GetProperty("id").GetString() == "notes" && r.GetProperty("on").GetBoolean());
        var choices = new { blocks = new { notes = false }, at = 5 };
        JsonElement without = await Ok(new { action = "special", song = "composition \"q\" { ample 3  tempo 100  master-seed 3 }\n", from, choices });
        string preview = string.Join('\n', without.GetProperty("preview").EnumerateArray().Select(l => l.GetString()));
        Assert.DoesNotContain("midi-clip riff", preview, StringComparison.Ordinal);
        Assert.Contains("at 5 for 8", preview, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Text_from_outside_that_is_no_block_is_refused()
    {
        (HttpStatusCode status, JsonElement answer) = await Send(new { action = "paste", song = Song, text = "nothing that is a block" });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("AMP5286", answer.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_file_outside_the_project_does_not_come_with_text_from_outside_and_the_paste_says_so()
    {
        JsonElement paste = await Ok(new { action = "paste", song = Song, text = "sampler x at 1 for 4 {\n  sample ../../secret.wav\n}\n" });
        Assert.DoesNotContain("secret.wav", paste.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains("sample is left out", paste.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task More_names_than_a_paste_may_have_and_a_wrong_action_are_refused()
    {
        (HttpStatusCode many, _) = await Send(new { action = "copy", song = Song, blocks = Enumerable.Range(0, 501).Select(i => "b" + i).ToArray() });
        (HttpStatusCode wrong, _) = await Send(new { action = "burn", song = Song });
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (many, wrong));
    }

    [Fact]
    public async Task The_route_needs_the_token()
    {
        using HttpClient stranger = new() { BaseAddress = new Uri(server.Url) };
        using HttpResponseMessage answer = await stranger.PostAsync("/api/text/blocks", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
    }

    private async Task<(HttpStatusCode Status, JsonElement Answer)> Send(object body)
    {
        using StringContent content = new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await http.PostAsync("/api/text/blocks", content);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, doc.RootElement.Clone());
    }

    private async Task<JsonElement> Ok(object body)
    {
        (HttpStatusCode status, JsonElement answer) = await Send(body);
        Assert.True(status == HttpStatusCode.OK, answer.ToString());
        return answer;
    }
}
