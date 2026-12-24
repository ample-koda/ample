using System.Globalization;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>The notes a tracker block plays, in the form that every tool for notes compares (<see cref="SemNote"/>).</summary>
public static class TrackerNoteList
{
    private const long Micro = 1_000_000;

    /// <summary>The notes of a block, or of one of its channels.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The tracker block.</param>
    /// <param name="files">The files it reads.</param>
    /// <param name="channel">The number or the name of a channel, or an empty text for all of them.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The notes in millionths of a quarter note from the start of the block.</returns>
    /// <exception cref="AmpleException">AMP5458: there is no such channel. AMP5810: the music cannot be read.</exception>
    public static List<SemNote> Of(AmpleDocument doc, BlockNode block, BuildFiles files, string channel, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(channel);
        BlockClock clock = TrackerPreflight.ClockOf(block);
        TrackerPrepared prepared = Ready(block, files, clock, token);
        TrackerModule module = prepared.Loaded.Module;
        int only = channel.Length == 0 ? 0 : Number(module, channel);
        if (only < 0) throw new AmpleException("AMP5458", $"'{block.Name}' has no channel {channel}. Its channels are: {string.Join(", ", Channels(module))}.");
        (long quarters, long over) = MidiMeter.Fraction(clock.BeatsPerBar);
        long bar = clock.SamplesPerBar * over;
        long Beats(long frame) => clock.Song is { } song ? (long)Math.Round(song.QuartersAt(frame) * Micro) : (long)((((Int128)frame * quarters * Micro) + (bar / 2)) / bar);
        return
        [
            .. TrackerNoteTake.Of(TrackerNotes.Events(prepared.Plan, token), prepared.Places)
                .Where(n => only == 0 || n.First.Channel == only)
                .Select(n => new SemNote(
                    Beats(n.Frame), Math.Max(1, Beats(n.Frame + n.Frames) - Beats(n.Frame)), n.First.Pitch, n.First.Velocity, -1, 0, 0, n.First.Pan, n.First.Cents, -1, 100, 0, 0, 0)),
        ];
    }

    /// <summary>The channels of a block that play a note, as a person names them.</summary>
    /// <param name="block">The block.</param>
    /// <param name="files">The files it reads.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The numbers, with the name where there is one.</returns>
    public static IReadOnlyList<string> Channels(BlockNode block, BuildFiles files, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Channels(Ready(block, files, TrackerPreflight.ClockOf(block), token).Loaded.Module);
    }

    private static TrackerPrepared Ready(BlockNode block, BuildFiles files, BlockClock clock, CancellationToken token)
    {
        // the notes need no samples: a missing one is no reason to say nothing
        BlockNode silent = block;
        if (TrackerFiles.Value(block, "missing") != "silent")
        {
            silent = block.CopyHeader();
            silent.Parts.AddRange(block.Parts);
            silent.Parameters.AddRange(block.Parameters.Where(p => p.Name != "missing"));
            silent.Parameters.Add(new Parameter("missing", "silent", block.Line));
        }

        int bars = 1;
        if (block.Parts.Count == 0 && TrackerFiles.Value(block, "end") != "loop")
        {
            // an unplaced block is as long as its music
            TrackerLoaded loaded = TrackerFiles.Load(files, silent, TrackerLimits.Default, token);
            TrackerSettingsResult settings = TrackerSettings.Read(silent, loaded, clock, 0, TrackerLimits.Default, token);
            settings.ThrowIfWrong();
            long frames = TrackerPlanCache.Get(loaded, settings.Options, TrackerLimits.Default, token).LengthFrames;
            bars = (int)clock.BarsFor(frames);
        }

        return TrackerPrepared.Of(files, silent, clock, bars, null, TrackerLimits.Default, token);
    }

    private static int Number(TrackerModule module, string channel)
    {
        if (int.TryParse(channel, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return number >= 1 && number <= module.Channels.Length ? number : -1;
        int at = module.Channels.ToList().FindIndex(c => c.Name == channel);
        return at < 0 ? -1 : at + 1;
    }

    private static IReadOnlyList<string> Channels(TrackerModule module) =>
    [
        .. module.Channels.Select((c, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1}") + (c.Name.Length > 0 ? $" \"{c.Name}\"" : string.Empty)),
    ];
}
