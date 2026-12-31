using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using MixCurves = Ample.Audio.Engine.ChannelCurves;   // Perform has a type of the same name, and this file is also built without it

namespace Ample.Serendipity.Playback;

/// <summary>
/// What feeds a live chain (W1/W5): a take, or a live mix of other chains. It hands out the engine's integers, one run between jumps at a time, with the take
/// frame of the run's first frame, so the twins above it follow the song.
/// </summary>
public interface IFuseInput
{
    /// <summary>Gets the channels.</summary>
    int Channels { get; }

    /// <summary>Gets a take under this input, or null when nothing under it is a take (a live instrument).</summary>
    TakeStream? FirstTake { get; }

    /// <summary>Gets the rate of the frames.</summary>
    int SampleRate { get; }

    /// <summary>Gets the frames that can be read before the next possible jump (the audio thread).</summary>
    /// <returns>The frames; 0 when nothing is ready.</returns>
    int Contiguous();

    /// <summary>Gets the take frame the next pull starts at, or -1 when nothing is ready.</summary>
    /// <returns>The frame.</returns>
    long NextFrame();

    /// <summary>
    /// Asks for float samples (ample 2, before the first pull): an input that makes float samples (a float take, a float sum, a chain that ends in a float
    /// block) gives them from now on as float bit patterns in the same integers (<see cref="FloatBits"/>) and returns true; an input that makes 16-bit
    /// samples returns false and keeps giving integers. Only a reader that reads float in the build asks (a mixer, bus or volume of ample 2, a master of a
    /// float mix), so an ample 1 chain never carries floats.
    /// </summary>
    /// <returns>Whether the samples are float bit patterns from now on.</returns>
    bool GiveFloat() => false;

    /// <summary>Writes the next frames (interleaved integers) and moves on.</summary>
    /// <param name="into">The samples.</param>
    /// <param name="frames">How many frames are wanted.</param>
    /// <returns>The frames written.</returns>
    int Pull(Span<int> into, int frames);

    /// <summary>Takes a seek that was asked for (the audio thread).</summary>
    void ReadyNow();

    /// <summary>Gets the take frame a lap starts at (Z60): the start of the loop, so a wrap there is a lap and not a jump; 0 when it loops over all of it.</summary>
    long LapStart => 0;

    /// <summary>Retires every take under this input.</summary>
    void RetireAll();

    /// <summary>Moves to a take frame before the chain plays (the UI thread; W13): a take seeks, a live instrument plays up to it silently.</summary>
    /// <param name="frame">The take frame.</param>
    void SeekTo(long frame);
}

/// <summary>An input that pulls other live chains (a mixer, a send, a join, a chain played ahead): what walks a tree goes on through them.</summary>
internal interface IBranched
{
    /// <summary>Gets the chains under it.</summary>
    IReadOnlyList<FuseChainVoice> Voices { get; }

    /// <summary>Gets the ring of each chain that a worker plays ahead, or null for one that is pulled here.</summary>
    IReadOnlyList<FuseBranch?> Rings { get; }

    /// <summary>Gets whether every chain has frames ready.</summary>
    /// <returns>True when a pull finds frames.</returns>
    bool Ready();
}

/// <summary>A take as the input of a chain: its floats back to the engine's 16-bit integers.</summary>
/// <param name="take">The take.</param>
/// <param name="maxFrames">The largest pull.</param>
public sealed class TakeInput(TakeStream take, int maxFrames = 16384) : IFuseInput
{
    private readonly float[] floats = new float[maxFrames * take.Channels];
    private bool givesFloat;   // a float take to a reader of floats: the build's floats as float bit patterns, not 16-bit steps
    private long owed;   // Z110: frames given as silence on the audio thread that the take still has to skip, so it keeps its time
    private long next;   // the take frame after the last frame given (counts the silence)
    private bool gone;   // the take is let go of and what it had is played (Gone)
    private bool fresh = true;   // after a seek, until the take gave frames: a short read waits (the warm-up needs the real frames), as before

    /// <summary>
    /// Gets or sets a value indicating whether other inputs play beside it in a sum, which goes on without it: the frames it misses are then counted right after a seek too.
    /// Set before it plays. Alone, a take that was not read yet waits, and nothing of it is lost.
    /// </summary>
    public bool Beside { get; set; }

    /// <summary>Gets the frames this input gave as silence because the take had not read ahead far enough (Z110), and skipped once they came.</summary>
    public long Padded { get; private set; }

    /// <inheritdoc/>
    public int Channels => take.Channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => take;

    /// <inheritdoc/>
    public int SampleRate => take.SampleRate;

    /// <inheritdoc/>
    public int Contiguous()
    {
        if (Owing()) return Run();
        return Gone() ? AtEnd ? 0 : Run() : take.Contiguous();
    }

    /// <inheritdoc/>
    public long NextFrame() => Owing() || Gone() ? next : take.NextFrame() is var at and >= 0 ? at : CanPad ? next : -1;

    // the frames of silence in one run: a chunk, and not over the end of the loop, or of a take without one
    private int Run() => (int)Math.Max(1, Math.Min(TakeStream.ChunkFrames, Left()));

    private long Left() => take.LoopEnd > 0 ? ToLoopEnd(next) : Math.Max(0, take.LengthFrames - next);

    // whether the take cannot be read any more and what it had read is played: from here on it is silence that keeps its place, on every thread, or the sum it plays in would wait for it
    private bool Gone()
    {
        if (gone) return true;   // for good, until a jump: a read that was under way when the take was let go of can still put a chunk in the ring
        if (!take.IsRetired || take.Contiguous() > 0) return false;
        gone = true;
        // it never gave a frame since the last jump: from where it was asked to play, unless silence was given in its place (Beside): that is counted in next
        if (fresh && owed == 0) next = take.PlayedFrame;
        fresh = false;
        owed = 0;
        return true;
    }

    // a take without a loop ends where it always did
    private bool AtEnd => Left() == 0;

    // whether a short read is given as silence here (Z110): on the audio thread, once the take gave frames since the last seek, or beside others in a sum
    private bool CanPad => (!fresh || Beside) && !FuseWorkers.MayWait && !take.Ended;

    // whether the take is behind what was given: it skips what it can first; true while it still owes frames
    private bool Owing()
    {
        if (owed <= 0) return false;
        owed -= take.Skip((int)Math.Min(owed, int.MaxValue));
        return owed > 0;
    }

    // the frames from a take frame to the end of the take's loop (a jump happens only there)
    private long ToLoopEnd(long frame) => take.LoopEnd > 0 ? Math.Max(1, take.LoopEnd - frame) : long.MaxValue;

    // the take frame after some frames from another, over the take's loop
    private long After(long frame, int frames)
    {
        long to = frame + frames;
        long start = take.LoopStart, end = take.LoopEnd;
        return end > start && to >= end ? start + ((to - end) % (end - start)) : to;
    }

    /// <inheritdoc/>
    public long LapStart => take.LoopEnd > 0 ? take.LoopStart : 0;

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = take.IsFloat;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int n = Math.Min(frames, floats.Length / take.Channels);
        Span<float> f = floats.AsSpan(0, n * take.Channels);
        f.Clear();
        bool owing = Owing();
        // a thread that may wait (a worker, a warm-up, a test) reads the take itself when the feeder is late, as it fills a ring: without it a sum would hear silence here,
        // and the take would stay behind the other inputs by those frames
        if (!owing && FuseWorkers.MayWait) take.FillNow();
        if (Gone())
        {
            int silent = (int)Math.Min(n, Left());
            into[..(silent * take.Channels)].Clear();
            next = After(next, silent);
            return silent;
        }

