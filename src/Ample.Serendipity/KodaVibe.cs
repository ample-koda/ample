namespace Ample.Serendipity;

/// <summary>
/// Koda moves with the music (R3, a port of <c>web/lib/koda-vibe.mjs</c>): from the level of what is playing (a peak per frame) it finds the beats by itself (a rise above
/// the running average), keeps a feel for the time between them and says how much Koda moves now. No tempo of the song is needed. Pure.
/// </summary>
public sealed class KodaVibe
{
    private const double Loud = 0.012;      // below this it is silence
    private const double StopAfter = 900;   // ms of silence before the music counts as stopped
    private const double StartAfter = 120;  // ms of sound before it counts as started
    private double slow, previous, loud, quiet, time;
    private double last = -1e9;
    private int direction = 1;
    private int count;

    /// <summary>Music plays.</summary>
    public bool Active { get; private set; }

    /// <summary>How much Koda moves (0..1).</summary>
    public double Amp { get; private set; }

    /// <summary>The pulse of the last beat: 1 at the beat, fading.</summary>
    public double Pulse { get; private set; }

    /// <summary>Which way Koda leans (-1..1), flipping with the beats.</summary>
    public double Lean { get; private set; }

    /// <summary>The time between beats in ms.</summary>
    public double Period { get; private set; } = 520;

    /// <summary>One frame: the peak of the output (0..1) and the milliseconds since the last frame.</summary>
    public void Step(double level, double dt)
    {
        time += dt;
        slow += (level - slow) * K(900, dt);
        bool rising = level > (slow * 1.4) + 0.03 && level > previous + 0.01 && time - last > 170;
        previous = level;
        if (level > Loud)
        {
            loud += dt;
            quiet = 0;
        }
        else
        {
            quiet += dt;
            loud = 0;
        }

        if (!Active && loud >= StartAfter)
        {
            Active = true;
            Pulse = 1;
            last = time;
        }
        else if (Active && quiet >= StopAfter)
        {
            Active = false;
        }

        if (Active)
        {
            if (rising)
            {
                double gap = time - last;
                if (gap is > 200 and < 1300) Period += (gap - Period) * 0.35;
                last = time;
                Pulse = 1;
                // at a fast tempo the body leans every second beat only: it keeps up without flapping
                if (Period > 330 || ++count % 2 == 0) direction = -direction;
            }
            else if (time - last > Math.Max(1000, Period * 2))
            {
                // sound without a clear beat: keep to the pace, softer
                last = time;
                Pulse = Math.Max(Pulse, 0.55);
                direction = -direction;
            }
        }

        Pulse *= Math.Exp(-dt / 150);
        Lean += (direction - Lean) * K(130, dt);
        Amp += ((Active ? 1 : 0) - Amp) * K(Active ? 120 : 350, dt);
    }

    /// <summary>
    /// The movement for this frame: how far up (for a body of 140 px, negative is up), the squash and the lean in degrees. A busy Koda (<paramref name="soft"/>) only sways a little.
    /// </summary>
    public (double Lift, double Squash, double Lean) Pose(bool soft)
    {
        // the faster the beat, the smaller each bounce
        double amount = Amp * (soft ? 0.22 : 1) * Math.Clamp(Period / 480, 0.5, 1);
        double pulse = Pulse * amount;
        return (-18 * pulse, 0.06 * pulse, Lean * (soft ? 2 : 4) * Amp);
    }

    private static double K(double tau, double dt) => 1 - Math.Exp(-dt / tau);
}
