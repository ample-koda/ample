using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Language;
using Ample.Server.Lite;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>The starter song of a new song: Studio's (StarterSong) and Remix's (web/remix/lite-templates.mjs) are the same, and it builds and sounds with built-in synths only.</summary>
public sealed class StarterSongTests : IDisposable
{
    private static readonly string Root = FindRoot();
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-starter-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(home, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [Fact]
    public void Studio_and_Remix_start_a_new_song_with_the_same_text()
    {
        string module = File.ReadAllText(Path.Combine(Root, "web", "remix", "lite-templates.mjs"));
        Match match = Regex.Match(module, @"STARTER_BODY = `(?<body>[^`]*)`;", RegexOptions.Singleline);
        Assert.True(match.Success, "the body of the starter song is a template literal in lite-templates.mjs");
        string remix = match.Groups["body"].Value.ReplaceLineEndings("\n").TrimEnd('\n');
        Assert.Equal(StarterSong.Body.ReplaceLineEndings("\n").TrimEnd('\n'), remix);
        Assert.DoesNotContain("${", match.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Remix_has_the_same_Beat()
    {
        string module = File.ReadAllText(Path.Combine(Root, "web", "remix", "lite-templates.mjs"));
        Match match = Regex.Match(module, @"BEAT_BODY = `(?<body>[^`]*)`;", RegexOptions.Singleline);
        Assert.True(match.Success, "the body of the Beat is a template literal in lite-templates.mjs");
        Assert.EndsWith(match.Groups["body"].Value.ReplaceLineEndings("\n").Trim(), SongTemplates.Text(SongTemplates.BeatId, "x", 130, 1).ReplaceLineEndings("\n").Trim(), StringComparison.Ordinal);
        Assert.DoesNotContain("${", match.Groups["body"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_song_has_a_composition_line_a_mixer_and_a_master()
    {
        string text = StarterSong.Text("Fresh", "100", "7");
        Assert.StartsWith($"composition \"Fresh\" {{ {AmpleVersions.Stated}  tempo 100  master-seed 7 }}\n", text, StringComparison.Ordinal);
        Assert.Equal(AmpleVersions.Current, Parser.Parse(text, Ample.Docs.SpecRoot.At(Root).LoadSpecData()).Project!.Ample);   // a new song states the current version
        Assert.Contains("\nmixer console {", text, StringComparison.Ordinal);
        Assert.Contains("\nmaster out {", text, StringComparison.Ordinal);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_starter_song_builds_with_the_limits_of_Lite_and_gives_about_ten_seconds_of_sound()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(Root).LoadSpecData();
        List<LiteFile> files = [new LiteFile("song.amplet", System.Text.Encoding.UTF8.GetBytes(StarterSong.Text("Starter", "100", "1")))];
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, "song.amplet", files, LiteLimits.Default, new LiteOutputs(), CancellationToken.None);
        Assert.True(result.Ok, string.Join("; ", result.Diagnostics.Where(d => d.Severity == "error").Select(d => $"{d.Code} line {d.Line}: {d.Message}")));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == "error");
        Assert.InRange(result.AudioSeconds, 9, 11);   // four bars of four beats at 100 BPM: 9.6 s, and the tails
        Assert.True(result.Bytes > 100_000, "the sound is not silence");
    }

    // the Beat with a kick in it (as it comes it is silent), or the demo: the first songs a person hears
    private static string FirstSong(string which) => which == "beat"
        ? SongTemplates.Text(SongTemplates.BeatId, "Beat", 130, 1).Replace("kick:................", "kick:x...x...x...x...", StringComparison.Ordinal)
        : File.ReadAllText(Path.Combine(Root, "spec", "demo", "demo.amplet"));

    // what a new person opens first says nothing: no error, no warning, no advice and no note about its version
    public static TheoryData<string> FirstSongs() =>
        [.. SongTemplates.All.Where(t => t.Id != "blank").Select(t => t.Id), "spec/demo/demo.amplet", "docs/clientside-preview/demo/advanced/sequencer.amplet"];

    [Theory]
    [MemberData(nameof(FirstSongs))]
    public void The_songs_a_new_person_gets_have_no_message(string which)
    {
        string text = which.EndsWith(".amplet", StringComparison.Ordinal) ? File.ReadAllText(Path.Combine(Root, which)) : SongTemplates.Text(which, "First", SongTemplates.Find(which).Tempo, 1);
        AmpleDocument song = Parser.Parse(text, Ample.Docs.SpecRoot.At(Root).LoadSpecData());
        Assert.NotEmpty(song.Blocks);
        Assert.Equal(string.Empty, string.Join("\n", song.Diagnostics.Select(d => $"{d.Code} line {d.Line}: {d.Message}")));
    }

    [Theory]
    [InlineData("beat")]
    [InlineData("demo.amplet")]
    public async Task The_first_songs_build_and_need_no_sound_pack(string which)
    {
        // the ordinary build of the Studio (issues 27, 45 and 60). The packs of this computer cannot hide a need: the song names no pack and plays no General MIDI
        string text = FirstSong(which);
        Assert.DoesNotContain("pack:", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(text, Ample.Docs.SpecRoot.At(Root).LoadSpecData()).Blocks, b => b.Type == "gm");
        string folder = Path.Combine(home, "project");
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "first", null, CancellationToken.None))
        {
        }

        await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(folder, Root, LibraryHome: Path.Combine(home, "library")));
        using HttpClient http = new() { BaseAddress = new Uri(server.Url), Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
        using HttpResponseMessage response = await http.PostAsJsonAsync("/api/build/text", new { text, intent = "bake" }, CancellationToken.None);
        string answer = await response.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(response.IsSuccessStatusCode, answer);
        using JsonDocument report = JsonDocument.Parse(answer);
        Assert.False(string.IsNullOrEmpty(report.RootElement.GetProperty("masterTakeId").GetString()), answer);
    }

    [Theory]
    [InlineData("beat")]
    [InlineData("demo.amplet")]
    public async Task The_first_songs_also_fit_Remix(string which)
    {
        string text = FirstSong(which);
        SpecData spec = Ample.Docs.SpecRoot.At(Root).LoadSpecData();
        List<LiteFile> files = [new LiteFile("song.amplet", System.Text.Encoding.UTF8.GetBytes(text))];
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, "song.amplet", files, LiteLimits.Default, new LiteOutputs(), CancellationToken.None);
        Assert.True(result.Ok, string.Join("; ", result.Diagnostics.Where(d => d.Severity == "error").Select(d => $"{d.Code} line {d.Line}: {d.Message}")));
        Assert.True(result.AudioSeconds > 5);
    }
}
