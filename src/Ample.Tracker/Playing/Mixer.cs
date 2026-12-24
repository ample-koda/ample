// After OpenMPT soundlib/Sndmix.cpp and Fastmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

/// <summary>Adds the voices of a piece of a tick together: into the sum, into the slots of the plugins and into the lanes. The sum never
/// depends on the lanes.</summary>
internal sealed class Mixer
{
    /// <summary>The longest piece.</summary>
    internal const int MostFrames = VoiceReader.MostFrames;

    /// <summary>The lanes.</summary>
    internal const int Lanes = 8;

    /// <summary>All voices, without those that go through a plugin.</summary>
    internal readonly double[] SumL = new double[MostFrames];
    internal readonly double[] SumR = new double[MostFrames];

    /// <summary>The voices of each lane, left and right.</summary>
    internal readonly double[][] LaneL = new double[Lanes][];
    internal readonly double[][] LaneR = new double[Lanes][];

    /// <summary>1 for each lane that has a voice in this piece.</summary>
    internal readonly byte[] LaneUsed = new byte[Lanes];

    /// <summary>The highest level of each channel of the module.</summary>
    internal readonly double[] Peaks;

    /// <summary>Where the piece starts in the slots of the plugins.</summary>
    internal int BusAt;

    private readonly Engine engine;
    private readonly Score score;
    private readonly VoiceReader reader;
    private readonly PluginRack? rack;
    private readonly ITrackerControls? controls;
    private readonly int[] vi;
    private readonly double[] vd;
    private readonly int glide;

    // the factor of a channel over the piece: its mute and its curve from outside
    private readonly double[] factor = new double[MostFrames];
    private readonly float[] curve = new float[MostFrames];
    private readonly float[] pans = new float[MostFrames];
    private bool shaped;
    private bool turned;

    // a voice as it was before it moved on, and the two gains that a pan from outside gave
    private readonly int[] keptWhole = new int[V.Size];
    private readonly double[] keptParts = new double[W.Size];
    private double movedL;
    private double movedR;

    private readonly float[] fm;
    private readonly double[] parts;

    internal Mixer(Engine engine)
    {
        this.engine = engine;
        score = engine.Score;
        rack = engine.Plugins;
        controls = engine.Controls;
        vi = engine.Vi;
        vd = engine.Vd;
        reader = new VoiceReader(engine);
        glide = Math.Max(1, score.Rate / 100);
        Peaks = new double[score.Channels];
        for (int i = 0; i < Lanes; i++)
        {
            LaneL[i] = new double[MostFrames];
            LaneR[i] = new double[MostFrames];
        }

        fm = new float[engine.Opl is null ? 0 : MostFrames * 2];
        parts = new double[engine.Opl is null ? 0 : MostFrames * OplBank.Channels * 2];
    }

    /// <summary>Mutes a channel or lets it sound again, from the next frame on.</summary>
    internal void SetMute(int c, bool muted)
    {
        int v = c * V.Size, now = muted ? 1 : 0;
        if (vi[v + V.Muted] == now) return;
        vi[v + V.Muted] = now;
        vi[v + V.MuteLeft] = glide - vi[v + V.MuteLeft];
    }

    /// <summary>The lane of a channel and a sound, both from 1, or 0.</summary>
    private int LaneOf(int from, int sound)
    {
        int number = sound - 1, channel = from - 1, lane = 0;
        TrackerPlayOptions options = score.Options;
        if (number >= 0 && number < options.LaneOfInstrument.Length) lane = options.LaneOfInstrument[number];
        if (lane == 0 && channel >= 0 && channel < options.LaneOfChannel.Length) lane = options.LaneOfChannel[channel];
        return lane;
    }

    /// <summary>Works out what a channel from 1 does to its voices over the piece.</summary>
    private void Shape(int channel, int frames)
    {
        shaped = false;
        turned = false;
        if (channel == 0) return;
        int v = (channel - 1) * V.Size, muted = vi[v + V.Muted], left = vi[v + V.MuteLeft];
        if (muted != 0 || left > 0)
        {
            shaped = true;
            for (int i = 0; i < frames; i++)
            {
                double still = Math.Max(0, left - 1 - i);
                factor[i] = (muted != 0 ? still : glide - still) / glide;
            }
        }

        if (controls is null) return;
        if (controls.Has(channel, TrackerControl.Gain))
        {
            controls.Fill(channel, TrackerControl.Gain, engine.Frame, curve.AsSpan(0, frames));
            for (int i = 0; i < frames; i++)
            {
                double gain = Math.Clamp((double)curve[i], 0.0, 8.0);
                factor[i] = shaped ? factor[i] * gain : gain;
            }

            shaped = true;
        }

        if (!controls.Has(channel, TrackerControl.Pan)) return;
        controls.Fill(channel, TrackerControl.Pan, engine.Frame, pans.AsSpan(0, frames));
        turned = true;
    }

