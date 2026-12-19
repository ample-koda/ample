using System.Globalization;
using System.Text;

namespace Ample.Plugins.Standard;

/// <summary>
/// The notes a person plays on a live plugin instrument, kept as a clip when recording is on: each note with the song frame that was heard when the key went down
/// (the position of the audio clock, not the frame the plugin renders ahead), its length and its velocity. Called from the thread of the MIDI device, never from
/// the audio thread.
/// </summary>
public sealed class LiveNoteLog
{
    private readonly object gate = new();
    private readonly List<(long Frame, bool On, int Pitch, int Velocity)> events = [];

    /// <summary>Gets or sets a value indicating whether the notes are kept.</summary>
    public bool Recording { get; set; }

    /// <summary>Keeps a key press or release when recording is on.</summary>
    /// <param name="frame">The song frame that is heard now.</param>
    /// <param name="on">True for a key down, false for a key up.</param>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">The velocity of a key down.</param>
    public void Add(long frame, bool on, int pitch, int velocity)
    {
        if (!Recording) return;
        lock (gate) events.Add((frame, on, pitch, velocity));
    }

    /// <summary>Forgets what was kept.</summary>
    public void Clear()
    {
        lock (gate) events.Clear();
    }

    /// <summary>Starts or stops keeping notes; starting forgets what an earlier take kept.</summary>
    /// <param name="on">True to record the notes that are played from now on.</param>
    public void SetRecording(bool on)
    {
        if (on && !Recording) Clear();
        Recording = on;
    }

    /// <summary>Gets the notes kept so far as the text of a structured notes parameter (<c>bar:beat:length:pitch:velocity</c>, beats from the bar start).</summary>
    /// <param name="samplesPerBar">The frames of a bar of the song.</param>
    /// <param name="beatsPerBar">The quarter notes in a bar.</param>
    /// <param name="openEnd">The frame at which a note that is still held ends.</param>
    /// <returns>The entries separated by a space; a note over a bar line is cut at it and the pieces after the first are marked <c>tie</c>; empty when nothing was kept.</returns>
    public string ClipText(int samplesPerBar, double beatsPerBar, long openEnd)
    {
        if (samplesPerBar < 1 || beatsPerBar <= 0) return string.Empty;
        long barMicro = (long)Math.Round(beatsPerBar * 1_000_000);
        StringBuilder text = new();
        int tieId = 0;
        foreach ((long start, long length, int pitch, int velocity) in Clip(openEnd))
        {
            long at = Math.Max(0, start), end = at + length;
            bool first = true;
            while (at < end)
            {
                long bar = at / samplesPerBar, barEnd = (bar + 1) * samplesPerBar;
                long piece = Math.Min(end, barEnd) - at;
                long beat = Math.Min(barMicro - 1, (at - (bar * samplesPerBar)) * barMicro / samplesPerBar);
                long span = Math.Clamp(piece * barMicro / samplesPerBar, 1, barMicro - beat);
                if (text.Length > 0) text.Append(' ');
                text.Append(bar + 1).Append(':').Append(Micro(beat)).Append(':').Append(Micro(span)).Append(':')
                    .Append(Math.Clamp(pitch, 0, 127)).Append(':').Append(Math.Clamp(velocity, 1, 127));
                if (!first) text.Append(";tie=").Append(tieId);
                else if (end > barEnd) text.Append(";tie=").Append(tieId);
                first = false;
                at += piece;
            }

            if (end > ((start / samplesPerBar) + 1) * samplesPerBar) tieId++;
        }

        return text.ToString();
    }

    private static string Micro(long microbeats)
    {
        string fraction = (microbeats % 1_000_000).ToString("D6", CultureInfo.InvariantCulture).TrimEnd('0');
        string whole = (microbeats / 1_000_000).ToString(CultureInfo.InvariantCulture);
        return fraction.Length == 0 ? whole : whole + "." + fraction;
    }

    /// <summary>Gets the notes kept so far as a clip: a key still down ends at <paramref name="openEnd"/>.</summary>
    /// <param name="openEnd">The frame at which a note that is still held ends.</param>
    /// <returns>The notes by start frame: start, length in frames, pitch and velocity.</returns>
    public List<(long Start, long Length, int Pitch, int Velocity)> Clip(long openEnd)
    {
        List<(long Start, long Length, int Pitch, int Velocity)> notes = [];
        Dictionary<int, (long Start, int Velocity)> down = [];
        lock (gate)
        {
            foreach ((long frame, bool on, int pitch, int velocity) in events)
            {
                if (on)
                {
                    if (down.Remove(pitch, out (long Start, int Velocity) again)) notes.Add((again.Start, Math.Max(1, frame - again.Start), pitch, again.Velocity));
                    down[pitch] = (frame, velocity);
                }
                else if (down.Remove(pitch, out (long Start, int Velocity) held))
                {
                    notes.Add((held.Start, Math.Max(1, frame - held.Start), pitch, held.Velocity));
                }
            }
        }

        foreach ((int pitch, (long start, int velocity)) in down) notes.Add((start, Math.Max(1, openEnd - start), pitch, velocity));
        return [.. notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch)];
    }
}
