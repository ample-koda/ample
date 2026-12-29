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

    private static byte[] Tone(double hertz) =>
        Wav.Encode([.. Enumerable.Range(0, 44100).Select(i => (short)(9000 * Math.Sin(i * 2 * Math.PI * hertz / 44100)))], 44100);

    private void PutLive(string rel, ReadOnlySpan<byte> bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Live(rel))!);
        File.WriteAllBytes(Live(rel), bytes.ToArray());
    }

    private Task<JsonObject> AcceptAsync(bool whole, string path = "notes/new.txt") =>
        whole ? AcceptAsync() : session.Ai.AcceptSelectedAsync(task.Id, [path], string.Empty, null, false, CancellationToken.None);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Another_file_of_the_project_with_the_same_name_is_refused_and_stays(bool whole, bool beforeTheCheck)
    {
        Put("notes/new.txt", "plays samples/kick.wav"u8);
        Put("samples/kick.wav", Tone(220));
        if (beforeTheCheck) PutLive("samples/kick.wav", Tone(1760));
        await CheckAsync();
        PutLive("samples/kick.wav", Tone(1760));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => AcceptAsync(whole));
        Assert.Equal("AMP5458", refused.DiagnosticCode);
        Assert.Contains("samples/kick.wav", refused.Message, StringComparison.Ordinal);
        Assert.Equal(["samples/kick.wav"], Written());   // no text of the proposal
        Assert.Equal(Tone(1760), await File.ReadAllBytesAsync(Live("samples/kick.wav")));
        File.Delete(Live("samples/kick.wav"));
        await AcceptAsync(whole);
        Assert.Equal(Tone(220), await File.ReadAllBytesAsync(Live("samples/kick.wav")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_sound_in_the_project_is_used_as_it_is_and_stays_after_undo(bool whole)
    {
        Put("notes/new.txt", "plays samples/kick.wav"u8);
        Put("samples/kick.wav", Tone(220));
        await CheckAsync();
        PutLive("samples/kick.wav", Tone(220));
        await AcceptAsync(whole);
        Assert.Equal(["notes/new.txt", "samples/kick.wav"], Written());
        await session.Ai.UndoAsync(task.Id, CancellationToken.None);
        Assert.Equal(["samples/kick.wav"], Written());   // it was not of the proposal
    }

    [Fact]
    public async Task A_sound_that_an_earlier_accept_brought_and_the_person_changed_stays_as_it_is()
    {
        Put("notes/new.txt", "plays samples/kick.wav"u8);
        Put("notes/other.txt", "plays samples/kick.wav too"u8);
        Put("samples/kick.wav", Tone(220));
        await CheckAsync();
        await AcceptAsync(whole: false);
        PutLive("samples/kick.wav", Tone(1760));
        await AcceptAsync(whole: true);
        Assert.Equal(["notes/new.txt", "notes/other.txt", "samples/kick.wav"], Written());
        Assert.Equal(Tone(1760), await File.ReadAllBytesAsync(Live("samples/kick.wav")));
    }

    // another sound of the same length: what was built and heard of the old one may not stand for it
    [Fact]
    public async Task Another_sound_of_the_same_length_is_built_and_heard_again()
    {
        const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\nimport-audio hit at 1 for 1 {\n  file samples/kick.wav\n}\n\nmaster main {\n  from hit.audio -> audio\n}\n";
        task.SkipBuildRequested = false;
        Put("song.amplet", Encoding.UTF8.GetBytes(Song));
        Put("samples/kick.wav", Tone(220));
        await CheckAsync();
        await BuiltAsync();
        double low = Crossings(), lowHeard = await HeardAsync();
        Put("samples/kick.wav", Tone(1760));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => session.Ai.AcceptAsync(task.Id, false, null, CancellationToken.None));
        Assert.Equal("AMP5458", refused.DiagnosticCode);
        await BuiltAsync();   // it is checked again without being asked
        Assert.InRange(Crossings() / low, 7, 9);
        Assert.InRange(await HeardAsync() / lowHeard, 7, 9);
        await session.Ai.AcceptAsync(task.Id, false, null, CancellationToken.None);
        Assert.Equal(Tone(1760), await File.ReadAllBytesAsync(Live("samples/kick.wav")));

        async Task BuiltAsync()
        {
            using CancellationTokenSource limit = new(TimeSpan.FromMinutes(2));
            while (task.BuildStatus is "pending" or "running") await Task.Delay(20, limit.Token);
            Assert.True(task.BuildStatus == "ok", task.BuildMessage);
        }

        // how often the sound goes through zero says which tone it is
        double Crossings()
        {
            using Stream audio = session.Ai.BlockAudio(task.Id, "hit") ?? throw new InvalidOperationException("no sound");
            return CrossingsOf(audio);
        }

        async Task<double> HeardAsync()
        {
            double heard = 0;
            FieldInfo tokens = typeof(AiService).GetField("ContextTokens", BindingFlags.NonPublic | BindingFlags.Static)!;
            ((ConcurrentDictionary<string, AiTask>)tokens.GetValue(null)!)[task.ContextToken] = task;
            MethodInfo listen = typeof(AiService).GetMethod("ListenCoreAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Action<Ample.Storage.Takes.Takebank, string, Ample.Language.AmpleDocument> capture = (bank, take, _) =>
            {
                using Stream audio = bank.OpenData(bank.ReadTake(bank.ResolveTakeId(take)).Take.Data[0].DataId);
                heard = CrossingsOf(audio);
            };
            JsonObject said = await (Task<JsonObject>)listen.Invoke(session.Ai, [task.ContextToken, "hit", "none", "song.amplet", null, capture, false, CancellationToken.None])!;
            Assert.True(heard > 0, said.ToJsonString());
            return heard;
        }

        static double CrossingsOf(Stream audio)
        {
            using MemoryStream all = new();
            audio.CopyTo(all);
            float[] left = FloatTake.Is(all.ToArray()) ? FloatTake.Decode(all.ToArray()).Left : [.. ChannelAudio.Decode(all.ToArray()).Buffer!.Left.Select(v => (float)v)];
            return left.Zip(left.Skip(1)).Count(p => p.First < 0 != p.Second < 0);
        }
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
