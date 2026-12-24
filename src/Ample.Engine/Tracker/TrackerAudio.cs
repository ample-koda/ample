using System.Buffers.Binary;
using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What the parts of an audio export are.</summary>
public enum TrackerStems
{
    /// <summary>One file: the mix.</summary>
    None,

    /// <summary>A file for every channel that plays.</summary>
    Channels,

    /// <summary>A file for every instrument that plays.</summary>
    Instruments,
}

/// <summary>How the sound of a module is written.</summary>
/// <param name="Stems">The mix, or its parts.</param>
/// <param name="WholeBars">Whether it lasts whole bars of the song; else it is as long as the module, to the frame.</param>
/// <param name="Floats">Whether the samples are 32-bit float; else 16-bit.</param>
public sealed record TrackerAudioOptions(TrackerStems Stems = TrackerStems.None, bool WholeBars = false, bool Floats = true);

/// <summary>What an audio export made.</summary>
/// <param name="Names">The names of the files, without a folder.</param>
/// <param name="Frames">How long each of them is.</param>
/// <param name="Rate">Frames per second.</param>
/// <param name="Warnings">What a listener should know: a missing sample or plugin.</param>
public sealed record TrackerAudioResult(IReadOnlyList<string> Names, long Frames, int Rate, IReadOnlyList<string> Warnings);

/// <summary>
/// Writes the sound of a tracker block to WAV files, for the Studio, the server and the command line: the mix, or a file for every channel or instrument. The parts are rendered
/// in groups of eight, because a run has eight lanes; the mix does not depend on the lanes, so the parts of every group belong to the same performance. Nothing is held in memory:
/// the frames go to the stream as they are made.
/// </summary>
public static class TrackerAudio
{
    private const int Chunk = 4096;

    /// <summary>Writes the sound.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="block">The block. Its placements do not count: the module is written from its beginning.</param>
    /// <param name="clock">The clock of the song.</param>
    /// <param name="options">What is written.</param>
    /// <param name="open">Makes the file of a name (without a folder, with <c>.wav</c>). The stream is closed here; it must be able to be written only.</param>
    /// <param name="progress">Gets 0 to 1; null for none.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>What was made.</returns>
    /// <exception cref="AmpleException">It cannot be played (AMP5810 to AMP5813, AMP5816), or it is too big for a WAV file.</exception>
    public static TrackerAudioResult Write(
        BuildFiles files, BlockNode block, BlockClock clock, TrackerAudioOptions options, Func<string, Stream> open, Action<double>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(open);
        BlockNode alone = Alone(block);
        long exact = Length(files, alone, clock, token);
        long bars = clock.BarsFor(exact);
        if (bars >= int.MaxValue) throw new AmpleException("AMP5813", "The module is too long to write.");
        long frames = options.WholeBars ? clock.StartOf((int)bars + 1) : exact;
        if (44 + (frames * (options.Floats ? 8 : 4)) > uint.MaxValue - 8L) throw new AmpleException("AMP5813", "The sound is longer than a WAV file can hold. Choose a part with first and last.");
        TrackerPrepared prepared = TrackerPrepared.Of(files, alone, clock, (int)bars, null, TrackerLimits.Default, token);
        List<string> warnings = [.. prepared.Warnings];
        List<(string Name, bool Instrument, int Number)> parts = Parts(prepared, options.Stems, token);
        string stem = TrackerNewFiles.SafeStem(block.Name);
        if (options.Stems == TrackerStems.None)
        {
            string name = stem + ".wav";
            Run(files.ProjectRoot, prepared, [(name, 0)], frames, options.Floats, open, progress, warnings, token);
            return new TrackerAudioResult([name], frames, clock.Rate, warnings);
        }

        if (parts.Count == 0) throw new AmpleException("AMP5810", "Nothing plays in this module, so it has no parts.");
        List<string> names = [];
        for (int group = 0; group < parts.Count; group += TrackerRouting.Lanes)
        {
            List<(string Name, bool Instrument, int Number)> here = parts.GetRange(group, Math.Min(TrackerRouting.Lanes, parts.Count - group));
            (string Name, int Slot)[] wanted = [.. here.Select((p, i) => ($"{stem} {p.Name}.wav", i + 1))];
            double from = (double)group / parts.Count, part = (double)here.Count / parts.Count;
            Run(files.ProjectRoot, InLanes(prepared, here, token), wanted, frames, options.Floats, open, p => progress?.Invoke(from + (p * part)), warnings, token);
            names.AddRange(wanted.Select(w => w.Name));
        }

        return new TrackerAudioResult(names, frames, clock.Rate, [.. warnings.Distinct()]);
    }

    /// <summary>The length of a block in frames when nothing cuts it.</summary>
    /// <param name="files">The files.</param>
    /// <param name="block">The block.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The frames.</returns>
    public static long Length(BuildFiles files, BlockNode block, BlockClock clock, CancellationToken token)
    {
        BlockNode alone = Alone(block);
        TrackerLoaded loaded = TrackerFiles.Load(files, alone, TrackerLimits.Default, token);
        TrackerSettingsResult settings = TrackerSettings.Read(alone, loaded, clock, 0, TrackerLimits.Default, token);
        settings.ThrowIfWrong();
        return TrackerPlanCache.Get(loaded, settings.Options, TrackerLimits.Default, token).LengthFrames;
    }

    /// <summary>The clock of a block outside a build, at a rate.</summary>
    /// <param name="block">The block.</param>
    /// <param name="rate">Frames per second.</param>
    /// <returns>The clock.</returns>
    public static BlockClock ClockOf(BlockNode block, int rate) => TrackerPreflight.ClockOf(block, rate);

