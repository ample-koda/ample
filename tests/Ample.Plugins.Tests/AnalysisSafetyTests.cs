using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Plugins.Analysis;
using Ample.Storage.Projects;
using Ample.Storage.Quality;
using Ample.Storage.Takes;

namespace Ample.Plugins.Tests;

/// <summary>
/// What an analysis must not do: read more than its limit, go on after it was stopped, trust a kept result or a folder of a project that came from somebody else
/// (security finding 146), hang on a damaged WAV (147), or start a plugin that nobody approved for exactly this project and exactly these files.
/// </summary>
[Trait("Category", "Analysis")]
public sealed class AnalysisSafetyTests : IDisposable
{
    private static readonly AnalysisLimits Wide = new(1L << 30, 3600);
    private readonly string folder = Directory.CreateTempSubdirectory("ample-analysis-safe-").FullName;
    private readonly PluginHost host = new();

    private string Root => Path.Combine(folder, "proj");

    private string Approvals => Path.Combine(folder, "approvals.json");

    private string Kept => Path.Combine(Root, ".ample", "analysis");

    public void Dispose()
    {
        host.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private async Task<(Takebank Bank, string Take)> RigAsync(double seconds = 2)
    {
        PhysicalFileSystem fs = new();
        using (OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), Root, "analysis"))
        {
            _ = p;
        }

        Takebank bank = Takebank.Open(fs, new SystemClock(), Root);
        short[] wave = [.. Synth.Tone(440, seconds).Select(s => (short)(s * 32767))];
        PlanRecord plan = new(Guid.NewGuid(), "u-vox", "vox", "h" + Guid.NewGuid().ToString("N"), [], [], 1, "test", "1", "{}", "{}", "bake", null);
        TakeRecord take = await (await bank.BeginAsync(plan)).CommitAsync([("audio", new MemoryStream(Wav.Encode(wave, Synth.Rate)))]);
        return (bank, take.TakeId);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_analyser_stops_when_asked_and_says_how_far_it_is()
    {
        float[] x = Synth.Join(Synth.Tone(440, 4), Synth.Clicks(120, 4));
        foreach (IAnalyzer a in BuiltInAnalyzers.All)
        {
            List<double> heard = [];
            a.Analyze(new AnalysisInput(x, Synth.Rate) { Progress = heard.Add });
            Assert.True(heard.Count > 1, a.Id + " says nothing about its progress");
            Assert.All(heard, f => Assert.InRange(f, 0, 1));
            Assert.Equal(heard.Order(), heard);

            using CancellationTokenSource stop = new();
            int steps = 0;
            Assert.ThrowsAny<OperationCanceledException>(() => a.Analyze(new AnalysisInput(x, Synth.Rate)
            {
                Cancel = stop.Token,
                Progress = _ =>
                {
                    steps++;
                    stop.Cancel();
                },
            }));
            Assert.True(steps == 1, $"{a.Id} went on to step {steps} after it was stopped");
        }
    }

    [Fact]
    public async Task Audio_over_the_limit_is_refused_and_a_stopped_analysis_keeps_nothing()
    {
        (Takebank bank, string take) = await RigAsync();
        AnalysisService service = new(bank, Root);
        Assert.Equal("AMP5346", Assert.Throws<AmpleException>(() => service.Analyze(take, "tempo", "{}", new AnalysisLimits(1000, 60))).DiagnosticCode);
        Assert.Equal("AMP5346", Assert.Throws<AmpleException>(() => service.Analyze(take, "tempo", "{}", new AnalysisLimits(1L << 30, 1))).DiagnosticCode);
        using CancellationTokenSource stop = new();
        Assert.ThrowsAny<OperationCanceledException>(() => service.Analyze(take, "loudness", "{}", Wide, _ => stop.Cancel(), stop.Token));
        Assert.Empty(service.ForTake(take));
        Assert.False(Directory.Exists(Kept) && Directory.EnumerateFiles(Kept).Any(), "a refused or stopped analysis left a file");
    }

