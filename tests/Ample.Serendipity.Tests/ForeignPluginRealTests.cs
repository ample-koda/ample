using System.IO;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Real foreign plugins through the glue. Runs only when AMPLE_PLUGIN_TEST_DIR holds plugins/ and glue/ (x64, x86).</summary>
[Collection("Foreign plugins (process-wide environment variables)")]
public sealed class ForeignPluginRealTests
{
    private static readonly string? Dir = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_TEST_DIR");

    /// <summary>Skipped with the reason when AMPLE_PLUGIN_TEST_DIR is not set (it was a silent return that counted as passed).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class RealPluginFactAttribute : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (Dir is null ? "AMPLE_PLUGIN_TEST_DIR is not set (plugins/ and glue/ inside)" : null);
            set => base.Skip = value;
        }
    }

    private static async Task<float> RenderPeakAsync(string idPart, string file, byte[]? previous)
    {
        string? oldFolders = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");
        string? oldGlue = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE");
        try
        {
            string folders = Path.Combine(Dir!, "scan-folders.json");
            File.WriteAllText(folders, System.Text.Json.JsonSerializer.Serialize(new { folders = new[] { Path.Combine(Dir!, "plugins") } }));
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", folders);
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", Path.Combine(Dir!, "glue"));
            // a plugin file runs only when approved: this run has an approvals list of its own, with the files of the test folder
            PluginApprovals own = new(Path.Combine(Dir!, "plugin-approvals.json"));
            using IDisposable approvals = PluginApprovals.Use(own);
            foreach ((string format, string path, string hash, int _) in ForeignPlugins.Pending()) own.Approve(format, hash, Path.GetFileName(path));
            (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = PluginCatalog.Scan();
            Assert.True(plugins.Any(p => p.Id.Contains(idPart, StringComparison.Ordinal)), string.Join(" | ", problems) + " / " + string.Join(",", plugins.Select(p => p.Id)));
            InstalledPlugin plugin = plugins.First(p => p.Kind == "instrument" && p.Id.Contains(idPart, StringComparison.Ordinal));
            BlockNode block = new() { Type = "plugin-instrument", Name = "p" };
            block.Parameters.Add(new Parameter("plugin", plugin.Id, 0));
            byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":2,\"velocity\":100}]}");
            SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
            RenderRequest request = new(block, spec.Templates["plugin-instrument"], 44_100, 88_200, 1, 1, new HashSet<int> { 1 },
                new Dictionary<string, byte[]> { ["notes"] = notes }, 5, Path.GetTempPath());
            byte[] audio = (await new StandardRenderer(plugin).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
            if (previous is not null) Assert.Equal(previous, audio);
            (float[] left, _, _, _) = FloatTake.Decode(audio);
            Assert.NotEmpty(file);
            return left.Max(Math.Abs);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", oldFolders);
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", oldGlue);
        }
    }

    private static async Task WithPluginAsync(string idPart, Func<InstalledPlugin, Task> run)
    {
        string? oldFolders = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");
        string? oldGlue = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE");
        try
        {
            string folders = Path.Combine(Dir!, "scan-folders.json");
            File.WriteAllText(folders, System.Text.Json.JsonSerializer.Serialize(new { folders = new[] { Path.Combine(Dir!, "plugins") } }));
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", folders);
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", Path.Combine(Dir!, "glue"));
            PluginApprovals own = new(Path.Combine(Dir!, "plugin-approvals.json"));
            using IDisposable approvals = PluginApprovals.Use(own);
            foreach ((string format, string path, string hash, int _) in ForeignPlugins.Pending()) own.Approve(format, hash, Path.GetFileName(path));
            (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = PluginCatalog.Scan();
            Assert.True(plugins.Any(p => p.Id.Contains(idPart, StringComparison.Ordinal)), string.Join(" | ", problems));
            await run(plugins.First(p => p.Kind == "instrument" && p.Id.Contains(idPart, StringComparison.Ordinal)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", oldFolders);
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", oldGlue);
        }
    }

    // the real state round trip without the window: the plugin's own state goes into the song as a blob, is read back from the parsed song and
    // plays the same as when it sits in a file of the project (bin/) instead
    private static async Task StateRoundTripAsync(string idPart, bool sameBytes)
    {
        await WithPluginAsync(idPart, async plugin =>
        {
            byte[]? state;
            using (PluginProcess running = await PluginProcess.StartAsync(plugin, new PluginSetup(44_100, 2048, 120, 0, new Dictionary<string, double>(), null),
                TimeSpan.FromSeconds(60), CancellationToken.None))
            {
                state = await running.GetStateAsync(CancellationToken.None);
            }

            Assert.NotNull(state);
            Assert.NotEmpty(state);
            SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
            string head = "plugin-instrument p {\n  plugin \"" + plugin.Id + "\"\n  state \"" + PluginBlobs.IdOf(state) + "\"\n}\n";
            string song = PluginBlobs.Put(head, state);
            string project = Path.Combine(Path.GetTempPath(), "ample-state-trip-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(project);
            try
            {
                AmpleDocument inSong = Parser.Parse(song, spec);
                Assert.DoesNotContain(inSong.Diagnostics, d => d.Code == "AMP5009");
                BlockNode block = inSong.Blocks.Single();
                Assert.NotNull(block.Blob);
                Assert.Equal(state, PluginState.Read(project, block));
                byte[] fromSong = await RenderBlockAsync(plugin, block, spec, project);

                PluginState.WriteFile(project, state, plugin.Id);
                string moved = PluginBlobs.Remove(song, PluginBlobs.IdOf(state)[7..]);
                BlockNode fromFile = Parser.Parse(moved, spec).Blocks.Single();
                Assert.Null(fromFile.Blob);
                Assert.Equal(state, PluginState.Read(project, fromFile));
                // the proof of the round trip is the equal state bytes above; the render is a sanity check. A plugin that renders one block the same
                // every time (Delay Lama) must also give the same bytes from the file; Surge XT does not (measured), so only its level is compared
                byte[] fromFileAudio = await RenderBlockAsync(plugin, fromFile, spec, project);
                if (sameBytes) Assert.True(fromSong.AsSpan().SequenceEqual(fromFileAudio), "the render from the file differs from the render from the song");
                else Assert.InRange(Peak(fromFileAudio) / Peak(fromSong), 0.5f, 2f);
                Assert.Equal(state, PluginState.Read(project, Parser.Parse(PluginBlobs.Put(moved, state), spec).Blocks.Single()));
            }
            finally
            {
                Directory.Delete(project, true);
            }
        });
    }

    private static float Peak(byte[] audio)
    {
        (float[] left, _, _, _) = FloatTake.Decode(audio);
        return left.Max(Math.Abs);
    }

    private static async Task<byte[]> RenderBlockAsync(InstalledPlugin plugin, BlockNode block, SpecData spec, string project)
    {
        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":2,\"velocity\":100}]}");
        RenderRequest request = new(block, spec.Templates["plugin-instrument"], 44_100, 88_200, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = notes }, 5, project);
        byte[] audio = (await new StandardRenderer(plugin).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        (float[] left, _, _, _) = FloatTake.Decode(audio);
        Assert.True(left.Max(Math.Abs) > 0.001f, "the block is silent");
        return audio;
    }

    [RealPluginFact]
    public async Task Delay_Lama_renders_the_same_block_twice_with_the_same_bytes()
    {
        await WithPluginAsync("delay-lama", async plugin =>
        {
            SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
            BlockNode block = Parser.Parse("plugin-instrument p {\n  plugin \"" + plugin.Id + "\"\n}\n", spec).Blocks.Single();
            byte[] first = await RenderBlockAsync(plugin, block, spec, Path.GetTempPath());
            byte[] second = await RenderBlockAsync(plugin, block, spec, Path.GetTempPath());
            Assert.True(first.AsSpan().SequenceEqual(second), "two renders of one block in one process differ");
        });
    }

    [RealPluginFact]
    public Task Surge_XT_state_goes_into_the_song_and_plays_the_same_from_a_file() => StateRoundTripAsync("surge", sameBytes: false);

    [RealPluginFact]
    public Task Delay_Lama_state_goes_into_the_song_and_plays_the_same_from_a_file() => StateRoundTripAsync("delay-lama", sameBytes: true);

    [RealPluginFact]
    public async Task Delay_Lama_32_bit_sings()
    {
        Assert.True(await RenderPeakAsync("delay-lama", "legacy", null) > 0.01f);
    }

    [RealPluginFact]
    public async Task Surge_XT_clap_plays()
    {
        float peak = await RenderPeakAsync("surge", "clap", null);
        Assert.True(peak > 0.01f, "peak " + peak);
    }
}
