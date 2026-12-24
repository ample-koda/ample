using System.Text;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Midi;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What a MIDI file of a module is.</summary>
/// <param name="Bytes">The file.</param>
/// <param name="Notes">How many notes it has.</param>
/// <param name="Lost">What a MIDI file cannot say, one sentence each.</param>
public sealed record TrackerMidiFile(byte[] Bytes, int Notes, IReadOnlyList<string> Lost);

/// <summary>
/// The notes of a module as a Standard MIDI File: a track per channel and instrument, and the tempo changes of the module in the first track, so that every note starts at the time
/// it has in the module. Bends, effects and samples are not in it.
/// </summary>
public static class TrackerMidi
{
    /// <summary>The ticks of a quarter note.</summary>
    public const int Ppq = 960;

    /// <summary>Writes the file.</summary>
    /// <param name="plan">How the module plays.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The file.</returns>
    /// <exception cref="AmpleException">AMP5813: there is too much in it for a MIDI file.</exception>
    public static TrackerMidiFile Write(TrackerPlan plan, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        TrackerProjection projection = TrackerNotes.Project(plan, new TrackerNoteOptions { Ppq = 96 }, token);
        List<Tempo> tempo = TempoOf(projection.Tempo, plan.Options.SampleRate);
        List<TrackerNoteEvent> notes = Whole(TrackerNotes.Events(plan, token));
        List<SmfEvent> first = [Meta(0, 0x03, Encoding.UTF8.GetBytes(TrackerReport.Clean(plan.Module.Title)))];
        IEnumerable<SmfEvent> meters = (TrackerSongTimeline.Of(plan, 1, 1000, token)?.Meters ?? []).Select(m => MidiSongTimeline.MeterEvent(TickOf(tempo, m.Frame), m.Top, m.Bottom));
        IEnumerable<SmfEvent> tempos = tempo.Select(t => Meta(t.Tick, 0x51, [(byte)(t.Micros >> 16), (byte)(t.Micros >> 8), (byte)t.Micros]));
        first.AddRange(meters.Concat(tempos).OrderBy(e => e.Tick));
        first.Add(Meta(first[^1].Tick, 0x2F, []));
        List<SmfTrack> tracks = [new SmfTrack(first)];
        bool cents = false;
        foreach (IGrouping<(int Channel, int Instrument), TrackerNoteEvent> track in notes.GroupBy(n => (n.Channel, n.Instrument)).OrderBy(g => g.Key))
        {
            token.ThrowIfCancellationRequested();
            string name = projection.Tracks.FirstOrDefault(t => t.Channel == track.Key.Channel && t.Instrument == track.Key.Instrument)?.Name ?? $"Channel {track.Key.Channel}";
            cents |= track.Any(n => n.Cents != 0);
            tracks.Add(TrackOf(track, name, tempo));
        }

        List<string> lost = [.. projection.Losses.Select(TrackerExporter.Line)];
        if (cents) lost.Add("A MIDI note is a whole semitone: the cents of the notes are left out.");
        try
        {
            return new TrackerMidiFile(SmfWriter.Write(new SmfFile(1, Ppq, tracks), SmfLimits.Standard), notes.Count, lost);
        }
        catch (SmfFormatException ex)
        {
            throw new AmpleException("AMP5813", "The module does not fit in a MIDI file: " + ex.Message);
        }
    }

    // a piece that goes on from the one before with the same pitch is one note; with another pitch (a glide) it is a new one
    private static List<TrackerNoteEvent> Whole(IReadOnlyList<TrackerNoteEvent> pieces)
    {
        List<TrackerNoteEvent> notes = [];
        Dictionary<int, int> last = [];
        foreach (TrackerNoteEvent piece in pieces)
        {
            if (piece.Tied && last.TryGetValue(piece.Channel, out int at) && notes[at] is { } before && before.Pitch == piece.Pitch
                && before.Instrument == piece.Instrument && before.Frame + before.Frames == piece.Frame)
            {
                notes[at] = before with { Frames = before.Frames + piece.Frames };
                continue;
            }

            last[piece.Channel] = notes.Count;
            notes.Add(piece);
        }

        return notes;
    }