    // review of #3040: the CLI has no limits, so it can keep a result of audio that is too much for the server
    [Fact]
    public async Task A_kept_result_does_not_open_audio_over_the_limit()
    {
        (Takebank bank, string take) = await RigAsync();
        AnalysisService service = new(bank, Root);
        AnalysisRecord kept = service.Analyze(take, "tempo");
        foreach (AnalysisLimits small in new[] { new AnalysisLimits(1000, 3600), new AnalysisLimits(1L << 30, 1) })
        {
            Assert.Equal("AMP5346", Assert.Throws<AmpleException>(() => service.Analyze(take, "tempo", "{}", small)).DiagnosticCode);
        }

        foreach (AnalysisLimits? enough in new[] { null, Wide })
        {
            AnalysisRecord again = service.Analyze(take, "tempo", "{}", enough);
            Assert.True(again.FromCache);
            Assert.Equal(kept, again with { FromCache = false });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stop_at_the_last_moment_keeps_nothing(bool plugin)
    {
        (Takebank bank, string take) = await RigAsync(1);
        AnalysisService service = new(bank, Root);
        using CancellationTokenSource stop = new();
        service.BeforeKeep = stop.Cancel;   // the result is made and fits its schema
        DiscoveredPlugin fake = Fake();
        MachineSettings.Approve(Root, AnalysisPlugins.Request(fake), Approvals);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => _ = plugin
            ? await service.AnalyzeWithPluginAsync(host, fake, take, "tempo", "{}", Wide, TimeSpan.FromSeconds(30), null, stop.Token, Approvals)
            : service.Analyze(take, "tempo", "{}", Wide, null, stop.Token));
        Assert.False(Directory.Exists(Kept) && Directory.EnumerateFiles(Kept).Any(), "a stopped analysis left a file");
        string tmp = Path.Combine(Root, ".ample", "tmp");
        Assert.True(!Directory.Exists(tmp) || Directory.GetFileSystemEntries(tmp).Length == 0, "the copy of the audio stayed behind");
    }

    [Fact]
    public async Task A_stop_does_not_link_a_kept_result_to_a_take()
    {
        (Takebank bank, string take) = await RigAsync(1);
        AnalysisService service = new(bank, Root);
        service.Analyze(take, "tempo");
        File.Delete(Path.Combine(Kept, "index.json"));
        using CancellationTokenSource stop = new();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => service.Analyze(take, "tempo", "{}", null, null, stop.Token));
        Assert.False(File.Exists(Path.Combine(Kept, "index.json")));
    }

    [Fact]
    public async Task A_kept_result_of_a_plugin_does_not_open_audio_over_the_limit_and_a_wrong_one_is_never_kept()
    {
        (Takebank bank, string take) = await RigAsync();
        AnalysisService service = new(bank, Root);
        DiscoveredPlugin fake = Fake();
        MachineSettings.Approve(Root, AnalysisPlugins.Request(fake), Approvals);
        Task<AnalysisRecord> RunAsync(string kind, AnalysisLimits limits) =>
            service.AnalyzeWithPluginAsync(host, fake, take, kind, "{}", limits, TimeSpan.FromSeconds(30), null, CancellationToken.None, Approvals);
        Assert.Equal("AMP5343", (await Assert.ThrowsAsync<AmpleException>(() => RunAsync("key", Wide))).DiagnosticCode);   // "mode": "weird"
        Assert.False(Directory.Exists(Kept) && Directory.EnumerateFiles(Kept).Any(), "a result that does not fit was kept");
        Assert.False((await RunAsync("tempo", Wide)).FromCache);
        Assert.True((await RunAsync("tempo", Wide)).FromCache);
        Assert.Equal("AMP5346", (await Assert.ThrowsAsync<AmpleException>(() => RunAsync("tempo", new AnalysisLimits(1000, 3600)))).DiagnosticCode);
        Assert.Equal("AMP5346", (await Assert.ThrowsAsync<AmpleException>(() => RunAsync("tempo", new AnalysisLimits(1L << 30, 1)))).DiagnosticCode);
    }

