using System.Collections.Concurrent;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;

namespace Ample.Audio.Voice;

public static partial class SynthEngine
{
    /// <summary>A chain of a take: its segments, its amplifier envelope, the frames of the take it sounds in and its fade at the end.</summary>
    internal sealed record ChainPlan(List<int> Chain, EnvelopeSpec Amp, long From, long To, long LastEnd, long Declick, long FadeAt = long.MaxValue, long FadeFrames = 0);

    /// <summary>A take of a synth 2.0 as the build plays it: what it was prepared from and its chains in the order the build adds them.</summary>
    internal sealed record Take(Prepared? P, IReadOnlyList<ChainPlan> Chains, int Frames);

    /// <summary>
    /// The live twin of a synth 2.0 (plan instrument-depth ID15): the chains of the take play as voices that go on, added in the order the build adds them, and
    /// each frame is rounded to 16 bits as the build writes its take, so at the song's rate it gives the samples of the take. A jump plays the chains that sound at
    /// the new place from their start, without output, up to it. A live note (<see cref="NoteOn"/>) is a chain of its own, made on the calling thread and taken at the
    /// next buffer; the oldest gives way past <see cref="MaxLive"/>. The voices of the chains that start in the next half second are made ahead on a thread of their own
    /// (<see cref="ChainPreparer"/>), so the audio thread does not allocate when a chain starts; one that is not ready in time is made there (counted in
    /// <see cref="LateVoices"/>). Limits: a live note
    /// plays the written values of the curves of the song and the controllers (it has no frame of the take).
    /// A twin of a float take (ample 2 with takes float, <see cref="FloatTake.Makes(string, bool, FloatMode)"/>) gives the float samples of the take to <see cref="RenderFloat"/>, each
    /// frame cast to float as the build writes it, and to <see cref="Render"/> the 16-bit step a 16-bit block reads from that take (<see cref="FloatTake.Round"/>).
    /// </summary>
    internal sealed class TakeStream : IRetunableInstrument, IFloatInstrument, Ample.Audio.Live.IPreparedNotes
    {
        // chains of the twin this one took over from that still sound (plan/pulse-live P2), with the frame their chain ends at
        private const int MostCarried = 64;
        private readonly ChainVoice?[] carried = new ChainVoice?[MostCarried];
        private readonly long[] carriedEnd = new long[MostCarried];
        private int carriedCount;

        private readonly Take take;
        private readonly int[] byFrom;   // chain indexes by the frame they start at
        private readonly ChainVoice?[] voices;
        private readonly List<int> active;   // the chains that sound, in chain order
        private readonly double[] left = new double[MaxPiece], right = new double[MaxPiece];
        private readonly double[] skipLeft = new double[MaxPiece], skipRight = new double[MaxPiece];
        private int next;
        private long position;

        // the chains made ahead, one slot per chain: null none, the mark of the pass that makes it, its voice once made, or Taken by the audio thread (or made
        // there). A pass hands its voice over only into the slot that still holds its own mark (plan D step 10, piece 3): a pass held up while the twin went to
        // another place found its slot made again by another pass, wrote its voice over that one and emptied the slot, so the chain was late
        private static readonly object Taken = new();
        private const int MostReady = 8;
        private readonly object?[] slots;
        private long late;

        // live notes: made off the audio thread, queued in the order the keys were pressed and let go, played beside the take
        private readonly ConcurrentQueue<(ChainVoice? Voice, int Pitch, long ReleaseFrames)> events = new();
        private readonly ChainVoice?[] live = new ChainVoice?[MaxLive];
        private readonly int[] livePitch = new int[MaxLive];
        private readonly long[] liveEnd = new long[MaxLive], liveRelease = new long[MaxLive], liveAge = new long[MaxLive];
        private long liveCount, liveSeed;
        private double bend;

        /// <summary>Initializes a new instance of the <see cref="TakeStream"/> class.</summary>
        /// <param name="take">The take.</param>
        /// <param name="floats">Whether the build writes the take as floats (ample 2 with takes float).</param>
        public TakeStream(Take take, bool floats = false)
        {
            ArgumentNullException.ThrowIfNull(take);
            this.take = take;
            GivesFloat = floats;
            byFrom = [.. Enumerable.Range(0, take.Chains.Count).OrderBy(i => take.Chains[i].From).ThenBy(i => i)];
            voices = new ChainVoice?[take.Chains.Count];
            active = new List<int>(take.Chains.Count);
            slots = new object?[take.Chains.Count];
            if (take.Chains.Count > 0) ChainPreparer.Register(this);
        }

