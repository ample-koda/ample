using System.Collections.Concurrent;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    /// <summary>
    /// A value that follows the song: the curve at a frame of the take, turned into what the effect counts with (a gain, a coefficient, a number of frames) only
    /// where its hundredths change, as the build does. It is a function of the frame, so a twin has nothing to save for it and a seek needs nothing.
    /// </summary>
    private sealed class MovingValue(LiveCurve curve, StreamTiming timing, Func<int, double> of)
    {
        private int last = int.MinValue;
        private double value;

        /// <summary>Gets the highest value of the curve, in hundredths.</summary>
        public int Highest => curve.Highest;

        public double At(long frame)
        {
            int centi = curve.At(timing.SongSample(Math.Max(0, frame)));
            if (centi == last) return value;
            last = centi;
            return value = of(centi);
        }
    }

    /// <summary>The value of a parameter as it moves, or null for a fixed one. False when it moves in a way that is not read live (<see cref="Following"/>).</summary>
    private static bool Moving(string text, StreamTiming? timing, double min, double max, Func<int, double> of, out MovingValue? moving)
    {
        moving = null;
        if (!Following(text, timing, min, max, out LiveCurve? curve)) return false;
        if (curve is not null) moving = new MovingValue(curve, timing!, of);
        return true;
    }

    // whether a delay, a reverb or a distortion follows its curves: a float take of ample 3, or one with curves ample-legacy-v0.3.0, does not (RoomCurves)
    private static bool CurvesFollow(Func<string, string> text, bool floats) =>
        !floats || !text("curves").Equals(Ample.Language.RoomCurves.Legacy, StringComparison.OrdinalIgnoreCase);

    // the turns of a swing whose period (ms) moves, counted from the first sample of the take as the build does; false when the curve is not read live
    private static bool Swings(string text, StreamTiming? timing, double start, out RunningCount? turns)
    {
        turns = null;
        if (!Automation.Is(text)) return true;
        if (timing is null) return false;
        int rate = timing.SongRate;
        turns = RunningCount.Of(start == 0 ? "swing" : "swing ahead", text, timing, 100, 10000, timing.FirstSample,
            (sum, centi) => sum + (1.0 / Math.Max(2, (int)Math.Floor(centi / 100.0 * rate / 1000))), start);
        return turns is not null;
    }

    private static double TurnsAt(RunningCount turns, StreamTiming timing, long frame) =>
        turns.At(Math.Max(0, timing.SongSample(Math.Max(0, frame)) - timing.FirstSample));

    /// <summary>Reads the values of a 2.0 effect that move. One that is not read live (a fade, a control) sets <see cref="Refused"/>: the block plays its take.</summary>
    private sealed class LaneCurves(StreamTiming? timing)
    {
        /// <summary>Gets a value indicating whether a value moves in a way that is not read live.</summary>
        public bool Refused { get; private set; }

        /// <summary>A value as the build's CurveReader reads it, or null for a fixed one.</summary>
        public MovingValue? Lane(string text, double min, double max, Func<double, double>? of = null)
        {
            if (!Moving(text.Trim().Trim('"').Trim(), timing, min, max, centi => of is null ? centi / 100.0 : of(centi / 100.0), out MovingValue? moving)) Refused = true;
            return moving;
        }

        /// <summary>A mix (0..1) as the build's MixLane reads it, also a fade or a control, or null for a fixed one.</summary>
        public MovingValue? Mix(string text)
        {
            string t = text.Trim().Trim('"').Trim();
            if (!Automation.Is(t)) return null;
            LiveCurve? curve = LiveCurve.Of(t, timing, v => Math.Clamp(v, 0, 10000), fades: true, fadeScale: 10000, scale: 100);
            if (curve is null) Refused = true;
            return curve is null ? null : new MovingValue(curve, timing!, centi => centi / 10000.0);
        }
    }

    // a length in frames from hundredths of a ms, in the clamp of the fixed value
    private static Func<int, double> FramesOf(int low, int high, int rate, int least = 1) =>
        centi => Math.Max(least, Ample.Language.Fine.Samples(Math.Clamp(centi, low, high), rate));

    // a level in dB as the detectors compare it (Q15 of full scale)
    private static double LevelOf(int centi) => (long)FixedAudio.GainFromCentiDb(centi) * 32767 >> 15;

    // the highest value of a parameter: its number, or the highest point of its curve; for the memory of a block, which must hold for its longest setting
    private static int HighestOf(string text, int fallback)
    {
        if (!Automation.Is(text) || Fades.Is(text)) return AudioEffects.Read(text, fallback);
        try
        {
            return Automation.ParseSamples(text, 1, 1).Select(p => p.Value).DefaultIfEmpty(fallback).Max() + 1;   // the points are read as whole numbers here
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return fallback;   // the build reports the text
        }
    }

    /// <summary>
    /// A count that runs on from the first sample along a curve (the turns of a tremolo whose rate moves, the place inside a held sample of a bitcrusher whose
    /// downsample moves). The build steps it sample by sample from the start; here every <see cref="PlaceLanes.Every"/>th value is worked out ahead on another thread and
    /// shared by the twins of the same curve, so after a seek the count goes on from the last known value before it and is the build's, bit for bit.
    /// </summary>
    private sealed class RunningCount : Running<double>
    {
        private static readonly ConcurrentDictionary<(string Kind, string Text, StreamTiming Timing), Places<double>> Shared = new();

        private RunningCount(Places<double> places, StreamTiming timing)
            : base(places, timing)
        {
        }

        /// <summary>The count of a curve, or null when the curve cannot be read live.</summary>
        /// <param name="kind">What is counted (one word per <paramref name="step"/>).</param>
        /// <param name="text">The text of the curve.</param>
        /// <param name="timing">Where the take sits.</param>
        /// <param name="min">The lowest value.</param>
        /// <param name="max">The highest value.</param>
        /// <param name="first">The song sample of count 0.</param>
        /// <param name="start">The count before the first sample.</param>
        /// <param name="step">The count after a sample, from the count before it and the hundredths of the curve there.</param>
        public static RunningCount? Of(string kind, string text, StreamTiming timing, double min, double max, long first, Func<double, int, double> step, double start = 0)
        {
            if (!Following(text, timing, min, max, out LiveCurve? readable) || readable is null) return null;
            if (Shared.Count > 32) Shared.Clear();   // a curve that is dragged gives a new text at each step; a twin keeps the values it holds
            return new RunningCount(Shared.GetOrAdd((kind, text, timing), _ => new Places<double>(
                () =>
                {
                    LiveCurve curve = Following(text, timing, min, max, out LiveCurve? own) && own is not null ? own : throw new InvalidOperationException("the curve was readable");
                    return (count, sample) => step(count, curve.At(first + sample));
                },
                start)), timing);
        }
    }
}