    // the list may believe a size and a time, a start never does
    [Fact]
    public async Task A_list_reads_the_files_of_a_plugin_once_and_a_start_reads_them_every_time()
    {
        (Takebank bank, string take) = await RigAsync(1);
        DiscoveredPlugin fake = Fake();
        MachineRequest shown = AnalysisPlugins.Listed(fake);
        for (int i = 0; i < 5; i++) Assert.Equal(shown.Hash, AnalysisPlugins.Listed(fake).Hash);
        Assert.Equal(1, AnalysisPlugins.TimesRead(fake.Folder));
        Assert.Equal(shown.Hash, AnalysisPlugins.Request(fake).Hash);
        Assert.Equal(2, AnalysisPlugins.TimesRead(fake.Folder));

        // another program of the same length and with the same times: the list cannot see it, the start does
        MachineSettings.Approve(Root, shown, Approvals);
        string program = Path.Combine(fake.Folder, "plugin.mjs");
        DateTime written = File.GetLastWriteTimeUtc(program);
        byte[] bytes = await File.ReadAllBytesAsync(program);
        bytes[3] ^= 1;   // in the comment of its first line
        await File.WriteAllBytesAsync(program, bytes);
        File.SetLastWriteTimeUtc(program, written);
        Assert.Equal("AMP5348", Assert.Throws<AmpleException>(() => AnalysisPlugins.RequireApproved(Root, fake, Approvals)).DiagnosticCode);
        Assert.NotEqual(shown.Hash, AnalysisPlugins.Listed(fake).Hash);   // the whole read of the start corrected the list

        // a normal change is seen by the list at once
        string before = AnalysisPlugins.Listed(fake).Hash;
        await File.AppendAllTextAsync(program, "// changed\n");
        Assert.NotEqual(before, AnalysisPlugins.Listed(fake).Hash);
        string link = Path.Combine(fake.Folder, "link");
        Directory.CreateDirectory(Path.Combine(folder, "far"));
        if (OperatingSystem.IsWindows()) Assert.True(Junction.TryCreate(link, Path.Combine(folder, "far")));
        else Directory.CreateSymbolicLink(link, Path.Combine(folder, "far"));
        Assert.Equal("AMP5344", Assert.Throws<AmpleException>(() => AnalysisPlugins.Listed(fake)).DiagnosticCode);
        Directory.Delete(link);
    }

    [Theory]
    [InlineData("{\"bpm\":999,\"confidence\":2}")]
    [InlineData("not json")]
    [InlineData("")]
    public async Task A_kept_result_that_was_changed_is_worked_out_again(string changed)
    {
        (Takebank bank, string take) = await RigAsync();
        AnalysisService service = new(bank, Root);
        AnalysisRecord first = service.Analyze(take, "tempo");
        string file = Path.Combine(Kept, first.Key + ".json");
        Assert.True(File.Exists(file));
        await File.WriteAllTextAsync(file, changed);
        Assert.Empty(service.ForTake(take));
        AnalysisRecord again = service.Analyze(take, "tempo");
        Assert.False(again.FromCache);
        Assert.Equal(first.Json, again.Json);
    }

    [Fact]
    public async Task A_name_in_the_index_that_leads_out_of_the_folder_is_not_read()
    {
        (Takebank bank, string take) = await RigAsync();
        AnalysisService service = new(bank, Root);
        AnalysisRecord good = service.Analyze(take, "tempo");
        string index = Path.Combine(Kept, "index.json");
        string text = await File.ReadAllTextAsync(index);
        Assert.Contains(good.Key, text, StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(folder, "secret.json"), good.Json);   // fits the schema: only the name can stop it
        foreach (string key in new[] { "../../../secret", Path.Combine(folder, "secret").Replace('\\', '/') })
        {
            await File.WriteAllTextAsync(index, text.Replace(good.Key, key, StringComparison.Ordinal));
            Assert.Empty(service.ForTake(take));
        }
    }

    [Fact]
    public async Task An_analysis_folder_that_is_a_link_out_of_the_project_is_not_used()
    {
        (Takebank bank, string take) = await RigAsync();
        string outside = Path.Combine(folder, "elsewhere");
        Directory.CreateDirectory(outside);
        if (OperatingSystem.IsWindows()) Assert.True(Junction.TryCreate(Kept, outside));
        else Directory.CreateSymbolicLink(Kept, outside);
        AmpleException refused = Assert.Throws<AmpleException>(() => new AnalysisService(bank, Root).Analyze(take, "tempo"));
        Assert.Equal("AMP5203", refused.DiagnosticCode);
        Assert.DoesNotContain(folder, refused.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        Directory.Delete(Kept);
    }

    [Theory]
    [InlineData(-8)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public async Task A_wav_with_an_impossible_chunk_length_ends_at_once(int size)
    {
        byte[] wav = Wav.Encode(new short[100], 44100);
        byte[] bad = [.. wav.AsSpan(0, 12), (byte)'j', (byte)'u', (byte)'n', (byte)'k', 0, 0, 0, 0, .. wav.AsSpan(12)];
        BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(16), size);
        Task read = Task.Factory.StartNew(() => AudioAnalysis.ReadChannels(bad), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.Same(read, await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(20))));
        await Assert.ThrowsAsync<InvalidDataException>(async () => await read);
    }

    [Theory]
    [InlineData(181.5)]
    [InlineData(180)]
    [InlineData(70)]
    [InlineData(69.6)]
    public void A_tempo_at_the_edge_of_the_range_fits_the_schema(double bpm)
    {
        string json = BuiltInAnalyzers.Find("tempo")!.Analyze(new AnalysisInput(Synth.Clicks(bpm, 12), Synth.Rate));
        Assert.Empty(AnalysisSchema.Validate("tempo", json));
    }

