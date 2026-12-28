using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Security finding 229: Accept writes only what the review showed. A file that is no text comes along when it is a sound, notes, a score or a picture by its content, never into a hidden
/// folder, and every one of them is in the review.
/// </summary>
public sealed class AiStagedFilesTests : IAsyncLifetime
{
    private static readonly byte[] Program = [.. "MZ"u8, 0, 0, 1, 2, 3, 0];
    private static readonly byte[] Sound = Wav.Encode(new short[4410], 44100);
    private readonly string top = Directory.CreateTempSubdirectory("ample-staged-").FullName;
    private ProjectSession session = null!;
    private AiTask task = null!;

    private string Live(string rel) => Path.Combine(top, "live", rel);

    public async Task InitializeAsync()
    {
        string live = Path.Combine(top, "live");
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), live, "staged", null, CancellationToken.None))
        {
            _ = made;
        }

        ServerOptions options = new(live, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library"));
        session = await ProjectSession.OpenAsync(options, new EventBus(), CancellationToken.None);
        task = new()
        {
            Request = new AiTaskRequest("modify-file", "file", "x", "song.amplet", "song.amplet", null, null, null, null),
            Workspace = Path.Combine(top, "work"),
            SkipBuildRequested = true,
        };
        Put("notes/new.txt", "a text"u8);
        session.Ai.Adopt(task);
    }

    public async Task DisposeAsync()
    {
        await session.DisposeAsync();
        Directory.Delete(top, recursive: true);
    }

    private void Put(string rel, ReadOnlySpan<byte> bytes)
    {
        string full = Path.Combine(task.ProjectDir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes.ToArray());
    }

    private async Task CheckAsync()
    {
        await session.Ai.BuildProposalAsync(task);
        task.Status = "ready";
    }

    private Task<JsonObject> AcceptAsync() => session.Ai.AcceptAsync(task.Id, true, null, CancellationToken.None);

    private string[] Written() =>
        [.. Directory.EnumerateFiles(Live(string.Empty), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Live(string.Empty), f).Replace('\\', '/'))
            .Where(f => !f.StartsWith(".ample/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Files_the_review_does_not_offer_are_not_written_by_accept()
    {
        Put(".git/hooks/post-commit.bin", Program);
        Put("tools/run.exe", Program);
        Put("samples/not-a-sound.wav", Program);
        Put(".vscode/kick.wav", Sound);
        Put("samples/kick.wav", Sound);
        await CheckAsync();
        await AcceptAsync();
        Assert.Equal(["notes/new.txt", "samples/kick.wav"], Written());
    }

    [Fact]
    public async Task The_review_shows_every_file_that_is_no_text_and_what_becomes_of_it()
    {
        Put("tools/run.exe", Program);
        Put("samples/kick.wav", Sound);
        await CheckAsync();
        JsonArray staged = AiService.TaskJson(task)["staged"]!.AsArray();
        Assert.Equal(["samples/kick.wav=sound", "tools/run.exe="], staged.Select(f => f!["path"]!.GetValue<string>() + "=" + f["kind"]!.GetValue<string>()));
        Assert.Equal(Sound.Length, staged[0]!["bytes"]!.GetValue<long>());
        Assert.Contains(task.Log, l => l.Kind == "warn" && l.Text.StartsWith("tools/run.exe was ignored", StringComparison.Ordinal));
        Assert.DoesNotContain(task.Log, l => l.Kind == "warn" && l.Text.Contains("kick.wav", StringComparison.Ordinal));
        Assert.Contains(task.Log, l => l.Kind == "info" && l.Text.StartsWith("samples/kick.wav comes along", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_that_came_or_changed_after_the_check_is_shown_before_it_is_written(bool whole)
    {
        Put("samples/kick.wav", Sound);
        await CheckAsync();
        Put("samples/kick.wav", Wav.Encode(new short[8820], 44100));
        Put("samples/late.wav", Sound);
        task.Status = "ready";
        Task AcceptOnce() => whole ? AcceptAsync() : session.Ai.AcceptSelectedAsync(task.Id, ["notes/new.txt"], string.Empty, null, false, CancellationToken.None);
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(AcceptOnce);
        Assert.Equal("AMP5458", refused.DiagnosticCode);
        Assert.Empty(Written());
        Assert.Equal(["samples/kick.wav", "samples/late.wav"], task.StagedFiles.Select(f => f.Path));   // the review has the new list
        await AcceptAsync();
        Assert.Equal(["notes/new.txt", "samples/kick.wav", "samples/late.wav"], Written());
    }

    [Fact]
    public void Each_type_is_known_by_its_content_and_not_by_its_name()
    {
        (string Name, byte[] Head)[] good =
        [
            ("a.wav", Sound), ("a.mp3", [0xFF, 0xFB, 0x90, 0]), ("a.mp3", [.. "ID3"u8, 4, 0]), ("a.flac", [.. "fLaC"u8]), ("a.ogg", [.. "OggS"u8]), ("a.aiff", [.. "FORM\0\0\0\0AIFF"u8]),
            ("a.sf2", [.. "RIFF\0\0\0\0sfbk"u8]), ("a.mid", [.. "MThd"u8]), ("a.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]), ("a.JPG", [0xFF, 0xD8, 0xFF, 0xE0]),
            ("a.webp", [.. "RIFF\0\0\0\0WEBP"u8]), ("a.pdf", [.. "%PDF-1.7"u8]), ("a.mxl", [.. "PK"u8, 3, 4]),
        ];
        Assert.All(good, g => Assert.NotEmpty(StagedFile.KindOf("map/" + g.Name, g.Head)));
        Assert.All(good, g => Assert.Empty(StagedFile.KindOf("map/" + g.Name, Program)));
        Assert.All(good, g => Assert.Empty(StagedFile.KindOf(".map/" + g.Name, g.Head)));
        Assert.All(good, g => Assert.Empty(StagedFile.KindOf("map/." + g.Name, g.Head)));
        string[] unknown = ["a.exe", "a.dll", "a.zip", "a", "a.wav.exe", "a.amplet"];
        Assert.All(unknown, name => Assert.Empty(StagedFile.KindOf(name, Sound)));
        Assert.All(good, g => Assert.Empty(StagedFile.KindOf("map/" + g.Name, [])));
        Assert.Empty(StagedFile.KindOf("a.it", Encoding.ASCII.GetBytes("no module")));
    }

    // the way the assistant makes a sample set: the tool writes the sound, the review shows it, Accept brings it
    [Fact]
    public async Task A_sample_set_of_the_assistant_still_comes_along()
    {
        Directory.CreateDirectory(Live("raw"));
        short[] tone = [.. Enumerable.Range(0, 44100).Select(i => (short)(8000 * Math.Sin(i * 2 * Math.PI * 220 / 44100)))];
        File.WriteAllBytes(Live("raw/pad.wav"), Wav.Encode(tone, 44100));
        FieldInfo tokens = typeof(AiService).GetField("ContextTokens", BindingFlags.NonPublic | BindingFlags.Static)!;
        ((ConcurrentDictionary<string, AiTask>)tokens.GetValue(null)!)[task.ContextToken] = task;
        AiService.SampleSetAdd(task.ContextToken, JsonSerializer.SerializeToElement(new { source = "raw/pad.wav", destination = "sets/pad/a3.wav" }), Live(string.Empty));
        await CheckAsync();
        Assert.Contains(task.StagedFiles, f => f is { Path: "sets/pad/a3.wav", Kind: "sound" });
        await AcceptAsync();
        Assert.Contains("sets/pad/a3.wav", Written());
    }
}