        /// <inheritdoc/>
        public string BlockType => "synth";

        /// <inheritdoc/>
        public bool GivesFloat { get; }

        /// <inheritdoc/>
        public int Channels => 2;

        /// <inheritdoc/>
        public long LengthFrames => take.Frames;

        /// <inheritdoc/>
        public long Position
        {
            get => Volatile.Read(ref position);
            private set => Volatile.Write(ref position, value);
        }

        /// <summary>Gets how many chains of the take were not made ahead in time and were made on the audio thread.</summary>
        public long LateVoices => Interlocked.Read(ref late);

        /// <summary>Makes the voices of the chains that start soon (from the thread of <see cref="ChainPreparer"/>, or a test).</summary>
        public void PrepareAhead()
        {
            if (take.P is null) return;
            long horizon = Position + (take.P.Rate / 2);
            int made = 0;
            Maker? mine = null;
            for (int j = Volatile.Read(ref next); j < byFrom.Length && made < MostReady; j++)
            {
                int c = byFrom[j];
                ChainPlan plan = take.Chains[c];
                if (plan.From >= horizon) break;
                if (Volatile.Read(ref slots[c]) is ChainVoice) made++;
                mine ??= new Maker();
                if (Interlocked.CompareExchange(ref slots[c], mine, null) is not null) continue;
                ChainVoice voice = VoiceOf(plan);
                MadeAhead?.Invoke(c, false);
                if (Interlocked.CompareExchange(ref slots[c], voice, mine) == mine)
                {
                    made++;
                }
                else
                {
                    voice.Dispose();   // taken by the audio thread meanwhile, or the twin went to another place: the slot is no longer this pass's
                }

                MadeAhead?.Invoke(c, true);
            }
        }

        /// <summary>Gets or sets a seam for a test: called with a chain and false when its voice is made ahead and not handed over yet, and with true once it is.</summary>
        internal Action<int, bool>? MadeAhead { get; set; }

        /// <summary>Gets or sets a value indicating whether a fault of making voices ahead was told (the thread of <see cref="ChainPreparer"/>).</summary>
        internal bool AheadFailed { get; set; }

        /// <summary>True while the thread of <see cref="ChainPreparer"/> is making the voice of a chain that starts soon (for a test that must not race with it).</summary>
        internal bool AheadIsBeingMade()
        {
            if (take.P is null) return false;
            long horizon = Position + (take.P.Rate / 2);
            for (int j = Volatile.Read(ref next); j < byFrom.Length && take.Chains[byFrom[j]].From < horizon; j++)
            {
                if (Volatile.Read(ref slots[byFrom[j]]) is Maker) return true;
            }

            return false;
        }

        /// <summary>The most live notes at once; one more takes the place of the oldest.</summary>
        public const int MaxLive = 32;

        /// <summary>Gets how many live notes are worked out now, let-go ones included (for a test; not from the audio thread).</summary>
        internal int LiveSounding => live.Count(v => v is not null);

        /// <inheritdoc/>
        public bool NoteOn(int pitch, int velocity)
        {
            if (PrepareLive(pitch, velocity) is not { } made) return false;
            StartLive(made);
            return true;
        }

        /// <summary>A live note ready to start: its voice, its key and the length of its release.</summary>
        private sealed record LiveChain(ChainVoice Voice, int Pitch, long ReleaseFrames);

        /// <inheritdoc/>
        public void StartLive(object made)
        {
            LiveChain chain = (LiveChain)made;
            events.Enqueue((chain.Voice, chain.Pitch, chain.ReleaseFrames));
        }

        /// <inheritdoc/>
        public object? PrepareLive(int pitch, int velocity)
        {
            if (take.P is not { } p) return null;
            int key = Math.Clamp(pitch, 0, 127), vel = Math.Clamp(velocity, 1, 127);
            // a held note of its own: one segment from frame 0 whose gate the key closes, the patch and files of the take, no curves of the song
            VoiceSegment segment = new(0, 0, long.MaxValue, long.MaxValue, key, vel, false, -1, false);
            SynthNoteIn note = new(0, long.MaxValue / 4, key, vel);
            ulong seed = p.Seed ^ ((ulong)Interlocked.Increment(ref liveSeed) * 0xD1B54A32D192ED03UL);
            Prepared one = new(p.Patch, p.Settings, [segment], [(0, long.MaxValue, 0)], [note], [0], p.Rate, seed, p.Bpm, p.BeatsPerBar, p.SongStart + Position, NoFollow,
                p.Tables, p.Samples, p.OperatorSamples, null, null);
            EnvelopeSpec amp = p.Patch.Amp;
            // a note that is let go ends where its level is 0: keys that follow each other fast do not pile up voices nobody hears
            long release = Envelope.SilentAfter(amp, key, p.Rate)
                ?? (long)Math.Ceiling(((Math.Max(0, amp.Release) * 4) + (amp.NoteEnd == "nectar" ? EnvelopeSpec.NectarTailLengthMs : 0)) * p.Rate / 1000.0);
            return new LiveChain(new ChainVoice(one, [0], amp, 0, long.MaxValue, long.MaxValue, 0, MaxPiece, follows: true), key, release);
        }

