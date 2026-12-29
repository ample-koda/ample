using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The live twin of a <c>tracker</c> block (Fuse, Pulse, Jam and Perform): the mix or one lane, from the player that made the take (<see cref="TrackerRun"/>), so it is the take
/// sample for sample from any place; with plugins of this machine it is close to the take (<see cref="Approximate"/>). The lanes of one block share a player (<see cref="TrackerTiles"/>).
/// Gain, mute, solo, pitch and the values of the channels change while it plays.
/// </summary>
internal sealed class TrackerStream : IRetunableInstrument, IFloatInstrument, ITrackerLive
{
    private const int Piece = 1024;
    private readonly float[] scratch = new float[2 * Piece];
    private readonly TrackerValues values;
    private readonly bool floats;
    private readonly string name;
    private readonly TrackerTileTable? table;
    private TrackerTiles.Reader reader;

    private TrackerStream(TrackerTiles tiles, TrackerValues values, int output, bool floats, string name, TrackerTileTable? table)
    {
        this.name = name;
        this.table = table;
        reader = tiles.Open(output);
        this.values = values;
        this.floats = floats;
    }

    /// <inheritdoc/>
    public string BlockType => "tracker";

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public long LengthFrames => reader.Tiles.LengthFrames;

    /// <inheritdoc/>
    public long Position => reader.Position;

    /// <inheritdoc/>
    public bool GivesFloat => floats;

    /// <inheritdoc/>
    public TrackerPlan Plan => reader.Tiles.Prepared.PlanAt(reader.Position);

    /// <inheritdoc/>
    public TrackerPlaces Places => reader.Tiles.Prepared.Places;

    /// <inheritdoc/>
    public IReadOnlyList<float> ChannelPeaks => reader.Tiles.Peaks;

    /// <inheritdoc/>
    public bool Approximate => reader.Tiles.Approximate;

    internal TrackerTiles Tiles => reader.Tiles;

    /// <summary>The twin of a block; null when Build would refuse the block (its take says why) or the output is no sound of it.</summary>
    /// <param name="request">The request of the take from bar 1.</param>
    /// <param name="output">The output, or null for the mix.</param>
    /// <param name="table">The players of the tree the twin is in, or null for one of its own.</param>
    /// <returns>The twin.</returns>
    public static TrackerStream? Of(RenderRequest request, string? output, TrackerTileTable? table)
    {
        ArgumentNullException.ThrowIfNull(request);
        int slot = string.IsNullOrEmpty(output) ? 0 : TrackerOutputs.SlotOf(output);
        if (slot < 0) return null;
        try
        {
            // no token: StreamingInstruments.Create, which every live tree and the planner call, has none for any instrument
            TrackerPrepared prepared = TrackerPrepared.Of(
                BuildFiles.Of(request.ProjectRoot, request.AmpleRoot), request.Block, BlockClock.Of(request), TrackerRenderer.LastBar(request),
                request.Inputs.GetValueOrDefault("notes"), TrackerLimits.Default, CancellationToken.None);
            if (slot > 0 && !prepared.Settings.Routing.LaneItems.ContainsKey(slot)) return null;
            TrackerValues values = TrackerValues.Of(prepared);
            // the planner of Pulse names the lanes of one block name~lane1 and so on: one player for all of them
            string name = request.Block.Name.Split('~')[0];
            TrackerLiveRack? rack = null;
            if (TrackerPluginHost.Needs(prepared.Loaded, prepared.Settings).Count > 0)
            {
                // only a tree that says "approximate" has running plugins; everything else plays the take (TrackerLive.TakeReason says it)
                if (table?.Racks is not { } racks || request.ProjectRoot is not { } root) return null;
                rack = table.Drafts ? racks.Draft(name, root, prepared) : racks.Of(name, root, prepared);
                if (rack is null) return null;
            }

            TrackerTiles tiles = table?.Of(name, prepared, rack) ?? new TrackerTiles(values, keepStates: false);
            return new TrackerStream(tiles, values, slot, InstrumentOut.Floats("tracker", request), name, table);
        }
        catch (AmpleException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        for (int done = 0; done < frames;)
        {
            int n = Math.Min(Piece, frames - done);
            reader.Read(scratch, n);
            for (int f = 0; f < n; f++)
            {
                int at = (done + f) * channels;
                interleaved[at] = FloatTake.Round(scratch[2 * f]);
                for (int c = 1; c < channels; c++) interleaved[at + c] = FloatTake.Round(scratch[(2 * f) + 1]);
            }

            done += n;
        }
    }

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        if (channels == 2)
        {
            reader.Read(interleaved, frames);
            return;
        }

        for (int done = 0; done < frames;)
        {
            int n = Math.Min(Piece, frames - done);
            reader.Read(scratch, n);
            for (int f = 0; f < n; f++)
            {
                int at = (done + f) * channels;
                interleaved[at] = scratch[2 * f];
                for (int c = 1; c < channels; c++) interleaved[at + c] = scratch[(2 * f) + 1];
            }

            done += n;
        }
    }

    /// <inheritdoc/>
    public void Restart() => SkipTo(0);

    /// <inheritdoc/>
    /// <remarks>True at the start, where it stands, where a placement begins the module again, and in the frames its player still has.</remarks>
    public bool SkipTo(long frame) => reader.SkipTo(Math.Clamp(frame, 0, LengthFrames));

