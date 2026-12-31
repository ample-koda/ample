using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>The note pipelines through the server: the notes a clip plays, the bake, the detach and the write-back into an editable piece.</summary>
public sealed class NotePipelineRoutesTests : IAsyncLifetime, IDisposable
{
    private const string Song = "composition \"demo\" { ample 1  tempo 100  master-seed 1 }\n\n" +
        "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100 1:1:1:62:100 1:2:1:64:100\"\n}\n\n" +
        "midi-clip b at 2 for auto {\n  notes a.notes\n    |> transpose(+2)\n    |> concat(\n         editable {\n           notes 1:0:1:70:100\n         }\n       )\n}\n";

    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-notes-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        try
        {
            Directory.Delete(folder, true);
            Directory.Delete(folder + "-library", true);
        }
        catch (IOException)
        {
        }
    }

    private async Task<JsonElement> Post(string url, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using HttpResponseMessage r = await http.PostAsJsonAsync(url, body, CancellationToken.None);
        Assert.Equal(expected, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>(CancellationToken.None);
    }

    [Theory]
    [InlineData("melody \"c4:4 e4:4 g4:4\"", 3)]
    [InlineData("bars 2\n  chords C Am F", 9)]
    public async Task A_clip_that_hides_bars_gives_what_is_heard_and_on_request_all_of_it(string line, int all)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "hides.amplet"),
            "composition \"h\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip tune at 1 for 2 {\n  offset -1bars\n  " + line + "\n}\n");
        string[] heard = (await Post("/api/midi/clip-notes", new { path = "hides.amplet", block = "tune" })).GetProperty("text").GetString()!.Split(' ');
        string[] whole = (await Post("/api/midi/clip-notes", new { path = "hides.amplet", block = "tune", whole = true })).GetProperty("text").GetString()!.Split(' ');
        Assert.Equal((all / 3 * 2, all), (heard.Length, whole.Length));
        Assert.Equal("1 2 3", string.Join(' ', whole.Select(n => n.Split(':')[0]).Distinct()));
        Assert.Equal("1 2", string.Join(' ', heard.Select(n => n.Split(':')[0]).Distinct()));
    }

    // review 3 of #2021: the browser preview, the live chain, the Listen marks and the roll read a clip's notes from this route, so an ample 1 melody
    // (docs/clientside-preview/demo/effects/bitcrusher.amplet) gives the notes the build plays: c4:1/8 is one beat there (the melody-lengths step)
    [Theory]
    [InlineData(1, "1")]
    [InlineData(2, "0.5")]
    public async Task A_melody_with_fractions_gives_the_notes_the_build_plays_in_its_version(int ample, string beats)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, $"melody{ample}.amplet"),
            $"composition \"m\" {{ ample {ample}  tempo 100  master-seed 1 }}\n\nmidi-clip phrase {{\n  melody C4:1/8 G4:1/8 E4:1/8 G4:1/8\n}}\n");
        string text = (await Post("/api/midi/clip-notes", new { path = $"melody{ample}.amplet", block = "phrase" })).GetProperty("text").GetString()!;
        string[] notes = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, notes.Length);
        Assert.All(notes, n => Assert.Equal(beats, n.Split(':')[2]));
    }

    [Fact]
    public async Task A_clip_with_a_pipeline_plays_the_notes_it_makes()
    {
        JsonElement notes = await Post("/api/midi/clip-notes", new { path = "song.amplet", block = "b" });
        Assert.Equal(4, notes.GetProperty("count").GetInt32());
        string text = notes.GetProperty("text").GetString()!;
        Assert.Contains("1:0:1:62:100", text, StringComparison.Ordinal);
        Assert.Contains("2:0:1:70:100", text, StringComparison.Ordinal);
    }

    // A clip written with melody or chords is a pipeline source (2026-11-17, owner): the pipeline reads exactly the notes the midi-clip renderer makes for it.
    [Theory]
    [InlineData("melody \"mp c4:1 d4 < e4:1 g4:1 ff c5:2 g4:1/8 r:1\"\n  bars 2")]
    [InlineData("chords Am F.G C/E\n  bars 4")]
    public async Task A_pipeline_reads_a_melody_or_chords_clip_as_the_notes_the_clip_plays(string shorthand)
    {
        string song = "composition \"demo\" { ample 1  tempo 100  master-seed 1 }\n\n" +
            $"midi-clip theme {{\n  {shorthand}\n}}\n\n" +
            "midi-clip copy at 1 for auto {\n  notes theme.notes\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
        string played = (await Post("/api/midi/clip-notes", new { path = "song.amplet", block = "theme" })).GetProperty("text").GetString()!;   // the renderer
        string read = (await Post("/api/midi/clip-notes", new { path = "song.amplet", block = "copy" })).GetProperty("text").GetString()!;     // the pipeline
        Assert.NotEmpty(played);
        Assert.Equal(played, read);
    }

    // a looping clip plays for the length the build gives it (its placement), not for a fixed 16 bars
    [Fact]
    public async Task A_looping_clip_gives_the_notes_of_its_effective_length()
    {
        string song = "composition \"demo\" { ample 1  tempo 100  master-seed 1 }\n\n" +
            "midi-clip loopy at 1 for 6 {\n  melody \"c4:4\"\n  loop on\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
        JsonElement result = await Post("/api/midi/clip-notes", new { path = "song.amplet", block = "loopy" });
        Assert.Equal(6, result.GetProperty("count").GetInt32());
        Assert.Equal(6, result.GetProperty("bars").GetInt32());
    }

    // note-origin plan, step 3: with origins: true a clip whose notes are a chain says which source note each note comes from; without it nothing changes
    [Fact]
    public async Task Clip_notes_say_where_the_notes_of_a_chain_come_from_when_asked()
    {
        string song = "composition \"demo\" { ample 1  tempo 100  master-seed 1 }\n\n" +
            "midi-clip theme {\n  melody \"c4:1 d4:1 e4:1 g4:1\"\n  bars 1\n}\n\n" +
            "midi-clip high at 1 for auto {\n  notes theme.notes |> transpose(+12) |> repeat(2)\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
        JsonElement plain = await Post("/api/midi/clip-notes", new { path = "song.amplet", block = "high" });
        Assert.Equal(JsonValueKind.Null, plain.GetProperty("origins").ValueKind);
        JsonElement asked = await Post("/api/midi/clip-notes", new { path = "song.amplet", block = "high", origins = true });
        Assert.Equal(plain.GetProperty("text").GetString(), asked.GetProperty("text").GetString());
        static string Show(JsonElement o) => $"{o.GetProperty("source").GetString()}#{o.GetProperty("index").GetInt32()}@{o.GetProperty("lap").GetInt32()}:{o.GetProperty("pitch").GetInt32()}";
        string[] origins = [.. asked.GetProperty("origins").EnumerateArray().Select(Show)];
        Assert.Equal(["theme#0@0:72", "theme#1@0:74", "theme#2@0:76", "theme#3@0:79", "theme#0@1:72", "theme#1@1:74", "theme#2@1:76", "theme#3@1:79"], origins);
        JsonElement literal = await Post("/api/midi/clip-notes", new { path = "song.amplet", block = "theme", origins = true });
        Assert.Empty(literal.GetProperty("origins").EnumerateArray());   // a clip that is not a chain has no origins to give
    }

    [Fact]
    public async Task Bake_returns_the_new_text_and_writes_nothing()
    {
        JsonElement result = await Post("/api/notes/bake", new { path = "song.amplet", block = "b", stage = "mid" });
        string text = result.GetProperty("text").GetString()!;
        Assert.Contains("bake mid {", text, StringComparison.Ordinal);
        Assert.Contains("notes-hash", text, StringComparison.Ordinal);
        Assert.Equal(4, result.GetProperty("notes").GetInt32());
        Assert.Equal(Song, await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
    }

    [Fact]
    public async Task Detach_returns_plain_notes()
    {
        JsonElement result = await Post("/api/notes/bake", new { path = "song.amplet", block = "b", detach = true });
        string text = result.GetProperty("text").GetString()!;
        Assert.DoesNotContain("|>", text, StringComparison.Ordinal);
        Assert.Contains("1:0:1:62:100", text, StringComparison.Ordinal);
    }

    // a clip on one line: what stands after its notes on that line stays, and the song still loads
    [Theory]
    [InlineData("bake")]
    [InlineData("detach")]
    [InlineData("editable")]
    [InlineData("duplicate")]
    public async Task A_clip_on_one_line_keeps_what_stands_after_its_notes(string what)
    {
        const string line = "composition \"demo\" { ample 4  tempo 100  master-seed 1 }\nmidi-clip a at 1 for 1 { notes 1:0:1:60:100 1:1:1:62:100 }\n" +
            "midi-clip b { notes a.notes |> transpose(+2) |> concat(editable { notes 1:0:1:70:100 }); bars 1; sustain 64 }\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "line.amplet"), line);
        JsonElement result = what switch
        {
            "bake" => await Post("/api/notes/bake", new { path = "line.amplet", block = "b" }),
            "detach" => await Post("/api/notes/bake", new { path = "line.amplet", block = "b", detach = true }),
            "editable" => await Post("/api/notes/editable", new { path = "line.amplet", block = "b", index = 0, notes = "1:0:1:80:100" }),
            _ => await Post("/api/notes/duplicate", new { path = "line.amplet", block = "b", name = "b-2", mode = "independent" }),
        };
        string text = result.GetProperty("text").GetString()!;
        Ample.Language.AmpleDocument doc = Ample.Language.Parser.Parse(text, Ample.Docs.SpecRoot.At(FindAmpleRoot()).LoadSpecData());
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Ample.Language.Severity.Error).Select(d => $"{d.Code} {d.Message}"));
        foreach (Ample.Language.BlockNode b in doc.Blocks.Where(b => b.Name.StartsWith('b')))
        {
            Assert.Equal("1", b.Parameters.Single(p => p.Name == "bars").Value);
            Assert.Equal("64", b.Parameters.Single(p => p.Name == "sustain").Value);
        }

        Assert.Equal(what == "duplicate" ? 3 : 2, doc.Blocks.Count);
    }

    [Fact]
    public async Task The_editable_piece_is_rewritten_and_a_missing_piece_is_refused()
    {
        JsonElement result = await Post("/api/notes/editable", new { path = "song.amplet", block = "b", index = 0, notes = "\"1:0:1:80:100 1:1:1:82:100\"" });
        string text = result.GetProperty("text").GetString()!;
        Assert.Contains("1:1:1:82:100", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1:0:1:70:100", text, StringComparison.Ordinal);
        await Post("/api/notes/editable", new { path = "song.amplet", block = "b", index = 3, notes = "1:0:1:60:100" }, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Bake_of_a_clip_that_is_not_a_pipeline_is_refused()
    {
        using HttpResponseMessage r = await http.PostAsJsonAsync("/api/notes/bake", new { path = "song.amplet", block = "a" }, CancellationToken.None);
        Assert.False(r.IsSuccessStatusCode);
        Assert.Contains("AMP5702", await r.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Random_seeds_are_picked_once_and_written_as_numbers()
    {
        const string song = "composition \"demo\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip b at 2 for auto {\n  notes a.notes\n    |> humanize(timing=10ms, seed=random-seed())\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
        JsonElement result = await Post("/api/notes/random-seed", new { path = "song.amplet" });
        Assert.Equal(1, result.GetProperty("count").GetInt32());
        string text = result.GetProperty("text").GetString()!;
        Assert.DoesNotContain("random-seed()", text, StringComparison.Ordinal);
        Assert.Matches(@"seed=\d{6,}\)", text);
    }

    [Fact]
    public async Task A_copy_with_a_mode_comes_back_as_text_and_a_wrong_mode_is_refused()
    {
        const string song = "composition \"demo\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip b at 2 for auto {\n  notes a.notes\n    |> humanize(timing=10ms, seed=stable(\"verse\"))\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
        JsonElement fork = await Post("/api/notes/duplicate", new { path = "song.amplet", block = "b", name = "b-2", mode = "fork" });
        Assert.Contains("stable(\"verse\").fork(\"copy-b-2\")", fork.GetProperty("text").GetString(), StringComparison.Ordinal);
        JsonElement independent = await Post("/api/notes/duplicate", new { path = "song.amplet", block = "b", name = "b-2", mode = "independent" });
        Assert.Contains("stable(\"verse_2\")", independent.GetProperty("text").GetString(), StringComparison.Ordinal);
        await Post("/api/notes/duplicate", new { path = "song.amplet", block = "b", name = "b-2", mode = "nonsense" }, HttpStatusCode.BadRequest);
        await Post("/api/notes/duplicate", new { path = "song.amplet", block = "b", name = "a", mode = "reuse" }, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_provenance_lists_the_seeds_of_a_clip_and_the_names_of_the_song()
    {
        const string song = "composition \"demo\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100 1:1:1:62:100\"\n}\n\nmidi-clip b at 2 for auto {\n  random-stream d stable(\"verse\").fork(\"d\")\n  notes a.notes\n    |> humanize(timing=10ms, seed=stable(\"verse\"))\n    |> shift(d.next(0ms..=10ms))\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
        JsonElement result = await Post("/api/notes/provenance", new { path = "song.amplet", block = "b" });
        Assert.Contains(result.GetProperty("seeds").EnumerateArray(), x => x.GetProperty("operator").GetString() == "humanize" && x.GetProperty("draws").GetInt64() == 2);
        Assert.Equal(1, result.GetProperty("streams")[0].GetProperty("consumed").GetInt32());
        Assert.Equal("verse", result.GetProperty("names")[0].GetProperty("name").GetString());
        Assert.Equal(2, result.GetProperty("names")[0].GetProperty("count").GetInt32());
    }

    private static string FindAmpleRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
