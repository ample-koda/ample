using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The channel mode of a block (A01) for a live chain (Z94): <c>mono</c> sums the stereo output of the block to mono, as Build does at the end of the block
/// (<c>(left + right) / 2</c>, whole numbers, then both channels carry the sum). <c>stereo</c> and <c>auto</c> change nothing here: a live chain always has two
/// channels, so a mono sound already sounds on both.
/// </summary>
public static class ChannelFold
{
    /// <summary>Folds one stereo frame run to mono in place, with the arithmetic of the build.</summary>
    /// <param name="interleaved">The samples (left, right, left, right ...).</param>
    /// <param name="frames">How many frames.</param>
    public static void Fold(Span<int> interleaved, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            int mid = (interleaved[i * 2] + interleaved[(i * 2) + 1]) / 2;
            interleaved[i * 2] = mid;
            interleaved[(i * 2) + 1] = mid;
        }
    }

    /// <summary>Wraps a twin so that its output is folded to mono when the mode says so.</summary>
    /// <param name="effect">The twin.</param>
    /// <param name="mode">The effective channel mode of its block (auto, mono or stereo).</param>
    /// <param name="channels">The channels of the chain (2 for a live chain; with 1 nothing is folded).</param>
    /// <returns>The twin itself, or a wrapper that folds.</returns>
    public static IStreamingEffect Wrap(IStreamingEffect effect, string mode, int channels)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (mode != "mono" || channels != 2) return effect;
        // a twin that reads and gives floats stays a float twin (the fold of the build: the mean of the two sides as floats); only a twin that has a meter shows one
        if (effect is IFloatStreamingEffect)
            return effect is IGainReductionMeter ? new MonoFoldFloatMetered(effect) : new MonoFoldFloat(effect);
        return effect is IGainReductionMeter ? new MonoFoldMetered(effect) : new MonoFold(effect);
    }

    /// <summary>Wraps an instrument twin so that a stereo take is folded to mono when the mode says so (Z83), as Build does at the end of the block.</summary>
    /// <param name="instrument">The twin.</param>
    /// <param name="mode">The effective channel mode of its block.</param>
    /// <returns>The twin itself, or a wrapper that folds and reports one channel.</returns>
    public static IStreamingInstrument Wrap(IStreamingInstrument instrument, string mode)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        if (mode != "mono" || instrument.Channels != 2) return instrument;
        // Build sums to mono first and follows the curve on the gain after it
        if (ClipLevelStream.UnderGain(instrument, inside => Wrap(inside, mode)) is { } gained) return gained;
        // a seekable twin stays seekable (the segment planner starts it inside its take): the fold has no state, so every call goes to the twin
        return instrument is ISeekableInstrument seekable ? new MonoSeekableInstrument(seekable) : new MonoInstrument(instrument);
    }

    /// <summary>The twin of the block itself: inside a fold, the bend of its notes and the levels of its clip.</summary>
    /// <param name="instrument">What <see cref="Wrap(IStreamingInstrument, string)"/> or the factory of the twins gave.</param>
    /// <returns>The twin.</returns>
    internal static IStreamingInstrument Inside(IStreamingInstrument instrument) => instrument switch
    {
        MonoSeekableInstrument fold => Inside(fold.Inner),
        BentInstrument bent => Inside(bent.Inner),
        _ when !ReferenceEquals(ClipLevelStream.Inside(instrument), instrument) => Inside(ClipLevelStream.Inside(instrument)),
        _ => instrument,
    };

    private sealed class MonoSeekableInstrument(ISeekableInstrument inner) : MonoInstrument(inner), IRetunableInstrument
    {
        internal ISeekableInstrument Inner => inner;

        // plan/pulse-live P2: the fold has no state, so the twin inside takes over from the twin inside the other fold
        public bool TakeOver(IStreamingInstrument playing) =>
            inner is IRetunableInstrument twin && playing is MonoSeekableInstrument other && twin.TakeOver(other.Inner);

        public bool ComesLater => inner is IRetunableInstrument { ComesLater: true };

        public bool CanTakeOver(IStreamingInstrument playing) =>
            inner is not IRetunableInstrument twin || (playing is MonoSeekableInstrument other && twin.CanTakeOver(other.Inner));

        public bool SkipTo(long frame) => inner.SkipTo(frame);

        public bool StartNear(long frame) => inner.StartNear(frame);

        public bool WalkTo(long frame) => inner.WalkTo(frame);

        public void LetGo() => inner.LetGo();

        public bool HasNoState => inner.HasNoState;

        public long[] SaveState() => inner.SaveState();

        public void RestoreState(long[] values) => inner.RestoreState(values);

        public long LongestHitFrames => inner.LongestHitFrames;
    }

    // a twin of a float take (ample 2) is folded as Build folds a float take: the mean of the two floats as a float, read as 16 bits only after that
    private class MonoInstrument(IStreamingInstrument inner) : IStreamingInstrument, IMeasuredInstrument, IFloatInstrument, ILiveParameters, IPlacedInstrument
    {
        public bool BeginAt(long frame) => inner is IPlacedInstrument placed && placed.BeginAt(frame);

        public bool SetParam(string key, double value) => inner is ILiveParameters twin && twin.SetParam(key, value);

        private const int Piece = 1024;
        private readonly float[] scratch = inner is IFloatInstrument { GivesFloat: true } ? new float[2 * Piece] : [];

        public bool GivesFloat => scratch.Length > 0;

        public void RenderFloat(Span<float> interleaved, int frames, int channels)
        {
            if (inner is not IFloatInstrument floating) throw new InvalidOperationException("this twin gives no floats");
            floating.RenderFloat(interleaved, frames, channels);
            if (channels == 2) FoldFloat(interleaved, frames);
        }

        private static void FoldFloat(Span<float> interleaved, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                float mid = (float)((interleaved[i * 2] + (double)interleaved[(i * 2) + 1]) / 2);
                interleaved[i * 2] = mid;
                interleaved[(i * 2) + 1] = mid;
            }
        }

        public IReadOnlyList<TwinMeasure> Measured => (inner as IMeasuredInstrument)?.Measured ?? [];

        public string BlockType => inner.BlockType;

        public int Channels => 1;

        public long LengthFrames => inner.LengthFrames;

        public long Position => inner.Position;

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            if (GivesFloat && channels == 2)
            {
                // the 16-bit step of the folded float take, not the fold of two 16-bit steps
                for (int done = 0; done < frames;)
                {
                    int n = Math.Min(Piece, frames - done);
                    RenderFloat(scratch, n, 2);
                    for (int i = 0; i < 2 * n; i++) interleaved[(2 * done) + i] = FloatTake.Round(scratch[i]);
                    done += n;
                }

                return;
            }

            inner.Render(interleaved, frames, channels);
            if (channels == 2) Fold(interleaved, frames);
        }

        public void Restart() => inner.Restart();

        public bool NoteOn(int pitch, int velocity) => inner.NoteOn(pitch, velocity);

        public void NoteOff(int pitch) => inner.NoteOff(pitch);

        public void Bend(double semitones) => inner.Bend(semitones);
    }

    private class MonoFold : IKeyedStreamingEffect
    {
        private protected readonly IStreamingEffect inner;

        public MonoFold(IStreamingEffect inner) => this.inner = inner;

        public string BlockType => inner.BlockType;

        public bool Exact => inner.Exact;

        public int LatencyFrames => inner.LatencyFrames;

        public void Process(Span<int> interleaved, int frames)
        {
            inner.Process(interleaved, frames);
            Fold(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            inner.Process(interleaved, frames, takeFrame);
            Fold(interleaved, frames);
        }

        public long KeyFrames
        {
            get => inner is IKeyedStreamingEffect keyed ? keyed.KeyFrames : -1;
            set { if (inner is IKeyedStreamingEffect keyed) keyed.KeyFrames = value; }
        }

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            if (inner is IKeyedStreamingEffect keyed) keyed.Process(interleaved, key, frames, takeFrame);
            else inner.Process(interleaved, frames, takeFrame);
            Fold(interleaved, frames);
        }

        public void Reset() => inner.Reset();
    }

    private sealed class MonoFoldMetered(IStreamingEffect effect) : MonoFold(effect), IGainReductionMeter
    {
        public int LastGainQ15 => ((IGainReductionMeter)inner).LastGainQ15;
    }

    private class MonoFoldFloat(IStreamingEffect effect) : MonoFold(effect), IFloatKeyedStreamingEffect
    {
        public bool GivesFloat => ((IFloatStreamingEffect)inner).GivesFloat;

        public bool TakesFloat(bool inputFloat) => ((IFloatStreamingEffect)inner).TakesFloat(inputFloat);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            ((IFloatStreamingEffect)inner).ProcessFloat(interleaved, frames, takeFrame);
            FoldFloat(interleaved, frames, GivesFloat);
        }

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            if (inner is IFloatKeyedStreamingEffect keyed) keyed.ProcessFloat(interleaved, key, frames, takeFrame);
            else ((IFloatStreamingEffect)inner).ProcessFloat(interleaved, frames, takeFrame);
            FoldFloat(interleaved, frames, GivesFloat);
        }

        // a twin that gives floats is folded as the build folds a float take; one that writes 16-bit steps as floats (a master) is folded as steps, as before
        private static void FoldFloat(Span<float> interleaved, int frames, bool gives)
        {
            if (!gives)
            {
                for (int i = 0; i < frames; i++)
                {
                    int mid = (((int)MathF.Round(interleaved[i * 2] * 32768f)) + ((int)MathF.Round(interleaved[(i * 2) + 1] * 32768f))) / 2;
                    interleaved[i * 2] = mid / 32768f;
                    interleaved[(i * 2) + 1] = mid / 32768f;
                }

                return;
            }

            for (int i = 0; i < frames; i++)
            {
                float mid = (float)((interleaved[i * 2] + (double)interleaved[(i * 2) + 1]) / 2);
                interleaved[i * 2] = mid;
                interleaved[(i * 2) + 1] = mid;
            }
        }
    }

    private sealed class MonoFoldFloatMetered(IStreamingEffect effect) : MonoFoldFloat(effect), IGainReductionMeter
    {
        public int LastGainQ15 => ((IGainReductionMeter)inner).LastGainQ15;
    }
}
