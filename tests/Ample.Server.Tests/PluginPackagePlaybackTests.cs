using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Language;
using Ample.Playback.Host;
using Ample.Playback.Host.Protocol;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>
/// PLA-17: the host of the VLC plugin plays the sound of plugin blocks that a package carries, and starts no plugin. The package is a real export; the plugin is a renderer of the test.
/// </summary>
[Collection("Plugin host")]
public sealed class PluginPackagePlaybackTests : IAsyncLifetime
{
    private const string Id = "maker.tone";

    private static string Song(int version) => $$"""
        composition "t" { ample {{version}}  tempo 120  master-seed 1{{(version < 3 ? "  features { plugins on }" : string.Empty)}} }
        midi-clip n at 1 for 2 {
          notes {
            note C3  at 1:0  len 1  vel 100
            note E3  at 1:1  len 1  vel 100
          }
          bars 2
        }
        plugin-instrument p {
          plugin "maker.tone"
          version "1"
          from n.notes -> notes
        }
        bass low {
          from n.notes -> notes
        }
        plugin-effect fx {
          plugin "maker.tone"
          version "1"
          from p.audio -> audio
          from low.audio -> key
        }
        mixer both {
          from fx.audio -> audio1
          from p.audio -> audio2
        }
        master m {
          from both.audio -> audio
        }

        """;

    private readonly string work = Path.Combine(Path.GetTempPath(), "ample-pluginplay-" + Guid.NewGuid().ToString("N"));
    private readonly List<ProjectSession> open = [];
    private readonly IPluginInstrumentHost? before = PluginInstrumentRenderer.Host;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(work);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        PluginInstrumentRenderer.Host = before;
        foreach (ProjectSession session in open) await session.DisposeAsync();
        try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // a plugin that gives a tone, another one in an effect, with what the real host keeps of it
    private sealed class Tones(bool notes) : IPluginInstrumentHost
    {
        public IReadOnlyCollection<string> Installed => [Id];

        public PluginSchema? Schema(string id, string requirement) => null;

        public IBlockRenderer RendererFor(BlockNode block) => new Tone(block.Type, notes);
    }

    private sealed class Tone(string type, bool notes) : IBlockRenderer
    {
        public string BlockType => type;

        public string Id => "plugin." + PluginPackagePlaybackTests.Id;

        public string Version => "1.0.0";

        public string Determinism => "unverified";

