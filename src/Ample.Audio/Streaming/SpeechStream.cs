using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The speech block live (A4 of plan/live-all, L-10). A worker makes the take with the renderer of the build (<see cref="SpeechRenderer.RenderWithMemo"/>), so it is the build's bit for bit;
/// a word (words mode) or an utterance (text mode) that was made before comes from <see cref="SpeechUnitMemo"/>, so a turn of the gain or the level makes no speech again and an edit of a
/// word makes that word. The audio thread only copies from a finished take, so a seek is exact and costs nothing. A twin made from new values takes over at once and goes on with the take
/// that sounds until its own is ready, then fades to it (<see cref="FadeFrames"/>): a moving knob is never silent and never clicks. It plays in real time and does not wait: what works
/// ahead of the sound (Pulse, an export) plays the take (<see cref="StreamingInstruments.RendersOnOpen"/>). No live keys (the length of a note is unknown when it begins).
/// </summary>
internal sealed class SpeechStream : IRetunableInstrument, IFloatInstrument, IDisposable
{
    /// <summary>The frames over which a new take fades in over the one that sounds.</summary>
    internal const int FadeFrames = 480;

    private readonly RenderRequest request;
    private readonly SpeechUnitMemo memo;
    private readonly int length;
    private readonly CancellationTokenSource stop = new();
    private readonly bool floats;
    private readonly TaskCompletionSource<bool> finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SpeechStream? before;   // the twin this one replaced, when its take was begun and may be ready sooner
    private Take? made;      // the worker's take, once it is there
    private Take? sounding;  // what the audio thread reads: null is silence
    private Take? leaving;   // what fades out
    private int fadeLeft;
    private bool played;     // a frame was given since the last jump
    private long position;
    private int underruns;
    private volatile bool failed;
    private volatile bool replaced;
    private volatile bool begun;

    private SpeechStream(RenderRequest request, int length, SpeechUnitMemo memo)
    {
        this.request = request;
        this.length = length;
        this.memo = memo;
        // a bent take is 16 bits, as the build leaves it
        byte[]? notes = request.Inputs.GetValueOrDefault("notes");
        floats = FloatTake.Makes("speech", false, request.FloatMode) && (notes is null || !PitchBend.Has(notes));
        Channels = ClipLevelCurve.Read(notes, request.SamplesPerBar, request.SampleRate) is { HasPan: true } ? 2 : 1;
    }

    // a finished take, in the samples the build wrote: one array for each channel, 16 bits or floats
    private sealed record Take(short[][]? Steps, float[][]? Floats)
    {
        public float FloatAt(long frame, int channel) =>
            Floats is { } f ? (frame < f[0].Length ? f[Math.Min(channel, f.Length - 1)][frame] : 0) : At(frame, channel) / 32768f;

        public int At(long frame, int channel) =>
            Steps is { } s ? (frame < s[0].Length ? s[Math.Min(channel, s.Length - 1)][frame] : 0) : FloatTake.Round(FloatAt(frame, channel));
    }

    /// <summary>Makes the twin of a speech block.</summary>
    /// <param name="request">The block as Build hands it to the renderer, with its notes input in words mode.</param>
    /// <param name="memo">What was made before; null: the shared memo.</param>
    /// <returns>The stream, or null when the block is too long for a take.</returns>
    public static SpeechStream? Of(RenderRequest request, SpeechUnitMemo? memo = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        long frames = (long)request.BarCount * request.SamplesPerBar;
        if (frames is <= 0 or > int.MaxValue) return null;
        SpeechStream stream = new(request, (int)frames, memo ?? SpeechUnitMemo.Shared);
        Workers.Add(stream);
        return stream;
    }

    /// <summary>Gets a value indicating whether the take is made.</summary>
    public bool Ready => Volatile.Read(ref made) is not null;

    /// <summary>Gets a value indicating whether the render failed (Build refuses the block too): the take of the block says why.</summary>
    public bool Failed => failed;

    /// <summary>Gets a task that ends when the worker is done: true with a take, false without (it failed, or nobody needed it any more).</summary>
    internal Task<bool> Finished => finished.Task;

    /// <summary>Gets how many buffers had nothing to play yet.</summary>
    public int Underruns => Volatile.Read(ref underruns);

    /// <inheritdoc/>
    public string BlockType => "speech";

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position => Volatile.Read(ref position);

    /// <inheritdoc/>
    public bool GivesFloat => floats;

    /// <inheritdoc/>
    public bool HasNoState => true;