        long first = owing ? next : take.NextFrame() is var at and >= 0 ? at : next;
        int got = owing ? 0 : take.ReadAdd(f, n);
        if (got > 0) fresh = false;
        // the 16-bit step a block reads from a take (FloatTake.Round: halves away from zero); a 16-bit take comes back as it is
        if (givesFloat) f[..(Math.Max(0, got) * take.Channels)].CopyTo(FloatBits.As(into));
        else for (int i = 0; i < got * take.Channels; i++) into[i] = FloatTake.Round(f[i]);
        got = Math.Max(0, got);
        if (got < n && CanPad)
        {
            // Z110: the audio thread never waits, and a short read padded by the chain above left the take behind for good: the rest is silence
            // here, counted as frames, and the take skips as many once they are there
            int rest = (int)Math.Min(n - got, ToLoopEnd(After(first, got)));
            into.Slice(got * take.Channels, rest * take.Channels).Clear();
            owed += rest;
            Padded += rest;
            got += rest;
        }

        if (first >= 0) next = After(first, got);
        return got;
    }

    /// <inheritdoc/>
    public void ReadyNow() => take.ReadyNow();

    /// <inheritdoc/>
    public void RetireAll() => take.Retire();

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        owed = 0;
        fresh = true;
        gone = false;
        next = take.LengthFrames > 0 ? ((frame % take.LengthFrames) + take.LengthFrames) % take.LengthFrames : 0;   // Z67: its own loop
        take.Seek(next);
    }
}

/// <summary>
/// A live instrument as the input of a chain (W16, W18): it plays its notes from the take's start and loops over the take's length, as a take does; no take is read.
/// </summary>
/// <param name="instrument">The instrument.</param>
/// <param name="rate">The rate it plays at.</param>
/// <param name="channels">The channels of the chain.</param>
/// <param name="notes">The notes it plays (the take of the block that makes them), or null when it plays from its own text: a knob makes its twin again from them.</param>
public sealed class InstrumentInput(Ample.Audio.Streaming.IStreamingInstrument first, int rate, int channels, byte[]? notes = null) : IFuseInput
{
    private Ample.Audio.Streaming.IStreamingInstrument instrument = first;
    private bool givesFloat;   // a twin of a float take (ample 2, takes float) to a reader of floats: the build's floats as float bit patterns

    /// <summary>Gets the frames a twin made again fades in over, beside the one it replaces (10 ms at 48 kHz; plan/pulse-live P2, as an effect twin in P1).</summary>
    public const int FadeFrames = 480;

    private Ample.Audio.Streaming.IStreamingInstrument? retuned;   // a twin of new values that waits for the audio thread
    private Ample.Audio.Streaming.IStreamingInstrument? fadingOut;   // the twin a swap replaced, heard less and less over FadeFrames
    private int fadeDone;
    private int[]? fadeScratch;

    /// <summary>Gets the notes the instrument plays, or null when it plays from its own text.</summary>
    public byte[]? Notes { get; internal set; } = notes;

    /// <summary>Gets the take on the key input the instrument follows (a synth 2.0 with the follow source), or null: a knob makes its twin again with it.</summary>
    public byte[]? Key { get; init; }

    /// <summary>Gets the notes and hits that cut the instrument (its choke inputs, by name), or null: a knob makes its twin again with them.</summary>
    public IReadOnlyDictionary<string, byte[]>? Cuts { get; init; }

    /// <summary>Gets the output of the block this place plays (a sequencer's lane), or null for its main sound; a retuned twin is made for the same output.</summary>
    public string? Output { get; init; }

    /// <summary>Gets what the controls of the block steer, or null: a retuned twin follows the same points.</summary>
    public SteeredValues? Steered { get; init; }

    /// <summary>
    /// Gets the blocks the <see cref="Key"/> take is made from (the key's block and every block before it), or null: a live block among them that changes while
    /// it plays would leave this twin following the old key, so the tree is made again instead (<see cref="FuseChainVoice.RetuneInstrument"/>, Renote).
    /// </summary>
    public IReadOnlySet<string>? KeyReads { get; init; }

    /// <summary>Gets how many knob turns took over from the twin that played (the sounding notes went on), and how many were swapped with a fade.</summary>
    public (int TookOver, int Faded) Turns => (Volatile.Read(ref tookOver), Volatile.Read(ref faded));

    private int tookOver;
    private int droppedRenotes;

    /// <summary>Gets how many instruments with new notes were left out at the pull because the twin that played gave other samples by then (floats or steps).</summary>
    public int DroppedRenotes => Volatile.Read(ref droppedRenotes);
    private int faded;

    /// <inheritdoc/>
    public int Channels => channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;

    /// <inheritdoc/>
    public int SampleRate => rate;

    /// <summary>Gets whether the engine gives this instrument a mono take.</summary>
    public bool Mono => instrument.Channels == 1;

    /// <summary>Gets the instrument (for live notes, W36).</summary>
    public Ample.Audio.Streaming.IStreamingInstrument Instrument => instrument;

    /// <summary>Hands a changed parameter to the twin that plays when it takes parameters while it plays (a plugin; any thread but the audio thread).</summary>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value.</param>
    /// <returns>False when the twin does not take it (it is not a plugin, or the change was dropped).</returns>
    public bool SetParam(string key, double value) => Volatile.Read(ref instrument) is Ample.Audio.Streaming.ILiveParameters twin && twin.SetParam(key, value);

    private Ample.Audio.Streaming.ISeekableInstrument? next;   // new notes that wait for the audio thread

    /// <summary>
    /// Takes an instrument made from new notes while it plays (any thread, W-9): at its next pull it goes on from the frame the old one stands at. A note that
    /// begins after that frame is heard at its own place; live notes that were held on the old one end.
    /// </summary>
    /// <param name="fresh">The instrument with the new notes; it must be able to start inside its take.</param>
    /// <returns>False when it gives other samples than the one that plays (floats against 16-bit steps): a reader of floats keeps getting floats, so the tree is
    /// made again instead.</returns>
    public bool Renote(Ample.Audio.Streaming.ISeekableInstrument fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        if (Floats(fresh) != Floats(instrument)) return false;
        if (fresh.Channels != instrument.Channels) return false;   // a clip that got a pan makes a mono sound stereo: the blocks after it were made for a mono one
        Interlocked.Exchange(ref next, fresh);
        return true;
    }

    /// <summary>
    /// Takes a twin made from new values of the block, with the same notes, while it plays (any thread but the audio thread; plan/pulse-live P2). At its next pull
    /// it takes over from the twin that plays when it can (<see cref="Ample.Audio.Streaming.IRetunableInstrument"/>: the sounding notes go on); else it starts at
    /// the same frame and fades in over <see cref="FadeFrames"/> while the old one fades out. The newest twin wins.
    /// </summary>
    /// <param name="fresh">The twin; it must never have been played, and have the channels and the length of the one that plays.</param>
    /// <returns>False when it cannot be taken (another channel count or length, or it cannot start inside its take): the tree is then made again.</returns>
    public bool Retune(Ample.Audio.Streaming.IStreamingInstrument fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        Ample.Audio.Streaming.IStreamingInstrument now = instrument;
        if (fresh.Channels != now.Channels || fresh.LengthFrames != now.LengthFrames || fresh is not Ample.Audio.Streaming.ISeekableInstrument) return false;
        if (Floats(fresh) != Floats(now)) return false;   // a reader of floats keeps getting floats
        if (fresh is Ample.Audio.Streaming.IRetunableInstrument able && !able.CanTakeOver(now)) return false;
        fadeScratch ??= new int[FadeFrames * Math.Max(1, channels)];   // made here, not on the audio thread
        Interlocked.Exchange(ref retuned, fresh);
        return true;
    }

