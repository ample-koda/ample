using Ample.Audio.Engine;
using static Ample.Audio.Engine.SampledInstruments;

namespace Ample.Audio.Streaming;

/// <summary>
/// The streaming twin of a SoundFont player (gm, midi, midi-render; W19): the very voices Build adds into its take (<see cref="Sf2Voice"/>), summed at every
/// frame, then finished as Build finishes the take: the level of <c>level auto</c>, the fade at the end of the take, the limiter, and for a MIDI player the
/// sum of its parts and the limiter of the sum. The level is a property of the whole take (its loudest reference sample goes to -6 dBFS), so the twin learns it
/// once, when it is made, by running its own voices through the take (a dry pass, a frame at a time, no take buffer), and plays from frame 0 with it. Exact
/// against Build at the song's rate; an SF3 font (engine float) is machine-exact like its Build.
/// </summary>
internal sealed class SoundFontStream : ISeekableInstrument, IMeasuredInstrument, IFloatInstrument
{
    // a let-go live note fades out over this many frames (no click)
    private const int Fade = 480;

    // the most live notes at once; one more takes the place of the oldest (voice stealing, W16)
    private const int MaxLive = 32;

    /// <summary>Gets the frames of a block of the dry pass over several threads (0: one thread, as before). <c>AMPLE_PULSE_GMBLOCK</c> sets it.</summary>
    internal static int DryBlock { get; } = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_PULSE_GMBLOCK"), out int given) && given >= 0 ? given : 1 << 19;

    /// <summary>Gets or sets a window for measuring only: the level pass stops this many frames after the first note (0: the whole take). For a quick start's guess.</summary>
    internal static int EstimateFrames { get; set; }

    private readonly Part[] parts;
    private readonly bool floats;
    private readonly bool summed;
    private readonly bool stereo;
    private readonly bool softLimit;
    private readonly Sf2Plan? livePlan;
    private readonly Sf2Voice[]?[] played = new Sf2Voice[]?[MaxLive];
    private readonly int[] fading = new int[MaxLive];
    private readonly System.Collections.Concurrent.ConcurrentQueue<Sf2Voice[]> ons = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<int> offs = new();
    private readonly LiveBend bend = new();
    private readonly BentStereo[] bentLive = new BentStereo[MaxLive];
    private ulong liveCount;

    // one frame of a live note (all its voices), for the bend (made once: no allocation on the audio thread)
    private static readonly Func<Sf2Voice[], (long Left, long Right)> StepNote = note =>
    {
        Sf2Frame f = default;
        long l = 0, r = 0;
        foreach (Sf2Voice voice in note)
        {
            if (!voice.Next(ref f, lean: true) || !f.Heard) continue;
            l += f.Left;
            r += f.Right;
        }

        return (l, r);
    };

    /// <summary>Makes the twin of a take and learns its level (a dry pass of the take's voices; call it off the audio thread).</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="plans">The plans of the take (one, or one per part of a MIDI player).</param>
    /// <param name="summed">True for a MIDI player: the parts are summed and limited again.</param>
    /// <param name="stereo">Whether a summed player keeps two channels; when not, a stereo part counts as its mono mix.</param>
    /// <param name="softLimit">The limiter of the sum.</param>
    /// <param name="length">The frames of the take.</param>
    /// <param name="live">True when live notes may be played (the plan of a gm player).</param>
    /// <param name="measured">What the dry pass of the same take learned before (<see cref="TwinMeasures"/>), one per plan, or null to learn it now.</param>
    /// <param name="floats">Whether the build writes the take as floats (ample 3): the level auto and the end fade in double, no limiter, no clip, no live notes.</param>
    /// <param name="estimateFrames">When above 0 and nothing was measured before: the dry pass stops this many frames after the first note (a guess of the level).</param>
    /// <param name="oneThread">Whether the dry pass stays on the calling thread (<see cref="TwinMeasures.OneThread"/>); it learns the same.</param>
    /// <param name="stop">Stops the dry pass (an OperationCanceledException: no twin, and nothing is learned).</param>
    public SoundFontStream(
        string blockType, IReadOnlyList<Sf2Plan> plans, bool summed, bool softLimit, bool stereo, long length, bool live, IReadOnlyList<TwinMeasure>? measured = null,
        bool floats = false, int estimateFrames = 0, bool oneThread = false, CancellationToken stop = default)
    {
        this.floats = floats;
        BlockType = blockType;
        this.summed = summed;
        this.stereo = stereo;
        this.softLimit = softLimit;
        LengthFrames = length;
        parts = [.. plans.Select((p, i) => new Part(p, measured is { } known && known.Count == plans.Count && !floats ? known[i] : null, floats, estimateFrames, oneThread, stop))];
        livePlan = live && plans.Count == 1 && !floats ? plans[0] : null;
    }

