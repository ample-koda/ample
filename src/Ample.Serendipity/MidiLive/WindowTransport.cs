using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>What the transport asks of the window: the state it shows and the acts of its buttons.</summary>
public sealed record TransportHooks
{
    /// <summary>Gets whether the song plays now (not paused).</summary>
    public required Func<bool> Playing { get; init; }

    /// <summary>Gets whether a playback is loaded, playing or paused: only then a place can be chosen in it.</summary>
    public required Func<bool> Loaded { get; init; }

    /// <summary>Gets whether the sound of the song is being made again (an edit, a hand-over, another block): it goes on by itself.</summary>
    public Func<bool> Remaking { get; init; } = () => false;

    /// <summary>Gets the song that plays, or null.</summary>
    public Func<object?> Song { get; init; } = () => null;

    /// <summary>Gets whether a take is recorded.</summary>
    public required Func<bool> Recording { get; init; }

    /// <summary>Gets the tempo.</summary>
    public required Func<double> Tempo { get; init; }

    /// <summary>Gets the composition line of what plays: in a song with later tempos or meters it says where a second is in beats, and the tempo there.</summary>
    public Func<Ample.Language.ProjectInfo?> Map { get; init; } = () => null;

    /// <summary>Gets the position in seconds that the player has rendered up to.</summary>
    public required Func<double> Seconds { get; init; }

    /// <summary>Gets how long the output takes until a rendered place is heard, in seconds.</summary>
    public Func<double> Latency { get; init; } = () => 0;

    /// <summary>Gets what Play does (build and play, or play on after a pause).</summary>
    public required Action Play { get; init; }

    /// <summary>Gets what Stop does.</summary>
    public required Action Stop { get; init; }

    /// <summary>Gets what the record button does.</summary>
    public required Action Record { get; init; }

    /// <summary>Gets what jumps to a place, in seconds.</summary>
    public required Action<double> SeekSeconds { get; init; }
}

/// <summary>
/// The play controls of the Studio for the buttons of a device and MIDI start and stop. A place that is chosen while nothing is loaded is kept: the playback goes
/// there when it starts. <see cref="PositionBeats"/> is the place that is <b>heard</b>: the rendered place less the latency of the output. <see cref="Changed"/>
/// is raised once for every play, stop, pause and seek, also the ones of the window's own buttons and slider; the wrap of a loop is no change. On the window's
/// thread.
/// </summary>
/// <param name="hooks">The window.</param>
public sealed class WindowTransport(TransportHooks hooks) : IStudioTransport
{
    private (bool Playing, bool Recording, double Tempo) shown;
    private double? pending;
    private bool jumping;

    /// <inheritdoc/>
    public event Action? Changed;

    /// <inheritdoc/>
    public bool IsPlaying => hooks.Playing();

    /// <inheritdoc/>
    public bool IsRecording => hooks.Recording();

    /// <inheritdoc/>
    public bool IsRemaking => hooks.Remaking();

    /// <inheritdoc/>
    public object? Song => hooks.Song();

    /// <summary>Gets how many times the person jumped.</summary>
    public int JumpCount { get; private set; }

    /// <inheritdoc/>
    int? IStudioTransport.Jumps => JumpCount;

    /// <inheritdoc/>
    public double Tempo => Map is { } map ? SongPlaces.TempoAt(map, SongPlaces.BarsAt(map, Math.Max(0, HeardSeconds)))
        : hooks.Tempo() is var bpm and > 0 ? bpm : 120;

    /// <inheritdoc/>
    public double PositionBeats => Math.Max(0, HeardBeats);

    /// <summary>Gets the heard place, below 0 while a song that just started is not heard yet (the clock that goes out waits for it).</summary>
    public double HeardBeats => pending ?? BeatsAt(HeardSeconds);

    private double HeardSeconds => hooks.Seconds() - (IsPlaying ? hooks.Latency() : 0);

    // only a song whose tempo or meter changes has one
    private Ample.Language.ProjectInfo? Map => hooks.Map() is { } project && SongPlaces.Changes(project) ? project : null;

    private double BeatsAt(double seconds) => Map is { } map && seconds >= 0 ? SongPlaces.QuartersAt(map, SongPlaces.BarsAt(map, seconds)) : seconds * Tempo / 60;

    /// <inheritdoc/>
    public void Play()
    {
        if (!IsPlaying) hooks.Play();
        Refresh();
    }

    /// <inheritdoc/>
    public void Stop()
    {
        pending = null;
        hooks.Stop();
        Refresh();
    }

    /// <inheritdoc/>
    public void ToggleRecord()
    {
        hooks.Record();
        Refresh();
    }

    /// <inheritdoc/>
    public void Seek(double beats)
    {
        double to = double.IsFinite(beats) ? Math.Max(0, beats) : 0;
        JumpCount++;
        if (hooks.Loaded()) Jump(to);
        else pending = to > 0 ? to : null;
        Changed?.Invoke();
    }