    private void TakeNew()
    {
        if (Volatile.Read(ref next) is not null && Interlocked.Exchange(ref next, null) is { } renoted)
        {
            long at = Math.Min(instrument.Position, renoted.LengthFrames);
            if (Floats(renoted) == Floats(instrument))
            {
                // speech: the voice that plays goes on until the one with the new notes is made
                if (renoted is not Ample.Audio.Streaming.IRetunableInstrument { ComesLater: true } later || !later.TakeOver(instrument)) renoted.SkipTo(at);
                instrument = renoted;
            }
            else
            {
                droppedRenotes++;   // Renote refuses another kind; only a retune of another kind in between gets here (counted, never silent)
            }
        }

        if (Volatile.Read(ref retuned) is null || Interlocked.Exchange(ref retuned, null) is not { } fresh) return;
        if (fresh is Ample.Audio.Streaming.IRetunableInstrument twin && twin.TakeOver(instrument))
        {
            instrument = fresh;
            fadingOut = null;   // a swap that still faded: the notes it carried were carried over too
            tookOver++;
            return;
        }

        // another kind of twin (a SoundFont, a source, a value over time): the new one starts at the frame and fades in, the old one fades out (no click)
        ((Ample.Audio.Streaming.ISeekableInstrument)fresh).SkipTo(Math.Min(instrument.Position, fresh.LengthFrames));
        fadingOut = instrument;
        fadeDone = 0;
        instrument = fresh;
        faded++;
    }

    // whether a twin gives the float samples of a float take
    private static bool Floats(Ample.Audio.Streaming.IStreamingInstrument twin) => twin is Ample.Audio.Streaming.IFloatInstrument { GivesFloat: true };

    // the old twin of a swap over the first frames of a pull: out = new * k / F + old * (F - k) / F, k the frames since the swap (floats: the same mix of floats)
    private void FadeOut(Span<int> into, int frames)
    {
        if (fadingOut is not { } old || fadeScratch is not { } scratch) return;
        if (givesFloat)
        {
            FadeOutFloat(FloatBits.As(into), frames, (Ample.Audio.Streaming.IFloatInstrument)old, FloatBits.As(scratch.AsSpan()));
            return;
        }

        int n = Math.Min(frames, FadeFrames - fadeDone);
        if (old.Position >= old.LengthFrames || n <= 0)
        {
            fadingOut = null;
            return;
        }

        n = (int)Math.Min(n, old.LengthFrames - old.Position);
        Span<int> was = scratch.AsSpan(0, n * channels);
        old.Render(was, n, channels);
        for (int f = 0; f < n; f++)
        {
            long k = fadeDone + f;
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                into[i] = (int)(((into[i] * k) + (was[i] * (FadeFrames - k))) / FadeFrames);
            }
        }

        fadeDone += n;
        if (fadeDone >= FadeFrames) fadingOut = null;
    }

    private void FadeOutFloat(Span<float> into, int frames, Ample.Audio.Streaming.IFloatInstrument old, Span<float> scratch)
    {
        int n = Math.Min(frames, FadeFrames - fadeDone);
        if (old.Position >= old.LengthFrames || n <= 0)
        {
            fadingOut = null;
            return;
        }

        n = (int)Math.Min(n, old.LengthFrames - old.Position);
        Span<float> was = scratch[..(n * channels)];
        old.RenderFloat(was, n, channels);
        for (int f = 0; f < n; f++)
        {
            float k = (fadeDone + f) / (float)FadeFrames;
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                into[i] = (into[i] * k) + (was[i] * (1 - k));
            }
        }

        fadeDone += n;
        if (fadeDone >= FadeFrames) fadingOut = null;
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        // the voices play up to the frame without being heard, so the place is exact (a note that began before it sounds on as it would)
        fadingOut = null;
        long target = instrument.LengthFrames > 0 ? ((frame % instrument.LengthFrames) + instrument.LengthFrames) % instrument.LengthFrames : 0;   // Z67
        // a twin that finds its place itself (its voices from the notes and their age) does so exactly; only one that says it cannot plays from the start up to
        // it (a seek of Transcendence to 3:00 played every instrument from bar 1 here: 7.7 s of silence, 2026-12-16)
        if (instrument is Ample.Audio.Streaming.ISeekableInstrument seekable && (seekable.SkipTo(target) || seekable.WalkTo(target))) return;
        // a program that plays on its own time goes there itself (a plugin was asked for the whole song up to the place: 5 to 10 s of silence at 3:50)
        if (instrument is Ample.Audio.Streaming.IPlacedInstrument placed && placed.BeginAt(target)) return;
        instrument.Restart();
        int[] scratch = new int[4096 * channels];
        while (instrument.Position < target) instrument.Render(scratch, (int)Math.Min(4096, target - instrument.Position), channels);
    }

    /// <inheritdoc/>
    public int Contiguous() => (int)Math.Clamp(instrument.LengthFrames - instrument.Position, 1, 4096);

    /// <inheritdoc/>
    /// <remarks>A twin of a float take gives its floats (ample 2, takes float: the synth 2.0); every other twin gives the engine's integers.</remarks>
    public bool GiveFloat() => givesFloat = Floats(instrument);

    /// <inheritdoc/>
    /// <remarks>Z57: at the end of a lap the next pull starts the next one, so the next frame is 0, not the length (a lap is then told apart from a jump).</remarks>
    public long NextFrame() => instrument.Position >= instrument.LengthFrames ? 0 : instrument.Position;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        TakeNew();
        if (instrument.Position >= instrument.LengthFrames) instrument.Restart();   // the loop over the take's length
        int n = (int)Math.Min(frames, instrument.LengthFrames - instrument.Position);
        if (givesFloat) ((Ample.Audio.Streaming.IFloatInstrument)instrument).RenderFloat(FloatBits.As(into)[..(n * channels)], n, channels);
        else instrument.Render(into, n, channels);
        FadeOut(into, n);
        return n;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
    }

    /// <inheritdoc/>
    public void RetireAll() => LetGo();

    /// <summary>Ends a walk of the instrument to a far place (any thread): the ring that waits for it is let go.</summary>
    internal void LetGo() => (Volatile.Read(ref instrument) as Ample.Audio.Streaming.ISeekableInstrument)?.LetGo();
}

/// <summary>
/// A live chain that a worker plays ahead of the chain above it, as the only input: a sound at the bottom of the whole tree that the audio thread must not make itself (a tracker:
/// its lanes share one player under a lock, and it saves states while it plays). The samples are the chain's.
/// </summary>
public sealed class AheadInput : IFuseInput, IBranched
{
    private readonly FuseChainVoice[] voice;
    private readonly FuseBranch?[] ring;
    private readonly bool floats;
    private bool givesFloat;

    /// <summary>Initializes a new instance of the <see cref="AheadInput"/> class.</summary>
    /// <param name="inner">The chain; from now on only its worker pulls it.</param>
    /// <param name="workers">The pool, or null: it is pulled here.</param>
    public AheadInput(FuseChainVoice inner, FuseWorkers? workers)
    {
        ArgumentNullException.ThrowIfNull(inner);
        floats = inner.GiveFloat();   // before the ring fills: it carries what the chain gives
        voice = [inner];
        ring = [FuseBranch.For(inner, workers)];
        Channels = inner.Channels;
    }

    /// <inheritdoc/>
    public IReadOnlyList<FuseChainVoice> Voices => voice;

    /// <inheritdoc/>
    public IReadOnlyList<FuseBranch?> Rings => ring;

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;

    /// <inheritdoc/>
    public int SampleRate => voice[0].Input.SampleRate;

    /// <inheritdoc/>
    public bool Ready() => ring[0]?.Ready() ?? voice[0].Ready();

