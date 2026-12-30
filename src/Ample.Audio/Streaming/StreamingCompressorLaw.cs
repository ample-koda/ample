using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    /// <summary>
    /// The law path of the compressor 1.x live (mode nectar, reduction db or a knee), one frame at a time: the arithmetic of <c>AudioEffects.CompressLaw</c> and
    /// <c>CompressLawD</c> with the functions of the build (<see cref="CompressorNectar.Law"/>, <see cref="AudioEffects.ReductionDb"/>).
    /// <see cref="CompressorStream"/> gives it the level it hears (the key or the sound) and plays the gain.
    /// </summary>
    private sealed class CompressorLawCore(bool nectar, bool db, double thresholdDb, double ratio, double attackMs, double releaseMs, double knee, double makeup, int rate)
    {
        private readonly CompressorNectar.Law? measured = nectar ? new CompressorNectar.Law(rate) : null;
        private double thresholdDb = thresholdDb, ratio = ratio, attackMs = attackMs, releaseMs = releaseMs, knee = knee, makeup = makeup;
        private double up = AudioEffects.FollowCoefficient(attackMs, rate), down = AudioEffects.FollowCoefficient(releaseMs, rate);
        private double linear = EngineMath.Exp10(thresholdDb / 20);
        private double follow, makeupFrom = makeup;
        private int makeupLeft;
        private long curveValue = -1;   // the last value of a threshold curve and what it is in dB and linear
        private double curveDb, curveLinear;

        /// <summary>The gain of the next frame, make-up not included.</summary>
        /// <param name="level">The louder channel of what the detector hears, in the 16-bit scale.</param>
        /// <param name="meanPower">The mean of the squares of the channels it hears (full scale 1); a key is one channel.</param>
        /// <param name="threshold">The value of a threshold curve (Q15), or a negative number for the fixed threshold.</param>
        /// <returns>The gain (linear).</returns>
        public double Gain(double level, double meanPower, long threshold)
        {
            double limitDb = thresholdDb, limit = linear;
            if (threshold >= 0)
            {
                if (threshold != curveValue)
                {
                    curveValue = threshold;
                    curveDb = 20 * EngineMath.Log(Math.Max(1, threshold) / 32768.0) / EngineMath.LogOf10;
                    curveLinear = EngineMath.Exp10(curveDb / 20);
                }

                (limitDb, limit) = (curveDb, curveLinear);
            }

            if (measured is not null) return measured.Next(meanPower, limitDb, ratio, attackMs, releaseMs, knee);
            level /= 32768.0;
            follow += (level - follow) * (level > follow ? up : down);
            if (follow <= 1e-12) return 1;
            double levelDb = 20 * EngineMath.Log(follow) / EngineMath.LogOf10;
            if (db) return EngineMath.Exp10(-AudioEffects.ReductionDb(levelDb - limitDb, ratio, knee) / 20);
            return levelDb > limitDb ? (limit + ((follow - limit) / ratio)) / follow : 1;
        }

        /// <summary>The make-up of the next frame: a turned knob glides over <see cref="Ramp.Frames"/> frames.</summary>
        /// <returns>The make-up (linear).</returns>
        public double Makeup()
        {
            if (makeupLeft == 0) return makeup;
            makeupLeft--;
            return makeup + ((makeupFrom - makeup) * makeupLeft / Ramp.Frames);
        }

        /// <summary>Takes the values of a core of the same kind; the detector and the gain go on.</summary>
        /// <param name="fresh">The core with the new values.</param>
        /// <returns>False when it is another kind.</returns>
        public bool TakeFrom(CompressorLawCore fresh)
        {
            if ((fresh.measured is null) != (measured is null) || fresh.Db != Db) return false;
            if (fresh.makeup != makeup)
            {
                makeupFrom = makeupLeft == 0 ? makeup : makeup + ((makeupFrom - makeup) * makeupLeft / Ramp.Frames);
                makeupLeft = Ramp.Frames;
            }

            (thresholdDb, ratio, attackMs, releaseMs, knee, makeup) = (fresh.thresholdDb, fresh.ratio, fresh.attackMs, fresh.releaseMs, fresh.knee, fresh.makeup);
            (up, down, linear) = (fresh.up, fresh.down, fresh.linear);
            return true;
        }

        private bool Db => db;

        /// <summary>Gets the ratio, attack and release (ms), make-up (linear) and knee (dB) as they move; null for a fixed one.</summary>
        public (MovingValue? Ratio, MovingValue? Attack, MovingValue? Release, MovingValue? Makeup, MovingValue? Knee) Moving { get; init; }

        /// <summary>Gets a value indicating whether a value moves.</summary>
        public bool Moves => Moving != default;

        /// <summary>Takes the values of a frame of the take.</summary>
        /// <param name="frame">The frame.</param>
        public void Move(long frame)
        {
            if (Moving.Ratio is { } r) ratio = r.At(frame);
            if (Moving.Makeup is { } m) makeup = m.At(frame);
            if (Moving.Knee is { } k) knee = k.At(frame);
            if (Moving.Attack is { } a && a.At(frame) is double attack && attack != attackMs) (attackMs, up) = (attack, AudioEffects.FollowCoefficient(attack, rate));
            if (Moving.Release is { } l && l.At(frame) is double release && release != releaseMs) (releaseMs, down) = (release, AudioEffects.FollowCoefficient(release, rate));
        }

        /// <summary>Every value a frame or a knob changes, in one order for saving and restoring.</summary>
        /// <param name="io">The state.</param>
        public void Walk(StateIo io)
        {
            io.Io(ref thresholdDb); io.Io(ref ratio); io.Io(ref attackMs); io.Io(ref releaseMs); io.Io(ref knee); io.Io(ref makeup);
            io.Io(ref up); io.Io(ref down); io.Io(ref linear); io.Io(ref follow); io.Io(ref makeupFrom); io.Io(ref makeupLeft);
            if (measured is null) return;
            (double power, double gain) = measured.State;
            io.Io(ref power);
            io.Io(ref gain);
            if (io.Loading) measured.State = (power, gain);
        }

        /// <summary>Starts again from silence (a seek).</summary>
        public void Reset()
        {
            follow = 0;
            makeupLeft = 0;
            measured?.Reset();
        }
    }
}