        /// <inheritdoc/>
        public void NoteOff(int pitch) => events.Enqueue((null, Math.Clamp(pitch, 0, 127), 0));

        /// <inheritdoc/>
        public void Bend(double semitones) => Volatile.Write(ref bend, semitones);

        /// <inheritdoc/>
        public void Render(Span<int> interleaved, int frames, int channels) => Run(interleaved, [], frames, channels);

        /// <inheritdoc/>
        public void RenderFloat(Span<float> interleaved, int frames, int channels) => Run([], interleaved, frames, channels);

        // the next frames into one of the two buffers: floats as the build casts them, or the build's 16-bit samples (of a float take: the step a 16-bit block reads)
        private void Run(Span<int> ints, Span<float> floats, int frames, int channels)
        {
            TakeLive();
            double wheel = Volatile.Read(ref bend);
            bool asFloat = !floats.IsEmpty;
            for (int done = 0; done < frames;)
            {
                int n = Math.Min(frames - done, MaxPiece);
                Piece(n);
                Live(n, wheel);
                for (int i = 0; i < n; i++)
                {
                    int at = (done + i) * channels;
                    if (asFloat)
                    {
                        float fl = (float)left[i], fr = (float)right[i];
                        floats[at] = fl;
                        for (int ch = 1; ch < channels; ch++) floats[at + ch] = ch == 1 ? fr : fl;
                        continue;
                    }

                    int l = GivesFloat ? FloatTake.Round((float)left[i]) : Pcm(left[i]), r = GivesFloat ? FloatTake.Round((float)right[i]) : Pcm(right[i]);
                    ints[at] = l;
                    for (int ch = 1; ch < channels; ch++) ints[at + ch] = ch == 1 ? r : l;
                }

                done += n;
                Position += n;
            }

            ChainPreparer.Wake();
        }

        /// <inheritdoc/>
        public void Restart() => SkipTo(0);

        /// <summary>
        /// Takes over from the twin that plays (plan/pulse-live P2; audio thread, no allocation): its chains that sound, and its live notes, go on here with the
        /// values they started with; the chains of the take that start from the place on are this twin's. A chain of the take does not take new values
        /// while it sounds; a live note glides to the ones it can take (<see cref="ChainVoice.Follow"/>).
        /// </summary>
        /// <param name="playing">The twin that plays now.</param>
        /// <returns>False for another kind of twin, another length or too many sounding chains.</returns>
        public bool TakeOver(IStreamingInstrument playing)
        {
            if (playing is not TakeStream old || old.take.Frames != take.Frames || old.GivesFloat != GivesFloat || Position != 0 || carriedCount != 0) return false;
            if (old.active.Count + old.carriedCount > carried.Length) return false;
            old.TakeLive();
            long at = old.Position;
            Position = at;
            int skip = Volatile.Read(ref next);
            while (skip < byFrom.Length && take.Chains[byFrom[skip]].From < at)
            {
                int c = byFrom[skip++];   // they sound on the old twin's chains, which go on here
                if (Interlocked.Exchange(ref slots[c], Taken) is ChainVoice made) made.Dispose();
            }

            Volatile.Write(ref next, skip);
            for (int k = 0; k < old.carriedCount; k++)
            {
                carried[carriedCount] = old.carried[k];
                carriedEnd[carriedCount++] = old.carriedEnd[k];
                old.carried[k] = null;
            }

            old.carriedCount = 0;
            foreach (int c in old.active)
            {
                if (old.voices[c] is not { } voice) continue;
                carried[carriedCount] = voice;
                carriedEnd[carriedCount++] = old.take.Chains[c].To;
                old.voices[c] = null;
            }

            old.active.Clear();
            for (int k = 0; k < MaxLive; k++)
            {
                live[k] = old.live[k];
                if (take.P is { } mine) live[k]?.Follow(mine.Patch);
                old.live[k] = null;
                livePitch[k] = old.livePitch[k];
                liveEnd[k] = old.liveEnd[k];
                liveRelease[k] = old.liveRelease[k];
                liveAge[k] = old.liveAge[k];
            }

            liveCount = old.liveCount;
            liveSeed = Interlocked.Read(ref old.liveSeed);
            bend = Volatile.Read(ref old.bend);
            return true;
        }

