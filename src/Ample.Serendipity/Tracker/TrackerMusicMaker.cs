using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Makes the plans that the editor plays: the song as its block plays it, one pattern alone, and the endless quiet pattern that keys sound in. Not on the UI thread.</summary>
/// <param name="projectRoot">The folder of the project.</param>
/// <param name="rate">The rate of the output.</param>
public sealed class TrackerMusicMaker(string projectRoot, int rate)
{
    /// <summary>Gets what could not be kept to: a plugin that is not here, a value that is wrong. Sentences for the status line.</summary>
    public IReadOnlyList<string> Said => said;

    private readonly List<string> said = [];

    /// <summary>The song.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="block">The block whose settings hold, or null.</param>
    /// <param name="sequence">The sequence to play; -1 the one of the block.</param>
    /// <param name="start">The order and the row to begin at when the song never comes there by itself, or null.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The music.</returns>
    public TrackerMusic Song(TrackerLoaded loaded, BlockNode? block, int sequence, (int Order, int Row)? start, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        (TrackerSettingsResult? settings, TrackerPlayOptions options) = Options(loaded, block, token);
        if (sequence >= 0 && sequence != options.Sequence) options = options with { Sequence = sequence, StartOrder = 0, StartRow = 0, EndOrder = -1, EndRow = 0 };
        if (start is { } at) options = options with { StartOrder = at.Order, StartRow = at.Row, EndOrder = -1, EndRow = 0 };
        TrackerPlan plan = TrackerPlanCache.Get(loaded, options, TrackerLimits.Default, token);
        return Made(loaded, settings, plan, -1, token);
    }

    /// <summary>One pattern alone.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="block">The block whose settings hold, or null.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="near">The row of the song where the pattern is looked at, for its tempo and speed, or null.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The music.</returns>
    public TrackerMusic Pattern(TrackerLoaded loaded, BlockNode? block, int pattern, TrackerRowTime? near, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        (TrackerSettingsResult? settings, TrackerPlayOptions options) = Options(loaded, block, token);
        TrackerSequence? first = loaded.Module.Sequences.Length > 0 ? loaded.Module.Sequences[0] : null;
        TrackerSequence alone = new("", [(ushort)pattern], 0, near?.TempoTenThousandths ?? first?.Tempo ?? 1_250_000, near?.Speed ?? first?.Speed ?? 6);
        TrackerModule module = loaded.Module with { Sequences = [alone] };
        options = options with { Sequence = 0, StartOrder = 0, StartRow = 0, EndOrder = -1, EndRow = 0, Repeats = 0, Tail = TrackerTail.Cut };
        return Made(loaded, settings, TrackerPlayer.Prepare(module, options, TrackerLimits.Default, token), pattern, token);
    }

    /// <summary>What keys sound in while nothing plays.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="block">The block whose settings hold, or null.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The music.</returns>
    public TrackerMusic Keys(TrackerLoaded loaded, BlockNode? block, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        (TrackerSettingsResult? settings, TrackerPlayOptions options) = Options(loaded, block, token);
        TrackerModule module = loaded.Module;
        int channels = Math.Max(1, module.Channels.Length);
        TrackerPattern quiet = new(64, channels, [.. new TrackerCell[64 * channels]]);
        TrackerSequence first = module.Sequences.Length > 0 ? module.Sequences[0] : new TrackerSequence("", [], 0, 1_250_000, 6);
        module = module with { Patterns = module.Patterns.Add(quiet), Sequences = [first with { Orders = [(ushort)module.Patterns.Length], Restart = 0 }] };
        options = options with
        {
            Sequence = 0,
            StartOrder = 0,
            StartRow = 0,
            EndOrder = -1,
            EndRow = 0,
            Repeats = -1,
            MutedChannels = [],
            SoloChannels = [],
            Notes = [],
            PlayPatterns = true,
            MaxFrames = 1L << 25,
        };
        return Made(loaded, settings, TrackerPlayer.Prepare(module, options, TrackerLimits.Default, token), -1, token);
    }

    private (TrackerSettingsResult? Settings, TrackerPlayOptions Options) Options(TrackerLoaded loaded, BlockNode? block, CancellationToken token)
    {
        TrackerPlayOptions plain = new() { SampleRate = rate };
        if (block is null) return (null, plain);
        BlockClock clock = TrackerPreflight.ClockOf(block, rate);
        TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, clock, 0, TrackerLimits.Default, token);
        if (settings.Problems.Count > 0)
        {
            said.Add(settings.Problems[0].Message);
            return (null, plain);
        }

        return (settings with { SilentWhenMissing = true }, settings.Options with { SampleRate = rate, LaneOfChannel = [], LaneOfInstrument = [], MaxFrames = 1L << 28 });
    }

    private TrackerMusic Made(TrackerLoaded loaded, TrackerSettingsResult? settings, TrackerPlan plan, int pattern, CancellationToken token)
    {
        TrackerPluginRack? rack = null;
        if (settings is not null && loaded.Module.Plugins.Length > 0)
        {
            try
            {
                rack = TrackerPluginHost.Start(projectRoot, loaded, settings, true, plan, said, token);
            }
            catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                said.Add(ex.Message);   // the music plays; the slot is silent
            }
        }

        return new TrackerMusic(plan, TrackerRowList.Of(plan), pattern, rack);
    }
}