    private static SmfTrack TrackOf(IEnumerable<TrackerNoteEvent> notes, string name, List<Tempo> tempo)
    {
        // channel 10 of MIDI is for drums, so the channels of the module go around it
        List<(long Tick, int Order, SmfEvent Event)> events = [];
        int pan = int.MinValue;
        foreach (TrackerNoteEvent note in notes)
        {
            int channel = (note.Channel - 1) % 15;
            if (channel >= 9) channel++;
            long on = TickOf(tempo, note.Frame), off = Math.Max(on + 1, TickOf(tempo, note.Frame + note.Frames));
            if (note.Pan != pan)
            {
                pan = note.Pan;
                int value = Math.Clamp(64 + (int)Math.Round(pan * 0.64, MidpointRounding.AwayFromZero), 0, 127);
                events.Add((on, 1, Channel(on, SmfEventKind.ControlChange, channel, 10, value)));
            }

            int pitch = Math.Clamp(note.Pitch, 0, 127);
            events.Add((on, 2, Channel(on, SmfEventKind.NoteOn, channel, pitch, Math.Clamp(note.Velocity, 1, 127))));
            events.Add((off, 0, Channel(off, SmfEventKind.NoteOff, channel, pitch, 0)));
        }

        // a note that ends where the next begins ends first
        List<SmfEvent> all = [Meta(0, 0x03, Encoding.UTF8.GetBytes(TrackerReport.Clean(name))), .. events.OrderBy(e => e.Tick).ThenBy(e => e.Order).Select(e => e.Event)];
        all.Add(Meta(all[^1].Tick, 0x2F, []));
        return new SmfTrack(all);
    }

    // a tempo event stands on a whole tick, so its frame is where that tick really is: nothing adds up over a long module
    private static List<Tempo> TempoOf(IReadOnlyList<(long Frame, int TempoTenThousandths, int RowsPerBeat)> steps, int rate)
    {
        List<Tempo> all = [];
        foreach ((long frame, int written, _) in steps)
        {
            int micros = (int)Math.Clamp(Math.Round(600_000_000_000.0 / Math.Max(1, written), MidpointRounding.AwayFromZero), 1, 0xFF_FFFF);
            double perFrame = Ppq * 1_000_000.0 / ((double)rate * micros);
            if (all.Count == 0)
            {
                all.Add(new Tempo(0, 0, micros, perFrame));
                continue;
            }

            Tempo before = all[^1];
            if (before.Micros == micros) continue;
            long tick = TickOf(all, frame);
            Tempo now = new(before.Frame + ((tick - before.Tick) / before.PerFrame), tick, micros, perFrame);
            if (tick == before.Tick) all[^1] = now;
            else all.Add(now);
        }

        return all.Count > 0 ? all : [new Tempo(0, 0, 500_000, Ppq * 2.0 / rate)];
    }

    private static long TickOf(List<Tempo> tempo, long frame)
    {
        int low = 0, high = tempo.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (tempo[middle].Frame <= frame) low = middle;
            else high = middle - 1;
        }

        Tempo at = tempo[low];
        return Math.Max(at.Tick, at.Tick + (long)Math.Round((frame - at.Frame) * at.PerFrame, MidpointRounding.AwayFromZero));
    }

    private static SmfEvent Meta(long tick, byte type, byte[] payload) => new(tick, SmfEventKind.Meta, 0, 0, 0, type, payload);

    private static SmfEvent Channel(long tick, SmfEventKind kind, int channel, int a, int b) => new(tick, kind, channel, a, b, null, []);

    private readonly record struct Tempo(double Frame, long Tick, int Micros, double PerFrame);
}