    /// <summary>Gets what the dry pass of each part learned (to keep for the next twin of the same take).</summary>
    public IReadOnlyList<TwinMeasure> Measured => [.. parts.Select(p => p.Measured)];

    public string BlockType { get; }

    public int Channels => (summed ? stereo : parts.Length == 1 && parts[0].Stereo) ? 2 : 1;

    public long LengthFrames { get; }

    public long Position { get; private set; }

    public bool NoteOn(int pitch, int velocity)
    {
        if (livePlan is not { } plan) return false;
        int p = Math.Clamp(pitch, 0, 127), v = Math.Clamp(velocity, 1, 127);
        Sf2Voice[] voices;
        lock (plan)
        {
            // made here, not on the audio thread: a note held until it is let go, at the zones the key and velocity reach, centred, no controllers
            voices = [.. plan.Regions.Where(z => p >= z.KeyLo && p <= z.KeyHi && v >= z.VelocityLo && v <= z.VelocityHi)
                .Select(z => new Sf2Voice(plan, new Sf2Note(z, p, v, 0, int.MaxValue / 4, null, 0, 100, 0, -1, null), int.MaxValue))];
        }

        if (voices.Length == 0) return false;
        ons.Enqueue(voices);
        return true;
    }

    public void NoteOff(int pitch) => offs.Enqueue(pitch);

    public void Bend(double semitones) => bend.Set(semitones);

    /// <inheritdoc/>
    public bool GivesFloat => floats;