    /// <summary>Makes a piece of at most <see cref="MostFrames"/> frames inside a tick. A quiet piece only moves what has to move: the voices, the
    /// filters, the chips.</summary>
    internal void Mix(int frames, bool lanes, bool quiet)
    {
        Array.Clear(SumL, 0, frames);
        Array.Clear(SumR, 0, frames);
        for (int i = 0; lanes && i < Lanes; i++)
        {
            LaneUsed[i] = 0;
            Array.Clear(LaneL[i], 0, frames);
            Array.Clear(LaneR[i], 0, frames);
        }

        for (int c = 0; c < score.Voices; c++)
        {
            int v = c * V.Size;
            if (vi[v + V.Sounding] != 0 && vi[v + V.Length] != 0 && vi[v + V.Opl] == 0) MixVoice(c, frames, lanes, quiet);
            else engine.LeaveRest(c, 0);
        }

        if (engine.Opl is not null && engine.Opl.Active)
        {
            engine.Opl.Render(fm, quiet ? null : parts, frames);
            if (!quiet) AddOpl(frames, lanes);
        }

        AddRests(frames, lanes, quiet);
        for (int c = 0; c < score.Channels; c++) vi[c * V.Size + V.MuteLeft] = Math.Max(0, vi[c * V.Size + V.MuteLeft] - frames);
    }

    private void MixVoice(int c, int frames, bool lanes, bool quiet)
    {
        int v = c * V.Size, w = c * W.Size, ramp = vi[v + V.Ramp], played, last = 0, number = vi[v + V.Sample];
        double goalL = vd[w + W.GoalL], goalR = vd[w + W.GoalR], stepL = vd[w + W.StepL], stepR = vd[w + W.StepR];
        bool filters = vi[v + V.Filter] != 0, silent = goalL == 0 && goalR == 0 && (ramp == 0 || (vd[w + W.GainL] == 0 && vd[w + W.GainR] == 0));
        bool chip = vi[v + V.Kernel] == 5 && engine.Paula is not null;
        bool counts = !silent && !engine.LeavesOut(v);
        if (!counts && !filters && !chip) played = reader.Skip(c, frames);
        else if (quiet && !filters && !chip) played = SkipToLast(c, frames);
        else
        {
            // a voice whose sample ends is over at once, with its filter and its glide, so that the length of a piece changes nothing
            played = reader.Read(c, frames);
            bool stereo = score.Samples[number].Stereo;
            if (filters)
            {
                Filter(reader.Left, v, w, W.Y1L, W.Y2L, played);
                if (stereo) Filter(reader.Right, v, w, W.Y1R, W.Y2R, played);
            }

            last = Math.Max(0, played - 1);
            if (counts && !quiet) Add(c, played, stereo ? reader.Right : reader.Left, lanes, ramp, goalL, goalR, stepL, stepR);
        }

        if (!counts || played > 0)
        {
            int left = ramp - played;
            double[] right = score.Samples[number].Stereo ? reader.Right : reader.Left;
            vd[w + W.LastL] = counts ? (left > 0 ? goalL - stepL * left : goalL) * reader.Left[last] : 0;
            vd[w + W.LastR] = counts ? (left > 0 ? goalR - stepR * left : goalR) * right[last] : 0;
            vi[v + V.LastSound] = engine.SoundNumber(v);
            vi[v + V.LastEffect] = engine.EffectOf(c);
        }

        if (vi[v + V.Length] == 0) engine.LeaveRest(c, played);
        int after = Math.Max(0, ramp - played);
        vd[w + W.GainL] = goalL - stepL * after;
        vd[w + W.GainR] = goalR - stepR * after;
        vi[v + V.Ramp] = after;
        if (after > 0) return;
        vd[w + W.GainL] = goalL;
        vd[w + W.GainR] = goalR;
    }

