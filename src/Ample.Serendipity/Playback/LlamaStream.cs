using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>The settings of the live Delay Llama voice, in the units of web/lib/clientside-delay-llama.mjs (DEFAULTS): places 0..1, times in ms, gain in dB.</summary>
public sealed record LlamaSettings
{
    /// <summary>Gets the vowel (0 a .. 1 u).</summary>
    public double Vowel { get; init; } = 0.5;

    /// <summary>Gets the size of the singer (0..1).</summary>
    public double Voice { get; init; } = 0.5;

    /// <summary>Gets how open the mouth is (0..1).</summary>
    public double Mouth { get; init; } = 0.6;

    /// <summary>Gets the glide between touching notes (ms).</summary>
    public double GlideMs { get; init; } = 60;

    /// <summary>Gets the depth of the vibrato (0..1).</summary>
    public double Vibrato { get; init; } = 0.3;

    /// <summary>Gets the rate of the vibrato (Hz).</summary>
    public double VibratoHz { get; init; } = 5.5;

    /// <summary>Gets the breath (0..1).</summary>
    public double Breath { get; init; } = 0.5;

    /// <summary>Gets the number of unison voices (1..7).</summary>
    public int Unison { get; init; } = 1;

    /// <summary>Gets how far the unison voices are apart (cents).</summary>
    public double DetuneCents { get; init; } = 12;

    /// <summary>Gets the stereo spread of the unison voices (0..1).</summary>
    public double Spread { get; init; } = 0.6;

    /// <summary>Gets the attack (ms).</summary>
    public double AttackMs { get; init; } = 20;

    /// <summary>Gets the decay (ms).</summary>
    public double DecayMs { get; init; } = 200;

    /// <summary>Gets the sustain level (0..1).</summary>
    public double Sustain { get; init; } = 0.85;

    /// <summary>Gets the release (ms).</summary>
    public double ReleaseMs { get; init; } = 180;

    /// <summary>Gets the level (dB).</summary>
    public double GainDb { get; init; } = -6;

    /// <summary>Gets the echo (0..1).</summary>
    public double Echo { get; init; }

    /// <summary>Gets the leveler (0..1).</summary>
    public double Leveler { get; init; } = 0.5;

    /// <summary>Gets a value indicating whether the output passes the soft knee of ample 1 and 2 instead of the clean limit (LlamaLimit).</summary>
    public bool Knee { get; init; }

    /// <summary>The settings of a block from its parameters as written in the song (the twin of <c>llamaSettings</c>); a curve gives the default.</summary>
    /// <param name="value">Gives the value of a parameter, or null.</param>
    /// <param name="blockVersion">The version the block is read as (AmpleVersions.OfBlock): the limit of a block without a limit line follows it.</param>
    /// <returns>The settings.</returns>
    public static LlamaSettings From(Func<string, string?> value, int blockVersion)
    {
        ArgumentNullException.ThrowIfNull(value);
        LlamaSettings d = new();
        double Num(string name, double fallback, double min, double max)
        {
            string? unit = name is "glide" or "attack" or "decay" or "release" ? "ms" : name == "vibrato_rate" ? "Hz" : null;
            double v = LlamaPad.KnobValue(Ample.Language.UnitValues.Normalize(value(name) ?? string.Empty, unit), double.NaN);   // 0.1 s is 100 ms
            return double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        }

        double Place(string name, double fallback, bool vowel) => LlamaPad.IsCurve(value(name)) || string.IsNullOrWhiteSpace(value(name))
            ? fallback : vowel ? LlamaPad.VowelOf(value(name)) : Math.Clamp(LlamaPad.KnobValue(value(name), fallback * 100) / 100, 0, 1);
        return new LlamaSettings
        {
            Vowel = Place("vowel", d.Vowel, true),
            Voice = Place("voice", d.Voice, false),
            Mouth = Place("mouth", d.Mouth, false),
            GlideMs = Num("glide", d.GlideMs, 0, 2000),
            Vibrato = Num("vibrato", 30, 0, 100) / 100,
            VibratoHz = Num("vibrato_rate", d.VibratoHz, 0.5, 12),
            Breath = Num("breath", 50, 0, 100) / 100,
            Unison = (int)WebRounding.HalfUp(Num("unison", 1, 1, 7)),
            DetuneCents = Num("detune", d.DetuneCents, 0, 100),
            Spread = Num("spread", 60, 0, 100) / 100,
            AttackMs = Num("attack", d.AttackMs, 0, 5000),
            DecayMs = Num("decay", d.DecayMs, 0, 5000),
            Sustain = Num("sustain", 85, 0, 100) / 100,
            ReleaseMs = Num("release", d.ReleaseMs, 0, 8000),
            GainDb = Num("gain", d.GainDb, -48, 12),
            Echo = Num("echo", 0, 0, 100) / 100,
            Leveler = Num("leveler", 50, 0, 100) / 100,
            Knee = Ample.Language.LlamaLimit.IsLegacy(value("limit"), blockVersion),
        };
    }
}

