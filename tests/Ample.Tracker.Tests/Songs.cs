using System.Collections.Concurrent;
using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>The five full songs of spec-tests/tracker/songs.json, and ways to make their sound.</summary>
internal static class Songs
{
    private static readonly JsonElement Data = Corpus.Json("songs.json");
    private static readonly ConcurrentDictionary<string, TrackerModule> Read = new();

    /// <summary>The names: one per format.</summary>
    internal static string[] Names { get; } = [.. Data.List("songs").Select(s => s.Str("name"))];

    internal static TrackerModule Module(string name) =>
        Read.GetOrAdd(name, n => CaseFiles.Module(Data.List("songs").First(s => s.Str("name") == n), n));

    /// <summary>A second of tail, and the rest as it comes.</summary>
    internal static TrackerPlayOptions Options(int rate = 44100) => new() { SampleRate = rate, TailSeconds = 1 };

    internal static TrackerPlan Plan(TrackerModule module, TrackerPlayOptions options) =>
        TrackerPlayer.Prepare(module, options, TrackerLimits.Default, CancellationToken.None);

    internal static TrackerPlan Plan(string name, TrackerPlayOptions? options = null) => Plan(Module(name), options ?? Options());

    /// <summary>The next frames of a player, made in blocks.</summary>
    internal static float[] Next(TrackerPlayer player, long frames, int block = 512)
    {
        float[] sound = new float[frames * 2];
        for (long at = 0; at < frames; at += block)
        {
            int size = (int)Math.Min(block, frames - at);
            player.Render(sound.AsSpan((int)at * 2, size * 2), size);
        }

        return sound;
    }

    internal static float[] Whole(TrackerPlan plan, int block = 512) => Next(new TrackerPlayer(plan), plan.LengthFrames, block);

    /// <summary>The next frames of a player with its eight lanes: the mix first, then the lanes.</summary>
    internal static float[][] WithLanes(TrackerPlayer player, long frames)
    {
        float[][] all = [.. Enumerable.Range(0, 9).Select(_ => new float[frames * 2])];
        float[]?[] lanes = [.. Enumerable.Range(0, 8).Select(_ => new float[1024])];
        for (long at = 0; at < frames; at += 512)
        {
            int size = (int)Math.Min(512, frames - at);
            player.Render(all[0].AsSpan((int)at * 2, size * 2), lanes, size);
            for (int i = 0; i < 8; i++) lanes[i].AsSpan(0, size * 2).CopyTo(all[i + 1].AsSpan((int)at * 2));
        }

        return all;
    }

    /// <summary>Fails at the first sample that differs, with its frame.</summary>
    internal static void Same(ReadOnlySpan<float> wanted, ReadOnlySpan<float> found, string where)
    {
        Assert.Equal(wanted.Length, found.Length);
        int at = wanted.CommonPrefixLength(found);
        if (at < wanted.Length) Assert.Fail($"{where}: frame {at / 2}, side {at % 2} is {found[at]:R} and not {wanted[at]:R}");
    }

    /// <summary>Fails at the first sample that is further away than allowed: near counts for sounds up to 1 and grows with louder ones.</summary>
    internal static void Near(ReadOnlySpan<float> wanted, ReadOnlySpan<float> found, double near, string where)
    {
        Assert.Equal(wanted.Length, found.Length);
        for (int i = 0; i < wanted.Length; i++)
        {
            if (!(Math.Abs((double)wanted[i] - found[i]) <= near * Math.Max(1, Math.Abs(wanted[i])))) Assert.Fail($"{where}: frame {i / 2}, side {i % 2} is {found[i]:R} and not {wanted[i]:R}");
        }
    }

    /// <summary>The hash of the bits of a sound, as the JavaScript tests make it.</summary>
    internal static string Hash(float[] sound)
    {
        byte[] bytes = new byte[sound.Length * 4];
        for (int i = 0; i < sound.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), sound[i]);
        return Hashing.Hex(bytes);
    }
}
