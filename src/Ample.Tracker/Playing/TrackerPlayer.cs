using Ample.Core.Abstractions;
using Ample.Tracker.Playing;

namespace Ample.Tracker;

public sealed partial class TrackerPlayer
{
    private readonly TrackerPlan plan;
    private readonly Score score;
    private readonly ITrackerPlugins? plugins;
    private readonly ITrackerEvents? events;
    private readonly ITrackerControls? controls;
    private readonly float[] curve = new float[PluginRack.Quantum];
    private Deck deck;

    /// <summary>A player at frame 0. It keeps the plan and changes nothing in it.</summary>
    /// <param name="plan">From <see cref="Prepare"/>.</param>
    /// <param name="plugins">The plugins of the machine, or null for none.</param>
    /// <param name="events">Who wants to hear of every row, or null.</param>
    /// <param name="controls">What moves values while it plays, or null.</param>
    public TrackerPlayer(TrackerPlan plan, ITrackerPlugins? plugins = null, ITrackerEvents? events = null, ITrackerControls? controls = null)
    {
        // the tables of the resampler take a while the first time: here, not at the first note, which can be on an audio thread
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Kernel).TypeHandle);
        ArgumentNullException.ThrowIfNull(plan);
        TrackerPlan own = plan;
        if (plan.Score is null || !ReferenceEquals(plan.Score.Module, plan.Module) || !ReferenceEquals(plan.Score.Options, plan.Options))
        {
            own = Prepare(plan.Module, plan.Options, TrackerLimits.Default, CancellationToken.None);
        }

        this.plan = own;
        this.plugins = plugins;
        this.events = events;
        this.controls = controls;
        score = own.Score!;
        deck = NewDeck();
    }

    private Deck NewDeck() => new(plan, score, plugins, events, controls);

    public partial long LengthFrames => plan.LengthFrames;

    public partial long Position => deck.Position;

    public static partial TrackerPlan Prepare(TrackerModule module, TrackerPlayOptions options, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(limits);
        OptionRules.Check(module, options);
        return new Scan(new Score(module, options, limits), token).Run();
    }

    public static partial TrackerPlan PrepareFrom(TrackerPlan whole, long frame, TrackerPlayOptions options, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        OptionRules.Check(whole.Module, options);
        return new Scan(new Score(whole.Module, options, limits), token, whole, frame).Run();
    }

    //js-skip
    public partial void Render(Span<float> stereo, int frames) => Render(stereo, [], frames);

    //js-skip
    public partial void Render(Span<float> stereo, ReadOnlySpan<float[]?> lanes, int frames)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        if (stereo.Length < (long)frames * 2) throw new ArgumentException("The output is shorter than its frames.", nameof(stereo));
        bool any = false;
        for (int i = 0; i < Math.Min(lanes.Length, Mixer.Lanes); i++) any = any || lanes[i] is not null;
        int done = 0;
        while (done < frames)
        {
            int made = Next(frames - done, any);
            if (made == 0) break;
            Give(stereo, done, made);
            for (int i = 0; any && i < Math.Min(lanes.Length, Mixer.Lanes); i++)
            {
                float[]? lane = lanes[i];
                if (lane is null) continue;
                double[] left = deck.LaneL[i], right = deck.LaneR[i];
                for (int f = 0; f < made; f++)
                {
                    lane[(done + f) * 2] = (float)left[f];
                    lane[(done + f) * 2 + 1] = (float)right[f];
                }
            }

            done += made;
        }

        if (done == frames) return;
        stereo[(done * 2)..(frames * 2)].Clear();
        for (int i = 0; i < Math.Min(lanes.Length, Mixer.Lanes); i++) lanes[i]?.AsSpan(done * 2, (frames - done) * 2).Clear();
        deck.Position += frames - done;
    }

    //js: /** The next frames, interleaved; lanes is a list of up to 8 outputs, or null for none. */
    //js: render(stereo, lanes, frames) {
    //js:   const count = lanes === null || lanes === undefined ? 0 : Math.min(lanes.length, 8);
    //js:   let any = false, done = 0;
    //js:   for (let i = 0; i < count; i++) any = any || !!lanes[i];
    //js:   if (stereo.length < frames * 2) throw new RangeError('The output is shorter than its frames.');
    //js:   while (done < frames) {
    //js:     const made = this.next(frames - done, any);
    //js:     if (made === 0) break;
    //js:     this.give(stereo, done, made);
    //js:     for (let i = 0; any && i < count; i++) {
    //js:       const lane = lanes[i];
    //js:       if (!lane) continue;
    //js:       const left = this.deck.laneL[i], right = this.deck.laneR[i];
    //js:       for (let f = 0; f < made; f++) {
    //js:         lane[(done + f) * 2] = left[f];
    //js:         lane[(done + f) * 2 + 1] = right[f];
    //js:       }
    //js:     }
    //js:     done += made;
    //js:   }
    //js:   if (done === frames) return;
    //js:   for (let i = done * 2; i < frames * 2; i++) stereo[i] = 0;
    //js:   for (let i = 0; i < count; i++) if (lanes[i]) for (let f = done * 2; f < frames * 2; f++) lanes[i][f] = 0;
    //js:   this.deck.position += frames - done;
    //js: }

    /// <summary>Makes the next piece; 0 after the end.</summary>
    private int Next(int most, bool lanes)
    {
        long left = plan.LengthFrames - deck.Position;
        return left <= 0 ? 0 : deck.Make((int)Math.Min(left, Math.Min(most, PluginRack.Quantum)), lanes, false);
    }

    /// <summary>The last stage: width, and the curves of the whole module.</summary>
    private void Give(Span<float> stereo, int first, int frames)
    {
        double[] left = deck.Left, right = deck.Right;
        int width = score.Options.StereoSeparation;
        if (width != 100)
        {
            for (int i = 0; i < frames; i++)
            {
                double middle = (left[i] + right[i]) / 2, side = (left[i] - right[i]) / 2 * width / 100;
                left[i] = middle + side;
                right[i] = middle - side;
            }
        }

        long from = deck.Position - frames;
        if (controls is not null && controls.Has(0, TrackerControl.Gain))
        {
            controls.Fill(0, TrackerControl.Gain, from, curve.AsSpan(0, frames));
            for (int i = 0; i < frames; i++)
            {
                double gain = Math.Clamp((double)curve[i], 0.0, 8.0);
                left[i] *= gain;
                right[i] *= gain;
            }
        }

        if (controls is not null && controls.Has(0, TrackerControl.Pan))
        {
            controls.Fill(0, TrackerControl.Pan, from, curve.AsSpan(0, frames));
            for (int i = 0; i < frames; i++)
            {
                double pan = Math.Clamp((double)curve[i], -1.0, 1.0);
                left[i] *= Math.Min(1, 1 - pan);
                right[i] *= Math.Min(1, 1 + pan);
            }
        }

        for (int i = 0; i < frames; i++)
        {
            stereo[(first + i) * 2] = (float)left[i];
            stereo[(first + i) * 2 + 1] = (float)right[i];
        }
    }

    public partial void Restart() => deck.Reset();

    public partial bool SkipTo(long frame)
    {
        if (frame == deck.Position) return true;
        if (frame != 0) return false;
        deck.Reset();
        return true;
    }

    /// <summary>What the plugins of the machine remember.</summary>
    private byte[][] HostStates()
    {
        if (!deck.Ahead) return [];
        return deck.Rack!.HostStates() ?? throw new AmpleException("AMP5803", "A plugin of this module gives no state, so its place cannot be saved.");
    }

    public partial int StateWords => CountWords(HostStates());

    private int CountWords(byte[][] host)
    {
        StateWriter count = new(0);
        deck.Save(count, score.Fingerprint, host);
        return count.Count;
    }

    public partial long[] SaveState()
    {
        byte[][] host = HostStates();
        int words = CountWords(host);
        if (words * 8L > score.Limits.MaxStateBytes)
        {
            throw new AmpleException("AMP5800", $"The state of this song needs {words * 8L} bytes; the limit is {score.Limits.MaxStateBytes}.");
        }

        StateWriter all = new(words);
        deck.Save(all, score.Fingerprint, host);
        return all.Words;
    }

    public partial void RestoreState(long[] state)
    {
        ArgumentNullException.ThrowIfNull(state);
        TakeState(state, score.Fingerprint);
    }

    public partial void AdoptState(long[] state, TrackerPlan from)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(from);
        Score other = from.Score ?? new Score(from.Module, from.Options, score.Limits);
        if (state.Length > Deck.Head && other.Fingerprint != score.Fingerprint)
        {
            long same = Sameness.Until(from, plan), ahead = deck.Ahead ? PluginRack.Quantum + deck.Rack!.Latency : 0;
            if (state[6] + ahead > same)
            {
                throw new AmpleException("AMP5802", $"The state is of frame {state[6]}, and the two versions of the song are the same until frame {same}.");
            }
        }

        TakeState(state, other.Fingerprint);
    }

    /// <summary>Reads a state beside the player and only then takes it.</summary>
    private void TakeState(long[] state, string fingerprint)
    {
        // a new deck puts the plugins of the machine at their start, so what they remember is kept first
        byte[][] before = HostStates();
        Deck next = NewDeck();
        byte[][]? host = next.Load(state, fingerprint);
        if (host is null || (next.Ahead && !next.Rack!.SetHostStates(host)))
        {
            if (next.Ahead) next.Rack!.SetHostStates(before);
            throw new AmpleException("AMP5801", "The state does not belong to this module, these options and this place.");
        }

        next.SetMutes(deck.Mutes());
        deck = next;
    }

    //js-skip
    public partial void ChannelPeaks(Span<float> peaks)
    {
        double[] own = deck.Mixer.Peaks;
        for (int i = 0; i < peaks.Length; i++) peaks[i] = i < own.Length ? (float)own[i] : 0;
        Array.Clear(own);
    }

    //js: channelPeaks(peaks) {
    //js:   const own = this.deck.mixer.peaks;
    //js:   for (let i = 0; i < peaks.length; i++) peaks[i] = i < own.length ? own[i] : 0;
    //js:   own.fill(0);
    //js: }

    public partial long RestorePoint(long frame)
    {
        int[] ticks = plan.Ticks;
        int low = 0, high = ticks.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (ticks[middle] <= frame) low = middle + 1;
            else high = middle;
        }

        return low == 0 ? 0 : ticks[low - 1];
    }

    public partial void Advance(long frames, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        long left = frames;
        int count = 0;
        while (left > 0)
        {
            if ((count++ & 63) == 0) token.ThrowIfCancellationRequested();
            long rest = plan.LengthFrames - deck.Position;
            if (rest <= 0)
            {
                deck.Position += left;
                return;
            }

            left -= deck.Make((int)Math.Min(PluginRack.Quantum, Math.Min(left, rest)), false, true);
        }
    }

    public partial void SetMute(int channel, bool muted)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 1);
        if (channel <= score.Channels) deck.Mixer.SetMute(channel - 1, muted);
    }

    public partial TrackerPosition Now => deck.Now();

    public partial int VoicesInUse => deck.Mixer.VoicesInUse();

    public partial void PlayNote(int channel, TrackerCell cell)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, Score.MostOutside);
        deck.Ear(channel, cell, false);
    }

    public partial void StopNote(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, Score.MostOutside);
        deck.Ear(channel, default, true);
    }
}
