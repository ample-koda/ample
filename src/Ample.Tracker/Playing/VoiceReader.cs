// After OpenMPT soundlib/Fastmix.cpp, IntMixer.h and Resampler.h (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

/// <summary>Moves a voice through its sample and reads it. Places are whole numbers of 1/2^32 frame, so the length of a block changes
/// nothing, and a voice that only moves ends up exactly where one that sounds does.</summary>
internal sealed class VoiceReader
{
    /// <summary>The longest block.</summary>
    internal const int MostFrames = 512;

    private const double One = 4294967296.0;

    /// <summary>What was read: the left side, or both when the sample is mono.</summary>
    internal readonly double[] Left = new double[MostFrames];

    /// <summary>The right side of a stereo sample.</summary>
    internal readonly double[] Right = new double[MostFrames];

    private readonly Engine engine;
    private readonly Score score;
    private readonly int[] vi;
    private readonly double[] vd;
    private readonly int[] near = new int[8];
    private readonly bool imprecise;
    private readonly bool old;
    private int edge;      // the lowest frame of the run that was made last

    // what the chip of the Amiga looks at: the place of this frame, and the step to the next in 1/2^32
    private short[] lookCopy = [];
    private ScoreSample lookSample;
    private int lookVoice;
    private int lookPlace;
    private double lookPart;
    private double lookStep;

    internal VoiceReader(Engine engine)
    {
        this.engine = engine;
        score = engine.Score;
        vi = engine.Vi;
        vd = engine.Vd;
        imprecise = score.Quirks.Has(Quirk.ItPingpongMode);
        old = score.Quirks.Has(Quirk.ImprecisePingPongLoops);
        lookSample = score.Samples[0];
    }

    /// <summary>Moves a voice without sound; gives the frames until its end.</summary>
    internal int Skip(int c, int frames) => Run(c, frames, false);

    /// <summary>Reads the next frames of a voice into <see cref="Left"/> and <see cref="Right"/>, with silence after its end; gives the
    /// frames until its end.</summary>
    internal int Read(int c, int frames) => Run(c, frames, true);

    private int Run(int c, int frames, bool sounds)
    {
        int v = c * V.Size, w = c * W.Size, done = 0;
        bool still = vi[v + V.Inc] == 0 && vd[w + W.IncFrac] == 0;
        // no song brings a voice that goes on, or one that stands, outside its sample; a saved state that somebody changed can
        if (vi[v + V.Pos] < 0 && (still || vi[v + V.Backward] == 0)) vi[v + V.Pos] = 0;
        if (still && vi[v + V.Pos] >= vi[v + V.Length]) vi[v + V.Pos] = Math.Max(0, vi[v + V.Length] - 1);
        while (done < frames && vi[v + V.Length] != 0)
        {
            int left = frames - done, run = still ? left : FramesToEdge(v, w, left);
            if (run > 0)
            {
                if (sounds) ReadRun(v, w, done, run);
                Move(v, w, run);
                done += run;
            }

            // the end of a loop or a sample is met by the frame after it: until then the voice stands past it (GetSampleCount, Fastmix.cpp of OpenMPT)
            if (run > 0 && !still) AtEnd(v);
            else if (!still) Turn(v, w);
        }

        for (int i = done; sounds && i < frames; i++)
        {
            Left[i] = 0;
            Right[i] = 0;
        }

        return done;
    }

    /// <summary>The lowest frame that the voice reaches when it goes back; one that starts before its loop turns at once (GetSampleCount, Fastmix.cpp
    /// 111-137 of OpenMPT).</summary>
    private int LowEdge(int v) => vi[v + V.Loop] != 0 ? vi[v + V.LoopStart] : 0;

    /// <summary>How many frames are read before the voice leaves its loop or its sample, at most a number.</summary>
    private int FramesToEdge(int v, int w, int most)
    {
        int position = vi[v + V.Pos], whole = vi[v + V.Inc];
        double part = vd[w + W.Frac], step = vd[w + W.IncFrac], size = whole + step / One;
        bool back = vi[v + V.Backward] != 0;
        int low = LowEdge(v), high = vi[v + V.Length];
        edge = low;
        if (back ? position < low : position >= high) return 0;
        double way = back ? position - low + part / One : high - position - part / One;
        int run = (int)Math.Max(0, Math.Min(most, Math.Floor(way / size) - 1));
        while (run < most)
        {
            bool inside;
            if (back) inside = position - (double)whole * run + Math.Floor((part - step * run) / One) >= low;
            else inside = position + (double)whole * run + Math.Floor((part + step * run) / One) < high;
            if (!inside) break;
            run++;
        }

        return run;
    }