        public string ToolprintJson => "{\"plugin\":\"maker.tone\"}";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
        {
            double step = type == "plugin-effect" ? 0.03 : 0.05;
            short[] tone = new short[request.BarCount * request.SamplesPerBar];
            for (int i = 0; i < tone.Length; i++) tone[i] = (short)(8000 * Math.Sin(i * step));
            string plugin = PluginPackagePlaybackTests.Id;
            PluginToolprints.Write(request.ProjectRoot, plugin, new StoredToolprint(plugin, Id, "1.0.0", "unverified", ToolprintJson, "Tone", "1.0.0"));
            IReadOnlyList<RenderOutput> made = [new RenderOutput("audio", Wav.Encode(tone, request.SampleRate, cancellationToken: cancellationToken))];
            return ValueTask.FromResult(notes ? PluginSounds.Noted(request, made) : made);
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(2)]   // takes of 16 bits
    [InlineData(4)]   // float takes
    public async Task A_player_without_the_plugin_plays_what_the_package_carries(int version)
    {
        (string package, float[] master) = await ExportAsync(version, notes: true);
        PluginInstrumentRenderer.Host = null;   // the computer of the listener
        string cache = Path.Combine(work, "cache");
        float[] heard = await PlayAsync(package, cache);
        Assert.Contains(heard, v => Math.Abs(v) > 0.1f);
        Same(master, heard);

        // another song with this block must not play what this package says the plugin gave
        Takebank kept = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), HostTakes.Folder(cache));
        string[] makers = [.. kept.ListTakes().Select(t => kept.GetPlan(t.PlanId).Plan.PluginId)];
        kept.Release();
        Assert.NotEmpty(makers);
        Assert.DoesNotContain(makers, m => m.StartsWith("plugin.", StringComparison.Ordinal));
        Same(master, await PlayAsync(package, cache));   // with the kept takes
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Another_mode_than_exact_plays_the_carried_sound_too()
    {
        (string package, float[] master) = await ExportAsync(4, notes: true);
        PluginInstrumentRenderer.Host = null;
        float[] heard = await PlayAsync(package, null, PlaybackMode.Dynamic);
        Assert.Equal(master.Length, heard.Length);
        Assert.Contains(heard, v => Math.Abs(v) > 0.1f);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_player_says_which_block_misses_which_plugin_when_its_sound_is_not_there()
    {
        (string package, _) = await ExportAsync(4, notes: false);
        PluginInstrumentRenderer.Host = null;
        PlaybackException refused = await Assert.ThrowsAsync<PlaybackException>(() => PlayAsync(package, null));
        Assert.Equal(WireError.OpenFailed, refused.Code);
        Assert.Contains("p: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains(Id, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_player_does_not_play_a_sound_for_a_block_that_is_told_something_else()
    {
        (string package, _) = await ExportAsync(4, notes: true);
        PluginInstrumentRenderer.Host = null;
        TxPackage made = TxPackage.Open(package);
        List<TxSource> sources = [];
        foreach (TxEntry entry in made.Entries)
        {
            using MemoryStream body = new();
            made.CopyTo(entry, body);
            bool song = entry.Role == AmpleTx.Roles.Song;
            string text = System.Text.Encoding.UTF8.GetString(body.ToArray());
            sources.Add(new TxSource(
                entry.Path, entry.Role, entry.MediaType, entry.OriginalName, entry.OriginalPath,
                Text: song ? text.Replace("note E3", "note F3", StringComparison.Ordinal) : null, Bytes: song ? null : body.ToArray(), Info: (JsonObject?)entry.Info?.DeepClone()));
        }

        string changed = Path.Combine(work, "changed.ampletx");
        TxWriter.Write(changed, "full", new JsonObject(), sources);
        PlaybackException refused = await Assert.ThrowsAsync<PlaybackException>(() => PlayAsync(changed, null));
        Assert.Contains(Id, refused.Message, StringComparison.Ordinal);
    }

    private static void Same(float[] master, float[] heard)
    {
        Assert.Equal(master.Length, heard.Length);
        for (int i = 0; i < master.Length; i++) Assert.True(Math.Abs(master[i] - heard[i]) <= 1f / 32768, $"sample {i}: {master[i]} and {heard[i]}");
    }

    private async Task<(string Package, float[] Master)> ExportAsync(int version, bool notes)
    {
        string folder = Path.Combine(work, "from");
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "from", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song(version));
        ProjectSession from = await ProjectSession.OpenAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"), new EventBus(), CancellationToken.None);
        open.Add(from);
        PluginInstrumentRenderer.Host = new Tones(notes);
        TxPrepared prepared = await TxExport.PrepareAsync(from, new TxExportRequest("song.amplet", "full", false, false, null, null), CancellationToken.None);
        Assert.Equal(notes ? [1, 1] : [0, 0], prepared.PluginBlocks.Select(b => b.Sounds.Count));
        string path = Path.Combine(from.Root, (await TxExport.WriteAsync(from, prepared, CancellationToken.None))["path"]!.GetValue<string>());
        using MemoryStream copy = new();
        await using (Stream data = from.Bank.OpenData(prepared.MasterDataId!)) await data.CopyToAsync(copy);
        byte[] wav = copy.ToArray();
        float[] left, right;
        if (FloatTake.Is(wav)) (left, right, _, _) = FloatTake.Decode(wav);
        else
        {
            (StereoBuffer both, _) = ChannelAudio.Decode(wav);
            (left, right) = ([.. both.Left.Select(v => v / 32768f)], [.. both.Right.Select(v => v / 32768f)]);
        }

        return (path, [.. left.Zip(right).SelectMany(f => new[] { f.First, f.Second })]);
    }

    private async Task<float[]> PlayAsync(string package, string? cache, PlaybackMode mode = PlaybackMode.Exact)
    {
        TaskCompletionSource kept = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> log = [];
        void Told(string line)
        {
            lock (log) log.Add(line);
            if (line.StartsWith("kept takes:", StringComparison.Ordinal)) kept.TrySetResult();
        }

        PlaybackOpenRequest request = new(package, mode) { TempRoot = Path.Combine(work, "stage"), CacheFolder = cache, CacheBytes = 64L << 20 };
        using PlaybackSession session = await PlaybackSession.OpenAsync(request, Told, CancellationToken.None);
        session.Start();
        float[] all = new float[2 * session.Info.Frames];
        int got = 0;
        DateTime limit = DateTime.UtcNow.AddSeconds(40);   // test-pattern-ok: liveness bound, not a speed claim
        while (got < all.Length && DateTime.UtcNow < limit)
        {
            ReadResult read = session.Read(all.AsSpan(got));
            got += 2 * read.Frames;
            if (read.State is not (ReadState.Data or ReadState.Buffering)) break;
            if (read.Frames == 0) Thread.Yield();
        }

        lock (log) Assert.True(got > 0, "no sound: " + session.Underruns + " " + string.Join(" | ", log));
        if (cache is not null) await kept.Task.WaitAsync(TimeSpan.FromSeconds(120));   // test-pattern-ok: liveness bound, not a speed claim
        return all[..got];
    }
}
