namespace Ample.Serendipity.MidiLive;

/// <summary>Where the song is, at a moment.</summary>
/// <param name="Playing">Whether it plays.</param>
/// <param name="Beats">The position in quarter notes at <paramref name="Ticks"/>.</param>
/// <param name="Bpm">The tempo.</param>
/// <param name="Ticks">The moment.</param>
/// <param name="Jump">Counts the starts and the jumps (a seek, a loop): another number means that the position did not simply go on.</param>
/// <param name="Frequency">The ticks in a second.</param>
public sealed record SongPlace(bool Playing, double Beats, double Bpm, long Ticks, int Jump, double Frequency)
{
    /// <summary>The position at another moment, at this tempo.</summary>
    /// <param name="ticks">The moment.</param>
    /// <returns>Quarter notes.</returns>
    public double At(long ticks) => Playing ? Beats + ((ticks - Ticks) / Frequency * Bpm / 60) : Beats;
}

/// <summary>
/// The position of the song as an even clock. The players tell where they are some tens of times a second and in steps of their buffers; this runs on between
/// two of those, goes a tenth of the difference towards each one, and jumps when the difference is more than 60 ms (a seek, a loop). Pure: the time comes with
/// each call.
/// </summary>
/// <param name="frequency">The ticks in a second (<see cref="System.Diagnostics.Stopwatch.Frequency"/>).</param>
public sealed class MidiSongClock(double frequency)
{
    /// <summary>A difference over this many seconds is a jump.</summary>
    public const double JumpSeconds = 0.06;

    /// <summary>
    /// After a rebuild the song can come back a little off its place: up to this many quarter notes the clock goes there by itself, without a stop.
    /// </summary>
    public const double CatchUpBeats = 1;

    private SongPlace place = new(false, 0, 120, 0, 0, frequency);
    private bool returns;   // the sound was made again and is not on its place yet
    private int? jumps;   // the jumps of the person that were seen
    private bool moved;   // the person jumped while the sound was made again

    /// <summary>Gets the last place (any thread).</summary>
    public SongPlace Place => Volatile.Read(ref place);

    /// <summary>
    /// The transport says where it is. While its sound is made again (an edit, a hand-over) nobody stopped: the clock runs on at the last tempo, and when the song is
    /// heard again it goes to that place without a stop. A jump of the person in between is a jump.
    /// </summary>
    /// <param name="transport">The transport.</param>
    /// <param name="beats">The position that is heard, in quarter notes; below 0 while the start is not heard yet.</param>
    /// <param name="bpm">The tempo.</param>
    /// <param name="ticks">Now.</param>
    public void Observe(IStudioTransport transport, double beats, double bpm, long ticks)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (transport.Jumps != jumps)
        {
            moved = place.Playing && jumps is not null;
            jumps = transport.Jumps;
        }

        if (place.Playing && transport.IsRemaking)
        {
            returns = true;
            if (!transport.IsPlaying) return;   // no place is known: the last one goes on
        }

        if (place.Playing && transport.IsPlaying && returns)
        {
            double off = beats - place.At(ticks);
            if (moved || !double.IsFinite(off) || Math.Abs(off) > CatchUpBeats)
            {
                returns = false;
            }
            else
            {
                if (!transport.IsRemaking && Math.Abs(off) * 60 / place.Bpm <= JumpSeconds) returns = false;
                double tempo = double.IsFinite(bpm) && bpm > 0 ? Math.Clamp(bpm, 10, 1000) : place.Bpm;
                Volatile.Write(ref place, new SongPlace(true, place.At(ticks) + (off * 0.1), tempo, ticks, place.Jump, frequency));
                return;
            }
        }

        moved = false;
        returns = false;
        Observe(transport.IsPlaying, beats, bpm, ticks);
    }

    /// <summary>The player says where it is.</summary>
    /// <param name="playing">Whether it plays.</param>
    /// <param name="beats">The position in quarter notes; below 0 while the start is not heard yet.</param>
    /// <param name="bpm">The tempo.</param>
    /// <param name="ticks">Now.</param>
    public void Observe(bool playing, double beats, double bpm, long ticks)
    {
        SongPlace was = place;
        double tempo = double.IsFinite(bpm) && bpm > 0 ? Math.Clamp(bpm, 10, 1000) : was.Bpm;
        double at = double.IsFinite(beats) ? beats : was.Beats;
        SongPlace next;
        if (!playing) next = new SongPlace(false, at, tempo, ticks, was.Jump, frequency);
        else if (!was.Playing) next = new SongPlace(true, at, tempo, ticks, was.Jump + 1, frequency);
        else
        {
            double expected = was.At(ticks), off = at - expected;
            bool jump = Math.Abs(off) * 60 / tempo > JumpSeconds;
            next = new SongPlace(true, jump ? at : expected + (off * 0.1), tempo, ticks, jump ? was.Jump + 1 : was.Jump, frequency);
        }

        Volatile.Write(ref place, next);
    }
}

