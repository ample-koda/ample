using Ample.Audio.Midi;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>Notes that go into a MIDI file as one track.</summary>
/// <param name="Name">The name of the track.</param>
/// <param name="Drums">Whether it is on the drum channel.</param>
/// <param name="Notes">The notes, in beats (quarter notes) from the start of the file.</param>
/// <param name="Lanes">The controllers, in the same beats.</param>
internal sealed record MidiExportTrack(string Name, bool Drums, IReadOnlyList<ToolNote> Notes, IReadOnlyList<KeptLane> Lanes);

/// <summary>Writes the notes of a take or of a clip as a MIDI file, with the tempo and the meter of the song. Pure.</summary>
internal static class MidiExport
{
    /// <summary>The ticks of a beat in the file.</summary>
    public const int Ppq = 960;

    /// <summary>The kinds of file the save dialog shows.</summary>
    public const string Filter = "MIDI file (*.mid)|*.mid";

    /// <summary>The parts of a take as tracks; the first bar that is kept is the start of the file.</summary>
    /// <param name="parts">What is kept.</param>
    /// <returns>The tracks.</returns>
    public static IReadOnlyList<MidiExportTrack> Tracks(IReadOnlyList<KeptPart> parts) => [.. parts.Select(part =>
    {
        bool drums = part.Target == LiveTarget.Drums;
        return new MidiExportTrack(
            part.Own ? "Pads" : drums ? "Drums" : "Melody",
            drums,
            [.. part.Notes.Select(n => n.Drawn with { Start = n.Start - part.From })],
            [.. part.Lanes.Select(l => l with { Points = [.. l.Points.Select(p => (p.Beat - part.From, p.Value))] })]);
    })];

    /// <summary>The notes of a midi-clip as a track: its first place in the song, from its own bar 1.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="clip">The name of the clip.</param>
    /// <param name="made">What the pipelines of the song make.</param>
    /// <returns>The track, or why there is none.</returns>
    public static (MidiExportTrack? Track, string? Why) OfClip(AmpleDocument doc, string clip, IReadOnlyDictionary<string, string>? made)
    {
        (IReadOnlyList<SungNote> notes, string? why) = ClipOutNotes.Of(doc, clip, made);
        if (why is not null) return (null, why);
        Part? first = doc.Blocks.First(b => b.Name == clip).Parts.OrderBy(p => p.At).FirstOrDefault();
        double from = first is null ? 0 : SongPlaces.QuartersAt(doc.Project, first.At);
        double to = first is null ? double.MaxValue : SongPlaces.QuartersAt(doc.Project, first.At + first.Length);
        List<ToolNote> own = [.. notes.Where(n => n.From >= from - 1e-9 && n.From < to - 1e-9).Select(n => new ToolNote(n.From - from, n.To - n.From, n.Pitch, n.Velocity))];
        return (new MidiExportTrack(clip, LiveSounds.IsDrums(LiveSounds.PlayerOf(doc, clip)), own, []), null);
    }

    /// <summary>Writes the file.</summary>
    /// <param name="tracks">The tracks.</param>
    /// <param name="project">The composition line as the first bar of the file sees it, or null.</param>
    /// <param name="bendRange">The semitones of the wheel at its end.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Write(IReadOnlyList<MidiExportTrack> tracks, ProjectInfo? project, double bendRange = 2)
    {
        double end = tracks.SelectMany(t => t.Notes).Select(n => n.Start + n.Length).DefaultIfEmpty(0).Max();
        return SmfWriter.Write(new SmfFile(1, Ppq, [Times(project, end), .. tracks.Select(t => Track(t, bendRange))]), SmfLimits.Standard);
    }