    /// <inheritdoc/>
    public int Contiguous() => ring[0]?.Contiguous() ?? voice[0].Contiguous();

    /// <inheritdoc/>
    public long NextFrame() => ring[0]?.NextFrame() ?? voice[0].NextFrame();

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = floats;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int got = ring[0] is { } ahead ? ahead.Read(into, frames) : voice[0].Pull(into, frames);
        if (floats && !givesFloat) FloatBits.Round(into[..(got * Channels)]);
        return got;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
        if (ring[0] is null) voice[0].Input.ReadyNow();   // a ring's worker takes its seeks itself
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        if (ring[0] is { } ahead) ahead.RetireAll();
        else voice[0].RetireAll();
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        if (ring[0] is { } ahead) ahead.SeekTo(frame);
        else voice[0].SeekTo(frame);
    }
}

/// <summary>
/// The send block as a live sum (W61): its inputs at the same take frames, either all of them (through) or each at its send level (send: dB, -60 is
/// off, -12 when a level cannot be read), clipped where the engine writes its take.
/// </summary>
public sealed class SendSource : IFuseInput, IBranched
{
    private readonly FuseChainVoice[] inputs;
    private readonly FuseBranch?[] rings;
    private readonly int[] ports;
    private readonly bool sends;   // the send output; false: through, the plain sum
    private readonly SendMotion? motion;   // the level curves (level1 to level4)
    private readonly SteeredValues? steered;
    private readonly StreamTiming? timing;
    private Levels levels;   // the audio thread's
    private Levels? turned;   // a turn that waits for it
    private bool ran;   // whether it was pulled since it was made
    private long expected;   // the take frame after the last pull, for an input that does not say where it is
    private readonly int[] scratch;
    private readonly int[] sum;
    private readonly bool floats;
    private readonly bool[] inputFloats = [];
    private readonly float[] floatSum = [];
    private bool givesFloat;
    private readonly SilentPorts? silent;   // the lines of the Playlist that are silent now
    private SilentSet off = SilentSet.None;   // of the pull before

    /// <summary>Initializes a new instance of the <see cref="SendSource"/> class.</summary>
    /// <param name="send">The send block.</param>
    /// <param name="inputs">The chain of each input, by its port (in1 to in4).</param>
    /// <param name="sendOutput">True for the send output, false for through.</param>
    /// <param name="maxFrames">The largest pull.</param>
    /// <param name="workers">The pool that renders the heavy inputs ahead (W10), or null: every input is pulled here.</param>
    /// <param name="floats">
    /// The build writes a float take for this send (ample 3, <see cref="TakePrecision.MakesFloat(BlockNode, FloatMode)"/>): the sums are float, as <c>SendRenderer.RenderFloat</c>.
    /// </param>
    /// <param name="timing">Where the take of the block sits in the song: its curves are read on that clock; null: nothing moves.</param>
    /// <param name="silent">The inputs that are silent now (the M and S of the Playlist); null: none ever is.</param>
    public SendSource(
        BlockNode send,
        IReadOnlyDictionary<string, FuseChainVoice> inputs,
        bool sendOutput,
        int maxFrames = 16384,
        FuseWorkers? workers = null,
        bool floats = false,
        StreamTiming? timing = null,
        SilentPorts? silent = null,
        SteeredValues? steered = null)
    {
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(inputs);
        this.steered = steered;
        Func<string, string?> value = Read(name => send.Parameters.FirstOrDefault(p => p.Name == name)?.Value);
        List<(FuseChainVoice, int)> list = [];
        for (int i = 1; i <= 4; i++)
        {
            if (inputs.TryGetValue("in" + i, out FuseChainVoice? voice)) list.Add((voice, i));
        }

        Name = send.Name;
        sends = sendOutput;
        this.timing = timing;
        this.silent = silent;
        off = silent?.Now ?? SilentSet.None;
        using (steered?.Use()) motion = timing is null || !sendOutput ? null : SendMotion.Of(value, timing, out _);
        this.inputs = [.. list.Select(l => l.Item1)];
        this.floats = floats;
        if (floats) inputFloats = [.. this.inputs.Select(v => v.GiveFloat())];   // before the rings fill: a ring carries what its chain gives

        rings = [.. this.inputs.Select(v => FuseBranch.For(v, workers))];
        for (int k = 0; k < rings.Length && rings.Length > 1; k++) if (rings[k] is null) this.inputs[k].PlaysBeside();   // alone it waits, and loses nothing
        ports = [.. list.Select(l => l.Item2)];
        levels = LevelsOf(value);
        Channels = this.inputs.Length > 0 ? this.inputs[0].Channels : 2;
        scratch = new int[maxFrames * Channels];
        sum = new int[maxFrames * Channels];
        if (floats) floatSum = new float[maxFrames * Channels];
    }

    // the values with the points of what a control steers
    private Func<string, string?> Read(Func<string, string?> written) => steered?.Read(written) ?? written;

    // the Q15 level of each input, or that it follows its curve
    private sealed record Levels(int[] Inputs, bool[] Moves);

    /// <summary>Gets the name of the send block.</summary>
    public string Name { get; }

    private Levels LevelsOf(Func<string, string?> value)
    {
        string[] words = (value("levels")?.Trim().Trim('"') ?? string.Empty).Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        return new Levels(
            [.. ports.Select(k => MixCurves.StillSend(value, words, k))],
            [.. ports.Select(k => motion?.Moves(k) == true && MixCurves.IsCurve(MixChannels.Own(value, "level", k)))]);
    }

    /// <summary>Takes new levels while it plays (any thread): heard in the next buffer, as a ramp over it. Another curve makes the tree again.</summary>
    /// <param name="send">The block as it is now.</param>
    /// <param name="values">Its values, when they differ from what the block says (a knob that is dragged); null: the block's own.</param>
    public void Turn(BlockNode send, Func<string, string?>? values = null)
    {
        ArgumentNullException.ThrowIfNull(send);
        Interlocked.Exchange(ref turned, LevelsOf(Read(values ?? (name => send.Parameters.FirstOrDefault(p => p.Name == name)?.Value))));
    }

    // the level of an input at a take frame, on the way from what held before a turn
    private int LevelAt(Levels was, Levels now, int k, long frame, int f, int n)
    {
        long at = timing?.SongSample(frame) ?? frame;
        int to = now.Moves[k] ? motion!.Level(ports[k], at) : now.Inputs[k];
        if (ReferenceEquals(was, now)) return to;
        int from = was.Moves[k] ? motion!.Level(ports[k], at) : was.Inputs[k];
        return (int)(from + ((to - (long)from) * (f + 1L) / n));
    }

    // how much of an input is heard at a frame of a pull in which its line went silent or came back: a ramp, no click
    private static float Heard(bool was, bool now, int f, int n) => was == now ? (now ? 1f : 0f) : now ? (f + 1f) / n : 1f - ((f + 1f) / n);

    // the levels of this pull and the take frame it starts at, before the inputs move on
    private (Levels Was, Levels Now, long Start) Begin(int frames)
    {
        Levels was = levels, now = Interlocked.Exchange(ref turned, null) ?? was;
        if (!ran) (was, off) = (now, silent?.Now ?? SilentSet.None);   // before the first frame there is no level it could go over from
        (levels, ran) = (now, true);
        long frame = NextFrame(), start = frame < 0 ? expected : frame;
        expected = start + frames;
        return (was, now, start);
    }

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public TakeStream? FirstTake => inputs.Length > 0 ? inputs[0].Source : null;

    /// <inheritdoc/>
    public int SampleRate => inputs.Length > 0 ? inputs[0].Input.SampleRate : 48000;

