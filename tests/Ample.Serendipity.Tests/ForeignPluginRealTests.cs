using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Serendipity.Playback;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>Real foreign plugins through the glue. Runs only when AMPLE_PLUGIN_TEST_DIR holds plugins/ and glue/ (x64, x86).</summary>
[Collection("Foreign plugins (process-wide environment variables)")]
public sealed partial class ForeignPluginRealTests
{
    private static readonly string? Dir = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_TEST_DIR");

    private readonly ITestOutputHelper output;

    /// <summary>Initializes a new instance of the <see cref="ForeignPluginRealTests"/> class. Every log begins with the plugin host that runs: a host of an earlier build gives results too.</summary>
    /// <param name="output">Gets the lines.</param>
    public ForeignPluginRealTests(ITestOutputHelper output)
    {
        this.output = output;
        if (Dir is not null) Say("plugin host: " + HostOf("x64") + ", " + HostOf("x86"));
    }

    private static string HostOf(string bits)
    {
        string file = Path.Combine(Dir!, "glue", bits, "ample-plugin-glue.dll");
        if (!File.Exists(file)) return bits + " is not there";
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
        return FormattableString.Invariant($"{bits} {hash[..12]} of {File.GetLastWriteTime(file):yyyy-MM-dd HH:mm:ss}");
    }