    // the tempo on every beat where it is another one, and the meter on every bar line where it is
    private static SmfTrack Times(ProjectInfo? project, double end)
    {
        List<SmfEvent> events = [];
        int tempo = 0;
        for (int beat = 0; beat == 0 || (beat < end && SongPlaces.Changes(project)); beat++)
        {
            double at = SongPlaces.TempoAt(project, SongPlaces.BarsOfQuarters(project, beat));
            int micros = Math.Clamp((int)Math.Round(60_000_000 / at), 1, 0xFFFFFF);
            if (micros == tempo) continue;
            tempo = micros;
            events.Add(new SmfEvent((long)beat * Ppq, SmfEventKind.Meta, 0, 0, 0, 0x51, [(byte)(micros >> 16), (byte)(micros >> 8), (byte)micros]));
        }

        (int Top, int Bottom) meter = default;
        for (int bar = 1; bar == 1 || (SongPlaces.Changes(project) && SongPlaces.QuartersAt(project, bar) < end); bar++)
        {
            (int Top, int Bottom) now = SongPlaces.MeterAt(project, bar);
            if (now == meter) continue;
            meter = now;
            long tick = Tick(SongPlaces.QuartersAt(project, bar));
            events.Add(new SmfEvent(tick, SmfEventKind.Meta, 0, 0, 0, 0x58, [(byte)now.Top, (byte)System.Numerics.BitOperations.Log2((uint)now.Bottom), 24, 8]));
        }

        return Ended([.. events.OrderBy(e => e.Tick)]);
    }

    private static SmfTrack Track(MidiExportTrack track, double bendRange)
    {
        int channel = track.Drums ? 9 : 0;
        // at one tick: the controllers, the ends, then the starts, so a repeated key is let go before it is struck again
        List<(long Tick, int Order, SmfEvent Event)> all = [];
        void Add(long tick, int order, SmfEventKind kind, int one, int two) => all.Add((tick, order, new SmfEvent(tick, kind, channel, one, two, null, [])));
        void Control(long tick, int number, int value)
        {
            if (number == TakeLane.Bend) Add(tick, 0, SmfEventKind.PitchBend, value & 127, value >> 7);
            else if (number is >= 0 and <= 127) Add(tick, 0, SmfEventKind.ControlChange, number, Math.Clamp(value, 0, 127));
        }

        if (track.Lanes.Any(l => l.Number == TakeLane.Bend))
        {
            int semitones = Math.Clamp((int)Math.Round(bendRange), 0, 127);
            foreach ((int number, int value) in new[] { (101, 0), (100, 0), (6, semitones), (38, 0), (101, 127), (100, 127) }) Control(0, number, value);
        }

        foreach (KeptLane lane in track.Lanes)
        {
            Control(0, lane.Number, lane.Initial);
            foreach ((double beat, int value) in lane.Points) Control(Tick(beat), lane.Number, value);
        }

        foreach (IGrouping<int, ToolNote> key in track.Notes.GroupBy(n => n.Pitch))
        {
            List<ToolNote> notes = [.. key.OrderBy(n => n.Start)];
            for (int i = 0; i < notes.Count; i++)
            {
                long start = Tick(notes[i].Start), stop = Math.Max(start + 1, Tick(notes[i].Start + notes[i].Length));
                // one key of a channel sounds once: a note ends where the same key is struck again
                if (i + 1 < notes.Count && Tick(notes[i + 1].Start) is var next && next > start) stop = Math.Min(stop, next);
                Add(start, 2, SmfEventKind.NoteOn, key.Key, Math.Clamp(notes[i].Velocity, 1, 127));
                Add(stop, 1, SmfEventKind.NoteOff, key.Key, 0);
            }
        }

        SmfEvent name = new(0, SmfEventKind.Meta, 0, 0, 0, 0x03, System.Text.Encoding.UTF8.GetBytes(track.Name));
        return Ended([name, .. all.OrderBy(e => e.Tick).ThenBy(e => e.Order).Select(e => e.Event)]);
    }

    private static SmfTrack Ended(IReadOnlyList<SmfEvent> events) =>
        new([.. events, new SmfEvent(events.Count == 0 ? 0 : events[^1].Tick, SmfEventKind.Meta, 0, 0, 0, 0x2F, [])]);

    private static long Tick(double beats) => Math.Max(0, (long)Math.Round(beats * Ppq));
}
