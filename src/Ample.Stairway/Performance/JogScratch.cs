using Ample.Audio.Streaming;

namespace Ample.Stairway.Performance;

/// <summary>
/// The jog wheel's twin on a deck (PF12): a live scratch on the output of the deck, built like a record player. It keeps the last seconds of what the deck plays. While the wheel is touched, the
/// POSITION of the platter follows the wheel (the screen sends where the wheel is, in turns since it was touched; one turn is 1.8 s of sound, a record at 33 1/3 rpm): forward plays forward, back
/// plays backward, holding it still stops the sound, and the pitch rises and falls with the speed of the hand. The platter follows the wheel through a critically damped follower that runs on every
/// sample, so a wheel that arrives 30 or 60 times a second moves the sound smoothly and never in steps. The sound is read from the memory with a cubic (Catmull-Rom) interpolation in both
/// directions. When the wheel is let go the motor takes the platter back to normal speed within about 150 ms, a little faster than normal until it has caught up with the live sound, and then
/// the sound passes through again. A cut (the crossfader of a scratcher) opens and closes the sound in a millisecond. The audio thread allocates nothing.
/// </summary>
public sealed class JogScratch : IStreamingEffect
{
    /// <summary>How many seconds of sound the wheel can reach back into.</summary>
    public const int MemorySeconds = 4;

    /// <summary>
    /// The seconds of sound one turn of the on-screen wheel is by default (the setting "Jog sensitivity"): the wheel is small, so a short drag is a big angle;
    /// a quarter turn is 0.2 s of sound, the size of a
    /// baby scratch. A real record is 1.8 s a turn, which throws whole seconds of sound for a drag of a few centimetres.
    /// </summary>
    public const double TurnSeconds = 0.8;

    /// <summary>The fastest the platter goes while a hand holds it, as a multiple of normal speed (a hand on vinyl rarely goes faster).</summary>
    public const double MaxSpeed = 3;

    /// <summary>The time the platter takes to go from standing still to <see cref="MaxSpeed"/>, in seconds: a jerk of the hand is not a violent rewind.</summary>
    public const double SpeedUpSeconds = 0.02;

    /// <summary>The frequency of the follower in hertz: how fast the platter follows the wheel (24 Hz: quick enough for a hand, smooth over a wheel that arrives 30 to 60 times a second).</summary>
    public const double FollowHz = 24;

    /// <summary>The time constant of the motor when the wheel is let go, in seconds.</summary>
    public const double MotorSeconds = 0.15;

    private readonly int channels;
    private readonly int rate;
    private readonly int[] ring;
    private readonly int capacity;
    private readonly double wn;        // the follower's frequency in radians a sample
    private readonly double motor;     // the share of the way to speed 1 the motor goes each sample
    private long written;
    private double position;           // where the platter reads, in frames of the memory (a fraction)
    private double velocity;           // frames a sample
    private double secondsPerTurn = TurnSeconds;
    private double anchor;             // where the platter was when the wheel was touched
    private int touching;
    private long turnsBits = BitConverter.DoubleToInt64Bits(0);
    private int cutting;
    private bool scratching;
    private bool released;
    private int blend;                 // the crossfade at the end of a scratch, in samples that are left
    private double gain;
    private double cutGain = 1;

    /// <summary>Initializes a new instance of the <see cref="JogScratch"/> class.</summary>
    /// <param name="sampleRate">The rate of the deck.</param>
    /// <param name="channelCount">The channels.</param>
    public JogScratch(int sampleRate, int channelCount)
    {
        channels = Math.Max(1, channelCount);
        rate = Math.Max(1000, sampleRate);
        capacity = Math.Max(1024, rate * MemorySeconds);
        ring = new int[capacity * channels];
        wn = 2 * Math.PI * FollowHz / rate;
        motor = 1 - Math.Exp(-1.0 / (MotorSeconds * rate));
    }

    /// <inheritdoc/>
    public string BlockType => "jog";

    /// <inheritdoc/>
    public bool Exact => false;

    /// <inheritdoc/>
    public int LatencyFrames => 0;

    /// <summary>Gets whether the wheel is touched.</summary>
    public bool Touching => Volatile.Read(ref touching) != 0;

