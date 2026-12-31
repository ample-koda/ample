using System.IO;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The transport of one sound for a view (the song, a block on its own, the sequencer, the Playlist, a preview), on the one <see cref="StudioAudioOutput"/>: the calls of
/// the old <c>AudioPlayer</c> (play, pause, resume, stop, position, length, peaks) plus a loop region on the audio clock and <see cref="SwapTo"/>, the seamless swap of a
/// rebuilt take at the next loop return, bar line or at once (plan/native-studio-fuse.md 6.5). Called from the UI thread. The sound is read through a
/// <see cref="StreamView"/>, so the caller's stream may be read by others at the same time; the caller keeps it alive until it is replaced or the player stops.
/// </summary>
public sealed class TakePlayer : IDisposable
{
    /// <summary>The crossfade of a swap.</summary>
    public static readonly TimeSpan SwapFade = TimeSpan.FromMilliseconds(10);

    /// <summary>The time a new take gets to be read ahead before it takes over.</summary>
    public static readonly TimeSpan SwapLead = TimeSpan.FromMilliseconds(150);

    /// <summary>The name of the player of the song: it goes with a clock that is followed.</summary>
    public const string SongName = "song";

    private readonly StudioAudioOutput output;
    private TakeVoice? voice;
    private (TimeSpan From, TimeSpan To)? loop;
    private float volume = 1f;
    private readonly List<(Stream Source, TakeStream Reader)> readers = [];
    private readonly List<Stream> released = [];

    /// <summary>Initializes a new instance of the <see cref="TakePlayer"/> class.</summary>
    /// <param name="name">A name for diagnostics.</param>
    /// <param name="output">The output; null for the shared one.</param>
    public TakePlayer(string name = "player", StudioAudioOutput? output = null)
    {
        Name = name;
        this.output = output ?? StudioAudioOutput.Shared;
    }

    /// <summary>When a swapped take takes over.</summary>
    public enum SwapPoint
    {
        /// <summary>After the lead time.</summary>
        Now,

        /// <summary>At the next bar line (inside the loop when one is set).</summary>
        Bar,

        /// <summary>When the loop comes round (its start); without a loop the next bar line.</summary>
        LoopReturn,
    }

    /// <summary>Gets the name.</summary>
    public string Name { get; }

    /// <summary>Gets or sets the device id: it is set on the shared output and used when that opens next.</summary>
    public string DeviceId
    {
        get => output.DeviceId;
        set => output.DeviceId = value ?? AudioDevices.Default;
    }

    /// <summary>Gets whether something is loaded and can be resumed.</summary>
    public bool Loaded => voice is not null;

    /// <summary>Gets whether it plays now (false when paused or played to its end).</summary>
    public bool Playing => voice is { Playing: true } v && !v.Finished;

    /// <summary>Gets whether the sound has played to its end.</summary>
    public bool Finished => voice?.Finished ?? false;

    /// <summary>Gets whether a swap waits for its boundary.</summary>
    public bool Swapping => voice?.Swapping ?? false;

    /// <summary>Gets the swaps that took over so far.</summary>
    public long Swaps => voice?.Swaps ?? 0;

    /// <summary>Gets where the take that waits comes in, or null when none waits.</summary>
    public TimeSpan? SwapsAt => voice is { Swapping: true } v ? TimeSpan.FromSeconds(swapsAt / (double)v.SampleRate) : null;

    private long swapsAt;

    /// <summary>Gives what happened to the swaps since the last call, for the log.</summary>
    /// <returns>The lines, oldest first.</returns>
    public IReadOnlyList<string> SwapLines() => voice is { } v ? v.Trace.Drain(Name, v.SampleRate) : [];

    /// <summary>Notes that the clock stood still while this counted as playing (<see cref="StallWatch"/>).</summary>
    public void NoteStall()
    {
        if (voice is { } v) v.Stalled();
    }

    /// <summary>Gets the underruns of the take that plays (a feeder that could not keep up).</summary>
    public long Underruns => voice?.Underruns ?? 0;

    /// <summary>Gets or sets the listening volume of this player (0 to 1); it never changes the sound itself.</summary>
    public float Volume
    {
        get => volume;
        set
        {
            volume = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
            if (voice is { } v) v.Gain = volume;
        }
    }

    /// <summary>Gets the peak of the left channel of the last buffer (0 when nothing plays).</summary>
    public float PeakLeft => Playing ? voice!.PeakLeft : 0f;

    /// <summary>Gets the peak of the right channel of the last buffer.</summary>
    public float PeakRight => Playing ? voice!.PeakRight : 0f;

    /// <summary>Gets the larger peak of the last buffer.</summary>
    public float CurrentPeak => Math.Max(PeakLeft, PeakRight);

    /// <summary>Gets the length of what is loaded.</summary>
    public TimeSpan Length => voice?.Length ?? TimeSpan.Zero;