    /// <summary>
    /// Writes the next frames as the floats of the build's take: each part is the level auto and the end fade of its sums in double, as a float; a MIDI player adds the
    /// parts as the build does (every part as a float times 32768, in double), with no limiter and no clip.
    /// </summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="channels">The channels of the buffer.</param>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        if (!floats) throw new InvalidOperationException("this twin gives no floats");
        foreach (Part part in parts) part.PrepareBlock((int)Position, frames);
        for (int i = 0; i < frames; i++, Position++)
        {
            int at = (int)Position;
            float left, right;
            if (summed)
            {
                double mixed = 0, mixedRight = 0;
                foreach (Part part in parts)
                {
                    (double dl, double dr) = part.FrameFloat(at);
                    double l = (float)(dl / 32768.0) * 32768.0, r = (float)(dr / 32768.0) * 32768.0;   // the part as the build's take holds it
                    if (stereo)
                    {
                        mixed += l;
                        mixedRight += part.Stereo ? r : l;
                    }
                    else
                    {
                        mixed += part.Stereo ? (l + r) * 0.5 : l;   // a stereo part as its mono mix
                    }
                }

                left = (float)(mixed / 32768.0);
                right = stereo ? (float)(mixedRight / 32768.0) : left;
            }
            else
            {
                (double dl, double dr) = parts.Length == 0 ? (0.0, 0.0) : parts[0].FrameFloat(at);
                left = (float)(dl / 32768.0);
                right = (float)(dr / 32768.0);
            }

            int o = i * channels;
            interleaved[o] = left;
            for (int ch = 1; ch < channels; ch++) interleaved[o + ch] = right;
        }
    }

    // the 16-bit step a 16-bit reader gets from the float take (FloatTake.Round), a few hundred frames at a time
    private void RenderRounded(Span<int> interleaved, int frames, int channels)
    {
        Span<float> piece = stackalloc float[256 * Math.Max(1, channels)];
        for (int done = 0; done < frames;)
        {
            int n = Math.Min(256, frames - done);
            RenderFloat(piece[..(n * channels)], n, channels);
            for (int k = 0; k < n * channels; k++) interleaved[(done * channels) + k] = FloatTake.Round(piece[k]);
            done += n;
        }
    }

    public void Render(Span<int> interleaved, int frames, int channels)
    {
        if (floats)
        {
            RenderRounded(interleaved, frames, channels);
            return;
        }

        TakeLive();
        bend.Begin(frames, 48000);   // the smoothing only needs the rate roughly
        foreach (Part part in parts) part.PrepareBlock((int)Position, frames);
        Sf2Frame f = default;
        for (int i = 0; i < frames; i++, Position++)
        {
            int at = (int)Position;
            int left, right;
            if (summed)
            {
                long mixed = 0, mixedRight = 0;
                foreach (Part part in parts)
                {
                    (short l, short r) = part.Frame(at, 0, 0);
                    if (stereo)
                    {
                        mixed += l;
                        mixedRight += part.Stereo ? r : l;
                    }
                    else
                    {
                        mixed += part.Stereo ? (short)((l + r) >> 1) : l;   // a stereo part as its mono mix (StereoBuffer.ToMono)
                    }
                }

                left = FixedAudio.Limit(mixed, softLimit);
                right = stereo ? FixedAudio.Limit(mixedRight, softLimit) : left;
            }
            else
            {
                long liveLeft = 0, liveRight = 0;
                for (int k = 0; k < MaxLive; k++)
                {
                    if (played[k] is not { } note) continue;
                    if (bend.Active)
                    {
                        (long bl, long br) = bentLive[k].Next(bend.Ratio(i), StepNote, note);   // the wheel: the live note steps faster or slower
                        liveLeft += fading[k] > 0 ? bl * fading[k] / Fade : bl;
                        liveRight += fading[k] > 0 ? br * fading[k] / Fade : br;
                        continue;
                    }

                    long nl = 0, nr = 0;
                    foreach (Sf2Voice voice in note)
                    {
                        if (!voice.Next(ref f, lean: true) || !f.Heard) continue;
                        nl += f.Left;
                        nr += f.Right;
                        liveLeft += fading[k] > 0 ? f.Left * fading[k] / Fade : f.Left;
                        liveRight += fading[k] > 0 ? f.Right * fading[k] / Fade : f.Right;
                    }

                    bentLive[k].Plain(nl, nr);
                }

                (short l, short r) = parts.Length == 0 ? ((short)0, (short)0) : parts[0].Frame(at, liveLeft, liveRight);
                left = l;
                right = r;
            }

            int o = i * channels;
            interleaved[o] = left;
            for (int ch = 1; ch < channels; ch++) interleaved[o + ch] = right;
            EndLive();
        }
    }

    public void Restart()
    {
        Position = 0;
        foreach (Part part in parts) part.Restart();
    }

    // Every voice is a function of its note and its age alone (its phase, envelopes, LFOs and filters start at its own first frame), and what is shared by the
    // voices is not state: the level and the end fade are measured before, the sum and the limiter hold nothing. So the voices that sound at the frame are
    // stepped silently from their own start up to it and nothing is saved (a voice that began long ago costs its age in steps, as the synth's does).
    public bool SkipTo(long frame)
    {
        Position = Math.Clamp(frame, 0, LengthFrames);
        foreach (Part part in parts) part.SkipTo((int)Position);
        return true;
    }

    public bool HasNoState => true;

    public long[] SaveState() => [];

    public void RestoreState(long[] values)
    {
    }

    // after a frame: a let-go note fades, a note that is done leaves its place
    private void EndLive()
    {
        for (int k = 0; k < MaxLive; k++)
        {
            if (played[k] is not { } note) continue;
            bool done = true;
            foreach (Sf2Voice v in note) done &= v.Done;
            if (fading[k] > 0 && --fading[k] == 0) done = true;
            if (done) played[k] = null;
        }
    }

    // the live notes asked for since the last buffer: new ones take a free place or the oldest one's, a let-go note starts to fade
    private void TakeLive()
    {
        while (ons.TryDequeue(out Sf2Voice[]? on))
        {
            int slot = Array.FindIndex(played, v => v is null);
            if (slot < 0) slot = (int)(liveCount % MaxLive);   // the oldest place goes
            played[slot] = on;
            bentLive[slot].Reset();
            fading[slot] = 0;
            liveCount++;
        }

        while (offs.TryDequeue(out int pitch))
        {
            for (int k = 0; k < MaxLive; k++)
            {
                if (played[k] is { Length: > 0 } note && note[0].Pitch == pitch && fading[k] == 0) fading[k] = Fade;
            }
        }
    }

    private const int BlockFrames = 1024;   // the frames summed voice by voice at a time (Part.PrepareBlock)

    /// <summary>One GM take: its voices by start, the level and the end fade it learned in its dry pass, its limiter.</summary>
    private sealed class Part
    {
        private readonly Sf2Voice[] voices;
        private readonly int[] active;
        private readonly int length;
        private readonly int fade;
        private readonly bool soft;
        private readonly long unity;
        private readonly bool fadeLeft;
        private readonly bool fadeRight;
        private readonly bool floats;
        private int activeCount;
        private int next;
        private readonly long[] blockLeft = new long[BlockFrames], blockRight = new long[BlockFrames];   // the sums of a block, voice by voice (PrepareBlock)
        private int blockFrom, blockCount;
        private long[][] groupLeft = [], groupRight = [];   // the sums of each group of voices when a block is split over threads
        private bool[]? ended;   // per active voice: whether it ended in the split block

        public Part(Sf2Plan plan, TwinMeasure? known, bool floats = false, int estimate = 0, bool oneThread = false, CancellationToken stop = default)
        {
            this.floats = floats;
            length = plan.Length;
            soft = plan.SoftLimit;
            Stereo = plan.Stereo;
            voices = [.. plan.Notes.Select(n => new Sf2Voice(plan, n, plan.Length)).OrderBy(v => v.Start)];
            active = new int[Math.Max(1, voices.Length)];
            fade = length < 2 ? 0 : EndDeclick.FadeOf(length, plan.Rate);
            if (known is { } kept)
            {
                (unity, fadeLeft, fadeRight) = (kept.Unity, kept.FadeLeft, kept.FadeRight);   // the same take was measured before: no dry pass
                Measured = kept;
                return;
            }

            // the dry pass: the loudest reference sample (level auto) and the last samples (the end fade applies only when one of them is not 0)
            long peak = 0;
            int watched = Math.Min(length, EndDeclick.Watched);
            long[] lastLeft = new long[watched], lastRight = new long[watched];
            int window = estimate > 0 ? estimate : EstimateFrames;
            int end = window > 0 && voices.Length > 0 ? (int)Math.Min(length, Math.Max(0, voices[0].Start) + (long)window) : length;
            bool shared = DryBlock > 0 && end > DryBlock && voices.Length > 1 && Environment.ProcessorCount > 1 && !oneThread;
            if (shared) peak = DryPassInBlocks(lastLeft, lastRight, end);
            else
            {
                for (int at = 0; at < end; at++)
                {
                    if ((at & 4095) == 0) stop.ThrowIfCancellationRequested();
                    if (activeCount == 0)
                    {
                        // no voice sounds: every frame up to the next voice is 0 (nothing to measure, the tail keeps its zeros), so the pass goes there at once
                        if (next >= voices.Length) break;
                        if (voices[next].Start > at)
                        {
                            at = Math.Min(length, voices[next].Start) - 1;
                            continue;
                        }
                    }

                    (long l, long r, long refLeft, long refRight) = Sum(at, lean: false);
                    peak = Math.Max(peak, Math.Max(Math.Abs(refLeft), Stereo ? Math.Abs(refRight) : 0));
                    int tail = at - (length - watched);
                    if (tail >= 0)
                    {
                        lastLeft[tail] = l;
                        lastRight[tail] = r;
                    }
                }
            }

            unity = plan.LevelAuto && plan.GainQ15 > 0 ? peak * 32768 / plan.GainQ15 : 0;
            // the build's float take tests the scaled sums (EndDeclick.ApplyFloat): a sum that is not 0 stays not 0
            fadeLeft = lastLeft.Any(v => floats ? v != 0 : Level(v) != 0);
            fadeRight = Stereo && lastRight.Any(v => floats ? v != 0 : Level(v) != 0);
            Measured = new TwinMeasure(unity, fadeLeft, fadeRight);

            Restart();
        }

        public bool Stereo { get; }

        public TwinMeasure Measured { get; }

        // the dry pass over several threads: the take is taken a block at a time, the voices that sound in a block are shared out, each thread sums its voices into
        // its own buffer and the buffers are added. A voice is a function of its note and its age alone and the sums are whole numbers, so the order changes nothing
        private long DryPassInBlocks(long[] lastLeft, long[] lastRight, int end)
        {
            int block = DryBlock, watched = lastLeft.Length;
            long peak = 0;
            List<int> sounding = [];
            List<long[]> buffers = [];
            Stack<long[]> free = new();
            for (int from = 0; from < end; from += block)
            {
                if (sounding.Count == 0)
                {
                    if (next >= voices.Length) break;
                    if (voices[next].Start >= from + block) continue;   // nothing sounds in this block
                }

                int to = Math.Min(end, from + block), count = to - from, first = from;
                while (next < voices.Length && voices[next].Start < to) sounding.Add(next++);
                buffers.Clear();
                Parallel.ForEach(
                    sounding,
                    () =>
                    {
                        long[] mine;
                        lock (free)
                        {
                            if (!free.TryPop(out mine!)) mine = new long[4 * block];
                            buffers.Add(mine);
                        }

                        Array.Clear(mine);
                        return mine;
                    },
                    (index, _, mine) =>
                    {
                        Sf2Voice v = voices[index];
                        Sf2Frame f = default;
                        for (int at = Math.Max(first, v.Start); at < to; at++)
                        {
                            if (!v.Next(ref f)) break;   // done: it stays done
                            if (!f.Heard) continue;
                            int o = 4 * (at - first);
                            mine[o] += f.Left;
                            mine[o + 1] += f.Right;
                            mine[o + 2] += f.ReferenceLeft;
                            mine[o + 3] += f.ReferenceRight;
                        }

                        return mine;
                    },
                    _ => { });
                for (int i = 0; i < count; i++)
                {
                    long l = 0, r = 0, refLeft = 0, refRight = 0;
                    foreach (long[] one in buffers)
                    {
                        l += one[4 * i];
                        r += one[(4 * i) + 1];
                        refLeft += one[(4 * i) + 2];
                        refRight += one[(4 * i) + 3];
                    }

                    peak = Math.Max(peak, Math.Max(Math.Abs(refLeft), Stereo ? Math.Abs(refRight) : 0));
                    int tail = from + i - (length - watched);
                    if (tail >= 0)
                    {
                        lastLeft[tail] = l;
                        lastRight[tail] = r;
                    }
                }

                lock (free)
                {
                    foreach (long[] one in buffers) free.Push(one);
                }

                // the voices that still sound at the end of the block go on into the next one
                sounding.RemoveAll(index => voices[index].Done || Math.Max(0, voices[index].Start) + voices[index].Frames <= to);
            }

            return peak;
        }

        /// <summary>Sums the voices of the frames from <paramref name="from"/> one voice at a time (each voice runs its frames in a row, which keeps its
        /// state in the cache); the frames then read the sums. A voice is a function of its own age and the sums are whole numbers, so the order changes
        /// nothing: the samples are those of frame by frame (live only, where the reference sums are not read).</summary>
        public void PrepareBlock(int from, int count)
        {
            count = Math.Min(count, BlockFrames);
            Array.Clear(blockLeft, 0, count);
            Array.Clear(blockRight, 0, count);
            int to = from + count;
            while (next < voices.Length && voices[next].Start < to) active[activeCount++] = next++;
            if (activeCount >= VoiceSplit.At && VoiceSplit.MayOnThisThread)
            {
                SumSplit(from, to);
                blockFrom = from;
                blockCount = count;
                return;
            }

            Sf2Frame f = default;
            for (int i = 0; i < activeCount; i++)
            {
                Sf2Voice v = voices[active[i]];
                bool ended = false;
                for (int at = Math.Max(from, v.Start); at < to; at++)
                {
                    if (!v.Next(ref f, lean: true)) { ended = true; break; }
                    if (!f.Heard) continue;
                    blockLeft[at - from] += f.Left;
                    blockRight[at - from] += f.Right;
                }

                if (ended) active[i--] = active[--activeCount];
            }

            blockFrom = from;
            blockCount = count;
        }

        // the voices of a block over threads (plan/pulse/heavy-branches.md A): each group sums its own voices into its own buffers, and the groups are added
        // after; the sums are whole numbers, so the samples are those of one thread. The voices that ended leave the active list afterwards.
        private void SumSplit(int from, int to)
        {
            int n = activeCount, count = to - from;
            int groups = Math.Clamp(n / VoiceSplit.PerGroup, 2, VoiceSplit.MaxGroups);
            if (groupLeft.Length < groups)
            {
                groupLeft = [.. Enumerable.Range(0, groups).Select(_ => new long[BlockFrames])];
                groupRight = [.. Enumerable.Range(0, groups).Select(_ => new long[BlockFrames])];
            }

            ended ??= new bool[active.Length];
            Parallel.For(0, groups, g =>
            {
                long[] l = groupLeft[g], r = groupRight[g];
                Array.Clear(l, 0, count);
                Array.Clear(r, 0, count);
                Sf2Frame f = default;
                for (int i = g * n / groups; i < (g + 1) * n / groups; i++)
                {
                    Sf2Voice v = voices[active[i]];
                    ended[i] = false;
                    for (int at = Math.Max(from, v.Start); at < to; at++)
                    {
                        if (!v.Next(ref f, lean: true))
                        {
                            ended[i] = true;
                            break;
                        }

                        if (!f.Heard) continue;
                        l[at - from] += f.Left;
                        r[at - from] += f.Right;
                    }
                }
            });

            for (int g = 0; g < groups; g++)
            {
                long[] l = groupLeft[g], r = groupRight[g];
                for (int k = 0; k < count; k++)
                {
                    blockLeft[k] += l[k];
                    blockRight[k] += r[k];
                }
            }

            for (int i = n - 1; i >= 0; i--)
            {
                if (ended[i]) active[i] = active[--activeCount];
            }

            VoiceSplit.Counted();
        }

        public void Restart()
        {
            blockCount = 0;
            next = 0;
            activeCount = 0;
            foreach (Sf2Voice v in voices) v.Reset();
        }

        /// <summary>Puts the part where it stands before frame <paramref name="frame"/>: the voices that began earlier and still sound have run their age.</summary>
        public void SkipTo(int frame)
        {
            Restart();
            Sf2Frame skipped = default;
            while (next < voices.Length && voices[next].Start < frame)
            {
                int index = next++;
                Sf2Voice v = voices[index];
                int steps = frame - Math.Max(0, v.Start);   // a voice joins at its start, or at frame 0 when it began before the take
                if (steps >= v.Frames) continue;   // over before the frame: the sum would have dropped it
                for (int i = 0; i < steps; i++) v.Next(ref skipped, lean: true);
                active[activeCount++] = index;
            }
        }

        /// <summary>The take's samples at a frame, with the live notes added before the level (they sound at the take's level).</summary>
        public (short Left, short Right) Frame(int at, long liveLeft, long liveRight)
        {
            (long l, long r, _, _) = Sum(at, lean: true);
            l = Level(l + liveLeft);
            r = Level(r + liveRight);
            int k = at - (length - fade);
            if (fade >= 2 && k >= 0)
            {
                if (fadeLeft) l = EndDeclick.Faded(l, k, fade);
                if (fadeRight) r = EndDeclick.Faded(r, k, fade);
            }

            short left = FixedAudio.Limit(l, soft);
            return (left, Stereo ? FixedAudio.Limit(r, soft) : left);
        }

        /// <summary>The take's samples at a frame in a float take (<c>SampledInstruments.Gm.FloatOut</c>): the sums times the level factor, then the end fade, at the 16-bit scale.</summary>
        public (double Left, double Right) FrameFloat(int at)
        {
            (long l, long r, _, _) = Sum(at, lean: true);
            double factor = unity > 0 ? 16423.0 / unity : 1.0;
            double left = l * factor, right = r * factor;
            int k = at - (length - fade);
            if (fade >= 2 && k >= 0)
            {
                if (fadeLeft) left = left * EndDeclick.GainOf(k, fade) / 32768.0;
                if (fadeRight) right = right * EndDeclick.GainOf(k, fade) / 32768.0;
            }

            return (left, Stereo ? right : left);
        }

        private long Level(long v) => unity > 0 ? v * 16423 / unity : v;

        // the voices that sound at a frame, summed (sound and reference); a voice joins at its start and leaves when it ends
        private (long Left, long Right, long ReferenceLeft, long ReferenceRight) Sum(int at, bool lean)
        {
            int k = at - blockFrom;
            if (k >= 0 && k < blockCount) return (blockLeft[k], blockRight[k], 0, 0);   // summed already, voice by voice (the reference is not asked for live)
            while (next < voices.Length && voices[next].Start <= at) active[activeCount++] = next++;
            long l = 0, r = 0, refLeft = 0, refRight = 0;
            Sf2Frame f = default;
            for (int i = 0; i < activeCount; i++)
            {
                Sf2Voice v = voices[active[i]];
                if (v.Next(ref f, lean))
                {
                    if (!f.Heard) continue;
                    l += f.Left;
                    r += f.Right;
                    refLeft += f.ReferenceLeft;
                    refRight += f.ReferenceRight;
                    continue;
                }

                active[i--] = active[--activeCount];   // done: the last one takes its place (a sum of longs does not care about order)
            }

            return (l, r, refLeft, refRight);
        }
    }
}