        /// <inheritdoc/>
        public bool SkipTo(long frame)
        {
            for (int k = 0; k < carriedCount; k++)
            {
                carried[k]?.Dispose();
                carried[k] = null;
            }

            carriedCount = 0;
            for (int k = 0; k < MaxLive; k++)
            {
                live[k]?.Dispose();
                live[k] = null;
            }

            foreach (int c in active)
            {
                voices[c]?.Dispose();
                voices[c] = null;
            }

            active.Clear();
            Position = Math.Max(0, frame);
            Volatile.Write(ref next, 0);
            for (int c = 0; c < slots.Length; c++)
            {
                if (Interlocked.Exchange(ref slots[c], null) is ChainVoice made) made.Dispose();
            }

            while (next < byFrom.Length && take.Chains[byFrom[next]].From < Position)
            {
                int c = byFrom[next];
                Volatile.Write(ref next, next + 1);
                ChainPlan plan = take.Chains[c];
                if (plan.To <= Position) continue;
                if (Interlocked.Exchange(ref slots[c], Taken) is ChainVoice ahead) ahead.Dispose();
                ChainVoice voice = Make(c);
                for (long at = plan.From; at < Position;)
                {
                    int n = (int)Math.Min(Position - at, MaxPiece);
                    Array.Clear(skipLeft, 0, n);
                    Array.Clear(skipRight, 0, n);
                    voice.Next(n, skipLeft, skipRight, 0);
                    at += n;
                }

                Insert(c);
            }

            return true;
        }

        /// <inheritdoc/>
        public long[] SaveState() => [];

        /// <inheritdoc/>
        public void RestoreState(long[] values)
        {
        }

        // the keys pressed and let go since the last buffer: a new note takes a free place or the oldest one's, a let-go key closes the gate of its newest note
        private void TakeLive()
        {
            while (events.TryDequeue(out (ChainVoice? Voice, int Pitch, long ReleaseFrames) e))
            {
                if (e.Voice is { } voice)
                {
                    int slot = -1;
                    for (int k = 0; k < MaxLive && slot < 0; k++) slot = live[k] is null ? k : -1;
                    if (slot < 0)
                    {
                        slot = 0;
                        for (int k = 1; k < MaxLive; k++) slot = liveAge[k] < liveAge[slot] ? k : slot;
                        live[slot]!.Dispose();
                    }

                    if (take.P is { } p) voice.Follow(p.Patch);   // it can be made by the twin of before
                    live[slot] = voice;
                    livePitch[slot] = e.Pitch;
                    liveRelease[slot] = e.ReleaseFrames;
                    liveEnd[slot] = long.MaxValue;
                    liveAge[slot] = ++liveCount;
                    continue;
                }

                int newest = -1;
                for (int k = 0; k < MaxLive; k++)
                {
                    if (live[k] is not null && livePitch[k] == e.Pitch && liveEnd[k] == long.MaxValue && (newest < 0 || liveAge[k] > liveAge[newest])) newest = k;
                }

                if (newest >= 0) liveEnd[newest] = live[newest]!.Release() + liveRelease[newest];
            }
        }

        // the live notes over the next n frames, added after the take's chains
        private void Live(int n, double wheel)
        {
            for (int k = 0; k < MaxLive; k++)
            {
                if (live[k] is not { } voice) continue;
                voice.Bend = wheel;
                int count = (int)Math.Min(n, liveEnd[k] - voice.Played);
                if (count > 0) voice.Next(count, left, right, 0);
                if (voice.Played >= liveEnd[k])
                {
                    voice.Dispose();
                    live[k] = null;
                }
            }
        }

        private static int Pcm(double x) => (short)Math.Clamp(Math.Round(x * 32768.0), short.MinValue, short.MaxValue);

        private ChainVoice Voice(int c)
        {
            if (Interlocked.Exchange(ref slots[c], Taken) is ChainVoice made) return voices[c] = made;
            Interlocked.Increment(ref late);
            return Make(c);
        }

        // the mark of one pass of PrepareAhead in the slots it makes
        private sealed class Maker
        {
        }

