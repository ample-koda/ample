using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// How long the take is that the build makes of a chain. A block that plays its sound in another order begins or ends with the end of that take, silence and all, so the Studio and Jam
/// on the phone ask the same one here. No WPF in this file: it is compiled for the phone too.
/// </summary>
public static class TimeLength
{
    /// <summary>The frames of the take that the build makes of a chain.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="parsed">The song.</param>
    /// <param name="under">What the chain plays.</param>
    /// <param name="voice">The chain.</param>
    /// <param name="deviceRate">The rate it plays at.</param>
    /// <returns>The frames, or 0 when they are not known.</returns>
    public static long Of(SpecData spec, string projectRoot, AmpleDocument parsed, FusePlan under, FuseChainVoice voice, int deviceRate)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(under);
        ArgumentNullException.ThrowIfNull(voice);
        BuildFiles files = BuildFiles.Of(projectRoot, StudioSession.FindAmpleRoot());
        StreamTiming timing = FusePlan.TimingOf(parsed, deviceRate);
        int Bars(string block) => parsed.Blocks.FirstOrDefault(b => b.Name == block) is { } n ? BuildEngine.RenderedBars(n, parsed, files, spec) : 0;
        long frames;
        string below;
        if (under.Cut is null && parsed.Blocks.FirstOrDefault(b => b.Name == under.Source) is { } source && EffectWindow.IsArranged(source, parsed.Blocks, []) && under.Timed is null)
        {
            (frames, below) = (FramesOf(timing, 1, Bars(under.Source)), under.Source);
        }
        else
        {
            (frames, below) = (voice.LoopFrames, under.Source);
        }

        if (frames <= 0) return 0;
        int version = AmpleVersions.Of(parsed);
        foreach (string live in under.Live)
        {
            BlockNode node = parsed.Blocks.First(b => b.Name == live);
            frames += RingFrames(node, below, parsed, version, timing, Bars);
            if (node.Type == "crossfade")
            {
                long other = under.Keys?.GetValueOrDefault(live) is { } key ? voice.Tree().FirstOrDefault(v => v.SourceBlock == key.Source)?.LoopFrames ?? 0 : 0;
                frames = Math.Max(Math.Max(frames, other), FramesOf(timing, 1, Bars(live)));
            }

            below = live;
        }

        return frames;
    }

    /// <summary>How long the echoes of a chain ring on after what they read, for those with a block behind them: that one hears the take, which ends there.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="parsed">The song.</param>
    /// <param name="plan">What the chain plays.</param>
    /// <param name="deviceRate">The rate it plays at.</param>
    /// <param name="last">The last block of the chain too: its take also ends there, for a sum that reads it.</param>
    /// <returns>The frames of each, by its block.</returns>
    public static IReadOnlyDictionary<string, long> Echoes(SpecData spec, string projectRoot, AmpleDocument parsed, FusePlan plan, int deviceRate, bool last = false)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(plan);
        Dictionary<string, long> rings = new(StringComparer.Ordinal);
        int version = AmpleVersions.Of(parsed);
        BuildFiles? files = null;
        int Bars(string block) => parsed.Blocks.FirstOrDefault(b => b.Name == block) is { } n
            ? BuildEngine.RenderedBars(n, parsed, files ??= BuildFiles.Of(projectRoot, StudioSession.FindAmpleRoot()), spec) : 0;
        string below = plan.Source;
        foreach (string live in plan.Live.SkipLast(last ? 0 : 1))
        {
            BlockNode node = parsed.Blocks.First(b => b.Name == live);
            if (EchoRing.Types.Contains(node.Type)) rings[live] = RingFrames(node, below, parsed, version, FusePlan.TimingOf(parsed, deviceRate), Bars);
            below = live;
        }

        return rings;
    }

    // an echo that rings on after its sound: the build gives it whole bars for that
    private static long RingFrames(BlockNode node, string below, AmpleDocument parsed, int version, StreamTiming timing, Func<string, int> bars)
    {
        if (!EchoRing.Types.Contains(node.Type) || !EchoRing.Rings(node, parsed.Blocks, version)) return 0;
        int before = bars(below);
        return FramesOf(timing, before + 1, Math.Max(0, bars(node.Name) - before));
    }

    /// <summary>The frames that some bars take.</summary>
    /// <param name="timing">The timing of the song.</param>
    /// <param name="bar">The first bar.</param>
    /// <param name="bars">How many.</param>
    /// <returns>The frames.</returns>
    public static long FramesOf(StreamTiming timing, int bar, int bars)
    {
        ArgumentNullException.ThrowIfNull(timing);
        if (timing.Song is not { } song) return (long)bars * timing.SamplesPerBar;
        long frames = song.Frames(bar, bars);
        return timing.DeviceRate == timing.SongRate ? frames : frames * timing.DeviceRate / timing.SongRate;
    }
}
