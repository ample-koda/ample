#pragma warning disable CA1859
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>The build of a song from disk for the Pulse measurements: the song, the notes of its sources, Build's take and the controls the effects read.</summary>
public sealed partial class PulseSeekListenTests
{
    // six places at fixed fractions of the song, a whole window of 5 s always inside it
    private static double[] Places(double seconds) =>
        [.. new[] { 0, 0.1, 0.75, 0.325, 0.9, 0.05 }.Select(f => Math.Max(0, Math.Round(Math.Min(f * seconds, seconds - 5.1), 1)))];

    /// <summary>What one run plays: the parsed song, its notes sources by block, the planner's song bars, the block to play, Build's take of it, the six places.</summary>
    internal sealed record Scenario(AmpleDocument Doc, Dictionary<string, byte[]> Notes, int Bars, string Master, short[][] Wanted, double[] Jumps, string Prefix)
    {
        /// <summary>Gets the folder of the song (what its files are read from).</summary>
        public string ProjectRoot { get; init; } = string.Empty;

        /// <summary>Gets the controls the effects read (follow and curve takes by <c>~block.output</c>).</summary>
        public Dictionary<string, byte[]>? Controls { get; init; }

        /// <summary>Gets a reader of Build's take of any block: frames <c>[from, from + count)</c> in two channels, or null when the block has no take (Adaptive Live measurements).</summary>
        public Func<string, long, long, short[][]?>? ReadBlock { get; init; }

        /// <summary>Gets the take bank of the song (the takes of every block, to compare a block with Build).</summary>
        public Takebank? Bank { get; init; }

        /// <summary>Gets the build report of the song.</summary>
        public BuildReport? Report { get; init; }
    }

    /// <summary>
    /// The CLI's build (src/Ample.Cli/BuildCommands.cs, Run) without the CLI: the song's folder is the project root (ReadFile and includes read from it, the
    /// packs come from AMPLE_HOME), the song is parsed with <c>ModuleService.ParseExpanded</c> (which sets ApplyNoteFlow and NoteLimit = DefaultBuildLimit, the options
    /// that the test rig's <c>Parser.Parse(text, spec)</c> lacks), the build intent is "bake", and the take bank lives in a project of its own outside the repository
    /// (AMPLE_PULSE_LISTEN_CACHE keeps it between runs, so a second run is a cache hit). It does not write ample.lock and starts no plugin host.
    /// </summary>
    internal static async Task<Scenario> BuildSongAsync(string songPath, ITestOutputHelper output, Action<Takebank, BuildReport>? tap = null)
    {
        string projectRoot = Path.GetDirectoryName(Path.GetFullPath(songPath))!;
        string bankRoot = Environment.GetEnvironmentVariable("AMPLE_PULSE_LISTEN_CACHE") is { Length: > 0 } cache
            ? Path.Combine(Path.GetFullPath(cache), "bank")
            : Path.Combine(Directory.CreateTempSubdirectory("pulse-listen-bank-").FullName, "bank");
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
            using OpenProject created = await ProjectStore.CreateAsync(fs, clock, new GuidV7Generator(), bankRoot, "listen");
            id = created.Manifest.Id;
        }

        Takebank bank = Takebank.Open(fs, clock, bankRoot);
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(projectRoot, clock);
        AmpleDocument doc = modules.ParseExpanded(await File.ReadAllTextAsync(songPath), EngineRig.Spec);
        Diagnostic[] errors = [.. doc.Diagnostics.Where(d => d.Severity == Severity.Error)];
        foreach (Diagnostic d in errors.Take(20)) output.WriteLine($"parse error {d.Code} line {d.Line}: {d.Message}");
        Assert.Empty(errors);

        Stopwatch watch = Stopwatch.StartNew();
        BuildEngine engine = new(bank, EngineRig.Spec, id, projectRoot);
        // fewer blocks at once than the CLI: the build of this song reached 6.7 GB resident with the default and was killed by the container's memory limit
        int parallel = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_PULSE_LISTEN_PARALLEL"), out int given) ? given : 2;
        BuildReport report = await engine.BuildAsync(doc, new BuildOptions("bake", Parallelism: parallel));
        BlockResult[] bad = [.. report.Blocks.Where(b => b.Status is "failed" or "skipped" or "cancelled")];
        foreach (BlockResult b in bad.Take(20)) output.WriteLine($"{b.Status} {b.Block} {b.Message}");
        output.WriteLine($"Build of {Path.GetFileName(songPath)}: {watch.Elapsed.TotalSeconds:0.0} s, {report.Blocks.Count} blocks, "
            + $"{report.Hits} from cache, {report.Misses} rendered, {bad.Length} not rendered");
        Assert.Empty(bad);
        tap?.Invoke(bank, report);

        // the notes of every notes source: the "notes" data of its take
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        foreach (BlockResult b in report.Blocks.Where(b => b.TakeId is not null))
        {
            TakeRecord take = bank.GetTake(b.TakeId!);
            if (take.Data.FirstOrDefault(d => d.Role == "notes") is not { } data) continue;
            using Stream s = bank.OpenData(data.DataId);
            using MemoryStream ms = new();
            s.CopyTo(ms);
            notes[b.Block] = ms.ToArray();
        }