    /// <inheritdoc/>
    public int Contiguous()
    {
        int least = int.MaxValue;
        for (int k = 0; k < inputs.Length; k++) least = Math.Min(least, rings[k]?.Contiguous() ?? inputs[k].Contiguous());   // a loop: the audio thread asks this (no LINQ, Z39)
        return least == int.MaxValue ? 0 : least;
    }

    /// <inheritdoc/>
    public long NextFrame() => inputs.Length == 0 ? -1 : rings[0] is { } ring ? ring.NextFrame() : inputs[0].NextFrame();

    /// <summary>Gets whether every input chain has frames ready.</summary>
    /// <returns>True when all are ready.</returns>
    public bool Ready()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (!(rings[k]?.Ready() ?? inputs[k].Ready())) return false;
        }

        return true;
    }

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = floats;

    // ample 3: the build's float sums (SendRenderer.RenderFloat): each input as the floats the build decodes (16 bits / 32768), added in float in the order of
    // the ports; send: the input times its level (Q15 / 32768, as one float) first; through: the plain sum. Nothing is clipped, a reader of 16 bits rounds once.
    private int PullFloat(Span<int> into, int frames)
    {
        int n = Math.Min(frames, scratch.Length / Channels), c = Channels;
        Span<float> acc = floatSum.AsSpan(0, n * c);
        acc.Clear();
        (Levels was, Levels now, long start) = Begin(n);
        SilentSet wasOff = off, nowOff = off = silent?.Now ?? SilentSet.None;   // read once per pull
        for (int k = 0; k < inputs.Length; k++)
        {
            Span<int> s = scratch.AsSpan(0, n * c);
            s.Clear();
            if (rings[k] is { } ring) ring.ReadInTime(s, n);   // the sum goes on by n frames whatever the ring has
            else inputs[k].Pull(s, n);
            Span<float> asFloat = FloatBits.As(s);
            bool isFloat = inputFloats[k];
            bool still = ReferenceEquals(was, now) && !now.Moves[k];
            bool wasOn = !wasOff.Has(ports[k]), nowOn = !nowOff.Has(ports[k]);
            if (!wasOn && !nowOn) continue;   // pulled, so it keeps its place
            float level = now.Inputs[k] / 32768f;
            for (int f = 0; f < n; f++)
            {
                if (sends && !still) level = LevelAt(was, now, k, start + f, f, n) / 32768f;
                for (int i = f * c; i < (f + 1) * c; i++)
                {
                    float x = isFloat ? asFloat[i] : s[i] / 32768f;
                    if (wasOn != nowOn) x *= Heard(wasOn, nowOn, f, n);
                    acc[i] += sends ? x * level : x;
                }
            }
        }

        Span<float> output = FloatBits.As(into);
        for (int i = 0; i < n * c; i++)
        {
            if (givesFloat) output[i] = acc[i];
            else into[i] = FloatTake.Round(acc[i]);
        }

        return n;
    }

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        if (floats) return PullFloat(into, frames);
        int n = Math.Min(frames, scratch.Length / Channels);
        Span<int> acc = sum.AsSpan(0, n * Channels);
        acc.Clear();
        (Levels was, Levels now, long start) = Begin(n);
        SilentSet wasOff = off, nowOff = off = silent?.Now ?? SilentSet.None;   // read once per pull
        for (int k = 0; k < inputs.Length; k++)
        {
            Span<int> s = scratch.AsSpan(0, n * Channels);
            s.Clear();
            if (rings[k] is { } ring) ring.ReadInTime(s, n);   // W10: rendered ahead on a worker; only copied here
            else inputs[k].Pull(s, n);
            bool still = ReferenceEquals(was, now) && !now.Moves[k];
            bool wasOn = !wasOff.Has(ports[k]), nowOn = !nowOff.Has(ports[k]);
            if (!wasOn && !nowOn) continue;   // pulled, so it keeps its place
            int level = now.Inputs[k];
            for (int f = 0; f < n; f++)
            {
                if (sends && !still) level = LevelAt(was, now, k, start + f, f, n);
                float heard = Heard(wasOn, nowOn, f, n);
                for (int i = f * Channels; i < (f + 1) * Channels; i++)
                {
                    int x = wasOn == nowOn ? s[i] : (int)(s[i] * heard);
                    acc[i] += sends ? (int)((long)x * level >> 15) : x;
                }
            }
        }

        for (int i = 0; i < n * Channels; i++) into[i] = FixedAudio.Clip(acc[i]);
        return n;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is null) inputs[k].Input.ReadyNow();   // a ring's worker takes its seeks itself
        }
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is { } ring) ring.RetireAll();
            else inputs[k].RetireAll();
        }
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is { } ring) ring.SeekTo(frame);
            else inputs[k].SeekTo(frame);
        }
    }

    /// <summary>Gets the ring of each input that is rendered ahead (W10), or null for one pulled here.</summary>
    public IReadOnlyList<FuseBranch?> Rings => rings;

    /// <summary>Gets the chains of the inputs.</summary>
    public IReadOnlyList<FuseChainVoice> Voices => inputs;
}

/// <summary>
/// The mixer and the bus as a live sum (W60): every input is its own live chain, pulled at the same take frames, scaled by its gain (dB), placed by its pan,
/// muted or soloed, summed in 64 bits, then the bus gain and the engine's soft limit, as the engine's mixer. Only inputs that start with the song (no placement).
/// </summary>
public sealed class MixSource : IFuseInput, IBranched
{
    private readonly FuseChainVoice[] inputs;
    private readonly FuseBranch?[] rings;
    private readonly int[] ports;
    private Levels levels;   // the audio thread's
    private Levels? turned;   // a turn that waits for it
    private bool ran;   // whether it was pulled since it was made
    private readonly Levels first;   // as the tree was made
    private readonly MixMotion? motion;   // the curves of the block: the level and the pan of an input, the gain of a bus, the fader
    private readonly SteeredValues? steered;
    private readonly StreamTiming? timing;
    private readonly bool turnsPans;
    private long expected;   // the take frame after the last pull, for an input that does not say where it is
    private readonly bool mono;
    private readonly int[] scratch;
    private readonly long[] sum;
    private readonly bool floats;   // ample 2: the sum of the build's Mixer.FloatMix, in double, no soft knee
    private readonly bool[] inputFloats = [];   // each input gives float bit patterns
    private readonly double[] floatSum = [];
    private bool givesFloat;
    private long lap;   // the lap of the inputs when the target rings on past it (RingOn), else 0
    private long ringTo;   // the target's take length: silence after the lap up to here, then the next lap; 0: none
    private long at;   // the audio thread's frame in the lap and its tail
    private readonly SilentPorts? silent;   // the lines of the Playlist that are silent now
    private SilentSet off = SilentSet.None;   // of the pull before
    private readonly BlockMeter[] meters;   // of each input after its fader: what its strip in the mixer shows

    /// <summary>
    /// What a mixer or bus block says now for the ports that play: per input its Q15 gain (0 when it is silent) and scales, or that it follows its curve; and the whole mix. A value that is turned
    /// while the song has a curve there stands still until the curve is said again (<see cref="CurveTurns"/>, a recording).
    /// </summary>
    private sealed record Levels(int[] Inputs, bool[] LevelMoves, int[] Lefts, int[] Rights, bool[] PanMoves, long Bus, bool Muted, int? StillGain, int? StillFader)
    {
        public bool WholeMoves => !Muted && (StillGain is null || StillFader is null);
    }

    // the values with the points of what a control steers
    private Func<string, string?> Read(Func<string, string?> written) => steered?.Read(written) ?? written;

