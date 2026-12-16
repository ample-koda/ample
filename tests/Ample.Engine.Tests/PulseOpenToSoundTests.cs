using System.Diagnostics;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// "Open the song and press play": the time of every step up to the first bar of sound, doing only what Pulse needs (the notes and curves, not a Build). Runs only with
/// AMPLE_OTS_SONG (the song) and AMPLE_OTS_BANK (a folder of its own for the take bank; empty: the song was never built). AMPLE_OTS_DISK: the checkpoint store, optional.
/// AMPLE_OTS_REF: the bank root of a full Build of the same song, to check the notes and the sound against (read after the timed part).
/// </summary>
public sealed class PulseOpenToSoundTests(ITestOutputHelper output)
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    [Fact]
    public async Task Open_to_first_sound()
    {
        if (Env("AMPLE_OTS_SONG") is not { } song) return;
        string projectRoot = Path.GetDirectoryName(Path.GetFullPath(song))!;
        string bankRoot = Path.GetFullPath(Env("AMPLE_OTS_BANK")!);
        Stopwatch total = Stopwatch.StartNew(), step = Stopwatch.StartNew();
        void Step(string name)
        {
            output.WriteLine($"STEP {name}: {step.Elapsed.TotalSeconds:0.00} s (since open {total.Elapsed.TotalSeconds:0.00} s)");
            step.Restart();
        }

        PhysicalFileSystem fs = new();
        SystemClock clock = new();
        Guid id;
        if (File.Exists(Path.Combine(bankRoot, ".ample", "project.json")))
        {
            using OpenProject existing = await ProjectStore.OpenAsync(fs, clock, bankRoot, readOnly: false);
            id = existing.Manifest.Id;
        }
        else
        {
            using OpenProject created = await ProjectStore.CreateAsync(fs, clock, new GuidV7Generator(), bankRoot, "ots");
            id = created.Manifest.Id;
        }

        Takebank bank = Takebank.Open(fs, clock, bankRoot);
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(projectRoot, clock);
        AmpleDocument doc = modules.ParseExpanded(await File.ReadAllTextAsync(song), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Step("read the song");

        string[] wanted = [.. doc.Blocks.SelectMany(b => b.Froms).Where(f => f.Input == "notes" && !f.Disabled).Select(f => f.Block)
            .Concat(doc.Blocks.Where(b => b.Type == "curve").Select(b => b.Name))
            .Distinct(StringComparer.Ordinal).Where(n => doc.Blocks.Any(x => x.Name == n && !x.Skipped))];
        BuildEngine engine = new(bank, EngineRig.Spec, id, projectRoot);
        BuildReport made = await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = wanted });
        Assert.DoesNotContain(made.Blocks, b => b.Status is "failed" or "skipped" or "cancelled");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal), controls = new(StringComparer.Ordinal);
        foreach (BlockResult b in made.Blocks.Where(b => b.TakeId is not null))
        {
            TakeRecord take = bank.GetTake(b.TakeId!);
            if (take.Data.FirstOrDefault(d => d.Role == "notes") is { } n) notes[b.Block] = ReadAll(bank, n.DataId);
            if (doc.Blocks.Any(x => x.Name == b.Block && x.Type == "curve"))
                foreach (TakeDataRef level in take.Data.Where(d => d.Role == "level")) controls["~" + b.Block + ".level"] = ReadAll(bank, level.DataId);
        }

        int bars = engine.SongBars(doc), bar = BuildEngine.Clock(doc).SamplesPerBar;
        Step($"notes and curves ({made.Blocks.Count} blocks, {made.Misses} made, {made.Hits} from the cache)");

        CheckpointDisk? disk = Env("AMPLE_OTS_DISK") is { } kept ? new CheckpointDisk(kept, 8L << 30) : null;
        Planner first = new(EngineRig.Spec, doc, notes, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = projectRoot, Disk = disk };
        foreach ((string key, byte[] value) in first.FollowControls()) controls[key] = value;
        Step($"follow controls ({first.FollowRuns} measured)");

        Planner planner = new(EngineRig.Spec, doc, notes, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(2L << 30, bar, maxSegmentBars: 1), new StateLedger())
        {
            ProjectRoot = projectRoot,
            Controls = controls,
            Disk = disk,
        };
        string master = doc.Blocks.Single(b => b.Type == "master").Name;
        _ = planner.SegKey(master, 0, bar);
        Step("key of bar 1");
        SegmentResult heard = planner.Range(new SegmentRequest(master, 0, bar), CancellationToken.None);
        Step("audio of bar 1");
        disk?.Flush();
        output.WriteLine($"TOTAL open to the first bar: {total.Elapsed.TotalSeconds:0.00} s; bar = {bar / 44100.0:0.00} s of sound");

        if (Env("AMPLE_OTS_REF") is not { } reference) return;
        using Ample.Engine.Modules.ModuleService again = Ample.Engine.Modules.ModuleService.WithUserLibrary(projectRoot, clock);
        // test-pattern-ok: only on a measuring run that names AMPLE_OTS_REF; the rest of the run then reads that listen cache on purpose
        Environment.SetEnvironmentVariable("AMPLE_PULSE_LISTEN_CACHE", reference);
        PulseSeekListenTests.Scenario full = await PulseSeekListenTests.BuildSongAsync(song, output);
        int other = notes.Count(n => !full.Notes.TryGetValue(n.Key, out byte[]? b) || !b.AsSpan().SequenceEqual(n.Value));
        output.WriteLine($"CHECK notes: {notes.Count} sources, {other} differ from the full Build's; bars {bars} against {full.Bars}; samples that differ in bar 1: "
            + P.Differ(heard.Frames, full.Wanted, 0, bar));
        Assert.Equal(0, other);
        Assert.Equal(0, P.Differ(heard.Frames, full.Wanted, 0, bar));
    }

    private static byte[] ReadAll(Takebank bank, string dataId)
    {
        using Stream stream = bank.OpenData(dataId);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