    private void Move(int v, int w, int run)
    {
        double part = vd[w + W.Frac], way = vd[w + W.IncFrac] * run, whole = (double)vi[v + V.Inc] * run;
        if (vi[v + V.Backward] != 0)
        {
            way = -way;
            whole = -whole;
        }

        double sum = part + way, carry = Math.Floor(sum / One);
        vd[w + W.Frac] = sum - carry * One;
        vi[v + V.Pos] = (int)Math.Clamp(vi[v + V.Pos] + whole + carry, -1073741824.0, 1073741823.0);
    }

    /// <summary>What ProTracker does as soon as the last frame has sounded: the sample that waits takes over, and a loop from frame 0 starts anew at
    /// its first frame, as a sample does (Fastmix.cpp 512-552 of OpenMPT).</summary>
    private void AtEnd(int v)
    {
        if (vi[v + V.Backward] != 0 || vi[v + V.Pos] < vi[v + V.Length]) return;
        if (vi[v + V.Swap] != 0)
        {
            Swap(v);
            return;
        }

        if (!score.Quirks.Has(Quirk.ModOneShotLoops) || vi[v + V.Loop] == 0 || vi[v + V.LoopStart] != 0) return;
        int end = score.Samples[vi[v + V.Sample]].LoopEnd;
        vi[v + V.LoopEnd] = end;
        vi[v + V.Length] = end;
        vi[v + V.Pos] = 0;
        vi[v + V.Wrapped] = 0;
    }

    /// <summary>What happens at the end of a loop or a sample.</summary>
    private void Turn(int v, int w)
    {
        int position = vi[v + V.Pos], start = vi[v + V.LoopStart], end = vi[v + V.Length];
        bool loops = vi[v + V.Loop] != 0;
        if (vi[v + V.Backward] == 0)
        {
            if (position < end) return;
            if (!loops)
            {
                Finish(v);
                return;
            }

            if (vi[v + V.PingPong] != 0 && old) OldMirror(v, w, end, start);
            else if (vi[v + V.PingPong] != 0) Mirror(v, w, 2.0 * end - position - (imprecise ? 1 : 0) - (vd[w + W.Frac] == 0 ? 0 : 1), 1);
            else
            {
                int real = score.Samples[vi[v + V.Sample]].LoopEnd, over = position - end;
                if (vi[v + V.Held] == 0 && real > 0 && real < end)
                {
                    // the whole sample has sounded once; from now on only its loop
                    end = real;
                    vi[v + V.LoopEnd] = real;
                    vi[v + V.Length] = real;
                }

                // a step longer than the loop ends the voice: the mixer goes back once (GetSampleCount, Fastmix.cpp 176-212 of OpenMPT)
                if (over >= end - start)
                {
                    Finish(v);
                    return;
                }

                vi[v + V.Pos] = start + over;
            }

            vi[v + V.Wrapped] = 1;
            return;
        }

        if (position >= edge) return;
        if (!loops)
        {
            Finish(v);
            return;
        }

        vi[v + V.Wrapped] = 1;
        double part = vd[w + W.Frac];
        if (vi[v + V.PingPong] != 0 && old) OldMirror(v, w, end, start);
        else if (vi[v + V.PingPong] != 0) Mirror(v, w, 2.0 * start - position - (part == 0 ? 0 : 1), 0);
        else
        {
            // back at the end, whatever the step was: only the part of a frame is turned, and that is lost when the step was too long
            int ahead = 2 * start - position - (part == 0 ? 0 : 1);
            vd[w + W.Frac] = part == 0 || ahead >= (start + end) / 2 ? 0 : One - part;
            vi[v + V.Pos] = end - 1;
        }
    }

    /// <summary>The turn of ModPlug: one frame less exact, and a step that is longer than the loop starts at its edge.</summary>
    private void OldMirror(int v, int w, int end, int start)
    {
        double part = vd[w + W.Frac];
        int position = vi[v + V.Pos];
        vd[w + W.Frac] = part == 0 ? 0 : One - part;
        if (vi[v + V.Backward] == 0)
        {
            int back = 2 * end - position;
            vi[v + V.Backward] = 1;
            vi[v + V.Pos] = back <= start || back >= end ? end - 1 : back;
            return;
        }

        int ahead = 2 * start - position - (part == 0 ? 0 : 1);
        vi[v + V.Backward] = 0;
        vi[v + V.Pos] = ahead < start || ahead >= (start + end) / 2 ? start : ahead;
    }