/// <summary>
/// The clock of one port: 24 in a quarter note, with start, continue, stop and the song position. A song that starts at its beginning sends start; anywhere else the
/// position of the next sixteenth note goes out and the device goes on exactly there. While the song stands still the clock keeps running at its tempo, so an
/// arpeggiator keeps its speed. Pure: it is asked with the time and gives the bytes.
/// </summary>
/// <param name="send">Gets the bytes of each message.</param>
public sealed class ClockOut(ClockOut.Sender send)
{
    /// <summary>The clocks in a quarter note.</summary>
    public const int PerBeat = 24;

    /// <summary>The highest song position a message can hold, in sixteenth notes.</summary>
    public const int LastPosition = 16_383;

    private bool running;
    private bool waiting;   // the position went out; continue follows at that sixteenth note
    private int jump;
    private long next;   // the clock that is sent next, counted from the start of the song
    private double idle = double.NaN;   // when the next clock goes out while the song stands still

    /// <summary>Takes a message.</summary>
    /// <param name="message">The bytes.</param>
    public delegate void Sender(ReadOnlySpan<byte> message);

    /// <summary>Sends what is due.</summary>
    /// <param name="place">Where the song is.</param>
    /// <param name="now">Now, with the delay of the port taken off.</param>
    public void Run(SongPlace place, long now)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (!place.Playing)
        {
            if (running) End();
            Idle(place, now);
            return;
        }

        double beats = place.At(now);
        if (running && !waiting && (beats * PerBeat) - next > PerBeat) running = Stop();   // more than a beat late (the PC stood still): the position is sent again
        if (!running || jump != place.Jump)
        {
            if (running) running = Stop();
            if (beats < 0) return;   // the port is late on purpose and the song only just started
            Begin(beats);
            jump = place.Jump;
        }

        while (next <= beats * PerBeat)
        {
            if (waiting) Send(0xFB);
            waiting = false;
            Send(0xF8);
            next++;
        }
    }

    /// <summary>The port is not used any more: a device that runs is stopped.</summary>
    public void End()
    {
        if (running) Stop();
        running = false;
        idle = double.NaN;
    }

    private void Begin(double beats)
    {
        running = true;
        idle = double.NaN;
        if (beats < 0.25)
        {
            // the player is seen a moment after it started: the clocks of that moment follow at once
            Send(0xFA);
            waiting = false;
            next = 0;
            return;
        }

        int sixteenth = (int)Math.Min(LastPosition, Math.Ceiling((beats * 4) - 0.001));
        send([0xF2, (byte)(sixteenth & 0x7F), (byte)(sixteenth >> 7)]);
        waiting = true;
        next = Math.Max(sixteenth * 6L, (long)Math.Ceiling((beats * PerBeat) - 0.001));   // past the last position the device goes on from there
    }

    private bool Stop()
    {
        Send(0xFC);
        waiting = false;
        return false;
    }

    private void Idle(SongPlace place, long now)
    {
        double step = place.Frequency * 60 / (place.Bpm * PerBeat);
        if (double.IsNaN(idle) || now - idle > step * PerBeat) idle = now;
        while (idle <= now)
        {
            Send(0xF8);
            idle += step;
        }
    }

    private void Send(byte status) => send([status]);
}

/// <summary>
/// The tempo and the state of a clock that comes in. The tempo is the time of the last two quarter notes together, so an uneven clock (a USB device sends in
/// steps of a millisecond) still gives a steady number. Pure; not for two threads at once.
/// </summary>
/// <param name="frequency">The ticks in a second.</param>
public sealed class ClockIn(double frequency)
{
    private const int Window = 48;
    private readonly long[] seen = new long[Window + 1];
    private int count;
    private long last = long.MinValue;
    private double bpm = double.NaN;

    /// <summary>Gets the tempo, or null until a quarter note of clocks came in. Any thread may ask.</summary>
    public double? Bpm => Volatile.Read(ref bpm) is var now && double.IsNaN(now) ? null : now;

    /// <summary>A clock came in.</summary>
    /// <param name="ticks">When.</param>
    public void Tick(long ticks)
    {
        if (count > 0 && ticks - last > frequency / 2) Reset();   // a clock slower than 5 bpm is a clock that stopped
        seen[count % seen.Length] = ticks;
        count++;
        Volatile.Write(ref last, ticks);
        int spans = Math.Min(count - 1, Window);
        if (spans < ClockOut.PerBeat) return;
        long first = seen[(count - 1 - spans) % seen.Length];
        if (ticks > first) Volatile.Write(ref bpm, 60 * frequency * spans / (ClockOut.PerBeat * (double)(ticks - first)));
    }

    /// <summary>Whether the clock runs.</summary>
    /// <param name="now">Now.</param>
    /// <returns>False when nothing came in for half a second.</returns>
    public bool Runs(long now) => Volatile.Read(ref last) is var at && at != long.MinValue && now - at <= frequency / 2;

    /// <summary>Starts again (another port, a gap).</summary>
    public void Reset()
    {
        count = 0;
        Volatile.Write(ref last, long.MinValue);
        Volatile.Write(ref bpm, double.NaN);
    }
}