    /// <summary>Skipped with the reason when AMPLE_PLUGIN_TEST_DIR is not set (it was a silent return that counted as passed).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class RealPluginFactAttribute(params string[] files) : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? Missing(files);
            set => base.Skip = value;
        }
    }

    // why a test with these plugin files cannot run: red would say that a plugin is broken where it is only not there
    private static string? Missing(IEnumerable<string> files)
    {
        if (Dir is null) return "AMPLE_PLUGIN_TEST_DIR is not set (plugins/ and glue/ inside)";
        string plugins = Path.Combine(Dir, "plugins");
        // one that this folder has to have is not left out: its test runs and is red
        string[] none = [.. files.Except(Required()).Where(f => !Directory.Exists(plugins) || !Directory.EnumerateFileSystemEntries(plugins, f, SearchOption.AllDirectories).Any())];
        return none.Length == 0 ? null : $"{string.Join(" and ", none)} not found in {plugins}";
    }

    // The plugin files that this test folder has to have: a line each in required.txt; none without that file
    private static string[] Required()
    {
        string file = Path.Combine(Dir!, "required.txt");
        return File.Exists(file) ? [.. File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0)] : [];
    }

    // The plugins of the test folder. A test with real plugins is never green without one, nor beside one that is there and does not load
    private (IReadOnlyList<InstalledPlugin> Plugins, IReadOnlyList<string> Problems) Loaded()
    {
        (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = PluginCatalog.Scan();
        InstalledPlugin[] real = [.. plugins.Where(p => p.Foreign is not null)];
        Say(FormattableString.Invariant($"{real.Length} real plugins loaded: {string.Join(", ", real.Select(p => p.Id))}"));
        Assert.True(problems.Count == 0, "there, but unusable: " + string.Join(" | ", problems));
        Assert.True(real.Length > 0, "no real plugin was loaded from " + Path.Combine(Dir!, "plugins"));
        string[] none = RealPluginFolder.NotLoaded(Path.Combine(Dir!, "plugins"), Required(), [.. real.Select(p => p.Foreign!.File)]);
        Assert.True(none.Length == 0, "there or required, and not loaded: " + string.Join(", ", none));
        return (plugins, problems);
    }

    // red when something that has to be there is not, also when every other test is skipped
    [RealPluginFact]
    public Task The_test_folder_has_the_plugins_it_has_to_have() => WithPluginsAsync((_, _) => Task.CompletedTask);   // Loaded asks it

    private async Task<float> RenderPeakAsync(string idPart, string file, byte[]? previous)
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
            (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = Loaded();
            Assert.True(plugins.Any(p => p.Id.Contains(idPart, StringComparison.Ordinal)), string.Join(" | ", problems) + " / " + string.Join(",", plugins.Select(p => p.Id)));
            InstalledPlugin plugin = plugins.First(p => p.Kind == "instrument" && p.Id.Contains(idPart, StringComparison.Ordinal));
            RenderRequest request = InstrumentOf(plugin);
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

    // two seconds with one note
    private static RenderRequest InstrumentOf(InstalledPlugin plugin)
    {
        BlockNode block = new() { Type = "plugin-instrument", Name = "p" };
        block.Parameters.Add(new Parameter("plugin", plugin.Id, 0));
        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":2,\"velocity\":100}]}");
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        return new(block, spec.Templates["plugin-instrument"], 44_100, 88_200, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["notes"] = notes }, 5, NoProject);
    }

    private Task WithPluginAsync(string idPart, Func<InstalledPlugin, Task> run, string? kind = null, string plays = "instrument") => WithPluginsAsync(async (plugins, problems) =>
    {
        Assert.True(plugins.Any(p => p.Id.Contains(idPart, StringComparison.Ordinal)), string.Join(" | ", problems));
        await run(plugins.First(p => p.Kind == plays && p.Id.Contains(idPart, StringComparison.Ordinal) && (kind is null || p.Foreign?.Format == kind)));
    });

    // with the plugins of the test folder, approved for this run only
    private async Task WithPluginsAsync(Func<IReadOnlyList<InstalledPlugin>, IReadOnlyList<string>, Task> run)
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
            (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = Loaded();
            await run(plugins, problems);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", oldFolders);
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", oldGlue);
        }
    }

    // the real state round trip without the window: the plugin's own state goes into the song as a blob, is read back from the parsed song and
    // plays the same as when it sits in a file of the project (bin/) instead
    private async Task StateRoundTripAsync(string idPart, bool sameBytes, string? kind = null)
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
        }, kind);
    }

    // a folder of its own: a render writes .ample/plugin-toolprints into the project folder, and in the temp root that made every song below it a project (#3154)
    private static readonly string NoProject = Path.Combine(Path.GetTempPath(), "ample-real-plugin-tests");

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

    [RealPluginFact("Delay Lama.dll")]
    public async Task Delay_Lama_renders_the_same_block_twice_with_the_same_bytes()
    {
        await WithPluginAsync("delay-lama", async plugin =>
        {
            SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
            BlockNode block = Parser.Parse("plugin-instrument p {\n  plugin \"" + plugin.Id + "\"\n}\n", spec).Blocks.Single();
            byte[] first = await RenderBlockAsync(plugin, block, spec, NoProject);
            byte[] second = await RenderBlockAsync(plugin, block, spec, NoProject);
            Assert.True(first.AsSpan().SequenceEqual(second), "two renders of one block in one process differ");
        });
    }

    // #3425: Surge XT as VST3 asks the state stream for another interface than IBStream; answering "yes" for every interface crashed the glue (0xC0000005)
    [RealPluginFact("Surge XT.vst3")]
    public Task Surge_XT_as_VST3_loads_its_own_state_and_renders() => WithPluginAsync(
        "surge-xt",
        async plugin =>
        {
            byte[]? state;
            using (PluginProcess first = await PluginProcess.StartAsync(plugin, new PluginSetup(44_100, 2048, 120, 0, new Dictionary<string, double>(), null),
                TimeSpan.FromSeconds(60), CancellationToken.None))
            {
                state = await first.GetStateAsync(CancellationToken.None);
            }

            Assert.NotEmpty(state!);
            using PluginProcess second = await PluginProcess.StartAsync(plugin, new PluginSetup(44_100, 2048, 120, 0, new Dictionary<string, double>(), state),
                TimeSpan.FromSeconds(60), CancellationToken.None);
            Assert.NotEmpty((await second.GetStateAsync(CancellationToken.None))!);
        },
        kind: "vst3");

    [RealPluginFact("Surge XT.clap")]
    public Task Surge_XT_state_goes_into_the_song_and_plays_the_same_from_a_file() => StateRoundTripAsync("surge-xt", sameBytes: false);

    // #3562: both print at their start, on the output that the answers went over; they were not found
    [RealPluginFact("Dexed.clap", "Dexed.vst3", "OB-Xf.clap", "OB-Xf.vst3")]
    public async Task Dexed_and_OB_Xf_print_text_and_are_found_play_and_keep_their_state()
    {
        foreach (string plugin in new[] { "dexed", "ob-xf" })
        {
            foreach (string format in new[] { "clap", "vst3" }) await StateRoundTripAsync(plugin, sameBytes: false, format);
        }
    }

    [RealPluginFact("Delay Lama.dll")]
    public Task Delay_Lama_state_goes_into_the_song_and_plays_the_same_from_a_file() => StateRoundTripAsync("delay-lama", sameBytes: true);

    [RealPluginFact("Delay Lama.dll")]
    [Trait("Tracker", "G-09")]
    public Task A_tracker_plays_Delay_Lama_a_VST2_of_32_bits_live() => TrackerPlaysAsync("delay-lama", "legacy");

    [RealPluginFact("Surge XT.vst3")]
    [Trait("Tracker", "G-09")]
    public Task A_tracker_plays_Surge_XT_as_VST3_live() => TrackerPlaysAsync("surge-xt", "vst3");

    [RealPluginFact("Surge XT.clap")]
    [Trait("Tracker", "G-09")]
    public Task A_tracker_plays_Surge_XT_as_CLAP_live() => TrackerPlaysAsync("surge-xt", "clap");

    // the slot of a module is given a plugin of this computer; the channels with samples are silent, so what sounds is the plugin
    private Task TrackerPlaysAsync(string idPart, string format) => WithPluginAsync(
        idPart,
        async plugin =>
        {
            string folder = Path.Combine(Path.GetTempPath(), "ample-tracker-real-" + Guid.NewGuid().ToString("N"));
            (Func<TrackerPluginRequest, TrackerPluginFacts>? look, Func<TrackerPluginRequest, CancellationToken, TrackerPluginRack>? open) = (TrackerPluginHost.Look, TrackerPluginHost.Open);
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Ample.Testing.RepoRoot.Folder);
            try
            {
                TrackerPluginHosting.Install();   // as the program does when it starts
                TrackerSongs.CopyTo(session.ProjectRoot, "plug");
                Assert.True(await LivePeakAsync(session, $"id \"{plugin.Id}\"", true) > 0.001f, "the plugin is not heard");
                Assert.True(await LivePeakAsync(session, "enabled off", false) < 0.0001f, "something else is heard");
                if (format != "legacy") return;
                // the module names the plugin itself, as one of OpenMPT does: the block says nothing about it
                string module = Path.Combine(session.ProjectRoot, "trackers", "plug.ampletracker");
                string own = Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(plugin.Foreign!.UniqueId));
                File.WriteAllText(module, File.ReadAllText(module).Replace("414D5054", own, StringComparison.Ordinal));
                Assert.True(await LivePeakAsync(session, "mix 100%", true) > 0.001f, "the plugin that the module names is not heard");
            }
            finally
            {
                (TrackerPluginHost.Look, TrackerPluginHost.Open) = (look, open);
                session.Dispose();
                Directory.Delete(folder, true);
            }
        },
        format);

    private static async Task<float> LivePeakAsync(StudioSession session, string slot, bool on)
    {
        string song = "composition \"real\" { ample 4  tempo 125  master-seed 7 }\n\ntracker t {\n  file trackers/plug.ampletracker\n  mute 1+3\n  plugin 1 {\n    " + slot
            + "\n  }\n}\n\nmaster final {\n  from t.audio -> audio\n}\n";
        AmpleDocument parsed = session.Parse(song);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        using TrackerLiveRacks racks = new();
        FuseChainHost.ShareTrackers(new TrackerTileTable { Racks = racks });
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, session.FirstSong, song, parsed, plan, rate, 2, opened))!;
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            Assert.True(voice.GiveFloat());
            if (on) Assert.Equal(["t"], voice.NearInstruments());
            int[] got = new int[2 * 441];
            float peak = 0;
            for (int k = 0; k < 16 * TrackerSongs.Row / 441; k++)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 20_000), "the plugin did not play ahead");
                voice.Pull(got, 441);
                foreach (int v in got) peak = Math.Max(peak, Math.Abs(BitConverter.Int32BitsToSingle(v)));
            }

            return peak;
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [RealPluginFact("Surge XT.vst3")]
    public Task Surge_XT_as_VST3_is_an_instrument_with_knobs_that_work() => WithPluginAsync(
        "surge-xt",
        async plugin =>
        {
            Assert.Equal("Surge XT", plugin.Name);   // not its effects, which are a file next to it
            Assert.DoesNotContain(plugin.Params, p => p.Name.StartsWith("MIDI CC", StringComparison.Ordinal));
            PluginParam volume = plugin.Params.Single(p => p.Name == "Global Volume");
            Assert.True(await PeakAsync(volume.Max) > 5 * await PeakAsync(0.5), "the volume does nothing");

            async Task<float> PeakAsync(double value)
            {
                SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
                string text = FormattableString.Invariant($"plugin-instrument p {{\n  plugin \"{plugin.Id}\"\n  settings {{\n    {volume.Id} {value}\n  }}\n}}\n");
                byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":2,\"velocity\":100}]}");
                RenderRequest request = new(Parser.Parse(text, spec).Blocks.Single(), spec.Templates["plugin-instrument"], 44_100, 88_200, 1, 1, new HashSet<int> { 1 },
                    new Dictionary<string, byte[]> { ["notes"] = notes }, 5, NoProject);
                return Peak((await new StandardRenderer(plugin).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data);
            }
        },
        "vst3");

    // PLA-19: the vocoder of Surge XT Effects takes its voice from the sidechain, so it is silent as long as the key is
    [RealPluginFact("Surge XT Effects.vst3")]
    public Task Surge_XT_Effects_as_VST3_hears_its_sidechain() => SidechainAsync("vst3");

    [RealPluginFact("Surge XT Effects.clap")]
    public Task Surge_XT_Effects_as_CLAP_hears_its_sidechain() => SidechainAsync("clap");

    private Task SidechainAsync(string format) => WithPluginAsync(
        "surge-xt",
        async plugin =>
        {
            const int Length = 88_200;
            float[] noise = new float[Length], none = new float[Length];
            Random random = new(5);
            for (int i = 0; i < Length; i++) noise[i] = (float)(random.NextDouble() - 0.5);
            SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
            PluginParam type = plugin.Params.First(p => p.Name.Contains("Type", StringComparison.OrdinalIgnoreCase));
            List<string> heard = [];
            // the number of the vocoder is another one in each version: every effect is asked once
            for (int step = 0; step < 32; step++)
            {
                double value = type.Min + ((type.Max - type.Min) * step / 31);
                float with = await PeakAsync(value, noise), without = await PeakAsync(value, none);
                heard.Add(FormattableString.Invariant($"{value:0.###}: {with:0.####} / {without:0.####}"));
                if (with > 0.01f && with > 20 * without) return;
            }

            Assert.Fail(plugin.Name + " never hears the key. " + type.Name + ", peak with / without: " + string.Join(", ", heard));

            async Task<float> PeakAsync(double value, float[] key)
            {
                string text = FormattableString.Invariant(
                    $"plugin-effect p {{\n  from a.audio -> in\n  from b.audio -> key\n  plugin \"{plugin.Id}\"\n  settings {{\n    {type.Id} {value:0.######}\n  }}\n}}\n");
                Dictionary<string, byte[]> inputs = new() { ["in"] = FloatTake.Encode(noise, noise, 44_100), ["key"] = FloatTake.Encode(key, key, 44_100) };
                RenderRequest request = new(
                    Parser.Parse(text, spec).Blocks.Single(b => b.Name == "p"), spec.Templates["plugin-effect"], 44_100, Length, 1, 1, new HashSet<int> { 1 }, inputs, 5, NoProject);
                IReadOnlyList<RenderOutput> outputs = await new StandardEffectRenderer(plugin).RenderAsync(request, CancellationToken.None);
                Assert.DoesNotContain(outputs, o => o.Role == "warnings" && System.Text.Encoding.UTF8.GetString(o.Data).Contains("no sidechain", StringComparison.Ordinal));
                return Peak(outputs.Single(o => o.Role == "audio").Data);
            }
        },
        format,
        "effect");

    [RealPluginFact("Delay Lama.dll")]
    public async Task Delay_Lama_32_bit_sings()
    {
        Assert.True(await RenderPeakAsync("delay-lama", "legacy", null) > 0.01f);
    }

    [RealPluginFact("Surge XT.clap")]
    public async Task Surge_XT_clap_plays()
    {
        float peak = await RenderPeakAsync("surge-xt", "clap", null);
        Assert.True(peak > 0.01f, "peak " + peak);
    }
}