    /// <summary>Gets or sets where it plays (clamped to the sound).</summary>
    public TimeSpan Position
    {
        get
        {
            if (released.Count > 0) Collect();
            if (voice is not { } v) return TimeSpan.Zero;
            if (!v.IsSong || v.Finished) return v.Position;
            return TimeSpan.FromSeconds(MidiLive.SongSpeed.Shared.PlaceOf(v.Position.TotalSeconds, loop is { } l ? (l.From.TotalSeconds, l.To.TotalSeconds) : null));
        }
        set
        {
            if (voice is not { } v) return;
            TimeSpan at = value < TimeSpan.Zero ? TimeSpan.Zero : value > v.Length ? v.Length : value;
            v.Seek(Frames(at, v.SampleRate));
        }
    }

    /// <summary>Gets the loop region, or null.</summary>
    public (TimeSpan From, TimeSpan To)? Loop => loop;

    /// <summary>Plays a seekable WAV stream from a place (what played before stops).</summary>
    /// <param name="wav">The sound; the caller keeps it alive.</param>
    /// <param name="from">Where to start.</param>
    /// <exception cref="InvalidOperationException">No sound device could be opened.</exception>
    public void Play(Stream wav, TimeSpan from)
    {
        ArgumentNullException.ThrowIfNull(wav);
        Start(new WaveFileReader(new StreamView(wav)), from, wav);
    }

    /// <summary>Plays a seekable sound (a WAV, MP3 or other reader) from a place; the player owns the reader from now on.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="from">Where to start.</param>
    /// <exception cref="InvalidOperationException">No sound device could be opened.</exception>
    public void Play(WaveStream sound, TimeSpan from)
    {
        ArgumentNullException.ThrowIfNull(sound);
        Start(sound, from, null);
    }

    // source: the stream of the caller that the sound is read from. It is noted as read, like that of a take that is swapped in: without this ReleaseWhenDone closed the first take while it still
    // played up to the swap, its last half second came from the ring and then it was silent (issue 14)
    private void Start(WaveStream sound, TimeSpan from, Stream? source)
    {
        Stop();
        (int rate, int channels) = output.ProbeFormat();
        TakeStream stream = new(sound, rate, channels, Name);
        if (source is not null) readers.Add((source, stream));
        TakeVoice made = new(stream, Name) { Gain = volume, IsSong = Name == SongName };
        ApplyLoop(made, stream);
        made.Seek(Frames(from, stream.SampleRate));
        made.Playing = true;
        bool added;
        try
        {
            added = output.Add(made);
        }
        catch
        {
            // the device or a listener failed after the voice went into the mix: it must not stay there and read a stream that the caller closes
            output.Remove(made);
            made.Close();
            throw;
        }

        if (!added)
        {
            made.Close();
            throw new InvalidOperationException("No sound device could be opened.");
        }

        voice = made;
    }

    /// <summary>
    /// Swaps a new take in while the old one plays on: it takes over at the chosen point at the same place in the music, with a short crossfade. Nothing loaded:
    /// it plays at <paramref name="from"/>.
    /// </summary>
    /// <param name="wav">The new sound; the caller keeps it alive.</param>
    /// <param name="point">When it takes over.</param>
    /// <param name="barSeconds">The length of a bar (for <see cref="SwapPoint.Bar"/>), 0 when unknown.</param>
    /// <param name="from">Where to start when nothing is loaded.</param>
    /// <param name="nextBar">The first bar line at or after a time, in a song whose bars are not all as long (instead of <paramref name="barSeconds"/>), or null.</param>
    /// <param name="loopWholeTake">The loop is the whole take (the step loop, F7): the new take loops over its own length, which may differ from the old one.</param>
    public void SwapTo(Stream wav, SwapPoint point, double barSeconds, TimeSpan from = default, bool loopWholeTake = false, Func<double, double>? nextBar = null)
    {
        ArgumentNullException.ThrowIfNull(wav);
        if (voice is not { } v || v.Finished)
        {
            Play(wav, voice is null ? from : Position);
            return;
        }

        if (output.ProbeFormat() is var now && (now.Rate != v.SampleRate || now.Channels != v.Channels))
        {
            // the device has another rate or other channels since this take started: the two takes count other frames, so no boundary means the same in both. The new one starts at the same place
            Play(wav, Position);
            return;
        }

        TakeStream next = Open(wav);
        int rate = next.SampleRate;
        long lead = Frames(SwapLead, rate);
        long loopFrom = loop is { } l ? Frames(l.From, rate) : 0, loopTo = loop is { } k ? Frames(k.To, rate) : 0;
        long at = v.PositionFrames;
        long boundary = point switch
        {
            SwapPoint.LoopReturn when loopTo > loopFrom => loopFrom,
            SwapPoint.Now => at + lead,
            _ when nextBar is not null => TakeVoice.InLoop((long)Math.Round(nextBar((at + lead) / (double)rate) * rate), loopFrom, loopTo),
            _ => TakeVoice.NextBoundary(at, barSeconds > 0 ? barSeconds * rate : 0, lead, loopFrom, loopTo),
        };
        if (loopTo <= loopFrom) boundary = TakeVoice.InTake(boundary, at + lead, v.LengthFrames, next.LengthFrames);
        v.Trace.Note(SwapEvent.Asked, at, boundary, v.LengthFrames, next.LengthFrames);
        ((long From, long To)? frames, (TimeSpan From, TimeSpan To)? kept) = LoopOfSwap(loop, loopWholeTake, next.LengthFrames, rate);
        if (frames is { } f) next.SetLoop(f.From, f.To);
        loop = kept;   // the old take plays its own loop to the return; the new one loops as this says from there on

        next.Seek(boundary);
        swapsAt = boundary;
        v.SwapTo(next, boundary, (int)Frames(SwapFade, rate));
    }