    /// <summary>Turns round at an edge: the place on the other side of it, and the part of a frame turned as well.</summary>
    private void Mirror(int v, int w, double wanted, int back)
    {
        double place = wanted;
        int start = vi[v + V.LoopStart], end = vi[v + V.LoopEnd];
        double part = vd[w + W.Frac];
        if (part != 0) vd[w + W.Frac] = One - part;
        vi[v + V.Backward] = back;

        // back from the edge itself the voice stands just past the loop, where the readers find its last frame once more
        if (place < start || place >= (back != 0 ? end + 1 : Math.Max(start + 1, (start + end) / 2)))
        {
            place = start;
            vd[w + W.Frac] = 0;
        }

        vi[v + V.Pos] = (int)place;
    }

    private void Finish(int v)
    {
        vi[v + V.Length] = 0;
        vi[v + V.Pos] = 0;
        vd[v / V.Size * W.Size + W.Frac] = 0;
        vi[v + V.Backward] = 0;
        vi[v + V.Sounding] = 0;
    }

    /// <summary>The sample that waited for the end of the loop takes over (ProTracker).</summary>
    private void Swap(int v)
    {
        int next = vi[v + V.Swap];
        vi[v + V.Swap] = 0;
        ScoreSample sound = score.Samples[next];
        vi[v + V.Sample] = next;
        if (!sound.HasSound || (sound.LoopEnd == 0 && score.Quirks.Has(Quirk.ModOneShotLoops)))
        {
            Finish(v);
            return;
        }

        engine.TakeSample(v, sound);
        vi[v + V.Pos] = sound.LoopStart;
        if (sound.LoopEnd == 0)
        {
            // without a loop it plays once, from its start
            vi[v + V.Wrapped] = 0;
            return;
        }

        vi[v + V.Length] = sound.LoopEnd;
        vi[v + V.LoopEnd] = sound.LoopEnd;
        vi[v + V.Wrapped] = 1;
    }

    /// <summary>The frame that the ear hears a number of frames away. Before its start and after its end a sample stays at its first and its last value, so that
    /// the readers make no click there (PrecomputeLoopsImpl, ModSample.cpp 431-440 of OpenMPT).</summary>
    private int Neighbour(int v, int at)
    {
        int start = vi[v + V.LoopStart], end = vi[v + V.Length], place = at;
        if (vi[v + V.Loop] == 0) return Math.Clamp(place, 0, end - 1);
        int length = end - start;
        if (place >= end)
        {
            int over = place - end;
            if (vi[v + V.PingPong] == 0) return start + over % length;
            over = (over + (imprecise ? 1 : 0)) % (2 * length);
            return over < length ? end - 1 - over : start + over - length;
        }

        if (place >= start || vi[v + V.Wrapped] == 0) return Math.Max(0, place);
        int under = start - 1 - place;
        if (vi[v + V.PingPong] == 0) return end - 1 - under % length;
        under %= 2 * length;
        return under < length ? start + under : end - 1 - (under - length);
    }

    private void ReadRun(int v, int w, int first, int run)
    {
        int number = vi[v + V.Sample], kernel = vi[v + V.Kernel];
        ScoreSample sample = score.Samples[number];
        short[] copy = engine.Turned.Copies[number];
        ReadOnlySpan<short> data = copy.Length > 0 ? copy : sample.Data.Span;
        if (data.Length == 0)
        {
            for (int i = first; i < first + run; i++)
            {
                Left[i] = 0;
                Right[i] = 0;
            }

            return;
        }

        double scale = sample.Scale;
        if (kernel == 5 && engine.Paula is not null)
        {
            lookCopy = copy;
            lookSample = sample;
            lookVoice = v;
            lookPlace = vi[v + V.Pos];
            lookPart = vd[w + W.Frac];
            lookStep = vi[v + V.Inc] * One + vd[w + W.IncFrac];
            engine.Paula.Read(this, v / V.Size, first, run, engine.Gi[G.Light] != 0, scale);
            for (int i = first; sample.Stereo && i < first + run; i++) Right[i] = Left[i];
            return;
        }

        if (kernel == 1) ReadLinear(v, w, first, run, data, sample.Stereo, scale);
        else if (kernel == 2) ReadCubic(v, w, first, run, data, sample.Stereo, scale);
        else if (kernel >= 3 && kernel != 5) ReadSinc(v, w, first, run, data, sample.Stereo, scale, kernel);
        else ReadNearest(v, w, first, run, data, sample.Stereo, scale);
    }