    /// <summary>Moves a voice on and reads only the last frame that it gives, as the first one of the reader.</summary>
    private int SkipToLast(int c, int frames)
    {
        int v = c * V.Size, w = c * W.Size;
        Array.Copy(vi, v, keptWhole, 0, V.Size);
        Array.Copy(vd, w, keptParts, 0, W.Size);
        int played = reader.Skip(c, frames);
        if (played == 0) return 0;
        Array.Copy(keptWhole, 0, vi, v, V.Size);
        Array.Copy(keptParts, 0, vd, w, W.Size);
        if (played > 1) reader.Skip(c, played - 1);
        reader.Read(c, 1);
        if (played < frames) reader.Skip(c, frames - played);
        return played;
    }

    /// <summary>What is left of voices that ended, after everything that sounds.</summary>
    private void AddRests(int frames, bool lanes, bool quiet)
    {
        Rests rests = engine.Rests;
        for (int n = 0; n < rests.Count; n++)
        {
            int channel = Math.Max(0, rests.Channel[n]), place = rack is null ? -1 : rack.BusOf(rests.Effect[n]);
            int lane = lanes ? LaneOf(channel, rests.Sound[n]) : 0, shift = place >= 0 ? BusAt : 0;
            double[] outL = place >= 0 ? rack!.BusL[place] : SumL, outR = place >= 0 ? rack!.BusR[place] : SumR;
            double left = rests.Left[n], right = rests.Right[n], peak = channel > 0 ? Peaks[channel - 1] : 0;
            if (!quiet) Shape(channel, frames);
            for (int i = (int)Math.Max(0, rests.Frame[n] - engine.Frame); i < frames; i++)
            {
                left *= Rests.Keep;
                right *= Rests.Keep;
                if (Math.Abs(left) < Rests.Least && Math.Abs(right) < Rests.Least)
                {
                    left = 0;
                    right = 0;
                    break;
                }

                if (quiet) continue;
                double l = left, r = right;
                if (turned)
                {
                    Turn(l, r, pans[i]);
                    l = l < 0 ? -movedL : movedL;
                    r = r < 0 ? -movedR : movedR;
                }

                if (shaped)
                {
                    l *= factor[i];
                    r *= factor[i];
                }

                outL[i + shift] += l;
                outR[i + shift] += r;
                peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                if (lane == 0) continue;
                LaneL[lane - 1][i] += l;
                LaneR[lane - 1][i] += r;
            }

            rests.Left[n] = left;
            rests.Right[n] = right;
            if (channel > 0) Peaks[channel - 1] = peak;
            if (lane > 0) LaneUsed[lane - 1] = 1;
        }

        rests.Sweep();
    }

    /// <summary>The level and the pan that two gains stand for, the pan moved, and the law once more.</summary>
    private void Turn(double l, double r, double by)
    {
        double a = Math.Abs(l), b = Math.Abs(r), all, pan;
        if (score.Law == 1)
        {
            all = 2 * Math.Max(a, b);
            pan = all == 0 ? 0.5 : a >= b ? b / all : 1 - a / all;
            pan = Math.Clamp(pan + by / 2.0, 0.0, 1.0);
            a = all * Math.Min(0.5, 1 - pan);
            b = all * Math.Min(0.5, pan);
        }
        else if (score.Law == 2)
        {
            all = a * a + b * b;
            pan = all == 0 ? 0.5 : b * b / all;
            pan = Math.Clamp(pan + by / 2.0, 0.0, 1.0);
            a = Math.Sqrt(all * (1 - pan));
            b = Math.Sqrt(all * pan);
        }
        else
        {
            all = a + b;
            pan = all == 0 ? 0.5 : b / all;
            pan = Math.Clamp(pan + by / 2.0, 0.0, 1.0);
            a = all * (1 - pan);
            b = all * pan;
        }

        movedL = a;
        movedR = b;
    }

    /// <summary>The resonant filter; its memory stays within twice full scale, as in IT.</summary>
    private void Filter(double[] sound, int v, int w, int one, int two, int frames)
    {
        double a0 = vd[w + W.A0], b0 = vd[w + W.B0], b1 = vd[w + W.B1], y1 = vd[w + one], y2 = vd[w + two];
        bool high = vi[v + V.HighPass] != 0;
        for (int i = 0; i < frames; i++)
        {
            double x = sound[i];
            double y = x * a0 + (y1 > 2 ? 2 : y1 < -2 ? -2 : y1) * b0 + (y2 > 2 ? 2 : y2 < -2 ? -2 : y2) * b1;
            y2 = y1;
            y1 = high ? y - x : y;
            sound[i] = y;
        }

        vd[w + one] = y1;
        vd[w + two] = y2;
    }