    /// <summary>
    /// The loop of a take swapped in (F7, the step loop): the region it loops in frames (null: none) and the loop the player keeps for later. With
    /// <paramref name="wholeTake"/> the new take loops over its own length, which may differ from the old one's; else the region stays.
    /// </summary>
    /// <param name="loop">The loop now.</param>
    /// <param name="wholeTake">The loop is the whole take.</param>
    /// <param name="nextFrames">The length of the new take.</param>
    /// <param name="rate">Its rate.</param>
    /// <returns>The frames to loop in the new take, and the loop to keep.</returns>
    internal static ((long From, long To)? Frames, (TimeSpan From, TimeSpan To)? Kept) LoopOfSwap((TimeSpan From, TimeSpan To)? loop, bool wholeTake, long nextFrames, int rate)
    {
        if (loop is not { } l || l.To <= l.From) return (null, loop);
        if (wholeTake && nextFrames > 0) return ((0, nextFrames), (TimeSpan.Zero, TimeSpan.FromSeconds(nextFrames / (double)rate)));
        return ((Frames(l.From, rate), Frames(l.To, rate)), loop);
    }

    /// <summary>Sets a loop region on the audio clock (null: none). It applies to a take swapped in later too.</summary>
    /// <param name="region">The region.</param>
    public void SetLoop((TimeSpan From, TimeSpan To)? region)
    {
        (TimeSpan From, TimeSpan To)? wanted = region is { } r && r.To > r.From ? r : null;
        if (wanted == loop) return;
        loop = wanted;
        if (voice is { } v)
        {
            long from = loop is { } l ? Frames(l.From, v.SampleRate) : 0, to = loop is { } k ? Frames(k.To, v.SampleRate) : 0;
            v.SetLoop(from, to);
        }
    }

    /// <summary>Plays on from where it stands (from the start when it had ended).</summary>
    public void Resume()
    {
        if (voice is not { } v) return;
        if (v.Finished) v.Seek(loop is { } l ? Frames(l.From, v.SampleRate) : 0);
        v.Playing = true;
        output.Add(v);
    }

    /// <summary>Pauses (the place stays).</summary>
    public void Pause()
    {
        if (voice is { } v) v.Playing = false;
    }

    /// <summary>Stops and lets go of the sound (the output closes when nothing else plays).</summary>
    public void Stop()
    {
        if (voice is not { } v) return;
        voice = null;
        output.Remove(v);
        v.Close();
    }

    /// <summary>
    /// Hands a stream back that this player read (a take that was swapped out): it is closed as soon as no reader of this player uses it any more, so a take that still fades
    /// out is never closed under it.
    /// </summary>
    /// <param name="source">The stream, or null.</param>
    public void ReleaseWhenDone(Stream? source)
    {
        if (source is null) return;
        released.Add(source);
        Collect();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Stop();
        Collect();
    }

    private static long Frames(TimeSpan t, int rate) => (long)Math.Round(t.TotalSeconds * rate);

    private TakeStream Open(Stream wav)
    {
        Collect();
        (int rate, int channels) = output.ProbeFormat();
        TakeStream made = new(new WaveFileReader(new StreamView(wav)), rate, channels, Name);
        readers.Add((wav, made));
        return made;
    }

    private void Collect()
    {
        readers.RemoveAll(r => r.Reader.IsClosed);
        for (int i = released.Count - 1; i >= 0; i--)
        {
            Stream s = released[i];
            if (readers.Any(r => ReferenceEquals(r.Source, s))) continue;
            released.RemoveAt(i);
            s.Dispose();
        }
    }

    private void ApplyLoop(TakeVoice v, TakeStream s)
    {
        if (loop is not { } l) return;
        v.SetLoop(Frames(l.From, s.SampleRate), Frames(l.To, s.SampleRate));
    }
}