    /// <summary>Gets whether the sound is read from the memory now (touched, or the motor is still bringing it back to the live sound).</summary>
    public bool Scratching => Volatile.Read(ref scratching);

    /// <summary>Gets the speed of the platter now, in frames a sample (1 is normal, 0 stopped, negative backward); read by a test and the picture.</summary>
    public double Rate => Volatile.Read(ref velocity);

    /// <summary>Gets the sample rate of the sound the wheel scratches (to turn the platter's place into seconds).</summary>
    public int SampleRate => rate;

    /// <summary>Gets or sets the seconds of sound one turn of the wheel is (the setting "Jog sensitivity"; 0.2 to 2).</summary>
    public double SecondsPerTurn
    {
        get => Volatile.Read(ref secondsPerTurn);
        set
        {
            if (double.IsFinite(value)) Volatile.Write(ref secondsPerTurn, Math.Clamp(value, 0.2, 2));
        }
    }

    /// <summary>Gets where the platter reads, in frames of the memory (a test and the picture follow it).</summary>
    public double Position => Volatile.Read(ref position);

    /// <summary>Gets the turns since the wheel was touched that the screen last sent.</summary>
    public double Turns => BitConverter.Int64BitsToDouble(Interlocked.Read(ref turnsBits));

    /// <summary>The wheel is touched or let go (any thread). Touching starts the turns from 0: the platter stays where it is until the wheel moves.</summary>
    /// <param name="on">True when a hand is on the wheel.</param>
    public void Touch(bool on)
    {
        if (on) Interlocked.Exchange(ref turnsBits, BitConverter.DoubleToInt64Bits(0));
        Volatile.Write(ref touching, on ? 1 : 0);
    }

    /// <summary>The wheel is where this many turns say since it was touched (any thread): forward is positive, one turn is <see cref="TurnSeconds"/> of sound.</summary>
    /// <param name="turns">The turns since the touch.</param>
    public void Platter(double turns)
    {
        if (!double.IsFinite(turns)) return;   // refused: the platter stays where the wheel last was
        Interlocked.Exchange(ref turnsBits, BitConverter.DoubleToInt64Bits(Math.Clamp(turns, -4, 4)));
    }