    [Fact]
    public void The_spectrum_has_a_curve_with_its_peak_at_the_tone()
    {
        string json = BuiltInAnalyzers.Find("spectrum")!.Analyze(new AnalysisInput(Synth.Sine(1000, 2, 0.5), Synth.Rate));
        Assert.Empty(AnalysisSchema.Validate("spectrum", json));
        JsonElement[] curve = [.. JsonDocument.Parse(json).RootElement.GetProperty("curve").EnumerateArray()];
        double[] hz = [.. curve.Select(c => c.GetProperty("hz").GetDouble())];
        Assert.Equal(hz.Order(), hz);
        JsonElement top = curve.MaxBy(c => c.GetProperty("db").GetDouble());
        Assert.InRange(top.GetProperty("hz").GetDouble(), 900, 1120);
        Assert.Equal(0, top.GetProperty("db").GetDouble(), 1);
        Assert.True(curve.Where(c => c.GetProperty("hz").GetDouble() > 4000).All(c => c.GetProperty("db").GetDouble() < -30));
    }

    [Fact]
    public async Task A_plugin_starts_only_for_the_project_and_the_files_that_were_approved()
    {
        (Takebank bank, string take) = await RigAsync(1);
        string ample = Path.Combine(folder, "ample");
        _ = Fake();
        DiscoveredPlugin Plugin() => AnalysisPlugins.Installed(ample).Single(p => p.Manifest.Id == "analysis-fake");
        AnalysisService service = new(bank, Root);
        async Task<string> CodeAsync(DiscoveredPlugin plugin, string kind = "tempo", string options = "{}")
        {
            try
            {
                await service.AnalyzeWithPluginAsync(host, plugin, take, kind, options, Wide, TimeSpan.FromSeconds(30), null, CancellationToken.None, Approvals);
                return "ok";
            }
            catch (AmpleException ex)
            {
                Assert.DoesNotContain(folder, ex.Message, StringComparison.Ordinal);
                return ex.DiagnosticCode;
            }
        }

        Assert.Equal("AMP5348", await CodeAsync(Plugin()));
        MachineRequest shown = AnalysisPlugins.Request(Plugin());
        MachineSettings.Approve(Path.Combine(folder, "another"), shown, Approvals);
        Assert.Equal("AMP5348", await CodeAsync(Plugin()));   // approved, but for another project
        MachineSettings.Approve(Root, shown with { Plugin = "analysis-fake" }, Approvals);
        Assert.Equal("AMP5348", await CodeAsync(Plugin()));   // the settings a project asked for are not a permission to run

        MachineSettings.Approve(Root, shown, Approvals);
        Assert.Equal("ok", await CodeAsync(Plugin()));
        Assert.Equal("AMP5344", await CodeAsync(Plugin(), "pitch"));
        Assert.Equal("AMP5343", await CodeAsync(Plugin(), "key"));   // its answer does not fit
        string tmp = Path.Combine(Root, ".ample", "tmp");
        Assert.True(!Directory.Exists(tmp) || Directory.GetFileSystemEntries(tmp).Length == 0, "the copy of the audio stayed behind");

        await File.AppendAllTextAsync(Path.Combine(ample, "plugins", "analysis-fake", "plugin.mjs"), "// changed\n");
        Assert.Equal("AMP5348", await CodeAsync(Plugin(), "tempo", "{\"tempo\":100}"));   // another program than the approved one
        MachineSettings.Approve(Root, AnalysisPlugins.Request(Plugin()), Approvals);
        Assert.Equal("ok", await CodeAsync(Plugin(), "tempo", "{\"tempo\":100}"));

        string file = Path.Combine(ample, "plugins", "analysis-fake", "plugin.json");
        JsonNode manifest = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        manifest["needs"]!["network"] = true;
        await File.WriteAllTextAsync(file, manifest.ToJsonString());
        MachineSettings.Approve(Root, AnalysisPlugins.Request(Plugin()), Approvals);
        Assert.Equal("AMP5340", await CodeAsync(Plugin()));   // no approval opens the network
    }

    private DiscoveredPlugin Fake()
    {
        string ample = Path.Combine(folder, "ample");
        foreach (string part in new[] { "sdk", "analysis-fake" }) Copy(Path.Combine(Paths.AmpleRoot, "plugins", part), Path.Combine(ample, "plugins", part));
        return AnalysisPlugins.Installed(ample).Single(p => p.Manifest.Id == "analysis-fake");
    }

    private static void Copy(string from, string to)
    {
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