    /// <inheritdoc/>
    public bool ComesLater => true;

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity) => false;

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
    }

    /// <inheritdoc/>
    public void Restart() => SkipTo(0);

    /// <inheritdoc/>
    public bool SkipTo(long frame)
    {
        Volatile.Write(ref position, Math.Clamp(frame, 0, length));
        // a jump is a cut: what is ready plays from there at once
        if (Newest() is { } own) sounding = own;
        leaving = null;
        fadeLeft = 0;
        played = false;
        return true;
    }

    /// <inheritdoc/>
    public long[] SaveState() => [];

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
    }

    /// <inheritdoc/>
    public bool TakeOver(IStreamingInstrument playing)
    {
        if (playing is not SpeechStream old || old.length != length || old.floats != floats || old.Channels != Channels || Position != 0) return false;
        Volatile.Write(ref position, old.Position);
        (sounding, leaving, fadeLeft, played) = (old.sounding, old.leaving, old.fadeLeft, old.played);
        old.replaced = true;   // its worker need not begin any more
        before = old.begun ? old : old.before;   // while a knob turns, a take that was begun is heard when it is ready: the sound follows the hand
        old.before = null;
        return true;
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        long from = Begin();
        for (int i = 0; i < frames; i++)
        {
            bool fades = Faded(out float share);
            for (int c = 0; c < channels; c++)
            {
                int now = sounding?.At(from + i, c) ?? 0;
                interleaved[(i * channels) + c] = fades ? (int)Math.Round((now * (1 - share)) + ((leaving?.At(from + i, c) ?? 0) * share)) : now;
            }
        }

        End(from + frames);
    }

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        long from = Begin();
        for (int i = 0; i < frames; i++)
        {
            bool fades = Faded(out float share);
            for (int c = 0; c < channels; c++)
            {
                float now = sounding?.FloatAt(from + i, c) ?? 0;
                interleaved[(i * channels) + c] = fades ? (now * (1 - share)) + ((leaving?.FloatAt(from + i, c) ?? 0) * share) : now;
            }
        }

        End(from + frames);
    }

    /// <summary>Ends the worker.</summary>
    public void Dispose()
    {
        replaced = true;
        stop.Cancel();
    }

    // the newest take there is: its own, else the one of the twin before it
    private Take? Newest()
    {
        if (Volatile.Read(ref made) is { } own)
        {
            before = null;
            return own;
        }

        return before is { } old ? Volatile.Read(ref old.made) : null;
    }

    // the first thing of a buffer: a take that is ready comes in, at once when nothing was heard since the jump, else over a fade (after the fade that still runs)
    private long Begin()
    {
        long from = Volatile.Read(ref position);
        if (fadeLeft == 0 && Newest() is { } own && !ReferenceEquals(own, sounding))
        {
            if (played)
            {
                leaving = sounding;
                fadeLeft = FadeFrames;
            }

            sounding = own;
        }

        if (sounding is null && from < length) Interlocked.Increment(ref underruns);
        return from;
    }

    // the share of the take that leaves at this frame; false when nothing fades
    private bool Faded(out float share)
    {
        share = 0;
        if (fadeLeft == 0) return false;
        share = fadeLeft-- / (float)(FadeFrames + 1);
        return true;
    }

    private void End(long at)
    {
        played = true;
        if (fadeLeft == 0) leaving = null;
        Volatile.Write(ref position, Math.Min(length, at));
    }

    private void Make()
    {
        begun = true;
        try
        {
            // the steps of the build after the renderer (BuildEngine): the levels of the clip, then its bend
            IReadOnlyList<RenderOutput> rendered = new SpeechRenderer().RenderWithMemo(request, memo, stop.Token).AsTask().GetAwaiter().GetResult();
            byte[] take = PitchBend.Apply(ClipControls.Apply(rendered, request, stop.Token), request, stop.Token).First(o => o.Role is "out" or "audio").Data;
            if (FloatTake.Is(take))
            {
                (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(take);
                Volatile.Write(ref made, new Take(null, stereo ? [left, right] : [left]));
            }
            else
            {
                (StereoBuffer sound, _) = ChannelAudio.Decode(take);
                Volatile.Write(ref made, new Take(ChannelAudio.IsStereo(take) ? [sound.Left, sound.Right] : [sound.Left], null));
            }
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or OperationCanceledException or InvalidOperationException or ArgumentException
            or OverflowException or Ample.Speech.SpeechResourceLimitException)
        {
            failed = true;   // a take that sounds goes on: Build refuses the new values and says why
        }
#pragma warning disable CA1031 // this is the whole work of a thread: an exception that leaves it ends the program
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failed = true;
            LiveFault.Tell("A spoken line could not be made. The one before stays", ex);
        }

        finished.TrySetResult(Ready);
    }

    /// <summary>
    /// The threads that make the takes: a few for all the blocks, the newest first. A turning knob makes many twins, of which only the last is wanted: one that was replaced or that
    /// nobody holds any more is not begun.
    /// </summary>
    private static class Workers
    {
        private static readonly int Most = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        private static readonly Lock Gate = new();
        private static readonly Stack<WeakReference<SpeechStream>> Waiting = new();
        private static int running;

        public static void Add(SpeechStream stream)
        {
            lock (Gate)
            {
                Waiting.Push(new WeakReference<SpeechStream>(stream));
                if (running >= Most) return;
                running++;
            }

            new Thread(Work) { IsBackground = true, Name = "ample speech", Priority = ThreadPriority.BelowNormal }.Start();
        }

        private static void Work()
        {
            while (true)
            {
                WeakReference<SpeechStream> next;
                lock (Gate)
                {
                    if (!Waiting.TryPop(out next!))
                    {
                        running--;
                        return;
                    }
                }

                Begin(next);
            }
        }

        // a method of its own, so that the thread keeps no twin alive between two takes
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Begin(WeakReference<SpeechStream> next)
        {
            if (!next.TryGetTarget(out SpeechStream? stream)) return;
            if (stream.replaced) stream.finished.TrySetResult(false);
            else stream.Make();
        }
    }
}