    /// <summary>The value of the sample at one of the looks of the chip inside a frame.</summary>
    internal int Look(int look, int looks)
    {
        double way = Math.Floor(lookStep / looks) * look, sum = lookPart + (vi[lookVoice + V.Backward] != 0 ? -way : way), over = Math.Floor(sum / One);
        int place = lookPlace + (int)over;
        if (place < 0 || place >= vi[lookVoice + V.Length] || over < 0) place = Neighbour(lookVoice, place);
        if (place < 0) return 0;
        ReadOnlySpan<short> data = lookCopy.Length > 0 ? lookCopy : lookSample.Data.Span;
        return lookSample.Stereo ? (Value(data, place * 2) + Value(data, place * 2 + 1)) / 2 : Value(data, place);
    }

    /// <summary>The next frame for the chip.</summary>
    internal void StepOn()
    {
        double sum = lookPart + (vi[lookVoice + V.Backward] != 0 ? -lookStep : lookStep), over = Math.Floor(sum / One);
        lookPart = sum - over * One;
        lookPlace += (int)over;
    }

    private void ReadNearest(int v, int w, int first, int run, ReadOnlySpan<short> data, bool stereo, double scale)
    {
        int position = vi[v + V.Pos], way = vi[v + V.Backward] != 0 ? -1 : 1, whole = vi[v + V.Inc] * way;
        double part = vd[w + W.Frac], step = vd[w + W.IncFrac] * way;
        int high = vi[v + V.Length] - 1;
        for (int i = first; i < first + run; i++)
        {
            // the frame that is nearest, not the one before (NoInterpolation, MixerInterface.h 48-51 of OpenMPT)
            int at = part < One / 2 ? position : position + 1;
            if (at > high) at = Neighbour(v, at);
            if (stereo)
            {
                Left[i] = data[at * 2] * scale;
                Right[i] = data[at * 2 + 1] * scale;
            }
            else Left[i] = data[at] * scale;

            position += whole;
            part += step;
            if (part >= One)
            {
                part -= One;
                position++;
            }
            else if (part < 0)
            {
                part += One;
                position--;
            }
        }
    }

    private static int Value(ReadOnlySpan<short> data, int index) => index < 0 || index >= data.Length ? 0 : data[index];

    private void ReadLinear(int v, int w, int first, int run, ReadOnlySpan<short> data, bool stereo, double scale)
    {
        int position = vi[v + V.Pos], way = vi[v + V.Backward] != 0 ? -1 : 1, whole = vi[v + V.Inc] * way, high = vi[v + V.Length] - 1;
        double part = vd[w + W.Frac], step = vd[w + W.IncFrac] * way;
        for (int i = first; i < first + run; i++)
        {
            int here = position <= high ? position : Neighbour(v, position), next = position < high ? position + 1 : Neighbour(v, position + 1);
            double t = part / One;
            if (stereo)
            {
                int a = data[here * 2], b = next < 0 ? 0 : data[next * 2], c = data[here * 2 + 1], d = next < 0 ? 0 : data[next * 2 + 1];
                Left[i] = (a + (b - a) * t) * scale;
                Right[i] = (c + (d - c) * t) * scale;
            }
            else
            {
                int a = data[here], b = next < 0 ? 0 : data[next];
                Left[i] = (a + (b - a) * t) * scale;
            }

            position += whole;
            part += step;
            if (part >= One)
            {
                part -= One;
                position++;
            }
            else if (part < 0)
            {
                part += One;
                position--;
            }
        }
    }

