using System.Globalization;
using Ample.Audio.Midi;
using Ample.Engine.Midi;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One track of a MIDI file as the import preview shows it.</summary>
/// <param name="Index">The zero-based track number (what the block's <c>track</c> says).</param>
/// <param name="Name">The track name from the file, cleaned to text (never a path), or "Track N".</param>
/// <param name="Instrument">The General MIDI instrument of its first program change, "Drums" on channel 10, or empty.</param>
/// <param name="Notes">How many notes it plays.</param>
/// <param name="Bars">How many bars it lasts (in 4/4 of the file's quarters, as the web's import counts).</param>
public sealed record MidiTrackInfo(int Index, string Name, string Instrument, int Notes, int Bars)
{
    /// <summary>Gets whether the track plays anything (a tempo track or a track of only names plays nothing and is not checked at first).</summary>
    public bool HasNotes => Notes > 0;

    /// <summary>Gets the tick of its last event.</summary>
    public long LastTick { get; init; }
}

/// <summary>What a MIDI file holds for the import: its tracks, the tempo and meter it starts with, and its length.</summary>
/// <param name="Tracks">The tracks (at most <see cref="MidiImport.MaxTracks"/>).</param>
/// <param name="Tempo">The first tempo in beats per minute.</param>
/// <param name="MeterTop">The top of the first meter (4 when the file has none).</param>
/// <param name="MeterBottom">The bottom of the first meter.</param>
/// <param name="Bars">The bars of the whole file.</param>
public sealed record MidiImportInfo(IReadOnlyList<MidiTrackInfo> Tracks, double Tempo, int MeterTop, int MeterBottom, int Bars)
{
    /// <summary>Gets the tempos and the meters of the whole file as those of a song.</summary>
    public MidiSongTimeline? Timeline { get; init; }

    /// <summary>Gets the ticks of a quarter note.</summary>
    public int TicksPerQuarter { get; init; } = 480;

    /// <summary>Gets how often the tempo or the meter changes after the start.</summary>
    public int Changes => Timeline?.Entries.Count ?? 0;
}

/// <summary>
/// File > Import > MIDI (owner, 2026-11-27) and a .mid dropped on the board: the file is read with the bounded <see cref="SmfReader"/> (its own caps on size,
/// tracks and events, and a cap on the notes counted here), the person picks the tracks in a preview, and the song gets one <c>midi</c> block per track (the
/// web's import: <c>file</c>, <c>track</c>, <c>bars</c>), named after the track, with the file's tempo and meter when the song chooses to take them; one edit,
/// so one undo step. Pure: the caller copies the file into the project and applies the text.
/// </summary>
public static class MidiImport
{
    /// <summary>The most tracks an import lists and makes.</summary>
    public const int MaxTracks = 64;

    /// <summary>The most notes that are counted over the whole file (a count past it stops; the build has its own limits).</summary>
    public const int MaxNotes = 500_000;

    /// <summary>The most bars a track may last (the server's import limit).</summary>
    public const int MaxBars = 100_000;

    /// <summary>The horizontal distance between the cards of the new blocks.</summary>
    public const double Spacing = 40;