    /// <summary>The window calls this when the person jumped to another place (the slider, the ruler, a key).</summary>
    public void Moved()
    {
        if (jumping) return;
        JumpCount++;
        Changed?.Invoke();
    }

    /// <summary>The window calls this when its state may have changed (each time it shows the transport).</summary>
    public void Refresh()
    {
        (bool, bool, double) now = (IsPlaying, IsRecording, Tempo);
        if (now == shown) return;
        shown = now;
        if (shown.Playing && pending is { } to)
        {
            pending = null;
            Jump(to);
        }

        Changed?.Invoke();
    }

    // the window tells every jump, also this one: it is told once
    private void Jump(double beats)
    {
        jumping = true;
        try
        {
            hooks.SeekSeconds(Map is { } map ? SongPlaces.SecondsAt(map, SongPlaces.BarsOfQuarters(map, beats)) : beats * 60 / Tempo);
        }
        finally
        {
            jumping = false;
        }
    }
}

/// <summary>Start, stop, continue and the song position of a device, as acts of the transport. On the window's thread.</summary>
/// <param name="transport">The transport.</param>
public sealed class TransportMessages(IStudioTransport transport)
{
    private double from;   // where continue goes on

    /// <summary>Does what a message says.</summary>
    /// <param name="kind">Start, continue, stop or the song position; anything else does nothing.</param>
    /// <param name="value">The song position in sixteenth notes.</param>
    public void Apply(LiveMidiKind kind, int value)
    {
        switch (kind)
        {
            case LiveMidiKind.Start:
                from = 0;
                transport.Seek(0);
                transport.Play();
                break;
            case LiveMidiKind.Continue when !transport.IsPlaying:
                transport.Seek(from);
                transport.Play();
                break;
            case LiveMidiKind.Stop when transport.IsPlaying:
                from = transport.PositionBeats;
                transport.Stop();
                break;
            case LiveMidiKind.SongPosition:
                from = value / 4.0;
                if (transport.IsPlaying) transport.Seek(from);
                break;
        }
    }
}

/// <summary>
/// The transport as a take needs it. A take subtracts the latency of the live output from every note itself, so its clock may not have that latency taken off
/// already: this place is the heard place plus that latency. With one output it is the rendered place; when the song and the clicks leave through two outputs it
/// still makes the correction exactly once, and a click made now is heard together with the song.
/// </summary>
/// <param name="transport">The transport of the window.</param>
/// <param name="outputLatency">The latency the take subtracts, in seconds.</param>
public sealed class TakeTransport(WindowTransport transport, Func<double> outputLatency) : IStudioTransport
{
    /// <inheritdoc/>
    public event Action? Changed
    {
        add => transport.Changed += value;
        remove => transport.Changed -= value;
    }

    /// <inheritdoc/>
    public bool IsPlaying => transport.IsPlaying;

    /// <inheritdoc/>
    public bool IsRecording => transport.IsRecording;

    /// <inheritdoc/>
    public bool IsRemaking => transport.IsRemaking;

    /// <inheritdoc/>
    public int? Jumps => transport.JumpCount;

    /// <inheritdoc/>
    public object? Song => transport.Song;

    /// <inheritdoc/>
    public double Tempo => transport.Tempo;

    /// <inheritdoc/>
    public double PositionBeats => IsPlaying ? transport.HeardBeats + (outputLatency() * Tempo / 60) : transport.PositionBeats;

    /// <inheritdoc/>
    public void Play() => transport.Play();

    /// <inheritdoc/>
    public void Stop() => transport.Stop();

    /// <inheritdoc/>
    public void ToggleRecord() => transport.ToggleRecord();

    /// <inheritdoc/>
    public void Seek(double beats) => transport.Seek(beats);
}

/// <summary>The loop the playback goes round in, for a take: every lap of it is a layer. Pure.</summary>
public static class TakeLoop
{
    /// <summary>The loop in beats of the song.</summary>
    /// <param name="built">Whether a built song plays in the player.</param>
    /// <param name="loopOn">Whether the loop of the player is on.</param>
    /// <param name="region">The region in seconds, or null for the whole song.</param>
    /// <param name="songSeconds">The length of the built song.</param>
    /// <param name="fuseSeconds">The length of the take Fuse goes round in, or 0 when Fuse does not play or does not loop.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="map">The composition line of what plays, for a song with later tempos or meters.</param>
    /// <returns>The first and the last beat, or null when nothing goes round.</returns>
    public static (double From, double To)? Of(
        bool built, bool loopOn, (double From, double To)? region, double songSeconds, double fuseSeconds, double tempo, Ample.Language.ProjectInfo? map = null)
    {
        double Beat(double at) => SongPlaces.Changes(map) ? SongPlaces.QuartersAt(map, SongPlaces.BarsAt(map, at)) : at * tempo / 60;
        (double From, double To)? seconds = built ? (loopOn ? region ?? (0, songSeconds) : null) : fuseSeconds > 0 ? (0, fuseSeconds) : null;
        return seconds is { } s && s.To > s.From && tempo > 0 ? (Beat(s.From), Beat(s.To)) : null;
    }
}
