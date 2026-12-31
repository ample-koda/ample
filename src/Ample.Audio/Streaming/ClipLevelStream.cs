using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Audio.Streaming;

/// <summary>
/// The volume, expression and pan of the clip an instrument plays, live (#3152): the build turns them into gains on the take of the instrument, before everything after it
/// (<see cref="ClipControls.Apply"/>), and this does the same step, frame by frame, on the twin. The numbers and the arithmetic are those of the build
/// (<see cref="ClipLevelCurve"/>), so an exact twin stays exact. The curve on the gain of an instrument is the same kind of step (<see cref="WithGain"/>).
/// It has no memory but the place, so a seek and a saved state are those of the twin inside.
/// </summary>
internal static class ClipLevelStream
{
    /// <summary>Puts the levels of the clip after a twin.</summary>
    /// <param name="twin">The twin of an instrument.</param>
    /// <param name="notes">The notes it plays, as the build gives them to the block, or null.</param>
    /// <param name="timing">Where the take sits.</param>
    /// <returns>The twin itself when the clip writes none; null when the build refuses what is written (the block then plays its take, which says why).</returns>
    public static IStreamingInstrument? Wrap(IStreamingInstrument twin, byte[]? notes, StreamTiming timing)
    {
        ArgumentNullException.ThrowIfNull(twin);
        ArgumentNullException.ThrowIfNull(timing);
        if (notes is null || !ClipLevelCurve.AppliesTo(twin.BlockType)) return twin;
        try
        {
            int bar = BarOf(timing);
            if (ClipLevelCurve.Read(notes, bar, timing.DeviceRate) is not { } levels) return twin;
            return Of(twin, levels, (long)(timing.FirstBar - 1) * bar);
        }
        catch (AmpleException)
        {
            (twin as IDisposable)?.Dispose();
            return null;
        }
    }

    /// <summary>Puts the curve on the gain of the block after its twin: the last step of the build on the take (<see cref="GainCurve.Apply"/>).</summary>
    /// <param name="twin">The twin of the block at its default gain, with the levels and the bend of its clip.</param>
    /// <param name="gain">The curve.</param>
    /// <param name="timing">Where the take sits.</param>
    /// <returns>The twin with the curve.</returns>
    public static IStreamingInstrument WithGain(IStreamingInstrument twin, GainCurveLevels gain, StreamTiming timing) =>
        Of(twin, gain, (long)(timing.FirstBar - 1) * BarOf(timing));

    /// <summary>The same gain curve around another form of the twin inside (the build sums to mono before it follows the curve), or null when there is no gain curve.</summary>
    /// <param name="twin">The twin.</param>
    /// <param name="inside">Makes the other form.</param>
    /// <returns>The new twin, or null.</returns>
    public static IStreamingInstrument? UnderGain(IStreamingInstrument twin, Func<IStreamingInstrument, IStreamingInstrument> inside) =>
        twin is Levelled { Levels: GainCurveLevels gain } levelled ? Of(inside(levelled.Inner), gain, levelled.Origin) : null;

    /// <summary>The samples of a bar at the rate of the twin.</summary>
    /// <param name="timing">Where the take sits.</param>
    /// <returns>The samples.</returns>
    public static int BarOf(StreamTiming timing) => timing.DeviceRate == timing.SongRate ? timing.SamplesPerBar : (int)((long)timing.SamplesPerBar * timing.DeviceRate / Math.Max(1, timing.SongRate));

    /// <summary>The twin before the levels, or the twin itself.</summary>
    /// <param name="twin">What <see cref="Wrap"/> gave.</param>
    /// <returns>The twin.</returns>
    public static IStreamingInstrument Inside(IStreamingInstrument twin) => twin is Levelled levelled ? levelled.Inner : twin;

    /// <summary>The same twin from its first frame, for one that can be played again (<see cref="StreamingInstruments.Again"/>).</summary>
    /// <param name="twin">What <see cref="Wrap"/> gave.</param>
    /// <returns>The new twin, or null.</returns>
    public static IStreamingInstrument? Again(IStreamingInstrument twin) =>
        twin is Levelled levelled && StreamingInstruments.Again(levelled.Inner) is { } fresh ? Of(fresh, levelled.Levels.ForAnotherReader(), levelled.Origin) : null;