    // the block without its place in the song and without an endless loop: what a file of its sound is made of
    private static BlockNode Alone(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        BlockNode alone = block.CopyHeader();
        alone.NoteContext = block.NoteContext;
        alone.AutoBars = null;
        alone.Parameters.AddRange(block.Parameters.Where(p => p.Name is not ("bars" or "placements") && !(p.Name == "end" && Is(p.Value, "loop"))));
        alone.Flags.AddRange(block.Flags);
        return alone;
    }

    private static bool Is(string value, string word) => Comments.WithoutTrailing(value).Trim().Trim('"') == word;

    // the channels or the instruments that sound, each with a name that can be a file name
    private static List<(string Name, bool Instrument, int Number)> Parts(TrackerPrepared prepared, TrackerStems stems, CancellationToken token)
    {
        if (stems == TrackerStems.None) return [];
        TrackerModule module = prepared.Loaded.Module;
        bool instruments = stems == TrackerStems.Instruments;
        SortedSet<int> used = [];
        foreach (TrackerNoteEvent note in TrackerNotes.Events(prepared.Plan, token)) used.Add(instruments ? note.Instrument : note.Channel);
        used.Remove(0);
        string width = instruments ? "000" : "00";
        List<(string, bool, int)> parts = [];
        foreach (int number in used)
        {
            string own = instruments
                ? number <= module.Instruments.Length ? module.Instruments[number - 1].Name : number <= module.Samples.Length ? module.Samples[number - 1].Name : string.Empty
                : number <= module.Channels.Length ? module.Channels[number - 1].Name : string.Empty;
            string safe = string.IsNullOrWhiteSpace(own) ? string.Empty : " " + TrackerNewFiles.SafeStem(own);
            parts.Add(((instruments ? "instrument " : "channel ") + number.ToString(width, CultureInfo.InvariantCulture) + safe, instruments, number));
        }

        return parts;
    }

    // the same performance with the parts of one group on the lanes; the lanes of the block itself do not count here
    private static TrackerPrepared InLanes(TrackerPrepared prepared, List<(string Name, bool Instrument, int Number)> group, CancellationToken token)
    {
        TrackerModule module = prepared.Loaded.Module;
        int[] channels = new int[module.Channels.Length];
        int[] instruments = new int[Math.Max(module.Instruments.Length, module.Samples.Length)];
        for (int i = 0; i < group.Count; i++)
        {
            int[] laneOf = group[i].Instrument ? instruments : channels;
            if (group[i].Number <= laneOf.Length) laneOf[group[i].Number - 1] = i + 1;
        }

        if (module.Instruments.Length > 0) instruments = instruments[..module.Instruments.Length];
        TrackerPlayOptions options = prepared.Settings.Options with { LaneOfChannel = [.. channels], LaneOfInstrument = [.. instruments] };
        // the run only fills lanes that the routing names; what goes on them is said by the options above
        string lanes = string.Join(' ', group.Select((_, i) => string.Create(CultureInfo.InvariantCulture, $"lane{i + 1}={i + 1}")));
        TrackerSettingsResult settings = prepared.Settings with { Options = options, Routing = TrackerRouting.Parse(name => name == "lanes" ? lanes : null, null, []) };
        return prepared with { Settings = settings, Plan = TrackerPlanCache.Get(prepared.Loaded, options, TrackerLimits.Default, token) };
    }

    private static void Run(
        string root, TrackerPrepared prepared, (string Name, int Slot)[] wanted, long frames, bool floats, Func<string, Stream> open, Action<double>? progress,
        List<string> warnings, CancellationToken token)
    {
        using TrackerPluginRack? rack = TrackerPluginHost.Start(root, prepared.Loaded, prepared.Settings, live: false, prepared.Plan, warnings, token);
        TrackerRun run = new(prepared, rack?.Plugins);
        List<Stream> streams = [];
        try
        {
            float[]?[] buffers = new float[]?[TrackerRun.Outputs];
            foreach ((string name, int slot) in wanted)
            {
                Stream to = open(name);
                streams.Add(to);
                to.Write(Header(frames, prepared.Settings.Clock.Rate, floats));
                buffers[slot] = new float[2 * Chunk];
            }

            byte[] bytes = new byte[Chunk * (floats ? 8 : 4)];
            for (long at = 0; at < frames; at += Chunk)
            {
                token.ThrowIfCancellationRequested();
                int count = (int)Math.Min(Chunk, frames - at);
                run.Render(buffers, count);
                for (int i = 0; i < wanted.Length; i++) streams[i].Write(bytes, 0, Encode(buffers[wanted[i].Slot]!, count, floats, bytes));
                progress?.Invoke((double)(at + count) / frames);
            }
        }
        finally
        {
            foreach (Stream stream in streams) stream.Dispose();
        }
    }

    private static int Encode(float[] from, int frames, bool floats, byte[] to)
    {
        if (floats)
        {
            for (int i = 0; i < 2 * frames; i++) BinaryPrimitives.WriteSingleLittleEndian(to.AsSpan(4 * i), from[i]);
            return 8 * frames;
        }

        for (int i = 0; i < 2 * frames; i++) BinaryPrimitives.WriteInt16LittleEndian(to.AsSpan(2 * i), FloatTake.Round(from[i]));
        return 4 * frames;
    }

    // the header of a take of no frames, with the real size put in: the same header as every take has
    private static byte[] Header(long frames, int rate, bool floats)
    {
        byte[] header = floats ? FloatTake.Header(0, stereo: true, rate) : StereoWav.Header(0, rate);
        uint data = checked((uint)(frames * (floats ? 8 : 4)));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 36 + data);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(40), data);
        return header;
    }
}