    /// <summary>Whether a path is a MIDI file.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for .mid and .midi.</returns>
    public static bool IsMidi(string path) =>
        System.IO.Path.GetExtension(path ?? string.Empty) is { } ext && (ext.Equals(".mid", StringComparison.OrdinalIgnoreCase) || ext.Equals(".midi", StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads what a MIDI file holds.</summary>
    /// <param name="bytes">The bytes of the file (the caller checked the size against <see cref="SmfLimits.Standard"/>).</param>
    /// <param name="spec">The language data, for the tempos a song can have; null: every tempo.</param>
    /// <returns>The tracks, tempo, meter and length.</returns>
    /// <exception cref="SmfFormatException">The file is not a valid MIDI file or is over a limit.</exception>
    public static MidiImportInfo Read(ReadOnlySpan<byte> bytes, SpecData? spec = null)
    {
        SmfFile file = SmfReader.Parse(bytes, SmfLimits.Standard);
        if (file.Tracks.Count > MaxTracks) throw new SmfFormatException($"The MIDI file has {file.Tracks.Count} tracks; at most {MaxTracks} can be imported.");
        long quarter = Math.Max(1, file.TicksPerQuarter);
        List<MidiTrackInfo> tracks = [];
        int counted = 0;
        long lastTick = 0;
        for (int i = 0; i < file.Tracks.Count; i++)
        {
            SmfTrack track = file.Tracks[i];
            int notes = 0;
            if (counted < MaxNotes)
            {
                notes = MidiNotePairer.Pair(track, i).Notes.Count;
                counted += notes;
            }

            long last = track.Events.Count == 0 ? 0 : track.Events.Max(e => e.Tick);
            lastTick = Math.Max(lastTick, last);
            int bars = (int)Math.Min(MaxBars, Math.Max(1, (last + (4 * quarter) - 1) / (4 * quarter)));
            tracks.Add(new MidiTrackInfo(i, TrackName(track, i), InstrumentOf(track), notes, bars) { LastTick = last });
        }

        if (counted > MaxNotes) throw new SmfFormatException($"The MIDI file has more than {MaxNotes:N0} notes.");
        SmfTempo tempo = file.TempoMap[0];
        double bpm = Math.Round(60_000_000.0 / Math.Max(1, tempo.MicrosecondsPerQuarter), 2);
        SmfTimeSignature? meter = file.TimeSignatures.FirstOrDefault(t => t.Tick == 0);
        int top = meter is { Numerator: > 0 and <= 32 } ? meter.Numerator : 4;
        int bottom = meter is { DenominatorPower: >= 0 and <= 5 } ? 1 << meter.DenominatorPower : 4;
        int fileBars = (int)Math.Min(MaxBars, Math.Max(1, (lastTick + (4 * quarter) - 1) / (4 * quarter)));
        return new MidiImportInfo(tracks, bpm, top, bottom, fileBars)
        {
            Timeline = MidiSongTimeline.Of(file, spec?.MinTempo ?? 1, spec?.MaxTempo ?? 1000),
            TicksPerQuarter = file.TicksPerQuarter,
        };
    }

    /// <summary>The tracks that are checked at first: every track that plays notes.</summary>
    /// <param name="info">The file.</param>
    /// <returns>The track numbers.</returns>
    public static IReadOnlyList<int> DefaultTracks(MidiImportInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return [.. info.Tracks.Where(t => t.HasNotes).Select(t => t.Index)];
    }

    /// <summary>Whether a song is empty for the import (no blocks): then the file's tempo and meter are taken over without a question.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>True when it has no blocks.</returns>
    public static bool IsEmptySong(AmpleDocument? doc) => doc is null || doc.Blocks.Count == 0;

    /// <summary>
    /// The song text with the import: a <c>midi</c> block per chosen track (file, track, bars), named after the track (free and valid), laid out in a row from
    /// <paramref name="x"/>, <paramref name="y"/>; with <paramref name="takeTiming"/> the composition line gets the file's tempo and meter.
    /// </summary>
    /// <param name="doc">The song as parsed.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="text">The song text.</param>
    /// <param name="projectFile">The project path of the MIDI file (already inside the project).</param>
    /// <param name="info">What the file holds.</param>
    /// <param name="tracks">The chosen track numbers.</param>
    /// <param name="takeTiming">Whether the song takes the file's tempo and meter.</param>
    /// <param name="parse">Parses a text of the song (the edits are applied one after the other).</param>
    /// <param name="x">The board x of the first card.</param>
    /// <param name="y">The board y of the cards.</param>
    /// <param name="keepChanges">With <paramref name="takeTiming"/>: whether the later changes of tempo and meter come along.</param>
    /// <param name="lost">Gets what the song cannot say of them, or null.</param>
    /// <returns>The new text and the names of the blocks, or the reason it was refused.</returns>
    public static (string? Text, IReadOnlyList<string> Blocks, string? Error) Apply(
        AmpleDocument doc, SpecData spec, string text, string projectFile, MidiImportInfo info, IReadOnlyList<int> tracks, bool takeTiming,
        Func<string, AmpleDocument> parse, double x, double y, bool keepChanges = false, List<string>? lost = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(parse);
        if (tracks.Count == 0) return (null, Array.Empty<string>(), "Choose at least one track.");
        string current = text;
        if (takeTiming)
        {
            // a song that has changes of its own loses them: its tempo is that of the file from bar 1 on
            (string? timed, string? problem) = info.Timeline is { } timeline && (keepChanges || doc.Project?.Timeline is not null)
                ? timeline.Write(current, keepChanges, parse, spec, lost ?? [])
                : WithTiming(current, info);
            if (timed is null) return (null, Array.Empty<string>(), problem);
            current = timed;
        }

        // with a map the bars are those of the song; without one as before, in bars of four quarter notes
        SongClock clock = SongClock.Of(parse(current).Project, 44_100);
        HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name)];
        List<string> made = [];
        string value = FileKinds.FormatValue(projectFile);
        foreach (int index in tracks.Distinct().Order())
        {
            if (info.Tracks.FirstOrDefault(t => t.Index == index) is not { } track) return (null, Array.Empty<string>(), $"The MIDI file has no track {index}.");
            AmpleDocument now = parse(current);
            int bars = clock.IsConstant ? track.Bars : Math.Min(MaxBars, MidiSongImport.BarsOf(clock, track.LastTick, info.TicksPerQuarter));
            string name = FileBlocks.BlockName(track.Name, "midi", taken);
            taken.Add(name);
            (string? added, string? error, string? block) = BlockGraph.AddedAs(now, now.Spec ?? spec, current, "midi", name, x + (made.Count * (BlockGraph.NodeWidth + Spacing)), y);
            if (added is null || block is null) return (null, Array.Empty<string>(), error ?? "A midi block could not be added.");
            foreach ((string parameter, string setting) in new[]
            {
                ("file", value), ("track", track.Index.ToString(CultureInfo.InvariantCulture)), ("bars", bars.ToString(CultureInfo.InvariantCulture)),
            })
            {
                EditResult set = Edits.SetParameter(parse(added), block, parameter, setting);
                if (!set.Ok) return (null, Array.Empty<string>(), set.Error ?? $"{block} could not take its {parameter}.");
                added = Edits.Apply(added, set.Edits);
            }

            current = added;
            made.Add(block);
        }

        return (current, made, null);
    }

