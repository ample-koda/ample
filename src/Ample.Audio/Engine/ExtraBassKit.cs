namespace Ample.Audio.Engine;

/// <summary>
/// The BassKit bass enhancer: a port of the Airwindows plugin BassKit (MIT licence, Chris Johnson, https://github.com/airwindows/airwindows). The two channels are
/// summed, low-passed and run through a 22-stage subtracting low-pass; what is left is turned into a head bump (a soft-saturating integrator that rotates through
/// three states) and from that a sub-octave bass (full-wave rectified, its sign flipped every second zero crossing). Both are added back to both channels.
/// This is the plugin's 64 bit path (<c>processDoubleReplacing</c>) step for step, in doubles, in the same order of operations. The plugin starts its noise
/// generators from a random number; here they start from fixed numbers, so the sound is the same on every machine.
/// </summary>
internal sealed class BassKitCore
{
    private const double Fuzz = 0.111;
    private const uint SeedLeft = 0x9E3779B9, SeedRight = 0x85EBCA6B;

    private double bassGain, headBumpFreq, iirAmount, bassOutGain, subOutGain;   // the settings: a knob changes them while the state goes on
    private readonly double[] stage = new double[22];        // iirSampleA..V: the subtracting low-pass
    private readonly double[] drive = new double[6];         // iirDriveSampleA..F
    private readonly double[] head = new double[3];          // iirHeadBumpA..C
    private readonly double[] sub = new double[3];           // iirSubBumpA..C
    private double sampleW, sampleX, sampleY, sampleZ;
    private double oscGate = 1.0;
    private bool wasNegative, subOctave;
    private int bflip;
    private long fpdL = SeedLeft, fpdR = SeedRight;   // 32 bit values (a uint); kept as long so a checkpoint of the twin can save them

    /// <summary>The settings are the plugin's own 0 to 1 values: drive, voicing, bass out and sub out (the last two are 0.5 for nothing).</summary>
    /// <param name="sampleRate">The sample rate in Hz.</param>
    /// <param name="drive">How hard the bass is driven (A).</param>
    /// <param name="voicing">The frequency the bass is taken from (B).</param>
    /// <param name="bassOut">The level of the head bump, -1 to 1 as 0 to 1 (C).</param>
    /// <param name="subOut">The level of the sub-octave, -1 to 1 as 0 to 1 (D).</param>
    public BassKitCore(int sampleRate, double drive, double voicing, double bassOut, double subOut)
    {
        double overallscale = 1.0;
        overallscale /= 44100.0;
        overallscale *= sampleRate;
        bassGain = drive * 0.1;
        headBumpFreq = ((voicing * 0.1) + 0.02) / overallscale;
        iirAmount = headBumpFreq / 44.1;
        bassOutGain = ((bassOut * 2.0) - 1.0) * Math.Abs((bassOut * 2.0) - 1.0);
        subOutGain = ((subOut * 2.0) - 1.0) * Math.Abs((subOut * 2.0) - 1.0) * 4.0;
    }

    /// <summary>Takes the settings of another core and keeps the state (a knob turned while the sound plays).</summary>
    /// <param name="fresh">A core made with the new settings.</param>
    internal void Retune(BassKitCore fresh)
    {
        bassGain = fresh.bassGain;
        headBumpFreq = fresh.headBumpFreq;
        iirAmount = fresh.iirAmount;
        bassOutGain = fresh.bassOutGain;
        subOutGain = fresh.subOutGain;
    }