/// <summary>
/// The Delay Llama as a live voice (plan/native-studio-gaps.md S3): the twin of web/lib/llama-stream.mjs, the same FOF voice as the engine (DelayLlama.cs) but
/// streaming, so notes start and stop at any moment without a build. It keeps its state between blocks (phases, envelope, the grains that still ring) and does not
/// allocate while it renders: all seven unison voices are made up front. A preview: its bytes need not match the engine (it uses Math.Sin and Math.Exp).
/// </summary>
public sealed class LlamaStream
{
    private const int Ring = 8192;
    private static readonly double[] Bandwidths = [32.5, 47.5, 62.5];
    private static readonly double[,] Formants = { { 800, 350, 270, 450, 280 }, { 1150, 2000, 2140, 800, 600 }, { 2900, 2800, 2950, 2830, 2240 } };
    private readonly int rate;
    private readonly Tables tables;
    private readonly Voice[] voices = new Voice[7];
    private readonly (int Pitch, int Velocity)[] held = new (int, int)[32];
    private readonly double[] echoLeft, echoRight;
    private readonly int tapLeft, tapRight;
    private readonly double attack, release, smooth;
    private int heldCount, active = 1, echoPos;
    private long sample;
    private double leveler, vowel, voice, mouth, bend, bendTarget;
    private DelayLlama.OutputStage stage;   // the build's knee or clean limit (one rule): made again when the knee changes
    private LlamaSettings s = new();

    /// <summary>Initializes a new instance of the <see cref="LlamaStream"/> class.</summary>
    /// <param name="rate">The sample rate.</param>
    /// <param name="seed">The seed of the jitter.</param>
    public LlamaStream(int rate, int seed = 1)
    {
        this.rate = Math.Max(8000, rate);
        tables = new Tables(this.rate);
        for (int v = 0; v < voices.Length; v++) voices[v] = new Voice(this.rate, (uint)(seed + (v * 7919)), tables);
        tapLeft = (int)Math.Floor(this.rate * 0.3096);
        tapRight = (int)Math.Floor(this.rate * 0.3984);
        echoLeft = new double[tapLeft];
        echoRight = new double[tapRight];
        attack = 1 - Math.Exp(-1 / (this.rate * 0.01));
        release = 1 - Math.Exp(-1 / (this.rate * 0.25));
        smooth = 1 - Math.Exp(-1 / (this.rate * 0.012));
        stage = new DelayLlama.OutputStage(s.Knee, this.rate);
        Apply(new LlamaSettings());
        (vowel, voice, mouth) = (s.Vowel, s.Voice, s.Mouth);
    }

    /// <summary>Gets the settings that sound now.</summary>
    public LlamaSettings Settings => s;

    /// <summary>Gets how many notes are held.</summary>
    public int Held => heldCount;