    /// <summary>The song text with the file's tempo and meter on its composition line, or the reason it cannot be changed (no readable composition line).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="info">The file.</param>
    /// <returns>The text, or null and the reason.</returns>
    public static (string? Text, string? Error) WithTiming(string text, MidiImportInfo info)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(info);
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
            if (CompositionLine.Read(trimmed) is not { } parts) return (null, "The song's composition line could not be read, so its tempo and meter stay.");
            string tempo = info.Tempo.ToString("0.##", CultureInfo.InvariantCulture);
            CompositionLine.Parts timed = parts with
            {
                Tempo = tempo,
                MeterTop = info.MeterTop.ToString(CultureInfo.InvariantCulture),
                MeterBottom = info.MeterBottom.ToString(CultureInfo.InvariantCulture),
            };
            string indent = line[..(line.Length - line.TrimStart().Length)];
            lines[i] = indent + CompositionLine.Format(timed) + (lines[i].EndsWith('\r') ? "\r" : string.Empty);
            return (string.Join('\n', lines), null);
        }

        return (null, "The song has no composition line, so its tempo and meter stay.");
    }

    /// <summary>The name of a track: its first track-name meta event (0x03), cleaned to text of at most 40 characters, or "Track N".</summary>
    /// <param name="track">The track.</param>
    /// <param name="index">Its number.</param>
    /// <returns>The name.</returns>
    public static string TrackName(SmfTrack track, int index)
    {
        ArgumentNullException.ThrowIfNull(track);
        SmfEvent? named = track.Events.FirstOrDefault(e => e.Kind == SmfEventKind.Meta && e.MetaType == 0x03 && e.Payload.Length > 0);
        string text = named is null ? string.Empty : System.Text.Encoding.Latin1.GetString(named.Payload, 0, Math.Min(named.Payload.Length, 256));
        text = new string([.. text.Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        if (text.Length > 40) text = text[..40].TrimEnd();
        return text.Length > 0 ? text : "Track " + index.ToString(CultureInfo.InvariantCulture);
    }

    // the General MIDI instrument of the first note channel: drums on channel 10, else the first program change (piano when none)
    private static string InstrumentOf(SmfTrack track)
    {
        SmfEvent? note = track.Events.FirstOrDefault(e => e.Kind == SmfEventKind.NoteOn && e.Data2 > 0);
        if (note is null) return string.Empty;
        if (note.Channel == 9) return "Drums";
        SmfEvent? program = track.Events.FirstOrDefault(e => e.Kind == SmfEventKind.ProgramChange && e.Channel == note.Channel);
        return GmPrograms.NameOf(program?.Data1 ?? 0);
    }
}
