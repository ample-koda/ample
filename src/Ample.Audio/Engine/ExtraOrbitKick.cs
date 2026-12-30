namespace Ample.Audio.Engine;

/// <summary>
/// The OrbitKick effect: a port of the Airwindows plugin OrbitKick (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows). A loud positive peak of
/// the input sets a "speed"; that speed turns a phase (the position on a circle), whose cosine drives a damped oscillator (the orbit). The speed falls away on
/// every frame, so the oscillator sweeps down from a high pitch to nothing: a synthesised kick, started by the peaks of the sound that comes in. The kick is mixed
/// with the input (a dry/wet pair in which 50 % is both at full level). This is the plugin's 64 bit path (<c>processDoubleReplacing</c>) step for step, in
/// doubles, in the same order of operations. The plugin starts its noise generators from a random number; here they start from fixed numbers.
/// </summary>
internal sealed class OrbitKickCore
{
    private const uint SeedLeft = 0x9E3779B9, SeedRight = 0x85EBCA6B;

    private double drop, zone, start, envelope, threshold, wet, dry;   // the settings: a knob changes them while the state goes on
    private double orbit, position, speed;
    private SampleMath math;   // the block's maths (#2515)
    private long fpdL = SeedLeft, fpdR = SeedRight;   // 32 bit values (a uint); kept as long so a checkpoint of the twin can save them

    /// <summary>The settings are the plugin's own 0 to 1 values.</summary>
    /// <param name="sampleRate">The sample rate in Hz.</param>
    /// <param name="dropValue">How fast the kick falls (A).</param>
    /// <param name="shape">How exponential the fall is (B).</param>
    /// <param name="startValue">How high the kick starts (C).</param>
    /// <param name="finish">How much sub is let through before the cut (D).</param>
    /// <param name="threshold">The level a positive peak needs to start a kick (E).</param>
    /// <param name="mix">The dry and wet blend (F).</param>
    /// <param name="math">The maths of the block.</param>
    public OrbitKickCore(int sampleRate, double dropValue, double shape, double startValue, double finish, double threshold, double mix, SampleMath math)
    {
        this.math = math;
        double overallscale = 1.0;
        overallscale /= 44100.0;
        overallscale *= sampleRate;
        drop = 1.0 + (dropValue * (0.001 / overallscale));
        zone = shape * 0.01;
        start = startValue;
        envelope = 9.0 - ((1.0 - math.Pow(1.0 - finish, 2)) * 4.0);
        envelope *= (start * 0.4) + 0.6;
        this.threshold = math.Pow(threshold, 3);
        wet = mix * 2.0;
        dry = 2.0 - wet;
        if (wet > 1.0) wet = 1.0;
        if (dry > 1.0) dry = 1.0;
    }

    /// <summary>Takes the settings of another core and keeps the state (a knob turned while the sound plays).</summary>
    /// <param name="fresh">A core made with the new settings.</param>
    internal void Retune(OrbitKickCore fresh)
    {
        drop = fresh.drop;
        zone = fresh.zone;
        start = fresh.start;
        envelope = fresh.envelope;
        threshold = fresh.threshold;
        wet = fresh.wet;
        dry = fresh.dry;
        math = fresh.math;
    }

    /// <summary>Starts again as a new core would (the settings are kept).</summary>
    internal void Reset()
    {
        orbit = position = speed = 0.0;
        fpdL = SeedLeft;
        fpdR = SeedRight;
    }

    /// <summary>Puts the noise under a silent input where it is after <paramref name="frame"/> frames. The kick itself follows the sound, so it goes on.</summary>
    /// <param name="frame">The frame of the take that comes next.</param>
    internal void PlaceAt(long frame)
    {
        fpdL = ExactRun.XorShift(SeedLeft, frame);
        fpdR = ExactRun.XorShift(SeedRight, frame);
    }

