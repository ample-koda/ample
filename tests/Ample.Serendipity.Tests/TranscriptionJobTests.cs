using System.IO;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins;
using Ample.Plugins.Analysis;

namespace Ample.Serendipity.Tests;

/// <summary>R5: the separation job that the server route and the native Studio share: its folder, its checks of every artifact, and the result the web reads.</summary>
public sealed class TranscriptionJobTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-transcribe-" + Guid.NewGuid().ToString("N")[..8]);

    public TranscriptionJobTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { /* a file is still held */ }
    }

    // a 16-bit PCM WAV of silence
    private static byte[] Wav(int frames, int rate = 44_100, short channels = 1)
    {
        using MemoryStream stream = new();
        using BinaryWriter w = new(stream);
        int data = frames * channels * 2;
        w.Write("RIFF"u8);
        w.Write(36 + data);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write(channels);
        w.Write(rate);
        w.Write(rate * channels * 2);
        w.Write((short)(channels * 2));
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(data);
        w.Write(new byte[data]);
        w.Flush();
        return stream.ToArray();
    }

    private Task<StoredAudioTranscription> Run(Func<AnalysisJob, (string Role, string Name, byte[] Bytes)[]> outputs, string? id = null) =>
        AudioTranscriptionJob.RunAsync(
            root,
            id ?? Guid.NewGuid().ToString("N"),
            (path, token) => File.WriteAllBytesAsync(path, Wav(4410), token),
            (job, input, info, token) =>
            {
                string folder = Path.Combine(job.JobDir, "out");
                Directory.CreateDirectory(folder);
                List<(string, string)> made = [];
                foreach ((string role, string name, byte[] bytes) in outputs(job))
                {
                    string file = Path.GetFullPath(Path.Combine(folder, name));
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllBytes(file, bytes);
                    made.Add((role, file));
                }

                return Task.FromResult(new AnalysisPluginResult("{\"provider\":\"test\"}", made));
            },
            "{}",
            null,
            CancellationToken.None);

    [Fact]
    public async Task A_finished_job_keeps_aligned_stems_in_the_servers_own_format()
    {
        StoredAudioTranscription done = await Run(_ => [("vocals", "vocals.wav", Wav(4410)), ("backing", "backing.wav", Wav(4410))]);
        string folder = Path.Combine(root, ".ample", "transcriptions", done.Id);
        JsonNode index = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "result.json")))!;
        Assert.Equal(done.Id, (string?)index["id"]);
        Assert.Equal("{\"provider\":\"test\"}", (string?)index["resultJson"]);
        Assert.Equal(("vocals.wav", "audio/wav"), ((string?)index["files"]!["vocals"]!["path"], (string?)index["files"]!["vocals"]!["contentType"]));
        Assert.False(File.Exists(Path.Combine(root, ".ample", "transcriptions", done.Id + ".running")), "the lease is gone");
    }

    [Fact]
    public async Task An_artifact_outside_the_out_folder_a_misaligned_stem_or_a_missing_stem_is_refused_and_nothing_is_kept()
    {
        await Assert.ThrowsAsync<AmpleException>(() => Run(_ => [("vocals", "../vocals.wav", Wav(4410)), ("backing", "backing.wav", Wav(4410))]));
        await Assert.ThrowsAsync<AmpleException>(() => Run(_ => [("vocals", "vocals.wav", Wav(100)), ("backing", "backing.wav", Wav(4410))]));
        await Assert.ThrowsAsync<AmpleException>(() => Run(_ => [("vocals", "vocals.wav", Wav(4410))]));
        await Assert.ThrowsAsync<AmpleException>(() => Run(_ => [("vocals", "vocals.wav", Wav(4410)), ("backing", "backing.txt", [1, 2, 3])]));
        string jobs = Path.Combine(root, ".ample", "transcriptions");
        Assert.Empty(Directory.EnumerateDirectories(jobs));   // every failed job removed its folder
        Assert.Empty(Directory.EnumerateFiles(jobs));          // and its lease
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("not-a-guid")]
    [InlineData("0123456789abcdef0123456789abcdef\n")]
    public async Task A_job_id_that_is_not_a_plain_id_is_refused(string id) =>
        await Assert.ThrowsAsync<AmpleException>(() => Run(_ => [], id));

    [Fact]
    public async Task A_local_plugin_that_needs_the_network_is_refused()
    {
        PluginManifest needsNet = new("x", "1.0.0", "X", "analysis", 1, false, "x", [], [], [], "deterministic", [], new PluginNeeds(false, true, 0, []), "{}", ["transcription"]);
        DiscoveredPlugin plugin = new(needsNet, Path.Combine(root, "dummy"));
        using PluginHost host = new();
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => AudioTranscriptionJob.RunLocalAsync(host, plugin,
            new AnalysisJob(root, "transcription", "{}", TimeSpan.FromSeconds(5), null), false, CancellationToken.None));
        Assert.Equal("AMP5340", refused.DiagnosticCode);
    }

    [Fact]
    public async Task The_studio_copies_the_stems_into_the_project_and_refuses_a_stored_path_that_climbs()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        using StudioSession session = await StudioSession.OpenAsync(Path.Combine(root, "project"), dir!);
        StoredAudioTranscription done = await AudioTranscriptionJob.RunAsync(
            session.ProjectRoot,
            Guid.NewGuid().ToString("N"),
            (path, token) => File.WriteAllBytesAsync(path, Wav(4410), token),
            (job, input, info, token) =>
            {
                string folder = Path.Combine(job.JobDir, "out");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "vocals.wav"), Wav(4410));
                File.WriteAllBytes(Path.Combine(folder, "backing.wav"), Wav(4410));
                return Task.FromResult(new AnalysisPluginResult("{}", [("vocals", Path.Combine(folder, "vocals.wav")), ("backing", Path.Combine(folder, "backing.wav"))]));
            },
            "{}",
            null,
            CancellationToken.None);
        IReadOnlyList<string> kept = await session.KeepStemsAsync(done, "My Song!");
        Assert.Equal(["assets/audio/My-Song-backing.wav", "assets/audio/My-Song-vocals.wav"], kept.Order(StringComparer.Ordinal));
        Assert.True(File.Exists(Path.Combine(session.ProjectRoot, "assets", "audio", "My-Song-vocals.wav")));
        Assert.Contains("assets/audio/My-Song-vocals-2.wav", await session.KeepStemsAsync(done, "My Song!"));   // never over a file

        StoredAudioTranscription climbing = done with { Files = new(StringComparer.Ordinal) { ["vocals"] = new StoredAudioTranscriptionFile("../in/audio.wav", "audio/wav") } };
        await Assert.ThrowsAsync<AmpleException>(() => session.KeepStemsAsync(climbing, "x"));
    }
}