        output.WriteLine($"{notes.Count} notes sources taken from the build report");
        string master = doc.Blocks.Single(b => b.Type == "master").Name;
        TakeRecord masterTake = bank.GetTake(report.MasterTakeId ?? throw new InvalidOperationException("the build has no master take"));
        short[][] wanted = ReadWav(bank, masterTake.Data[0].DataId);
        // the planner's bar is the song's own (Build's clock: 72,993 frames at 145 BPM), so the song's length is Build's take in those bars
        int songBar = BuildEngine.Clock(doc).SamplesPerBar;
        int bars = (int)((wanted[0].LongLength + songBar - 1) / songBar);
        output.WriteLine($"play '{master}': {wanted[0].Length / (double)P.Rate:0.0} s of Build's take; the planner is given {bars} song bars (Build: {engine.SongBars(doc)})");

        // the controls the effects read: the follows from a first planner (one measurement pass), the curve takes from the build report
        Stopwatch pass = Stopwatch.StartNew();
        Planner first = new(EngineRig.Spec, doc, notes, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = projectRoot };
        Dictionary<string, byte[]> controls = first.FollowControls();
        output.WriteLine($"follow controls: {controls.Count} from the first planner in {pass.Elapsed.TotalSeconds:0.0} s");
        foreach (BlockNode curve in doc.Blocks.Where(b => b.Type == "curve"))
        {
            TakeRecord take = bank.GetTake(report.Blocks.Single(b => b.Block == curve.Name).TakeId!);
            foreach (TakeDataRef data in take.Data.Where(d => d.Role == "level"))
            {
                using Stream stream = bank.OpenData(data.DataId);
                using MemoryStream ms = new();
                stream.CopyTo(ms);
                controls["~" + curve.Name + "." + data.Role] = ms.ToArray();
            }
        }

        output.WriteLine($"controls in all: {controls.Count} ({string.Join(", ", controls.Keys.Order(StringComparer.Ordinal).Take(12))})");
        short[][]? ReadBlock(string block, long from, long count) =>
            report.Blocks.FirstOrDefault(b => b.Block == block)?.TakeId is { } takeId && bank.GetTake(takeId).Data.FirstOrDefault(d => d.Role != "notes") is { } wav
                ? ReadWavRange(bank, wav.DataId, from, count)
                : null;
        double seconds = wanted[0].Length / (double)P.Rate;
        return new Scenario(doc, notes, bars, master, wanted, Places(seconds), "pulse-song")
        {
            ProjectRoot = projectRoot,
            Controls = controls,
            ReadBlock = ReadBlock,
            Bank = bank,
            Report = report,
        };
    }

    // frames [from, from + count) of a take's wav (silence past its end), without reading the whole file
    private static short[][] ReadWavRange(Takebank bank, string dataId, long from, long count)
    {
        using Stream data = bank.OpenData(dataId);
        byte[] head = new byte[4096];
        int got = 0;
        while (got < head.Length && data.Read(head, got, head.Length - got) is > 0 and var n) got += n;
        int channels = BinaryPrimitives.ReadInt16LittleEndian(head.AsSpan(22));
        int at = 12;
        while (Encoding.ASCII.GetString(head, at, 4) != "data") at += 8 + BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(at + 4));
        int frames = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(at + 4)) / (2 * channels);
        short[][] x = [new short[count], new short[count]];
        long first = Math.Min(from, frames), last = Math.Min(from + count, frames);
        if (last <= first) return x;
        byte[] bytes = new byte[(last - first) * 2 * channels];
        long offset = at + 8 + (first * 2 * channels);
        if (data.CanSeek)
        {
            data.Seek(offset, SeekOrigin.Begin);
        }
        else
        {
            byte[] skip = new byte[1 << 16];
            for (long left = offset - got; left > 0;) left -= data.Read(skip, 0, (int)Math.Min(skip.Length, left));
        }

        int read = 0;
        while (read < bytes.Length && data.Read(bytes, read, bytes.Length - read) is > 0 and var m) read += m;
        for (long f = 0; f < last - first; f++)
        {
            for (int c = 0; c < 2; c++) x[c][f] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan((int)(2 * ((f * channels) + Math.Min(c, channels - 1)))));
        }

        return x;
    }

    private static short[][] ReadWav(Takebank bank, string dataId)
    {
        using Stream data = bank.OpenData(dataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        byte[] b = ms.ToArray();
        int channels = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(22));
        int at = 12;
        while (Encoding.ASCII.GetString(b, at, 4) != "data") at += 8 + BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4));
        int frames = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4)) / (2 * channels);
        short[][] x = [new short[frames], new short[frames]];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < 2; c++) x[c][f] = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(at + 8 + (2 * ((f * channels) + Math.Min(c, channels - 1)))));
        }

        return x;
    }
}
