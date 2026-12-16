namespace Ample.Audio.Engine;

/// <summary>
/// Ring mod (plan note-tools NT8): the sound is multiplied by a tone (a sine or a square). The tone has a fixed frequency, follows a curve or a control, or follows
/// the pitch of the notes on the notes input (the last note held wins) times a ratio; it can wobble, and a preset (robot, bell, alien, radio) fills in what the
/// block does not write. The browser preview twin is <c>web/lib/clientside-ringmod.mjs</c> (the same rule, checked by the conformance vectors).
/// </summary>
internal sealed class RingmodRenderer : ExtraEffect
{
    public override string BlockType => "ringmod";

    // 2: the frequency is kept in the range of the template (0.01 to 5000 Hz); 3: a wobble, a curve or follow notes run on the song clock from bar 1
    public override string Version => "4";

    /// <summary>The lowest frequency (0 would multiply the sound by sin(0), silence).</summary>
    internal const double MinHz = 0.01;

    /// <summary>The highest frequency, as the template says.</summary>
    internal const double MaxHz = 5000;

    /// <summary>What each preset sets when the block does not write the parameter itself. One table: the JS twin has the same one (<c>RINGMOD_PRESETS</c>).</summary>
    internal static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Presets = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
    {
        ["robot"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["frequency"] = "30 Hz", ["shape"] = "sine", ["mix"] = "100 %" },
        ["bell"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["frequency"] = "620 Hz", ["ratio"] = "1.41", ["shape"] = "sine", ["mix"] = "80 %" },
        ["alien"] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["frequency"] = "180 Hz",
            ["shape"] = "sine",
            ["mix"] = "100 %",
            ["wobble_rate"] = "3 Hz",
            ["wobble_depth"] = "60 %",
        },
        ["radio"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["frequency"] = "1500 Hz", ["shape"] = "square", ["mix"] = "30 %" },
    };

    /// <summary>The text of a parameter: what the block writes, else what its preset sets, else the template's default.</summary>
    internal static string Setting(RenderRequest r, string name)
    {
        string? written = r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
        if (written is { Length: > 0 }) return written;
        string preset = Text(r, "preset");
        return Presets.TryGetValue(preset, out IReadOnlyDictionary<string, string>? values) && values.TryGetValue(name, out string? value) ? value : Text(r, name);
    }

    /// <summary>The frequency of a MIDI note in Hz (A4 = 440), with the engine's own exp so every machine gives the same value.</summary>
    internal static double NoteHz(int note) => 440 * EngineMath.Exp2((note - 69) / 12.0);

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        (double[] l, double[] rr) = Carrier(r, [.. left.Select(v => (double)v)], [.. right.Select(v => (double)v)], rate, stereo, cancellationToken);
        short[] whole = [.. l.Select(v => FixedAudio.Clip((long)Math.Round(v)))];
        short[] wholeRight = [.. rr.Select(v => FixedAudio.Clip((long)Math.Round(v)))];
        return Out(Encode(whole, wholeRight, rate, stereo));
    }

    /// <inheritdoc/>
    protected override bool HasFloatPath => true;

    /// <summary>The float path (ample 3): the same carrier and gains in double at the 16-bit scale (x * 32768), no rounding and no clip.</summary>
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (float[] fl, float[] fr, int rate, bool stereo) = FloatInput(r);
        (double[] l, double[] rr) = Carrier(r, [.. fl.Select(v => v * 32768.0)], [.. fr.Select(v => v * 32768.0)], rate, stereo, cancellationToken);
        return Out(EncodeFloat([.. l.Select(v => (float)(v / 32768.0))], [.. rr.Select(v => (float)(v / 32768.0))], rate, stereo));
    }

    /// <summary>The ring mod on doubles at the 16-bit scale: the carrier, its wobble and the gain of each sample; the caller rounds (16 bit) or divides (float).</summary>
    private static (double[] Left, double[] Right) Carrier(RenderRequest r, double[] left, double[] right, int rate, bool stereo, CancellationToken cancellationToken)
    {
        int n = left.Length;
        string frequencyText = Setting(r, "frequency");
        IReadOnlyList<(long Sample, int Value)>? curvePoints = Automation.Is(frequencyText) ? Automation.ParseSamples(frequencyText, r.SamplesPerBar, rate, 100) : null;
        double fixedHz = Math.Clamp(NumberOf(frequencyText, 440), MinHz, MaxHz);
        bool follow = Setting(r, "follow") == "notes";
        double ratio = Math.Clamp(NumberOf(Setting(r, "ratio"), 1), 0.125, 8);
        // a ratio curve is read per sample on the song clock from bar 1, as the wobble curves
        double[]? ratioCurve = CurveReader.PerSample(Setting(r, "ratio"), r.SamplesPerBar, rate, 1, checked((int)((long)(r.FirstBar - 1) * r.SamplesPerBar + n)), 0.125, 8);
        bool square = Setting(r, "shape") == "square";
        double mix = Math.Clamp(NumberOf(Setting(r, "mix"), 100), 0, 100) / 100;
        double wobbleHz = Math.Clamp(NumberOf(Setting(r, "wobble_rate"), 0), 0, 20);
        double wobbleDepth = Math.Clamp(NumberOf(Setting(r, "wobble_depth"), 0), 0, 100) / 100;
        // curves on mix (percent, per sample of the block), wobble_rate (Hz, the wobble phase adds up the rate from the start of the song) and wobble_depth (percent)
        long originSamples = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        double[]? mixCurve = CurveReader.PerSample(Setting(r, "mix"), r.SamplesPerBar, rate, r.FirstBar, n, 0, 100);
        double[]? wobbleRateCurve = CurveReader.PerSample(Setting(r, "wobble_rate"), r.SamplesPerBar, rate, 1, checked((int)(originSamples + n)), 0, 20);
        double[]? wobbleDepthCurve = CurveReader.PerSample(Setting(r, "wobble_depth"), r.SamplesPerBar, rate, 1, checked((int)(originSamples + n)), 0, 100);
        double wobbleAcc = 0;
        bool wobbling = (wobbleHz > 0 && wobbleDepth > 0) || wobbleRateCurve is not null || wobbleDepthCurve is not null;

        // The carrier runs on the song clock from bar 1, so a range build (a preview of bars 5 to 8) continues the tone of the whole song exactly (review of
        // NT8): a steady tone has its phase in closed form; a tone that follows notes, a curve or a wobble is run without output over the frames before the block.
        long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        RenderRequest song = r with { FirstBar = 1, BarCount = r.FirstBar - 1 + r.BarCount };
        List<(int At, bool On, int Note, int Velocity)> events = follow ? NoteEvents.Of(song, (int)Math.Min(int.MaxValue, origin + n)) : [];
        List<int> down = [];
        int next = 0, chunkBar = -1;
        int[] chunk = [];
        double HzAt(long frame)
        {
            double hz = fixedHz;
            if (follow)
            {
                while (next < events.Count && events[next].At <= frame)
                {
                    if (events[next].On) down.Add(events[next].Note);
                    else down.Remove(events[next].Note);
                    next++;
                }
            }

            if (follow && down.Count > 0) hz = NoteHz(down[^1]) * (ratioCurve is null ? ratio : ratioCurve[frame]);
            else if (curvePoints is not null)
            {
                int bar = (int)(frame / r.SamplesPerBar) + 1;
                if (bar != chunkBar)
                {
                    chunk = Automation.CurveAt(curvePoints, bar, r.SamplesPerBar, r.SamplesPerBar, v => Math.Clamp(v, (int)(MinHz * 100), (int)(MaxHz * 100)));
                    chunkBar = bar;
                }

                hz = chunk[(int)(frame - ((long)(bar - 1) * r.SamplesPerBar))] / 100.0;
            }

            if (wobbling)
            {
                double depthNow = wobbleDepthCurve is null ? wobbleDepth : wobbleDepthCurve[frame] / 100;
                double w = wobbleRateCurve is null ? frame * wobbleHz / rate : wobbleAcc;
                if (wobbleRateCurve is not null)
                {
                    wobbleAcc += wobbleRateCurve[frame] / rate;
                }

                hz *= 1 + (depthNow * EngineMath.Sin(2 * Math.PI * (w - Math.Floor(w))));
            }

            return hz;
        }

        double phase = 0;
        bool steady = !follow && curvePoints is null && !wobbling;
        if (steady)
        {
            double start = origin * fixedHz / rate;
            phase = start - Math.Floor(start);
        }
        else
        {
            for (long f = 0; f < origin; f++)
            {
                if ((f & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
                phase += Math.Max(0, HzAt(f)) / rate;
                phase -= Math.Floor(phase);
            }
        }

        double[] l = new double[n];
        double[] rr = new double[n];
        for (int i = 0; i < n; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double hz = HzAt(origin + i);
            double tone = square ? (phase < 0.5 ? 1 : -1) : EngineMath.Sin(2 * Math.PI * phase);
            double gain = Voice.RingMod.Gain(tone, mixCurve is null ? mix : mixCurve[i] / 100);   // the one ring mod rule, shared with the oscillators of the voice engine
            l[i] = left[i] * gain;
            rr[i] = right[i] * gain;
            phase += Math.Max(0, hz) / rate;
            phase -= Math.Floor(phase);
        }

        return (l, rr);
    }
}