        private ChainVoice Make(int c)
        {
            ChainPlan plan = take.Chains[c];
            return voices[c] = VoiceOf(plan);
        }

        private ChainVoice VoiceOf(ChainPlan plan) => new(take.P!, plan.Chain, plan.Amp, plan.From, plan.To - plan.From, plan.LastEnd, plan.Declick, MaxPiece)
        {
            FadeAt = plan.FadeAt,
            FadeFrames = plan.FadeFrames,
        };

        // keeps the chains that sound in chain order: the build adds chain 3 before chain 5 at every frame
        private void Insert(int c)
        {
            int at = active.Count;
            while (at > 0 && active[at - 1] > c) at--;
            active.Insert(at, c);
        }

        // the next n frames from Position into left and right
        private void Piece(int n)
        {
            Array.Clear(left, 0, n);
            Array.Clear(right, 0, n);
            long end = Position + n;
            for (int k = 0; k < carriedCount; k++)
            {
                // a chain of the twin taken over from: first, as it started before every chain of this twin that sounds
                ChainVoice voice = carried[k]!;
                int count = (int)Math.Min(n, carriedEnd[k] - Position);
                if (count > 0) voice.Next(count, left, right, 0);
                if (carriedEnd[k] <= end)
                {
                    voice.Dispose();
                    for (int j = k; j < carriedCount - 1; j++)
                    {
                        carried[j] = carried[j + 1];   // the others keep their order
                        carriedEnd[j] = carriedEnd[j + 1];
                    }

                    carried[--carriedCount] = null;
                    k--;
                }
            }

            while (next < byFrom.Length && take.Chains[byFrom[next]].From < end)
            {
                Insert(byFrom[next]);
                Volatile.Write(ref next, next + 1);
            }

            for (int k = 0; k < active.Count; k++)
            {
                int c = active[k];
                ChainPlan plan = take.Chains[c];
                long from = Math.Max(plan.From, Position), to = Math.Min(plan.To, end);
                if (to > from) (voices[c] ?? Voice(c)).Next((int)(to - from), left, right, (int)(from - Position));
                if (plan.To <= end)
                {
                    voices[c]?.Dispose();
                    voices[c] = null;
                    active.RemoveAt(k--);
                }
            }
        }
    }
}

/// <summary>
/// The thread that makes the voices of the synth 2.0 twins ahead of the audio thread (plan instrument-depth ID15): one for the process, woken after every buffer a twin
/// gives and every 20 ms. It holds the twins weakly, so a twin nobody plays is let go.
/// </summary>
internal static class ChainPreparer
{
    private static readonly List<WeakReference<SynthEngine.TakeStream>> Streams = [];
    private static readonly AutoResetEvent WakeUp = new(false);
    private static readonly object Gate = new();
    private static Thread? worker;

    /// <summary>Adds a twin.</summary>
    /// <param name="stream">The twin.</param>
    public static void Register(SynthEngine.TakeStream stream)
    {
        lock (Gate)
        {
            Streams.Add(new WeakReference<SynthEngine.TakeStream>(stream));
            if (worker is not null) return;
            worker = new Thread(Run) { IsBackground = true, Name = "AMPLE synth 2.0 voices ahead", Priority = ThreadPriority.AboveNormal };
            worker.Start();
        }
    }

    /// <summary>Wakes the thread (no allocation: called by the audio thread).</summary>
    public static void Wake() => WakeUp.Set();

    private static void Run()
    {
        List<SynthEngine.TakeStream> alive = [];
        while (true)
        {
            WakeUp.WaitOne(20);
            alive.Clear();
            lock (Gate)
            {
                for (int i = Streams.Count - 1; i >= 0; i--)
                {
                    if (Streams[i].TryGetTarget(out SynthEngine.TakeStream? s)) alive.Add(s);
                    else Streams.RemoveAt(i);
                }
            }

            foreach (SynthEngine.TakeStream s in alive)
            {
                try
                {
                    s.PrepareAhead();
                }
                catch (InvalidOperationException)
                {
                    // a twin that cannot make a voice ahead makes it on the audio thread, as before
                }
                catch (ArgumentException)
                {
                }
#pragma warning disable CA1031 // this is the whole work of a thread: an exception that leaves it ends the program (no memory for a voice, too)
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    // the mark of the pass stays in the slot, so the voice that failed is not tried again here: it is made while it plays, as above. Told once for a twin
                    if (!s.AheadFailed) LiveFault.Tell("A synth makes its voices while it plays", ex);
                    s.AheadFailed = true;
                }
            }
        }
    }
}