    private static Levelled Of(IStreamingInstrument twin, ITakeLevels levels, long origin) =>
        twin is ISeekableInstrument seekable ? new SeekableLevelled(seekable, levels, origin) : new Levelled(twin, levels, origin);

    private class Levelled(IStreamingInstrument inner, ITakeLevels levels, long origin)
        : IFloatInstrument, IMeasuredInstrument, ILiveParameters, IPlacedInstrument, IDisposable
    {
        private const int Piece = 1024;
        private readonly float[] scratch = inner is IFloatInstrument { GivesFloat: true } ? new float[2 * Piece] : [];

        public IStreamingInstrument Inner => inner;

        public ITakeLevels Levels => levels;

        public long Origin => origin;

        public string BlockType => inner.BlockType;

        public int Channels => levels.HasPan ? 2 : inner.Channels;

        public long LengthFrames => inner.LengthFrames;

        public long Position => inner.Position;

        public bool GivesFloat => scratch.Length > 0;

        public IReadOnlyList<TwinMeasure> Measured => (inner as IMeasuredInstrument)?.Measured ?? [];

        public bool SetParam(string key, double value) => inner is ILiveParameters twin && twin.SetParam(key, value);

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            if (GivesFloat)
            {
                // the 16-bit step of the float take after the levels, not the levels of 16-bit steps
                int sides = Math.Min(2, channels);
                for (int done = 0; done < frames;)
                {
                    int n = Math.Min(Piece, frames - done);
                    RenderFloat(scratch, n, sides);
                    for (int f = 0; f < n; f++)
                    {
                        for (int c = 0; c < channels; c++) interleaved[((done + f) * channels) + c] = FloatTake.Round(scratch[(f * sides) + Math.Min(c, sides - 1)]);
                    }

                    done += n;
                }

                return;
            }

            long at = origin + inner.Position;
            bool stereo = inner.Channels == 2;
            inner.Render(interleaved, frames, channels);
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels, left = interleaved[i], right = channels > 1 ? interleaved[i + 1] : left;
                levels.Step(at + f, ref left, ref right, stereo);
                interleaved[i] = left;
                for (int c = 1; c < channels; c++) interleaved[i + c] = right;
            }
        }

        public void RenderFloat(Span<float> interleaved, int frames, int channels)
        {
            if (inner is not IFloatInstrument floating) throw new InvalidOperationException("this twin gives no floats");
            long at = origin + inner.Position;
            bool stereo = inner.Channels == 2;
            floating.RenderFloat(interleaved, frames, channels);
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                float left = interleaved[i], right = channels > 1 ? interleaved[i + 1] : left;
                levels.Step(at + f, ref left, ref right, stereo);
                interleaved[i] = left;
                for (int c = 1; c < channels; c++) interleaved[i + c] = right;
            }
        }

        public void Restart() => inner.Restart();

        public bool BeginAt(long frame) => inner is IPlacedInstrument placed && placed.BeginAt(frame);

        public bool NoteOn(int pitch, int velocity) => inner.NoteOn(pitch, velocity);

        public void NoteOff(int pitch) => inner.NoteOff(pitch);

        public void Bend(double semitones) => inner.Bend(semitones);

        public void Dispose() => (inner as IDisposable)?.Dispose();
    }

    private sealed class SeekableLevelled(ISeekableInstrument inner, ITakeLevels levels, long origin) : Levelled(inner, levels, origin), IRetunableInstrument
    {
        public bool HasNoState => inner.HasNoState;

        public long LongestHitFrames => inner.LongestHitFrames;

        public bool SkipTo(long frame) => inner.SkipTo(frame);

        public bool StartNear(long frame) => inner.StartNear(frame);

        public bool WalkTo(long frame) => inner.WalkTo(frame);

        public void LetGo() => inner.LetGo();

        public long[] SaveState() => inner.SaveState();

        public void RestoreState(long[] values) => inner.RestoreState(values);

        // the twin inside goes on only under the same levels: with others the new sound fades in, so a changed volume does not click
        public bool TakeOver(IStreamingInstrument playing) =>
            inner is IRetunableInstrument twin && playing is SeekableLevelled other && other.Levels.Key == Levels.Key && twin.TakeOver(other.Inner);

        public bool CanTakeOver(IStreamingInstrument playing) => inner is not IRetunableInstrument twin || twin.CanTakeOver(Inside(playing));
    }
}