    /// <summary>Closes or opens the sound (the crossfader of a scratcher: a baby scratch and a transformer are made with it).</summary>
    /// <param name="closed">True to cut the sound.</param>
    public void Cut(bool closed) => Volatile.Write(ref cutting, closed ? 1 : 0);

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, int frames)
    {
        bool hand = Volatile.Read(ref touching) != 0;
        double turns = BitConverter.Int64BitsToDouble(Interlocked.Read(ref turnsBits));
        double cutTarget = Volatile.Read(ref cutting) != 0 ? 0 : 1;
        for (int f = 0; f < frames; f++)
        {
            int slot = (int)(written % capacity) * channels;
            for (int ch = 0; ch < channels; ch++) ring[slot + ch] = interleaved[(f * channels) + ch];
            written++;
            if (hand && !scratching)
            {
                scratching = true;
                released = false;
                position = written - 1;   // the platter is where the sound is now
                anchor = position;
                velocity = 1;
                gain = 1;
                blend = 0;
            }
            else if (!hand && scratching && !released)
            {
                released = true;   // the motor takes over
            }

            cutGain += (cutTarget - cutGain) * 0.02;
            if (!scratching)
            {
                if (blend > 0) Blend(interleaved, f);   // the last samples of the crossfade to the live sound
                if (cutGain < 0.999) Cutting(interleaved, f);
                continue;
            }

            double newest = written - 1, oldest = written - capacity + 4;
            if (!released)
            {
                // the platter follows the wheel: a critically damped follower of the target position, every sample
                double target = anchor + (turns * Volatile.Read(ref secondsPerTurn) * rate);
                if (target > newest)
                {
                    anchor -= target - newest;   // a wheel pushed past the live sound cannot play what has not been heard: the wheel is then where the live sound is, and held still it stops
                    target = newest;
                }

                if (target < oldest)
                {
                    anchor += oldest - target;   // held longer than the history lasts: the platter rides the oldest sound instead of running away
                    target = oldest;
                }

                // the follower pulls, but the hand cannot make the record accelerate without limit: the change of speed per sample and the speed itself are capped
                double push = (wn * wn * (target - position)) - (2 * wn * velocity);
                double most = MaxSpeed / (SpeedUpSeconds * rate);
                velocity = Math.Clamp(velocity + Math.Clamp(push, -most, most), -MaxSpeed, MaxSpeed);
            }
            else
            {
                // the motor: back to normal speed, and a little faster than that until the platter has caught up with the live sound
                double behind = newest - position;
                double wanted = behind > rate * 0.02 ? 1 + Math.Min(1.0, behind / (rate * 0.4)) : 1;
                velocity += (wanted - velocity) * motor;
            }

            position = Math.Clamp(position + velocity, oldest, newest);
            if (released && newest - position < 1.5)
            {
                scratching = false;
                released = false;
                blend = 96;
                continue;
            }

            // a record that stands still makes no sound: the gain follows the speed (fast enough not to click, slow enough not to flutter)
            double audible = Math.Min(1, Math.Abs(velocity) * 4);
            gain += (audible - gain) * 0.05;
            for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = (int)(Hermite(position, ch) * gain * cutGain);
        }
    }

    /// <inheritdoc/>
    public void Reset()
    {
        Array.Clear(ring);
        written = 0;
        position = 0;
        velocity = 0;
        scratching = false;
        released = false;
        blend = 0;
        gain = 0;
        cutGain = 1;
    }

    // the crossfade from the platter to the live sound over the last samples of a scratch
    private void Blend(Span<int> interleaved, int f)
    {
        double t = 1 - (blend / 96.0);
        for (int ch = 0; ch < channels; ch++)
        {
            double scratched = Hermite(written - 1, ch) * gain;
            int i = (f * channels) + ch;
            interleaved[i] = (int)((scratched * (1 - t)) + (interleaved[i] * t));
        }

        blend--;
    }

    private void Cutting(Span<int> interleaved, int f)
    {
        for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = (int)(interleaved[(f * channels) + ch] * cutGain);
    }

    // the sound at a place between the frames of the memory: a cubic (Catmull-Rom) curve through the four nearest, the same in both directions
    private double Hermite(double at, int ch)
    {
        long i = (long)Math.Floor(at);
        double t = at - i;
        double a = Sample(i - 1, ch), b = Sample(i, ch), c = Sample(i + 1, ch), d = Sample(i + 2, ch);
        return b + (0.5 * t * (c - a + (t * ((2 * a) - (5 * b) + (4 * c) - d + (t * ((3 * (b - c)) + d - a))))));
    }

    private int Sample(long frame, int ch)
    {
        if (frame >= written) frame = written - 1;   // never past what has been heard
        if (frame < written - capacity) frame = written - capacity;
        if (frame < 0) return 0;
        return ring[(int)(frame % capacity) * channels + ch];
    }
}

/// <summary>
/// The geometry of a wheel (PF12): the angle of a point around the middle, the shortest step between two angles, and the ticks of a relative controller wheel. Pure, so it is tested without a
/// window. The speed of the sound is not made here: the platter of <see cref="JogScratch"/> follows the position of the wheel.
/// </summary>
public static class JogController
{
    /// <summary>The angle in turns of a point around a middle (0 at the top, clockwise).</summary>
    /// <param name="x">The x of the point from the middle.</param>
    /// <param name="y">The y from the middle (down is positive).</param>
    /// <returns>The turns, 0 to 1.</returns>
    public static double TurnsOf(double x, double y)
    {
        double t = Math.Atan2(x, -y) / (2 * Math.PI);
        return t < 0 ? t + 1 : t;
    }

    /// <summary>The shortest way between two angles (so a step over the top is a small one).</summary>
    /// <param name="from">The first angle in turns.</param>
    /// <param name="to">The second.</param>
    /// <returns>The signed turns, between -0.5 and 0.5.</returns>
    public static double Between(double from, double to)
    {
        double d = to - from;
        if (d > 0.5) d -= 1;
        if (d < -0.5) d += 1;
        return d;
    }

    /// <summary>The ticks of a relative controller wheel step (a CC value: 1 to 63 forward, 65 to 127 backward).</summary>
    /// <param name="value">The CC value, 0 to 127.</param>
    /// <returns>The ticks, signed.</returns>
    public static int TicksOf(int value) => value switch { 0 or 64 => 0, < 64 => value, _ => value - 128 };
}