    private void ReadCubic(int v, int w, int first, int run, ReadOnlySpan<short> data, bool stereo, double scale)
    {
        int position = vi[v + V.Pos], way = vi[v + V.Backward] != 0 ? -1 : 1, whole = vi[v + V.Inc] * way, high = vi[v + V.Length] - 2;
        double part = vd[w + W.Frac], step = vd[w + W.IncFrac] * way;
        double[] weights = Kernel.Cubic;
        int low = LowSafe(v, 1);
        for (int i = first; i < first + run; i++)
        {
            int k = (int)(part / 16777216.0) * 4, n0 = position - 1, n1 = position, n2 = position + 1, n3 = position + 2;
            if (position < low || position >= high)
            {
                n0 = Neighbour(v, n0);
                if (position > high + 1) n1 = Neighbour(v, n1);
                n2 = Neighbour(v, n2);
                n3 = Neighbour(v, n3);
            }

            if (stereo)
            {
                Left[i] = (Value(data, n0 * 2) * weights[k] + data[n1 * 2] * weights[k + 1] + Value(data, n2 * 2) * weights[k + 2]
                    + Value(data, n3 * 2) * weights[k + 3]) * scale;
                Right[i] = ((n0 < 0 ? 0 : Value(data, n0 * 2 + 1)) * weights[k] + data[n1 * 2 + 1] * weights[k + 1]
                    + (n2 < 0 ? 0 : Value(data, n2 * 2 + 1)) * weights[k + 2] + (n3 < 0 ? 0 : Value(data, n3 * 2 + 1)) * weights[k + 3]) * scale;
            }
            else
            {
                Left[i] = (Value(data, n0) * weights[k] + data[n1] * weights[k + 1] + Value(data, n2) * weights[k + 2]
                    + Value(data, n3) * weights[k + 3]) * scale;
            }

            position += whole;
            part += step;
            if (part >= One)
            {
                part -= One;
                position++;
            }
            else if (part < 0)
            {
                part += One;
                position--;
            }
        }
    }

    /// <summary>The first frame whose neighbours to the left are simply the frames before it.</summary>
    private int LowSafe(int v, int taps) => (vi[v + V.Wrapped] != 0 ? vi[v + V.LoopStart] : 0) + taps;

    private void ReadSinc(int v, int w, int first, int run, ReadOnlySpan<short> data, bool stereo, double scale, int kernel)
    {
        int position = vi[v + V.Pos], way = vi[v + V.Backward] != 0 ? -1 : 1, whole = vi[v + V.Inc] * way, high = vi[v + V.Length] - 4;
        double part = vd[w + W.Frac], step = vd[w + W.IncFrac] * way, size = vi[v + V.Inc] + vd[w + W.IncFrac] / One;
        double[] weights = kernel == 3 || size <= 1.1875 ? Kernel.Sinc : size > 1.5 ? Kernel.SincDownMore : Kernel.SincDown;
        int low = LowSafe(v, 3);
        for (int i = first; i < first + run; i++)
        {
            int k = (int)(part / 1048576.0) * 8;
            if (position >= low && position < high)
            {
                if (stereo)
                {
                    int p = position * 2;
                    Left[i] = (data[p - 6] * weights[k] + data[p - 4] * weights[k + 1] + data[p - 2] * weights[k + 2] + data[p] * weights[k + 3]
                        + data[p + 2] * weights[k + 4] + data[p + 4] * weights[k + 5] + data[p + 6] * weights[k + 6] + data[p + 8] * weights[k + 7]) * scale;
                    Right[i] = (data[p - 5] * weights[k] + data[p - 3] * weights[k + 1] + data[p - 1] * weights[k + 2] + data[p + 1] * weights[k + 3]
                        + data[p + 3] * weights[k + 4] + data[p + 5] * weights[k + 5] + data[p + 7] * weights[k + 6] + data[p + 9] * weights[k + 7]) * scale;
                }
                else
                {
                    int p = position;
                    Left[i] = (data[p - 3] * weights[k] + data[p - 2] * weights[k + 1] + data[p - 1] * weights[k + 2] + data[p] * weights[k + 3]
                        + data[p + 1] * weights[k + 4] + data[p + 2] * weights[k + 5] + data[p + 3] * weights[k + 6] + data[p + 4] * weights[k + 7]) * scale;
                }
            }
            else
            {
                double one = 0, two = 0;
                for (int tap = 0; tap < 8; tap++) near[tap] = Neighbour(v, position - 3 + tap);
                for (int tap = 0; tap < 8; tap++)
                {
                    int at = near[tap];
                    if (at < 0) continue;
                    if (stereo)
                    {
                        one += data[at * 2] * weights[k + tap];
                        two += data[at * 2 + 1] * weights[k + tap];
                    }
                    else one += data[at] * weights[k + tap];
                }

                Left[i] = one * scale;
                Right[i] = two * scale;
            }

            position += whole;
            part += step;
            if (part >= One)
            {
                part -= One;
                position++;
            }
            else if (part < 0)
            {
                part += One;
                position--;
            }
        }
    }
}