    // the levels, pans, mutes and solos of the ports that play, and a bus's gain, mute and fader
    private Levels LevelsOf(string type, Func<string, string?> Value)
    {
        string[] Words(string? text, string fallback) => (text ?? fallback).Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] gainWords = Words(Value("gains"), "0 0 0 0"), pans = Words(Value("pan"), "c"), mutes = Words(Value("mutes"), string.Empty), solos = Words(Value("solos"), string.Empty);
        bool On(string[] list, int k) => k - 1 < list.Length && list[k - 1].Equals("on", StringComparison.OrdinalIgnoreCase);
        bool anySolo = Enumerable.Range(1, MixChannels.SoloTop(ports.Length == 0 ? 0 : ports.Max())).Any(k => On(solos, k));
        bool Silent(int k) => On(mutes, k) || (anySolo && !On(solos, k));
        bool Curve(string kind, int k) => MixCurves.IsCurve(MixChannels.Own(Value, kind, k));
        int[] each = [.. ports.Select(k => Silent(k)
            ? 0
            : FixedAudio.GainFromCentiDb(MixChannels.Own(Value, "gain", k) is not null ? MixCurves.StillLevel(Value, k) : k - 1 < gainWords.Length
                ? Ample.Language.Decibels.Hundredths(gainWords[k - 1], 0) : 0))];
        (int Left, int Right)[] scales = [.. ports.Select(k => MixCurves.Scales(PanOf(MixChannels.Own(Value, "pan", k) ?? (k - 1 < pans.Length ? pans[k - 1] : null))))];
        bool bus = type == "bus";
        int? gain = !bus ? 32768 : motion?.GainMoves == true && MixCurves.IsCurve(Value("gain")) ? null : FixedAudio.GainFromCentiDb(Ample.Language.Decibels.Hundredths(Value("gain"), 0));
        int? fader = motion?.FaderMoves == true && MixCurves.IsCurve(Value("fader")) ? null : MixFader.Fixed(Value("fader"), Value("fader-curve")) ?? 32768;
        return new Levels(
            each,
            [.. ports.Select(k => !Silent(k) && motion?.LevelMoves(k) == true && Curve("gain", k))],
            [.. scales.Select(p => p.Left)],
            [.. scales.Select(p => p.Right)],
            [.. ports.Select(k => motion?.PanMoves(k) == true && Curve("pan", k))],
            BusLevel(type, Value),
            bus && Value("mute")?.Trim().Trim('"') == "on",
            gain,
            fader);
    }

    // a pan in hundredths: l, c, r or a number from -32 to 32; a curve gives the centre here
    private static int PanOf(string? text) => text?.ToLowerInvariant() switch
    {
        null or "c" or "centre" or "center" => 0,
        "l" or "left" => -(PanTable.Range * 100),
        "r" or "right" => PanTable.Range * 100,
        var n => Math.Clamp(Ample.Language.Decibels.Hundredths(n, 0), -(PanTable.Range * 100), PanTable.Range * 100),
    };

    // the gain of an input, its two scales, and the gain of the whole mix at a sample of the song
    private long GainAt(Levels at, int k, long sample) => at.LevelMoves[k] ? motion!.Level(ports[k], sample) : at.Inputs[k];

    private long LeftAt(Levels at, int k, long sample) => at.PanMoves[k] ? motion!.Left(ports[k], sample) : at.Lefts[k];

    private long RightAt(Levels at, int k, long sample) => at.PanMoves[k] ? motion!.Right(ports[k], sample) : at.Rights[k];

    private long WholeAt(Levels at, long sample) => at.WholeMoves ? motion!.Whole(sample, at.StillGain, at.StillFader) : at.Bus;

    // an input at a take frame: what holds now, or on the way to it from what held before the turn
    private (long Gain, long Left, long Right) At(Levels was, Levels now, int k, long frame, int f, int n, bool wasOn, bool nowOn)
    {
        long at = Sample(frame);
        (long gain, long left, long right) = (nowOn ? GainAt(now, k, at) : 0, LeftAt(now, k, at), RightAt(now, k, at));
        return ReferenceEquals(was, now) && wasOn == nowOn
            ? (gain, left, right)
            : (Ramp(wasOn ? GainAt(was, k, at) : 0, gain, f, n), Ramp(LeftAt(was, k, at), left, f, n), Ramp(RightAt(was, k, at), right, f, n));
    }

    // whether the line of an input is heard, before and in this pull
    private bool On(SilentSet silentThen, int k) => !silentThen.Has(ports[k]);

    private long Bus(Levels was, Levels now, long frame, int f, int n)
    {
        long whole = now.WholeMoves ? WholeAt(now, Sample(frame)) : now.Bus;
        return ReferenceEquals(was, now) ? whole : Ramp(was.WholeMoves ? WholeAt(was, Sample(frame)) : was.Bus, whole, f, n);
    }

    // the places of the inputs as the tree was made, where a turned pan cannot be heard
    private Levels Placed(Levels made) => turnsPans ? made : made with { Lefts = first.Lefts, Rights = first.Rights, PanMoves = first.PanMoves };

    // a turn: a ramp over this buffer, no click
    private static long Ramp(long from, long to, int f, int n) => from == to ? to : from + ((to - from) * (f + 1L) / n);

    // the song sample of the next frame the sum gives
    private long Here()
    {
        long frame = NextFrame();
        return frame < 0 ? expected : frame;
    }

    private long Sample(long frame) => timing?.SongSample(frame) ?? frame;

    /// <summary>The Q15 gain of the whole mix: a bus's gain and mute, times the fader of a bus or mixer, as the build (Renderers.Mixer.Faded).</summary>
    /// <param name="type">mixer or bus.</param>
    /// <param name="Value">The block's values.</param>
    /// <returns>The gain, 32768 for a mixer without a fader.</returns>
    internal static long BusLevel(string type, Func<string, string?> Value)
    {
        bool bus = type == "bus";
        bool muted = bus && Value("mute")?.Trim().Trim('"') == "on";
        long level = bus ? (muted ? 0 : FixedAudio.GainFromCentiDb(Ample.Language.Decibels.Hundredths(Value("gain"), 0))) : 32768;
        // one that moves is read per sample (WholeAt)
        int fader = MixFader.Fixed(Value("fader"), Value("fader-curve")) ?? 32768;
        return fader == 32768 ? level : level * fader / 32768;
    }

    /// <summary>Gets the name of the mixer or bus block.</summary>
    public string Name { get; }

    /// <summary>
    /// Takes new levels of the block while it plays (any thread): gains, pans, mutes, solos, the fader, a bus's gain and mute. The mixer sums after the rings, so they are heard in
    /// the next buffer, as a ramp over it. Channels and another curve are not taken: those make the tree again.
    /// </summary>
    /// <param name="mixer">The block as it is now.</param>
    /// <param name="values">Its values, when they differ from what the block says (a knob that is dragged); null: the block's own.</param>
    public void Turn(BlockNode mixer, Func<string, string?>? values = null)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        Interlocked.Exchange(ref turned, Placed(LevelsOf(mixer.Type, Read(values ?? (name => mixer.Parameters.FirstOrDefault(p => p.Name == name)?.Value)))));
    }

    /// <summary>Initializes a new instance of the <see cref="MixSource"/> class.</summary>
    /// <param name="mixer">The mixer or bus block (its gains, pans, mutes, solos, channels, and a bus's gain and mute).</param>
    /// <param name="inputs">The chain of each input, by its port (in1 up to in512).</param>
    /// <param name="maxFrames">The largest pull.</param>
    /// <param name="workers">The pool that renders the heavy inputs ahead (W10), or null: every input is pulled here.</param>
    /// <param name="floatTakes">The song asks for float takes (<c>takes float</c>): a mixer or bus sums in float (<see cref="FloatTake.Makes(string, bool, FloatMode)"/>).</param>
    /// <param name="timing">Where the take of the block sits in the song: its curves are read on that clock; null: nothing moves.</param>
    /// <param name="turnsPans">Whether a pan that is turned is heard: false for a tree that gives one side for both, where only a new tree can place an input.</param>
    /// <param name="silent">The inputs that are silent now (the M and S of the Playlist); null: none ever is.</param>
    public MixSource(
        BlockNode mixer,
        IReadOnlyDictionary<string, FuseChainVoice> inputs,
        int maxFrames = 16384,
        FuseWorkers? workers = null,
        bool floatTakes = false,
        StreamTiming? timing = null,
        bool turnsPans = true,
        SilentPorts? silent = null,
        SteeredValues? steered = null)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        ArgumentNullException.ThrowIfNull(inputs);
        this.steered = steered;
        Func<string, string?> value = Read(name => mixer.Parameters.FirstOrDefault(p => p.Name == name)?.Value);
        List<(FuseChainVoice, int)> list = [];
        int top = MixChannels.Top(mixer);   // the inputs that exist: 16, or more when the block has more
        for (int k = 1; k <= top; k++)
        {
            if (inputs.TryGetValue("in" + k, out FuseChainVoice? voice)) list.Add((voice, k));
        }

        this.timing = timing;
        this.turnsPans = turnsPans;
        this.silent = silent;
        off = silent?.Now ?? SilentSet.None;
        using (steered?.Use()) motion = timing is null ? null : MixMotion.Of(mixer.Type, value, timing, out _, top);   // what it cannot follow never comes here (FuseChain.MixInputs plays the take)
        this.inputs = [.. list.Select(l => l.Item1)];
        floats = FloatTake.Makes(mixer.Type, false, floatTakes);
        if (floats)
        {
            inputFloats = [.. this.inputs.Select(v => v.GiveFloat())];   // before the rings fill: a ring carries what its chain gives
            floatSum = new double[maxFrames * (this.inputs.Length > 0 ? this.inputs[0].Channels : 2)];
        }

        rings = [.. this.inputs.Select(v => FuseBranch.For(v, workers, this.inputs.Length))];
        for (int k = 0; k < rings.Length && rings.Length > 1; k++) if (rings[k] is null) this.inputs[k].PlaysBeside();   // alone it waits, and loses nothing
        Name = mixer.Name;
        ports = [.. list.Select(l => l.Item2)];
        meters = [.. ports.Select(_ => new BlockMeter())];   // made with the sum: the audio thread only writes its peaks
        levels = LevelsOf(mixer.Type, value);
        first = levels;
        mono = value("channels")?.Trim().Trim('"') == "mono";
        Channels = this.inputs.Length > 0 ? this.inputs[0].Channels : 2;
        scratch = new int[maxFrames * Channels];
        sum = new long[maxFrames * Channels];
    }

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public TakeStream? FirstTake => inputs.Length > 0 ? inputs[0].Source : null;

    /// <inheritdoc/>
    public int SampleRate => inputs.Length > 0 ? inputs[0].Input.SampleRate : 48000;

    /// <inheritdoc/>
    public int Contiguous()
    {
        int least = int.MaxValue;
        if (ringTo > 0 && at >= lap) return (int)Math.Max(1, Math.Min(4096, ringTo - at));   // the tail: silence, no input is asked
        for (int k = 0; k < inputs.Length; k++) least = Math.Min(least, rings[k]?.Contiguous() ?? inputs[k].Contiguous());
        return least == int.MaxValue ? 0 : ringTo > 0 ? (int)Math.Max(1, Math.Min(least, lap - at)) : least;
    }

    /// <inheritdoc/>
    public long NextFrame() => inputs.Length == 0 ? -1 : ringTo > 0 && at >= lap ? at : rings[0] is { } ring ? ring.NextFrame() : inputs[0].NextFrame();

    /// <summary>Gets whether every input chain has frames ready.</summary>
    /// <returns>True when all are ready.</returns>
    public bool Ready()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (!(rings[k]?.Ready() ?? inputs[k].Ready())) return false;
        }

        return true;
    }

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = floats;

    /// <summary>Gets the lap of the sum: the target's take length when it rings on past the inputs (<see cref="RingOn"/>), else the longest lap of its inputs.</summary>
    public long LoopFrames => ringTo > 0 ? ringTo : FuseChainVoice.LongestLap(inputs);

    /// <summary>
    /// The sum under a target whose take is longer than the inputs' lap (Z99 for a sum: the master's tail with <c>tail on</c>, made over the song and the tail
    /// bars and cut where it is quiet): after the lap the sum gives silence up to the target's length, so the live blocks after it ring out as the build's, then
    /// the next lap starts. Called before the sum plays; a target that is not longer changes nothing.
    /// </summary>
    /// <param name="targetFrames">The length of the target's take, in frames of the tree.</param>
    /// <returns>True when the sum rings on.</returns>
    public bool RingOn(long targetFrames)
    {
        long own = FuseChainVoice.LongestLap(inputs);
        if (own <= 0 || targetFrames <= own) return false;
        lap = own;
        ringTo = targetFrames;
        at = 0;
        return true;
    }

    // the frames the sum may give from here in one run: up to the end of the lap, or of the tail
    private int Room(int frames) => ringTo <= 0 ? frames : (int)Math.Min(frames, (at < lap ? lap : ringTo) - at);

    // after a run of frames: on into the tail, and from its end to the next lap
    private void Moved(int frames)
    {
        if (ringTo <= 0) return;
        at += frames;
        if (at >= ringTo) at = 0;
    }

    // ample 2: the build's float mix (Renderers.cs, Mixer.FloatMix): each input as the floats the build decodes, times one factor (Q15 gain times Q15 pan
    // scale), summed in double in the order of the ports; the mean of both sides for channels mono; times the bus gain; no soft knee (the master limits)
    private int PullFloat(Span<int> into, int frames)
    {
        int n = Math.Min(frames, scratch.Length / Channels), c = Channels;
        Span<double> acc = floatSum.AsSpan(0, n * c);
        acc.Clear();
        Levels was = levels, now = Interlocked.Exchange(ref turned, null) ?? was;
        if (!ran) (was, off) = (now, silent?.Now ?? SilentSet.None);   // before the first frame there is no level it could go over from
        (levels, ran) = (now, true);
        SilentSet wasOff = off, nowOff = off = silent?.Now ?? SilentSet.None;   // read once per pull
        long start = Here();   // before the inputs move on
        expected = start + n;
        for (int k = 0; k < inputs.Length; k++)
        {
            Span<int> s = scratch.AsSpan(0, n * c);
            s.Clear();
            if (rings[k] is { } ring) ring.ReadQuietly(s, n);
            else inputs[k].Pull(s, n);
            Span<float> asFloat = FloatBits.As(s);
            bool isFloat = inputFloats[k];
            bool wasOn = On(wasOff, k), nowOn = On(nowOff, k);
            if (!wasOn && !nowOn)
            {
                Metered(k, n, 0, 0);
                continue;   // pulled, so it keeps its place
            }

            bool still = ReferenceEquals(was, now) && wasOn == nowOn && !now.LevelMoves[k] && !now.PanMoves[k];
            float peakIn = 0, peak = 0;
            double fader = now.Inputs[k] / 32768.0;
            double leftFactor = (double)now.Lefts[k] * now.Inputs[k] / (32768.0 * 32768.0), rightFactor = (double)now.Rights[k] * now.Inputs[k] / (32768.0 * 32768.0);
            if (still && c == 2)
            {
                if (!isFloat) FloatBits.Widen(s);   // sample / 32768, exact
                LineSum.AddStereo(acc, asFloat, leftFactor, rightFactor);
                peakIn = LineSum.Peak(asFloat);
                Metered(k, n, peakIn, (float)(peakIn * fader));
                continue;
            }

            for (int f = 0; f < n; f++)
            {
                if (!still)
                {
                    (long gain, long left, long right) = At(was, now, k, start + f, f, n, wasOn, nowOn);
                    leftFactor = (double)left * gain / (32768.0 * 32768.0);
                    rightFactor = (double)right * gain / (32768.0 * 32768.0);
                    fader = gain / 32768.0;
                }

                float high = isFloat ? Math.Abs(asFloat[f * c]) : Math.Abs((long)s[f * c]) / 32768f;
                if (c > 1) high = Math.Max(high, isFloat ? Math.Abs(asFloat[(f * c) + 1]) : Math.Abs((long)s[(f * c) + 1]) / 32768f);
                if (high > peakIn) peakIn = high;
                if (high * fader > peak) peak = (float)(high * fader);
                acc[f * c] += (isFloat ? asFloat[f * c] : s[f * c] / 32768f) * leftFactor;
                if (c > 1) acc[(f * c) + 1] += (isFloat ? asFloat[(f * c) + 1] : s[(f * c) + 1] / 32768f) * rightFactor;
            }

            Metered(k, n, peakIn, peak);
        }

        AskRings();
        Span<float> output = FloatBits.As(into);
        for (int f = 0; f < n; f++)
        {
            long busGain = Bus(was, now, start + f, f, n);
            double bus = busGain / 32768.0, l = acc[f * c], r = c > 1 ? acc[(f * c) + 1] : l;
            if (mono) l = r = (l + r) / 2;   // channels mono: the mean of both sides, before the bus gain
            float outLeft = (float)(l * bus), outRight = (float)(r * bus);
            if (givesFloat)
            {
                output[f * c] = outLeft;
                if (c > 1) output[(f * c) + 1] = outRight;
            }
            else
            {
                into[f * c] = FloatTake.Round(outLeft);
                if (c > 1) into[(f * c) + 1] = FloatTake.Round(outRight);
            }
        }

        return n;
    }

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int room = Room(frames);
        if (ringTo > 0 && at >= lap)
        {
            int quiet = Math.Min(room, scratch.Length / Channels);
            into[..(quiet * Channels)].Clear();   // the tail: the inputs wait at the start of their next lap (0 is also 0.0f)
            for (int k = 0; k < meters.Length; k++) Metered(k, quiet, 0, 0);
            Moved(quiet);
            return quiet;
        }

        int got = floats ? PullFloat(into, room) : PullInts(into, room);
        Moved(got);
        return got;
    }

    // one call to the workers per pull, and one more when a ring has a worker of its own kind (a live instrument) and another does not
    private void AskRings()
    {
        bool background = false, interactive = false;
        for (int k = 0; k < rings.Length && !(background && interactive); k++)
        {
            if (rings[k] is not { } ring || (ring.Interactive ? interactive : background) || !ring.AskForMore()) continue;
            if (ring.Interactive) interactive = true;
            else background = true;
        }
    }

    private int PullInts(Span<int> into, int frames)
    {
        int n = Math.Min(frames, scratch.Length / Channels), c = Channels;
        Span<long> acc = sum.AsSpan(0, n * c);
        acc.Clear();
        Levels was = levels, now = Interlocked.Exchange(ref turned, null) ?? was;
        if (!ran) (was, off) = (now, silent?.Now ?? SilentSet.None);   // before the first frame there is no level it could go over from
        (levels, ran) = (now, true);
        SilentSet wasOff = off, nowOff = off = silent?.Now ?? SilentSet.None;   // read once per pull
        long start = Here();   // before the inputs move on
        expected = start + n;
        for (int k = 0; k < inputs.Length; k++)
        {
            Span<int> s = scratch.AsSpan(0, n * c);
            s.Clear();
            if (rings[k] is { } ring) ring.ReadQuietly(s, n);   // W10: rendered ahead on a worker; an empty ring is silence and a miss
            else inputs[k].Pull(s, n);   // an input that cannot give its frames in time adds silence
            bool wasOn = On(wasOff, k), nowOn = On(nowOff, k);
            if (!wasOn && !nowOn)
            {
                Metered(k, n, 0, 0);
                continue;   // pulled, so it keeps its place
            }

            long peakIn = 0, peak = 0;
            bool still = ReferenceEquals(was, now) && wasOn == nowOn && !now.LevelMoves[k] && !now.PanMoves[k];
            (long gain, long left, long right) = (now.Inputs[k], now.Lefts[k], now.Rights[k]);
            for (int f = 0; f < n; f++)
            {
                if (!still) (gain, left, right) = At(was, now, k, start + f, f, n, wasOn, nowOn);
                long high = Math.Max(Math.Abs((long)s[f * c]), c > 1 ? Math.Abs((long)s[(f * c) + 1]) : 0);
                if (high > peakIn) peakIn = high;
                if (high * gain > peak) peak = high * gain;
                acc[f * c] += (long)PanTable.Apply(s[f * c], (int)left) * gain / 32768;
                if (c > 1) acc[(f * c) + 1] += (long)PanTable.Apply(s[(f * c) + 1], (int)right) * gain / 32768;
            }

            Metered(k, n, peakIn / 32768f, peak / (32768f * 32768f));
        }

        AskRings();
        for (int f = 0; f < n; f++)
        {
            long busGain = Bus(was, now, start + f, f, n);
            long l = acc[f * c] * busGain / 32768, r = c > 1 ? acc[(f * c) + 1] * busGain / 32768 : l;
            if (mono) l = r = (l + r) / 2;   // channels mono: the mean of both sides
            into[f * c] = FixedAudio.Limit(l, true);
            if (c > 1) into[(f * c) + 1] = FixedAudio.Limit(r, true);
        }

        return n;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is null) inputs[k].Input.ReadyNow();   // a ring's worker takes its seeks itself
        }
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is { } ring) ring.RetireAll();
            else inputs[k].RetireAll();
        }
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        if (ringTo > 0)
        {
            at = ((frame % ringTo) + ringTo) % ringTo;
            frame = at < lap ? at : 0;   // into the tail: the inputs wait at the start of their next lap
        }

        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is { } ring) ring.SeekTo(frame);
            else inputs[k].SeekTo(frame);
        }
    }

    /// <summary>Gets the ring of each input that is rendered ahead (W10), or null for one pulled here.</summary>
    public IReadOnlyList<FuseBranch?> Rings => rings;

    /// <summary>Gets the chains of the inputs.</summary>
    public IReadOnlyList<FuseChainVoice> Voices => inputs;

    /// <summary>
    /// Gets the meter of each input that plays: the highest side after its fader, before its pan, as the strip of a song that was built shows it (<see cref="LaneLevels"/>).
    /// </summary>
    internal IReadOnlyList<(string Key, BlockMeter Meter)> Lanes => [.. ports.Select((port, k) => (LaneKey(Name, port - 1), meters[k]))];

    /// <summary>The name a strip has among the meters of a tree; no block can have it.</summary>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">Its input, 0 for audio1.</param>
    /// <returns>The key.</returns>
    internal static string LaneKey(string mixer, int lane) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{mixer} -> {lane}");

    /// <summary>Says which chain this sum is the bottom of: its meters show what is heard of it.</summary>
    /// <param name="chain">The chain.</param>
    internal void MeteredBy(FuseChainVoice chain)
    {
        foreach (BlockMeter meter in meters) meter.Chain = chain;
    }

    // the thread that pulls: only numbers, nothing is made and nothing waits
    private void Metered(int k, int frames, float peakIn, float peak)
    {
        meters[k].Spent(0, frames);
        meters[k].Set(peakIn, peak);
    }
}