    /// <summary>The frequency of a formant (0..2) at a vowel (0 a .. 1 u): a Catmull-Rom spline through the five vowel points (as the engine).</summary>
    /// <param name="index">The formant.</param>
    /// <param name="vowelPlace">The vowel.</param>
    /// <returns>The frequency in Hz.</returns>
    public static double Formant(int index, double vowelPlace)
    {
        double P(int i) => Formants[index, Math.Clamp(i - 1, 0, 4)];
        double position = Math.Clamp(vowelPlace, 0, 1) * 4;
        int segment = Math.Min(3, (int)Math.Floor(position));
        double t = position - segment, t2 = t * t, t3 = t2 * t;
        double p0 = P(segment), p1 = P(segment + 1), p2 = P(segment + 2), p3 = P(segment + 3);
        return 0.5 * ((2 * p1) + ((-p0 + p2) * t) + (((2 * p0) - (5 * p1) + (4 * p2) - p3) * t2) + ((-p0 + (3 * p1) - (3 * p2) + p3) * t3));
    }

    /// <summary>New settings: vowel, voice and mouth glide to the new values; the unison and its detune and spread change at once (the held note keeps sounding).</summary>
    /// <param name="next">The settings.</param>
    public void Apply(LlamaSettings next)
    {
        ArgumentNullException.ThrowIfNull(next);
        bool spread = Math.Clamp(next.Unison, 1, 7) != active || next.DetuneCents != s.DetuneCents || next.Spread != s.Spread;
        if (next.Knee != s.Knee) stage = new DelayLlama.OutputStage(next.Knee, rate);
        s = next;
        if (!spread) return;
        active = Math.Clamp(next.Unison, 1, 7);
        for (int v = 0; v < voices.Length; v++)
        {
            double place = active == 1 ? 0 : ((double)v / (active - 1) * 2) - 1;
            voices[v].Cents = place * s.DetuneCents;
            voices[v].Pan = place * Math.Clamp(s.Spread, 0, 1);
            if (v >= active) voices[v].Off();
            else if (heldCount > 0 && voices[v].Stage == 0) voices[v].On(held[heldCount - 1].Pitch, held[heldCount - 1].Velocity, false, s, sample);
        }
    }