    /// <summary>One frame in (full scale is 1.0), one frame out; the output is written to <paramref name="left"/> and <paramref name="right"/>.</summary>
    /// <param name="left">The left sample, replaced by the output.</param>
    /// <param name="right">The right sample, replaced by the output.</param>
    public void Next(ref double left, ref double right)
    {
        double inputSampleL = left;
        double inputSampleR = right;
        if (Math.Abs(inputSampleL) < 1.18e-23) inputSampleL = fpdL * 1.18e-17;
        if (Math.Abs(inputSampleR) < 1.18e-23) inputSampleR = fpdR * 1.18e-17;
        double drySampleL = inputSampleL;
        double drySampleR = inputSampleR;

        if ((inputSampleL > speed * start * 2.0) && (inputSampleL > threshold)) speed = inputSampleL * start;
        if ((inputSampleR > speed * start * 2.0) && (inputSampleR > threshold)) speed = inputSampleR * start;
        position += speed * start;
        speed /= drop + (speed * zone * start);
        if (position > 31415.92653589793) position -= 31415.92653589793;
        orbit += math.Cos(position) * 0.001;
        orbit *= 0.998272;
        double applySpeed = math.Cbrt(speed) * envelope;
        if (applySpeed < 1.0) orbit *= applySpeed;
        inputSampleL = inputSampleR = orbit * 2.0;

        inputSampleL = (inputSampleL * wet) + (drySampleL * dry);
        inputSampleR = (inputSampleR * wet) + (drySampleR * dry);

        uint noise = (uint)fpdL;
        noise ^= noise << 13;
        noise ^= noise >> 17;
        noise ^= noise << 5;
        fpdL = noise;
        noise = (uint)fpdR;
        noise ^= noise << 13;
        noise ^= noise >> 17;
        noise ^= noise << 5;
        fpdR = noise;

        left = inputSampleL;
        right = inputSampleR;
    }
}

/// <summary>The orbitkick block: a kick synthesised from the peaks of its input (Airwindows OrbitKick, MIT). Stereo in, stereo out; a mono source stays mono.</summary>
internal sealed class OrbitKickRenderer : ExtraEffect
{
    public override string BlockType => "orbitkick";

    public override string Version => "1";

    /// <summary>A percent parameter as the plugin's 0 to 1 value (the plugin's parameters are floats, so the value is rounded to one).</summary>
    internal static double Unit(Func<string, string> text, string name, double fallback) => (double)(float)(Math.Clamp(NumberOf(text(name), fallback), 0, 100) / 100);

    /// <summary>Makes the core of a block from the text of its options (the plugin's values 0 to 1).</summary>
    /// <param name="text">The text of an option by name.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="math">The maths of the block (a live twin passes <c>SampleMath.Of(text)</c>).</param>
    /// <returns>The core.</returns>
    internal static OrbitKickCore CoreOf(Func<string, string> text, int rate, SampleMath math) =>
        new(rate, Unit(text, "drop", 50), Unit(text, "shape", 50), Unit(text, "start", 50), Unit(text, "finish", 50), Unit(text, "threshold", 50), Unit(text, "mix", 100),
            math);

    /// <inheritdoc />
    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        // the core runs on 1.0 = full scale already: the float take goes in and out without the 16-bit grid and without the clip
        (float[] left, float[] right, int rate, bool stereo) = FloatInput(r);
        OrbitKickCore core = CoreOf(name => Text(r, name), rate, SampleMath.Of(r));
        float[] l = new float[left.Length], rr = new float[left.Length];
        for (int i = 0; i < left.Length; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            double outL = left[i], outR = right[i];
            core.Next(ref outL, ref outR);
            l[i] = (float)outL;
            rr[i] = (float)outR;
        }

        return Out(EncodeFloat(l, rr, rate, stereo));
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        OrbitKickCore core = CoreOf(name => Text(r, name), rate, SampleMath.Of(r));
        int n = left.Length;
        short[] l = new short[n];
        short[] rr = new short[n];
        for (int i = 0; i < n; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            double outL = left[i] / 32768.0, outR = right[i] / 32768.0;
            core.Next(ref outL, ref outR);
            l[i] = FixedAudio.Clip((long)Math.Round(outL * 32768.0));
            rr[i] = FixedAudio.Clip((long)Math.Round(outR * 32768.0));
        }

        return Out(Encode(l, rr, rate, stereo));
    }
}