    /// <summary>Starts again as a new core would (the settings are kept).</summary>
    internal void Reset()
    {
        Array.Clear(stage);
        Array.Clear(drive);
        Array.Clear(head);
        Array.Clear(sub);
        sampleW = sampleX = sampleY = sampleZ = 0.0;
        oscGate = 1.0;
        wasNegative = subOctave = false;
        bflip = 0;
        fpdL = SeedLeft;
        fpdR = SeedRight;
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

        double ataLowpass = (inputSampleL + inputSampleR) / 2.0;
        drive[0] = (drive[0] * (1.0 - headBumpFreq)) + (ataLowpass * headBumpFreq);
        ataLowpass = drive[0];
        drive[1] = (drive[1] * (1.0 - headBumpFreq)) + (ataLowpass * headBumpFreq);
        ataLowpass = drive[1];

        oscGate += Math.Abs(ataLowpass * 10.0);
        oscGate -= 0.001;
        if (oscGate > 1.0) oscGate = 1.0;
        if (oscGate < 0) oscGate = 0;
        double clamp = 1.0 - oscGate;
        clamp *= 0.00001;

        if (ataLowpass > 0)
        {
            if (wasNegative) subOctave = !subOctave;
            wasNegative = false;
        }
        else
        {
            wasNegative = true;
        }

        double randy = fpdL / (double)uint.MaxValue * Fuzz;
        double invrandy = 1.0 - randy;
        randy /= 2.0;

        for (int i = 0; i < 22; i++)
        {
            stage[i] = (stage[i] * (1.0 - iirAmount)) + (ataLowpass * iirAmount);
            ataLowpass -= stage[i];
        }

        double headBump = Rotate(head, ataLowpass * bassGain, headBumpFreq, invrandy, randy, clamp, 0.0);
        sampleW = (sampleW * (1.0 - iirAmount)) + (headBump * iirAmount);
        headBump -= sampleW;
        sampleX = (sampleX * (1.0 - iirAmount)) + (headBump * iirAmount);
        headBump -= sampleX;

        double subBump = headBump;
        sampleY = (sampleY * (1.0 - iirAmount)) + (subBump * iirAmount);
        subBump -= sampleY;

        drive[2] = (drive[2] * (1.0 - headBumpFreq)) + (subBump * headBumpFreq);
        subBump = drive[2];
        drive[3] = (drive[3] * (1.0 - headBumpFreq)) + (subBump * headBumpFreq);
        subBump = drive[3];

        subBump = Math.Abs(subBump);
        if (!subOctave) subBump = -subBump;

        subBump = Rotate(sub, subBump, headBumpFreq, invrandy, randy, clamp, subBump);

        sampleZ = (sampleZ * (1.0 - headBumpFreq)) + (subBump * headBumpFreq);
        subBump = sampleZ;
        drive[4] = (drive[4] * (1.0 - iirAmount)) + (subBump * iirAmount);
        subBump = drive[4];
        drive[5] = (drive[5] * (1.0 - iirAmount)) + (subBump * iirAmount);
        subBump = drive[5];

        inputSampleL += headBump * bassOutGain;
        inputSampleL += subBump * subOutGain;
        inputSampleR += headBump * bassOutGain;
        inputSampleR += subBump * subOutGain;

        bflip++;
        if (bflip < 1 || bflip > 3) bflip = 1;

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

    // the three-state integrator of the head bump and of the sub bump: the state of this step (bflip 1, 2 or 3) takes its input, cubes its own value away
    // (a soft saturation), mixes in a little of the other two (the noise) and is pulled to zero by the clamp. The plugin's very first frame has bflip 0, which
    // none of its cases handles: nothing changes and the value of before (for the head bump 0, for the sub bump its input) goes on.
    private double Rotate(double[] v, double input, double freq, double invrandy, double randy, double clamp, double idle)
    {
        int i = bflip - 1;
        if (i < 0 || i > 2) return idle;
        v[i] += input;
        v[i] -= v[i] * v[i] * v[i] * freq;
        v[i] = i switch
        {
            0 => (invrandy * v[0]) + (randy * v[1]) + (randy * v[2]),
            1 => (randy * v[0]) + (invrandy * v[1]) + (randy * v[2]),
            _ => (randy * v[0]) + (randy * v[1]) + (invrandy * v[2]),
        };
        if (v[i] > 0) v[i] -= clamp;
        if (v[i] < 0) v[i] += clamp;
        return v[i];
    }
}

/// <summary>The basskit block: a bass enhancer (Airwindows BassKit, MIT). Stereo in, stereo out; a mono source stays mono.</summary>
internal sealed class BassKitRenderer : ExtraEffect
{
    public override string BlockType => "basskit";

    public override string Version => "1";

    /// <summary>A percent parameter as the plugin's 0 to 1 value (the plugin's parameters are floats, so the value is rounded to one).</summary>
    internal static double Unit(Func<string, string> text, string name, double fallback) => (double)(float)(Math.Clamp(NumberOf(text(name), fallback), 0, 100) / 100);

    /// <summary>Makes the core of a block from the text of its options (the plugin's values 0 to 1).</summary>
    /// <param name="text">The text of an option by name.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The core.</returns>
    internal static BassKitCore CoreOf(Func<string, string> text, int rate) =>
        new(rate, Unit(text, "drive", 50), Unit(text, "voicing", 50), Signed(text, "bass", 50), Signed(text, "sub", 25));

    /// <summary>A -100 to 100 percent parameter as the plugin's 0 to 1 value (0 % is the plugin's 0.5).</summary>
    internal static double Signed(Func<string, string> text, string name, double fallback) => (double)(float)((Math.Clamp(NumberOf(text(name), fallback), -100, 100) / 200) + 0.5);

    /// <inheritdoc />
    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        // the core runs on 1.0 = full scale already: the float take goes in and out without the 16-bit grid and without the clip
        (float[] left, float[] right, int rate, bool stereo) = FloatInput(r);
        BassKitCore core = CoreOf(name => Text(r, name), rate);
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
        BassKitCore core = CoreOf(name => Text(r, name), rate);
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
