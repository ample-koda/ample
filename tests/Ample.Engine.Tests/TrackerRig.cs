using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>A project with the tracker texts of the tests, songs over them, and their takes as plain samples.</summary>
internal sealed class TrackerRig : IDisposable
{
    private TrackerRig(EngineRig rig) => Rig = rig;

    internal EngineRig Rig { get; }

    internal string Root => Rig.ProjectRoot;

    internal static async Task<TrackerRig> CreateAsync(params string[] names)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        TrackerSongs.CopyTo(rig.ProjectRoot, names);
        return new TrackerRig(rig);
    }

    internal static AmpleDocument Parse(string song)
    {
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    /// <summary>A song with one tracker and a master that plays it.</summary>
    internal static string Song(string name, string lines = "", string place = "", int version = 4, string tempo = "125", string more = "") =>
        TrackerSongs.Song(name, lines, place, version, tempo, more + "master m {\n  from t.audio -> audio\n}\n");

    internal async Task<BuildReport> BuildAsync(string song, BuildOptions? options = null)
    {
        BuildReport report = await Rig.Engine.BuildAsync(Parse(song), options ?? new BuildOptions());
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        return report;
    }

    /// <summary>The bytes of an output of a block, or null when the take has none.</summary>
    internal byte[]? Bytes(BuildReport report, string block, string output)
    {
        TakeRecord take = Rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId ?? throw new InvalidOperationException(block + " has no take"));
        // what a song calls the audio of a tracker or a mixer is mix in the take
        if ((take.Data.FirstOrDefault(d => d.Role == output) ?? take.Data.FirstOrDefault(d => output == "audio" && d.Role == TrackerOutputs.Mix)) is not { } data) return null;
        using Stream stream = Rig.Bank.OpenData(data.DataId);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    internal IEnumerable<string> Roles(BuildReport report, string block) =>
        Rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!).Data.Select(d => d.Role).Order(StringComparer.Ordinal);

    /// <summary>A sound of a block, interleaved.</summary>
    internal float[] Sound(BuildReport report, string output = "audio", string block = "t") =>
        Interleaved(Bytes(report, block, output) ?? throw new InvalidOperationException($"{block} has no {output}"));

    /// <summary>The sound of the song: the take that the report names as its master, which a range and a tail are cut from.</summary>
    internal float[] Master(BuildReport report)
    {
        TakeRecord take = Rig.Bank.GetTake(report.MasterTakeId ?? throw new InvalidOperationException("the song has no master"));
        using Stream read = Rig.Bank.OpenData(take.Data.First(d => d.Role is "master" or "mix" or "audio").DataId);
        using MemoryStream copy = new();
        read.CopyTo(copy);
        return Interleaved(copy.ToArray());
    }

    internal async Task<float[]> SoundAsync(string song, string output = "audio") => Sound(await BuildAsync(song), output);

    internal static float[] Interleaved(byte[] wav)
    {
        (float[] left, float[] right, _, _) = FloatTake.Decode(wav);
        float[] both = new float[2 * left.Length];
        for (int i = 0; i < left.Length; i++) (both[2 * i], both[(2 * i) + 1]) = (left[i], right[i]);
        return both;
    }

    /// <summary>What the core gives for a fixture, without anything of AMPLE around it.</summary>
    internal static float[] Core(string name, int frames, Func<TrackerPlayOptions, TrackerPlayOptions>? change = null)
    {
        TrackerLoaded loaded = TrackerSongs.Load(name);
        TrackerPlayOptions options = TrackerSongs.Settings(loaded, TrackerSongs.Block()).Options;
        TrackerPlan plan = TrackerPlayer.Prepare(loaded.Module, change?.Invoke(options) ?? options, TrackerLimits.Default, CancellationToken.None);
        float[] sound = new float[2 * frames];
        new TrackerPlayer(plan).Render(sound, frames);
        return sound;
    }

    /// <summary>A block that is ready, for tests of the run.</summary>
    internal static TrackerPrepared Prepared(string name, int bars, params (string Name, string Value)[] parameters)
    {
        BlockNode block = TrackerSongs.Block([("file", name + ".ampletracker"), .. parameters]);
        return TrackerPrepared.Of(BuildFiles.Of(TrackerSongs.Folder, null), block, TrackerSongs.Clock, bars, null, TrackerLimits.Default, CancellationToken.None);
    }

    /// <summary>Says the first difference of two sounds, never a comparison of the whole arrays.</summary>
    internal static void Same(ReadOnlySpan<float> want, ReadOnlySpan<float> got, float within = 0)
    {
        Assert.Equal(want.Length, got.Length);
        for (int i = 0; i < want.Length; i++)
        {
            if (Math.Abs(want[i] - got[i]) > within) Assert.Fail($"frame {i / 2}, side {i % 2}: {want[i]:R} and {got[i]:R}");
        }
    }

    internal static bool Silent(ReadOnlySpan<float> sound) => sound.IndexOfAnyExcept(0f) < 0;

    internal static float Peak(ReadOnlySpan<float> sound)
    {
        float peak = 0;
        foreach (float v in sound) peak = Math.Max(peak, Math.Abs(v));
        return peak;
    }

    public void Dispose() => Rig.Dispose();
}