    /// <inheritdoc/>
    public bool WalkTo(long frame)
    {
        reader.WalkTo(Math.Clamp(frame, 0, LengthFrames));
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>It begins at the row that sounds there, with the speed and the tempo of that row; notes and effects that were still going before it are not heard.</remarks>
    public bool StartNear(long frame)
    {
        long at = Math.Clamp(frame, 0, LengthFrames);
        if (Approximate) return reader.SkipTo(at);   // with plugins every start is one near the place
        if (reader.SkipTo(at) || TrackerNear.Of(reader.Tiles.Prepared, at) is not { } prepared) return false;
        TrackerTiles tiles = table?.Near(name, prepared) ?? new TrackerTiles(TrackerValues.Of(prepared), keepStates: false);
        reader = tiles.Open(reader.Output);
        reader.WalkTo(at);
        return true;
    }

    /// <inheritdoc/>
    public void LetGo() => reader.Close();

    /// <inheritdoc/>
    public long[] SaveState() => reader.Save();

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        reader.Restore(values);
    }

    /// <inheritdoc/>
    public bool CanTakeOver(IStreamingInstrument playing) =>
        playing is TrackerStream old && old.reader.Output == reader.Output && old.floats == floats && old.reader.Tiles.Fits(values);

    /// <inheritdoc/>
    /// <remarks>It goes on with the player of the twin that plays: only the values change, and they glide.</remarks>
    public bool TakeOver(IStreamingInstrument playing)
    {
        if (playing is not TrackerStream old || !CanTakeOver(old) || !old.reader.Tiles.Take(values)) return false;
        reader = old.reader;
        return true;
    }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        reader.Tiles.Strike(pitch, Math.Clamp(velocity, 1, 127));
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch) => reader.Tiles.Strike(pitch, 0);
}

/// <summary>What a panel can ask of a tracker that plays live.</summary>
public interface ITrackerLive
{
    /// <summary>Gets the plan it plays.</summary>
    TrackerPlan Plan { get; }

    /// <summary>Gets where it sounds.</summary>
    TrackerPlaces Places { get; }

    /// <summary>Gets the highest level of every channel in the frames that were played last.</summary>
    IReadOnlyList<float> ChannelPeaks { get; }

    /// <summary>Gets whether plugins of this machine play in it, so that it is close to the take and not equal to it (<see cref="TrackerLive.ApproximateNote"/>).</summary>
    bool Approximate { get; }
}

/// <summary>What the live players must know of a tracker block without making its twin.</summary>
public static class TrackerLive
{
    /// <summary>What is said of a tracker whose plugins play live.</summary>
    public const string ApproximateNote =
        "approximate: its plugins play live; after a jump long notes and echoes from before that place are missing for a moment; Exact and Build use the take";

    /// <summary>Whether a live instrument is a tracker whose plugins play live.</summary>
    /// <param name="playing">The instrument.</param>
    /// <returns>True when it is close to the take and not equal to it.</returns>
    public static bool IsApproximate(IStreamingInstrument? playing) => playing is not null && ChannelFold.Inside(playing) is TrackerStream { Approximate: true };

    /// <summary>Why the plugins of a tracker block cannot play live here, or null when they can, or when it wants none. It starts nothing.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The folder of the project, or null.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? WhyNotLive(Ample.Language.BlockNode block, string? projectRoot) =>
        Read(block, projectRoot) is { } at ? WhyNotLive(projectRoot!, at.Loaded, at.Settings) : null;

    /// <summary>The same for a block that was read.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="loaded">The music.</param>
    /// <param name="settings">The settings.</param>
    /// <returns>A short reason, or null.</returns>
    internal static string? WhyNotLive(string projectRoot, TrackerLoaded loaded, TrackerSettingsResult settings)
    {
        if (TrackerPluginHost.Needs(loaded, settings).Count == 0) return null;
        if (Environment.GetEnvironmentVariable("AMPLE_PLUGIN_LIVE") == "0") return "live plugins are switched off (AMPLE_PLUGIN_LIVE=0)";
        if (TrackerPluginHost.Open is null) return "this program has no plugins";
        if (TrackerPluginHost.Facts(projectRoot, loaded, settings, live: true) is not { Missing.Count: > 0 } facts) return null;
        // missing silent: the slots without a plugin are silent live as they are in the take
        return settings.SilentWhenMissing ? null : string.Join(' ', facts.Missing).TrimEnd('.');
    }

    /// <summary>
    /// Why a tracker block plays its take where it must be exact (Build, exact Pulse, a preview of notes): a plugin of this machine keeps a state that cannot be saved.
    /// The effects that the core plays itself are no reason. A block whose music cannot be read has no reason here: its take says what is wrong.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The folder of the project, or null.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? TakeReason(Ample.Language.BlockNode block, string? projectRoot)
    {
        if (Read(block, projectRoot) is not { } at) return null;
        return TrackerPluginHost.Needs(at.Loaded, at.Settings) is { Count: > 0 } needs
            ? $"its plugins keep their own state ({string.Join(", ", needs.Select(n => n.Name).Distinct(StringComparer.Ordinal))})"
            : null;
    }

    // the music and the settings of a block whose module names plugins; null for every other block
    private static (TrackerLoaded Loaded, TrackerSettingsResult Settings)? Read(Ample.Language.BlockNode block, string? projectRoot)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "tracker" || projectRoot is null) return null;
        try
        {
            // no token: a question of the planner and the live tree (TakeReason) that has none for any block; the module is in the cache by then or is needed next
            if (TrackerFiles.TryLoad(BuildFiles.Of(projectRoot, null), block, TrackerLimits.Default, CancellationToken.None).Loaded is not { } loaded) return null;
            if (loaded.Module.Plugins.IsEmpty) return null;
            return (loaded, TrackerSettings.Read(block, loaded, TrackerPreflight.ClockOf(block), 0, TrackerLimits.Default, CancellationToken.None));
        }
        catch (AmpleException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
