using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Every change of the working copy of a song checks the version it was made for, bumps the version and tells the other tabs (#2533), and
/// a route reads its request body once (#2534).
/// </summary>
public sealed class DocVersionRoutesTests : IAsyncLifetime, IDisposable
{
    private const string Song = "composition \"x\" { ample 3  tempo 120  master-seed 7 }\ndrums drums at 1 for 2 {\n  pattern beat-A\n}\n"
        + "master master {\n  from drums.audio -> audio\n}\n";

    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-docver-" + Guid.NewGuid().ToString("N"));
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library"));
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
    public async Task A_revert_is_a_new_version_so_a_tab_that_still_holds_the_thrown_away_text_cannot_write_it_back()
    {
        (int v1, _) = await Doc();
        const string Draft = Song + "// a draft that is thrown away\n";
        using (HttpResponseMessage put = await Put("/api/doc", new { path = "song.amplet", baseVersion = v1, text = Draft }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        (int v2, string text2) = await Doc();
        Assert.Equal(v1 + 1, v2);
        Assert.Equal(Draft, text2);

        using (HttpResponseMessage revert = await Post("/api/doc/revert", new { path = "song.amplet" }))
        {
            Assert.Equal(HttpStatusCode.OK, revert.StatusCode);
        }

        (int v3, string text3) = await Doc();
        Assert.Equal(v2 + 1, v3);
        Assert.Equal(Song, text3);

        // the other tab still holds v2 and the draft: refused, and the revert stays
        using HttpResponseMessage stale = await Put("/api/doc", new { path = "song.amplet", baseVersion = v2, text = Draft });
        await Refused(stale, HttpStatusCode.Conflict, "AMP5280");
        Assert.Equal((v3, Song), await Doc());
    }

    [Fact]
    public async Task A_revert_that_names_an_old_version_is_refused_and_changes_nothing()
    {
        (int v1, _) = await Doc();
        const string Draft = Song + "// kept\n";
        using (HttpResponseMessage put = await Put("/api/doc", new { path = "song.amplet", baseVersion = v1, text = Draft }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using HttpResponseMessage revert = await Post("/api/doc/revert", new { path = "song.amplet", baseVersion = v1 });
        await Refused(revert, HttpStatusCode.Conflict, "AMP5280");
        Assert.Equal((v1 + 1, Draft), await Doc());
    }

    [Fact]
    public async Task A_mark_needs_the_version_it_was_chosen_on_and_a_mark_on_an_old_version_is_refused()
    {
        (int v1, _) = await Doc();
        const string Edited = Song + "// an edit in another tab\n";
        using (HttpResponseMessage put = await Put("/api/doc", new { path = "song.amplet", baseVersion = v1, text = Edited }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        // the lost update of #2533: a mark chosen on v1 would have written over the edit, or the edit over the mark
        using (HttpResponseMessage stale = await Post("/api/tx/mark", new { path = "song.amplet", block = "drums", kind = "bake", baseVersion = v1 }))
        {
            await Refused(stale, HttpStatusCode.Conflict, "AMP5280");
        }

        using (HttpResponseMessage blind = await Post("/api/tx/mark", new { path = "song.amplet", block = "drums", kind = "bake" }))
        {
            await Refused(blind, HttpStatusCode.Conflict, "AMP5280");
        }

        Assert.Equal((v1 + 1, Edited), await Doc());

        using (HttpResponseMessage mark = await Post("/api/tx/mark", new { path = "song.amplet", block = "drums", kind = "bake", baseVersion = v1 + 1 }))
        {
            Assert.Equal(HttpStatusCode.OK, mark.StatusCode);
        }

        (int v3, string text3) = await Doc();
        Assert.Equal(v1 + 2, v3);
        Assert.Equal(Edited + "# export bake drums\n", text3);   // the mark is added to the edit, which stays
    }

    [Fact]
    public void Two_writers_that_saw_the_same_version_one_wins_and_the_other_is_refused_and_the_change_is_made_under_the_lock()
    {
        DocSession d = new("song.amplet", "a\n");
        using JsonDocument body = JsonDocument.Parse("{\"baseVersion\":1}");
        bool locked = false;
        EventBus events = new();
        (System.Threading.Channels.ChannelReader<string> reader, IDisposable subscription) = events.Subscribe();
        using IDisposable unsubscribe = subscription;

        int version = Routes.ChangeDoc(d, body.RootElement, versionRequired: true, basis: null, text =>
        {
            locked = Monitor.IsEntered(d);   // the text is read and replaced inside the lock of the document: no other writer between them
            return text + "first\n";
        }, events);

        Assert.True(locked);
        Assert.Equal(2, version);
        Assert.Equal("a\nfirst\n", d.Text);
        AmpleException second = Assert.Throws<AmpleException>(() => Routes.ChangeDoc(d, body.RootElement, true, null, text => text + "second\n", events));
        Assert.Equal("AMP5280", second.DiagnosticCode);
        Assert.Equal("a\nfirst\n", d.Text);
        Assert.Equal(2, d.Version);
        Assert.True(reader.TryRead(out string? published));
        Assert.Equal("event: doc.changed\ndata: {\"Path\":\"song.amplet\",\"Version\":2}\n\n", published);
        Assert.False(reader.TryRead(out _));   // the refused change told nobody
    }

    private static readonly string[] Writers = ["A", "B"];

    [Fact]
    public async Task Two_writers_that_both_passed_the_first_check_on_one_version_one_wins_and_the_other_is_refused_under_the_lock()
    {
        DocSession d = new("race.amplet", "a\n");
        using JsonDocument body = JsonDocument.Parse("{\"baseVersion\":1}");
        using Barrier bothChecked = new(2);
        bool allMet = true;
        // each writer waits here after the check before the lock: only when both are here do they go on to the lock (#2725)
        Routes.AfterPreLockCheck = doc =>
        {
            if (ReferenceEquals(doc, d)) allMet &= bothChecked.SignalAndWait(TimeSpan.FromSeconds(30));
        };
        try
        {
            Task<string?>[] writers = [.. Writers.Select(name => Task.Run(() =>
            {
                try
                {
                    Routes.ChangeDoc(d, body.RootElement, versionRequired: true, basis: null, text => text + name + "\n", events: null);
                    return (string?)null;
                }
                catch (AmpleException e)
                {
                    return e.DiagnosticCode;
                }
            }))];
            string?[] results = await Task.WhenAll(writers).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(allMet, "both writers passed the first check before either took the lock");
            Assert.Single(results, r => r is null);
            Assert.Single(results, r => r == "AMP5280");
            Assert.Equal(2, d.Version);
            Assert.True(d.Text is "a\nA\n" or "a\nB\n", d.Text);
        }
        finally { Routes.AfterPreLockCheck = null; }
    }

    [Fact]
    public void A_change_prepared_from_a_text_that_is_no_longer_the_working_copy_is_refused()
    {
        DocSession d = new("song.amplet", "now\n");
        using JsonDocument body = JsonDocument.Parse("{}");
        AmpleException refused = Assert.Throws<AmpleException>(() => Routes.ChangeDoc(d, body.RootElement, false, "before\n", _ => "next\n", null));
        Assert.Equal("AMP5280", refused.DiagnosticCode);
        Assert.Equal(("now\n", 1), (d.Text, d.Version));
        Assert.Equal(2, Routes.ChangeDoc(d, body.RootElement, false, "now\n", _ => "next\n", null));
        Assert.Equal("next\n", d.Text);
    }

    [Fact]
    public async Task Replace_take_with_an_unknown_decision_says_so_and_not_that_the_request_is_empty()
    {
        using HttpResponseMessage r = await Post("/api/acts/replace-take", new { path = "song.amplet", id = "no-such-decision" });
        await Refused(r, HttpStatusCode.BadRequest, "AMP5263");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Replace_take_with_an_open_decision_gives_a_token_and_what_to_type()
    {
        using HttpResponseMessage built = await Post("/api/build", new { path = "song.amplet", intent = "bake" });
        Assert.Equal(HttpStatusCode.OK, built.StatusCode);
        using JsonDocument build = JsonDocument.Parse(await built.Content.ReadAsStringAsync());
        string take = build.RootElement.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("block").GetString() == "drums")
            .GetProperty("takeId").GetString()!;
        using (HttpResponseMessage select = await Post("/api/control/select", new { path = "song.amplet", block = "drums", take }))
        {
            Assert.Equal(HttpStatusCode.OK, select.StatusCode);
        }

        using HttpResponseMessage regen = await Post("/api/control/regenerate", new { path = "song.amplet", block = "drums" });
        Assert.Equal(HttpStatusCode.OK, regen.StatusCode);
        using JsonDocument result = JsonDocument.Parse(await regen.Content.ReadAsStringAsync());
        JsonElement decision = result.RootElement.GetProperty("result");
        Assert.Equal("pending", decision.GetProperty("status").GetString());

        using HttpResponseMessage dry = await Post("/api/acts/replace-take", new { path = "song.amplet", id = decision.GetProperty("id").GetString() });
        string text = await dry.Content.ReadAsStringAsync();
        Assert.True(dry.StatusCode == HttpStatusCode.OK, text);
        using JsonDocument plan = JsonDocument.Parse(text);
        Assert.False(string.IsNullOrEmpty(plan.RootElement.GetProperty("token").GetString()));
        Assert.Equal("replace drums", plan.RootElement.GetProperty("acceptance").GetString());
    }

    [Fact]
    public void No_route_reads_its_request_body_twice()
    {
        string routes = File.ReadAllText(Path.Combine(FindAmpleRoot(), "src", "Ample.Server", "Routes.cs"));
        Assert.Empty(RoutesThatReadTheBodyTwice(routes));
    }

    [Fact]
    public void The_body_guard_finds_a_second_read_in_one_route_and_not_one_read_in_each_of_two_or_in_a_looped_route()
    {
        const string Twice = "add(\"POST\", \"/api/a\", \"t\", \"s\", false, async (HttpContext c) =>\n{\n"
            + "  X(Opt(await Body(c), \"path\"), Str(await Body(c), \"id\"));\n});\n";
        const string Once = "add(\"POST\", \"/api/b\", \"t\", \"s\", false, async (HttpContext c) => Ok(await Body(c)));\n"
            + "add(\"POST\", \"/api/c\", \"t\", \"s\", false, async (HttpContext c) => Ok(Obj(await Body(c))));\n";
        Assert.Equal(["/api/a"], RoutesThatReadTheBodyTwice(Twice + Once));
        Assert.Empty(RoutesThatReadTheBodyTwice(Once));
        const string Looped = "add(\"POST\", \"/api/d\", \"t\", \"s\", false, async (HttpContext c) => Ok(await Body(c)));\n"
            + "foreach (string route in new[] { \"/api/e\", \"/api/f\" })\n{\n"
            + "  add(\"POST\", route, \"t\", \"s\", false, async (HttpContext c) => Ok(await Body(c)));\n}\n";
        Assert.Empty(RoutesThatReadTheBodyTwice(Looped));
    }

    /// <summary>The routes (by path) whose handler, the text from its <c>add(</c> to the next, reads <c>Body(c)</c> more than once.</summary>
    private static List<string> RoutesThatReadTheBodyTwice(string source)
    {
        // a route path is a literal or a variable (the foreach over the rename and move routes);
        // a variable one still ends the route before it
        MatchCollection routes = Regex.Matches(source, "add\\(\"[A-Z]+\", (?:\"(?<path>[^\"]+)\"|(?<path>[A-Za-z_]\\w*))");
        List<string> twice = [];
        for (int i = 0; i < routes.Count; i++)
        {
            int end = i + 1 < routes.Count ? routes[i + 1].Index : source.Length;
            string handler = source[routes[i].Index..end];
            if (Regex.Matches(handler, "\\bBody\\(c\\)").Count > 1) twice.Add(routes[i].Groups["path"].Value);
        }

        return twice;
    }

    private static async Task Refused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {text}");
        using JsonDocument problem = JsonDocument.Parse(text);
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }

    private async Task<(int Version, string Text)> Doc()
    {
        using JsonDocument d = JsonDocument.Parse(await http.GetStringAsync("/api/doc?path=song.amplet"));
        return (d.RootElement.GetProperty("version").GetInt32(), d.RootElement.GetProperty("text").GetString()!);
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private Task<HttpResponseMessage> Post(string path, object body) => http.PostAsync(path, Json(body), CancellationToken.None);

    private Task<HttpResponseMessage> Put(string path, object body) => http.PutAsync(path, Json(body), CancellationToken.None);

    private static string FindAmpleRoot()
    {
        string? dir = global::Ample.Testing.RepoRoot.Folder;
        return dir ?? throw new InvalidOperationException("global.json not found.");
    }
}