    private void Add(int c, int frames, double[] rightSound, bool lanes, int ramp, double goalL, double goalR, double stepL, double stepR)
    {
        int channel = engine.ChannelOf(c), place = rack is null ? -1 : rack.BusOf(engine.EffectOf(c)), lane = lanes ? LaneOf(channel, engine.SoundNumber(c * V.Size)) : 0;
        int shift = place >= 0 ? BusAt : 0;
        Shape(channel, frames);
        double[] outL = place >= 0 ? rack!.BusL[place] : SumL, outR = place >= 0 ? rack!.BusR[place] : SumR, leftSound = reader.Left;
        double peak = channel > 0 ? Peaks[channel - 1] : 0;
        for (int i = 0; i < frames; i++)
        {
            int left = ramp - 1 - i;
            double l = left > 0 ? goalL - stepL * left : goalL, r = left > 0 ? goalR - stepR * left : goalR;
            if (turned)
            {
                Turn(l, r, pans[i]);
                l = movedL;
                r = vi[c * V.Size + V.Surround] != 0 ? -movedR : movedR;
            }

            if (shaped)
            {
                l *= factor[i];
                r *= factor[i];
            }

            l *= leftSound[i];
            r *= rightSound[i];
            outL[i + shift] += l;
            outR[i + shift] += r;
            if (l > peak) peak = l;
            else if (-l > peak) peak = -l;
            if (r > peak) peak = r;
            else if (-r > peak) peak = -r;
            if (lane == 0) continue;
            LaneL[lane - 1][i] += l;
            LaneR[lane - 1][i] += r;
        }

        if (channel > 0) Peaks[channel - 1] = peak;
        if (lane > 0) LaneUsed[lane - 1] = 1;
    }

    /// <summary>The FM chip. It has one output for all its channels, limited as the chip does; only when a channel is muted or moved from outside
    /// is the sum made again from its parts.</summary>
    private void AddOpl(int frames, bool lanes)
    {
        OplBank bank = engine.Opl!;
        bool apart = false;
        double loud = Levels.OfOpl(score.Profile);
        for (int o = 0; o < OplBank.Channels; o++)
        {
            Shape(engine.ChannelOf(bank.VoiceOf(o)), frames);
            apart = apart || shaped || turned;
        }

        for (int i = 0; i < frames && !apart; i++)
        {
            SumL[i] += fm[i * 2] * loud;
            SumR[i] += fm[i * 2 + 1] * loud;
        }

        for (int o = 0; o < OplBank.Channels; o++)
        {
            int c = bank.VoiceOf(o), channel = engine.ChannelOf(c), lane = lanes ? LaneOf(channel, engine.Vi[c * V.Size + V.OplSound]) : 0;
            double peak = channel > 0 ? Peaks[channel - 1] : 0;
            if (apart) Shape(channel, frames);
            for (int i = 0; i < frames; i++)
            {
                int at = (i * OplBank.Channels + o) * 2;
                double l = parts[at] * loud, r = parts[at + 1] * loud;
                if (apart && turned)
                {
                    double pan = pans[i];
                    l *= Math.Clamp(1 - pan, 0.0, 1.0);
                    r *= Math.Clamp(1 + pan, 0.0, 1.0);
                }

                if (apart && shaped)
                {
                    l *= factor[i];
                    r *= factor[i];
                }

                if (apart)
                {
                    SumL[i] += l;
                    SumR[i] += r;
                }

                peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                if (lane == 0) continue;
                LaneL[lane - 1][i] += l;
                LaneR[lane - 1][i] += r;
            }

            if (channel > 0) Peaks[channel - 1] = peak;
            if (lane > 0) LaneUsed[lane - 1] = 1;
        }
    }

    /// <summary>Voices that can be heard in this tick.</summary>
    internal int VoicesInUse()
    {
        int count = 0;
        for (int c = 0; c < score.Voices; c++)
        {
            int v = c * V.Size, w = c * W.Size;
            if (vi[v + V.Length] == 0 || (vi[v + V.Opl] == 0 && engine.LeavesOut(v))) continue;
            if (vi[v + V.Opl] != 0 || vd[w + W.GoalL] != 0 || vd[w + W.GoalR] != 0 || vi[v + V.Ramp] != 0) count++;
        }

        return count;
    }
}