    /// <summary>Starts a note at once (with a held note it glides to it, legato).</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    public void NoteOn(int pitch, int velocity)
    {
        bool legato = heldCount > 0;
        if (heldCount == held.Length) RemoveHeld(0);
        held[heldCount++] = (Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127));
        for (int v = 0; v < active; v++) voices[v].On(pitch, velocity, legato, s, sample);
    }

    /// <summary>Ends a note: the voice glides back to the note held before it, or releases.</summary>
    /// <param name="pitch">The pitch.</param>
    public void NoteOff(int pitch)
    {
        int at = -1;
        for (int i = heldCount - 1; i >= 0; i--)
        {
            if (held[i].Pitch == pitch) { at = i; break; }
        }

        if (at < 0) return;
        RemoveHeld(at);
        for (int v = 0; v < active; v++)
        {
            if (heldCount > 0) voices[v].On(held[heldCount - 1].Pitch, held[heldCount - 1].Velocity, true, s, sample);
            else voices[v].Off();
        }
    }

    /// <summary>Bends the voice (the pitch wheel), smoothed as the vowel and the voice are.</summary>
    /// <param name="semitones">Semitones, 0 for the middle.</param>
    public void Bend(double semitones) => bendTarget = double.IsFinite(semitones) ? Math.Clamp(semitones, -24, 24) : 0;

    /// <summary>Ends every note.</summary>
    public void AllOff()
    {
        heldCount = 0;
        foreach (Voice v in voices) v.Off();
    }

    /// <summary>Whether anything still sounds (a note, the release, the ringing grains or the echo).</summary>
    public bool Sounding
    {
        get
        {
            if (heldCount > 0 || leveler > 1e-5) return true;
            foreach (Voice v in voices)
            {
                if (v.Stage != 0 || v.Ringing) return true;
            }

            return false;
        }
    }

    /// <summary>Renders frames of left and right.</summary>
    /// <param name="left">Left.</param>
    /// <param name="right">Right.</param>
    public void Render(Span<float> left, Span<float> right)
    {
        int count = Math.Min(left.Length, right.Length);
        double gain = Math.Pow(10, Math.Clamp(s.GainDb, -48, 12) / 20), level = Math.Clamp(s.Leveler, 0, 1), echo = Math.Clamp(s.Echo, 0, 1);
        double share = Math.Sqrt(2) / Math.Sqrt(active);
        for (int i = 0; i < count; i++)
        {
            vowel += (s.Vowel - vowel) * smooth;
            voice += (s.Voice - voice) * smooth;
            mouth += (s.Mouth - mouth) * smooth;
            bend += (bendTarget - bend) * smooth;
            double l = 0, r = 0;
            for (int v = 0; v < voices.Length; v++)
            {
                if (v >= active && voices[v].Stage == 0 && !voices[v].Ringing) continue;
                voices[v].Bend = bend;
                double o = voices[v].Step(sample, s, vowel, voice, mouth) * share;
                l += o * Math.Cos((voices[v].Pan + 1) * Math.PI / 4);
                r += o * Math.Sin((voices[v].Pan + 1) * Math.PI / 4);
            }

            if (echo > 0)
            {
                double dl = echoLeft[echoPos % tapLeft], dr = echoRight[echoPos % tapRight];
                echoLeft[echoPos % tapLeft] = (l * echo) + (dl * 0.45);
                echoRight[echoPos % tapRight] = (r * echo) + (dr * 0.45);
                l += dl;
                r += dr;
                echoPos = (echoPos + 1) % (tapLeft * tapRight);
            }

            l *= gain;
            r *= gain;
            double peak = Math.Max(Math.Abs(l), Math.Abs(r));
            leveler += (peak > leveler ? attack : release) * (peak - leveler);
            double g = 1 - (level * (1 - (leveler > 0.3 ? 0.3 / leveler : 1)));
            (double outLeft, double outRight) = stage.Next(l * g, r * g);
            left[i] = (float)outLeft;
            right[i] = (float)outRight;
            sample++;
        }
    }

    private void RemoveHeld(int at)
    {
        for (int i = at; i < heldCount - 1; i++) held[i] = held[i + 1];
        heldCount--;
    }

    private sealed class Tables
    {
        public Tables(int rate)
        {
            Grain = Math.Max(16, (int)Math.Floor(rate * 0.02));
            Window = new double[Grain];
            Breath = new double[Grain];
            int attackLength = Math.Max(1, (int)Math.Floor(rate * 0.0018)), releaseStart = (int)Math.Floor(rate * 0.013), releaseLength = Math.Max(1, (int)Math.Floor(rate * 0.007));
            double p1 = rate * 0.000202, p2 = rate * 0.000263;
            for (int i = 0; i < Grain; i++)
            {
                Window[i] = i < attackLength ? 0.5 * (1 - Math.Cos(Math.PI * i / attackLength))
                    : i >= releaseStart ? 0.5 * (1 - Math.Cos(Math.PI * (releaseLength + i - releaseStart) / releaseLength)) : 1;
                Breath[i] = (Math.Sin(2 * Math.PI * i / p1) * Math.Exp(-50 * Math.PI * 3 * i / rate)) + (Math.Sin(2 * Math.PI * i / p2) * Math.Exp(-50 * Math.PI * 3.5 * i / rate));
            }

            JitterPeriod = Math.Max(1, (int)Math.Floor(rate * 0.104));
        }

        public int Grain { get; }

        public double[] Window { get; }

        public double[] Breath { get; }

        public int JitterPeriod { get; }
    }

    private sealed class Voice(int rate, uint seed, Tables t)
    {
        private readonly double[] ring = new double[Ring];
        private uint rng = Next(seed | 1);   // the first number is the place of the vibrato, so the voices of a unison never swing together
        private int pos, jitterCounter, ringing;
        private double envelope, level, pitch = 60, glideFrom = double.NaN, glideTo = double.NaN, sinceGrain = double.MaxValue, jitter = 1, vibratoPhase = Share(Next(seed | 1)) * 2 * Math.PI;
        private long glideStart, noteSince;

        public int Stage { get; private set; }

        public double Cents { get; set; }

        public double Bend { get; set; }

        public double Pan { get; set; }

        public bool Ringing => ringing > 0;

        public void On(double target, int velocity, bool legato, LlamaSettings s, long now)
        {
            if (legato && s.GlideMs > 0 && Stage is >= 1 and <= 3) { glideFrom = pitch; glideTo = target; glideStart = now; }
            else { pitch = target; glideFrom = glideTo = double.NaN; Stage = 1; noteSince = now; }
            level = 0.35 + (0.65 * velocity / 127.0);
        }

        public void Off()
        {
            if (Stage != 0) Stage = 4;
        }

        public double Step(long now, LlamaSettings s, double vowel, double voice, double mouth)
        {
            if (!double.IsNaN(glideTo))
            {
                double u = Math.Min(1, (now - glideStart) / Math.Max(1, s.GlideMs * rate / 1000));
                pitch = glideFrom + ((glideTo - glideFrom) * (u * u * (3 - (2 * u))));
                if (u >= 1) glideFrom = glideTo = double.NaN;
            }

            if (Stage == 1) { envelope += 1 / Math.Max(1, s.AttackMs * rate / 1000); if (envelope >= 1) { envelope = 1; Stage = 2; } }
            else if (Stage == 2) { envelope -= 1 / Math.Max(1, s.DecayMs * rate / 1000) * (1 - s.Sustain); if (envelope <= s.Sustain) { envelope = s.Sustain; Stage = 3; } }
            else if (Stage == 4) { envelope -= 1 / Math.Max(1, s.ReleaseMs * rate / 1000); if (envelope <= 0) { envelope = 0; Stage = 0; } }
            if (++jitterCounter >= t.JitterPeriod) { jitterCounter = 0; jitter = 0.9 + (Random() * 0.2); }
            vibratoPhase += 2 * Math.PI * s.VibratoHz * jitter / rate;
            if (Stage != 0)
            {
                double onset = Math.Min(1, (now - noteSince) / (rate * 0.3));
                double vibrato = (0.04 + (s.Vibrato * 0.6)) * onset * Math.Sin(vibratoPhase);
                double sung = pitch + (Cents / 100) + vibrato + Bend;
                double quantised = (Math.Floor((sung - 12) * 32) / 32) + 12;
                double period = Math.Max(1, rate / (440 * Math.Pow(2, (quantised - 69) / 12)));
                sinceGrain++;
                if (sinceGrain >= period)
                {
                    double overshoot = Math.Min(1, sinceGrain - period);
                    sinceGrain = overshoot;
                    double open = Math.Clamp(mouth, 0, 1), scale = (voice * 0.5) + 0.75;
                    double f1 = Formant(0, vowel) * scale * (0.75 + (0.45 * open)), f2 = Formant(1, vowel) * scale, f3 = Formant(2, vowel) * scale;
                    double breathAmount = s.Breath * (1.2 - (0.7 * open)), compensate = Math.Clamp(((sung - 12) * (-1 / 72.0)) + 2, 0.1, 3);
                    double amplitude = 0.5 * compensate * envelope * level * (0.45 + (0.55 * open));
                    for (int k = 0; k < t.Grain; k++)
                    {
                        double u = (k + overshoot) / rate;
                        double one = (Math.Sin(2 * Math.PI * f1 * u) * Math.Exp(-Math.PI * Bandwidths[0] * u))
                            + (Math.Sin(2 * Math.PI * f2 * u) * Math.Exp(-Math.PI * Bandwidths[1] * u) * (0.6 + (0.4 * open)))
                            + (Math.Sin(2 * Math.PI * f3 * u) * Math.Exp(-Math.PI * Bandwidths[2] * u) * 0.8) + (t.Breath[k] * breathAmount);
                        ring[(pos + k) % Ring] += one * t.Window[k] * amplitude;
                    }

                    ringing = t.Grain;
                }
            }
            else
            {
                sinceGrain = double.MaxValue;
            }

            double output = ring[pos];
            ring[pos] = 0;
            pos = (pos + 1) % Ring;
            if (ringing > 0) ringing--;
            return output;
        }

        private double Random()
        {
            rng = Next(rng);
            return Share(rng);
        }

        private static uint Next(uint state) => unchecked((state * 1103515245) + 12345);

        private static double Share(uint state) => ((state >> 16) & 0x7fff) / 32768.0;
    }
}
