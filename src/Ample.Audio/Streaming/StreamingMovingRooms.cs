using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    /// <summary>
    /// A delay whose time or feedback moves, as the build's DelayCurved and the curved path of DelayD: the echo is read through a pointer between two samples, so
    /// a moving time bends the pitch of the echo and never jumps. A time that moves is counted in 1/65536 of a sample, one that stands still in whole samples.
    /// </summary>
    private sealed class MovingDelayStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly bool off;
        private readonly int channels, size;
        private readonly long[][] input, echo;
        private readonly double[][] inputF, echoF;
        private MovingValue? lengths, feedbacks;
        private long length, at, take;
        private int feedback, mix;
        private Ramp mixRamp;

        /// <summary>Initializes a new instance of the <see cref="MovingDelayStream"/> class.</summary>
        /// <param name="off">Whether the block is off.</param>
        /// <param name="floats">Whether it reads and gives floats (ample 3).</param>
        /// <param name="length">The length in 1/65536 of a sample; the longest one when it moves.</param>
        /// <param name="lengths">The length as it moves, or null.</param>
        /// <param name="feedback">The feedback in hundredths of a percent.</param>
        /// <param name="feedbacks">The feedback as it moves, or null.</param>
        /// <param name="mix">The mix in hundredths of a percent.</param>
        /// <param name="channels">The channels.</param>
        public MovingDelayStream(bool off, bool floats, long length, MovingValue? lengths, int feedback, MovingValue? feedbacks, int mix, int channels)
        {
            (this.off, Floats, this.length, this.lengths) = (off, floats, length, lengths);
            (this.feedback, this.feedbacks, this.mix, this.channels) = (feedback, feedbacks, mix, channels);
            size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)((length >> 16) + 4));   // room for a longer time, so a turned knob keeps the echoes
            long[][] whole = [new long[floats ? 0 : size], new long[floats ? 0 : size]];
            double[][] exact = [new double[floats ? size : 0], new double[floats ? size : 0]];
            (input, inputF) = (whole, exact);
            echo = [new long[whole[0].Length], new long[whole[0].Length]];
            echoF = [new double[exact[0].Length], new double[exact[0].Length]];
        }

        public bool Floats { get; }

        public bool GivesFloat => Floats;

        public LiveCurve? MixCurve { get; set; }

        public StreamTiming? Timing { get; init; }

        public string BlockType => "delay";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TakesFloat(bool inputFloat) => Floats;

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not MovingDelayStream o || o.off != off || o.channels != channels || o.Floats != Floats || (o.length >> 16) + 4 > size) return false;
            mixRamp.Retune(mix, o.mix);
            (length, lengths, feedback, feedbacks, mix, MixCurve) = (o.length, o.lengths, o.feedback, o.feedbacks, o.mix, o.MixCurve);
            return true;
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            for (int f = 0; f < frames; f++, at++)
            {
                (int slot, int here, int before, long frac, int blend) = Place(first + f);
                double wetness = blend >= 0 ? 10000 : mixRamp.Next(mix);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0;
                    double heard = inputF[ch][here] + ((inputF[ch][before] - inputF[ch][here]) * frac / 65536.0);
                    double back = echoF[ch][here] + ((echoF[ch][before] - echoF[ch][here]) * frac / 65536.0);
                    double e = heard + (back * feedback / 10000.0);
                    (inputF[ch][slot], echoF[ch][slot]) = (x, e);
                    double y = x + (e * wetness / 10000.0);
                    if (blend >= 0) y = (x * (10000 - blend) / 10000.0) + (y * blend / 10000.0);
                    interleaved[i] = (float)(y / 32768.0);
                }
            }
        }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            for (int f = 0; f < frames; f++, at++)
            {
                (int slot, int here, int before, long frac, int blend) = Place(first + f);
                int wetness = blend >= 0 ? 10000 : mixRamp.Next(mix);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    long heard = input[ch][here] + ((input[ch][before] - input[ch][here]) * frac >> 16);
                    long back = echo[ch][here] + ((echo[ch][before] - echo[ch][here]) * frac >> 16);
                    long e = Math.Clamp(heard + (back * feedback / 10000), int.MinValue, int.MaxValue);
                    (input[ch][slot], echo[ch][slot]) = (x, e);
                    int y = (int)Math.Clamp(x + (e * wetness / 10000), int.MinValue, int.MaxValue);
                    interleaved[i] = blend >= 0 ? Blend(x, y, blend) : FixedAudio.Clip(y);
                }
            }
        }

        // the slot of this frame, the two samples the echo lies between, how far it lies back from the first to the second, and the mix of a curve (or -1); the
        // slots of frames before the first are silent
        private (int Slot, int Here, int Before, long Frac, int Blend) Place(long frame)
        {
            if (lengths is not null) length = (long)lengths.At(frame);
            if (feedbacks is not null) feedback = (int)feedbacks.At(frame);
            long back = at - (length >> 16);
            int blend = MixCurve is { } m && Timing is { } t ? m.At(t.SongSample(Math.Max(0, frame))) : -1;
            return ((int)(at & (size - 1)), (int)(back & (size - 1)), (int)((back - 1) & (size - 1)), length & 0xFFFF, blend);
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        private void Walk(StateIo io)
        {
            io.Io(ref length); io.Io(ref feedback); io.Io(ref mix); io.Io(ref mixRamp); io.Io(ref at); io.Io(ref take);
            io.Io(input); io.Io(echo); io.Io(inputF); io.Io(echoF);
        }

        public void Reset()
        {
            (at, take, mixRamp.Left) = (0, 0, 0);
            foreach (long[] r in input) Array.Clear(r);
            foreach (long[] r in echo) Array.Clear(r);
            foreach (double[] r in inputF) Array.Clear(r);
            foreach (double[] r in echoF) Array.Clear(r);
        }
    }

    /// <summary>
    /// A room whose size or decay moves, as the build's ReverbCurved and ReverbCurvedD: the decay sets the feedback every sample; the size sets the length of each
    /// comb once per <see cref="AudioEffects.RoomFade"/> samples of the take, and the comb fades from its old length to the new one over the next ones.
    /// </summary>
    private sealed class MovingReverbStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private const long Damping = 9830;
        private static readonly int[] CombBase = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], AllPassBase = [556, 441, 341, 225];
        private readonly bool off;
        private readonly int channels, rate, fine;
        private readonly long lowCoefficient;
        private readonly long[][] rings, stores, passes;
        private readonly double[][] ringsF, storesF, passesF;
        private readonly int[] ringAt = new int[2 * 8], passAt = new int[2 * 4], taps = new int[2 * 8], nexts = new int[2 * 8];
        private readonly long[] low = new long[2];
        private readonly double[] lowF = new double[2];
        private MovingValue? sizes, decays;
        private int size, decay, mix, lastDecay = -1, fade;
        private long feedback, gain, take, next = -1;
        private Ramp mixRamp;

        public MovingReverbStream(bool off, bool floats, int size, MovingValue? sizes, int decay, MovingValue? decays, int mix, int fine, int rate, int channels)
        {
            (this.off, Floats, this.size, this.sizes, this.decay, this.decays) = (off, floats, size, sizes, decay, decays);
            (this.mix, this.fine, this.rate, this.channels) = (mix, fine, rate, channels);
            lowCoefficient = AudioEffects.CutoffCoefficient(160, rate);
            int[] combs = new int[2 * 8], alls = new int[2 * 4];
            for (int k = 0; k < combs.Length; k++) combs[k] = (int)(((long)Comb(k) * rate * 16000 / (44100L * 11000)) + 3);
            for (int k = 0; k < alls.Length; k++) alls[k] = Math.Max(1, (int)((long)(AllPassBase[k % 4] + (k >= 4 ? 23 : 0)) * rate / 44100));
            rings = [.. combs.Select(n => new long[floats ? 0 : n])];
            ringsF = [.. combs.Select(n => new double[floats ? n : 0])];
            passes = [.. alls.Select(n => new long[floats ? 0 : n])];
            passesF = [.. alls.Select(n => new double[floats ? n : 0])];
            stores = [new long[8], new long[8]];
            storesF = [new double[8], new double[8]];
        }

        public bool Floats { get; }

        public bool GivesFloat => Floats;

        public LiveCurve? MixCurve { get; set; }

        public StreamTiming? Timing { get; init; }

        public string BlockType => "reverb";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TakesFloat(bool inputFloat) => Floats;

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not MovingReverbStream o || o.off != off || o.channels != channels || o.Floats != Floats || o.fine != fine || o.rate != rate) return false;
            mixRamp.Retune(mix, o.mix);
            (size, sizes, decay, decays, mix, MixCurve) = (o.size, o.sizes, o.decay, o.decays, o.mix, o.MixCurve);
            return true;   // the combs go to their new length in the next block, with its fade
        }

        // the length of a comb at 44.1 kHz in the classic room: those of the right side are a little longer
        private static int Comb(int k) => CombBase[k % 8] + (k >= 8 ? 23 : 0);

        // the values of a frame of the take: the feedback, and at the start of a block (or after a jump) the lengths the combs fade between
        private void Move(long frame)
        {
            const int Block = AudioEffects.RoomFade;
            frame = Math.Max(0, frame);
            if (decays is not null) decay = (int)decays.At(frame);
            if (decay != lastDecay)
            {
                lastDecay = decay;
                feedback = 22938 + (9175L * decay / 9500);
                double g = feedback / 32768.0;
                gain = (long)Math.Round(32768 * Math.Sqrt(0.5 * (1 - (g * g)) / CombBase.Length));
            }

            fade = (int)(frame % Block);
            if (fade == 0 || frame != next)
            {
                bool runs = frame == next;   // the block before this one ended here: its lengths are where the fade starts
                long start = frame - fade;
                int now = sizes is null ? size : (int)sizes.At(start), before = sizes is null ? size : (int)sizes.At(Math.Max(0, start - Block));
                for (int k = 0; k < taps.Length; k++)
                {
                    taps[k] = runs ? nexts[k] : AudioEffects.CombLength(Comb(k), rate, before);
                    nexts[k] = AudioEffects.CombLength(Comb(k), rate, now);
                }
            }

            next = frame + 1;
        }

        private int Wetness(long frame, out int blend)
        {
            blend = MixCurve is { } m && Timing is { } t ? m.At(t.SongSample(Math.Max(0, frame))) : -1;
            return blend >= 0 ? 10000 : mixRamp.Next(mix);
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            double damping = Damping / 32768.0, k0 = lowCoefficient / 32768.0;
            for (int f = 0; f < frames; f++)
            {
                Move(first + f);
                double wetness = Wetness(first + f, out int blend), gainD = gain / 32768.0, feedbackD = feedback / 32768.0;
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0;
                    lowF[ch] = Vanishing.Settled(lowF[ch] + (k0 * (x - lowF[ch])));
                    double feed = (x - lowF[ch]) * gainD, wet = 0;
                    for (int c = 0; c < 8; c++)
                    {
                        int k = (ch * 8) + c, write = ringAt[k];
                        double[] ring = ringsF[k];
                        double delayed = ring[Back(write, taps[k], ring.Length)];
                        if (nexts[k] != taps[k]) delayed += (ring[Back(write, nexts[k], ring.Length)] - delayed) * fade / (double)AudioEffects.RoomFade;
                        storesF[ch][c] = Vanishing.Settled((delayed * (1 - damping)) + (storesF[ch][c] * damping));
                        ring[write] = feed + (storesF[ch][c] * feedbackD);
                        wet += delayed;
                        ringAt[k] = write + 1 == ring.Length ? 0 : write + 1;
                    }

                    for (int c = 0; c < 4; c++)
                    {
                        int k = (ch * 4) + c, place = passAt[k];
                        double[] ring = passesF[k];
                        double delayed = ring[place], into = wet;
                        wet = delayed - into;
                        ring[place] = Vanishing.Settled(into + (delayed * 0.5));
                        passAt[k] = place + 1 == ring.Length ? 0 : place + 1;
                    }

                    double y = x + (wet * wetness / 10000.0);
                    if (blend >= 0) y = (x * (10000 - blend) / 10000.0) + (y * blend / 10000.0);
                    interleaved[i] = (float)(y / 32768.0);
                }
            }
        }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                Move(first + f);
                int wetness = Wetness(first + f, out int blend);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    long raised = (long)x << fine;
                    low[ch] += lowCoefficient * (raised - low[ch]) >> 15;
                    long feed = (raised - low[ch]) * gain >> 15, wet = 0;
                    for (int c = 0; c < 8; c++)
                    {
                        int k = (ch * 8) + c, write = ringAt[k];
                        long[] ring = rings[k];
                        long delayed = ring[Back(write, taps[k], ring.Length)];
                        if (nexts[k] != taps[k]) delayed += (ring[Back(write, nexts[k], ring.Length)] - delayed) * fade >> AudioEffects.RoomFadeBits;
                        stores[ch][c] = ((delayed * (32768 - Damping)) + (stores[ch][c] * Damping)) >> 15;
                        ring[write] = feed + (stores[ch][c] * feedback >> 15);
                        wet += delayed;
                        ringAt[k] = write + 1 == ring.Length ? 0 : write + 1;
                    }

                    for (int c = 0; c < 4; c++)
                    {
                        int k = (ch * 4) + c, place = passAt[k];
                        long[] ring = passes[k];
                        long delayed = ring[place], into = wet;
                        wet = delayed - into;
                        ring[place] = into + (delayed >> 1);
                        passAt[k] = place + 1 == ring.Length ? 0 : place + 1;
                    }

                    int y = (int)Math.Clamp(x + (AudioEffects.Rounded(wet, fine) * wetness / 10000), int.MinValue, int.MaxValue);
                    interleaved[i] = blend >= 0 ? Blend(x, y, blend) : FixedAudio.Clip(y);
                }
            }
        }

        private static int Back(int write, int tap, int length) => write >= tap ? write - tap : write - tap + length;

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // the lengths of the combs are worked out again from the place in the song (next is not kept)
        private void Walk(StateIo io)
        {
            io.Io(ref size); io.Io(ref decay); io.Io(ref mix); io.Io(ref mixRamp); io.Io(ref take); io.Io(rings); io.Io(stores); io.Io(passes);
            io.Io(ringAt); io.Io(passAt); io.Io(low); io.Io(ringsF); io.Io(storesF); io.Io(passesF); io.Io(lowF);
            if (io.Loading) next = -1;
        }

        public void Reset()
        {
            (take, next, mixRamp.Left) = (0, -1, 0);
            foreach (long[] r in rings.Concat(stores).Concat(passes)) Array.Clear(r);
            foreach (double[] r in ringsF.Concat(storesF).Concat(passesF)) Array.Clear(r);
            Array.Clear(ringAt);
            Array.Clear(passAt);
            Array.Clear(low);
            Array.Clear(lowF);
        }
    }
}
