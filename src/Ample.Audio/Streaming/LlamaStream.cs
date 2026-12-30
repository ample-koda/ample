using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Streaming;

/// <summary>An instrument that tells the planner what its sound in a stretch of the take is made from (the notes window of a segment key).</summary>
internal interface IWindowedInstrument
{
    /// <summary>Gets the text that says everything bar <paramref name="bar"/> reads besides the state it starts from and the block's own values.</summary>
    /// <param name="from">The first frame of the bar.</param>
    /// <param name="to">The frame after the bar.</param>
    /// <param name="bar">The bar (0-based).</param>
    /// <returns>The text.</returns>
    string Window(long from, long to, int bar);
}

/// <summary>
/// One parameter curve of the Delay Llama, asked one sample at a time: the very points and the very integer arithmetic of <see cref="Automation.CurveAt"/>,
/// then the same division and scale as <see cref="DelayLlama.Shape"/> and <see cref="CurveReader.PerSample"/> make the array with (the arrays are not made:
/// a take of 90 bars would hold tens of megabytes per curve).
/// </summary>
internal sealed class LlamaCurve
{
    private readonly long[] samples;
    private readonly int[] gains;
    private readonly long origin;
    private readonly double divisor;
    private readonly double scale;
    private int segment;

    private LlamaCurve(IReadOnlyList<(long Sample, int Value)> points, Func<int, int> gainOf, long origin, double divisor, double scale)
    {
        samples = [.. points.Select(p => p.Sample)];
        gains = [.. points.Select(p => gainOf(p.Value))];
        this.origin = origin;
        this.divisor = divisor;
        this.scale = scale;
    }

    /// <summary>The curve a percent setting makes (vowel, voice, mouth: <see cref="DelayLlama.Shape"/>), or null when the text is no curve.</summary>
    public static LlamaCurve? Shape(string text, RenderRequest r)
    {
        string t = text.Trim().Trim('"');
        if (t.Length == 0 || !Automation.Is(t)) return null;
        // length 0: Build's own parse and its refusals, without the array
        (_, double[]? probe) = DelayLlama.Shape(text, 0, r, 0);
        if (probe is null) return null;
        return new LlamaCurve(Automation.ParseSamples(t, r.SamplesPerBar, r.SampleRate), v => Math.Clamp(v, 0, 100) * 100, ((long)(r.FirstBar - 1)) * r.SamplesPerBar, 10000.0, 1);
    }

    /// <summary>The curve of a number parameter (<see cref="CurveReader.PerSample"/>, times <paramref name="scale"/>), or null when the text is no curve.</summary>
    public static LlamaCurve? Follow(string text, RenderRequest r, double min, double max, double scale = 1) =>
        Follow(text, r.SamplesPerBar, r.SampleRate, r.FirstBar, min, max, scale);

    /// <summary>The curve of a number parameter for a take that starts at <paramref name="firstBar"/> (a live twin knows the take, not the request).</summary>
    public static LlamaCurve? Follow(string text, int samplesPerBar, int sampleRate, int firstBar, double min, double max, double scale = 1)
    {
        if (CurveReader.PerSample(text, samplesPerBar, sampleRate, firstBar, 0, min, max) is null) return null;
        string t = text.Trim().Trim('"').Trim();
        return new LlamaCurve(Automation.ParseSamples(t, samplesPerBar, sampleRate, 100), v => (int)Math.Round(Math.Clamp(v, min * 100, max * 100)),
            ((long)(firstBar - 1)) * samplesPerBar, 100.0, scale);
    }

    /// <summary>The value at a sample of the take, or <paramref name="fixedValue"/> when there is no curve.</summary>
    public static double At(LlamaCurve? curve, long sample, double fixedValue) => curve is null ? fixedValue : curve.At(sample);

    /// <summary>The value at a sample of the take.</summary>
    public double At(long sample)
    {
        long absolute = origin + sample;
        if (absolute < samples[segment]) segment = 0;
        while (segment + 1 < samples.Length && absolute >= samples[segment + 1]) segment++;
        int value;
        if (absolute < samples[0] || segment + 1 >= samples.Length)
        {
            value = absolute < samples[0] ? gains[0] : gains[^1];
        }
        else
        {
            long from = samples[segment], to = samples[segment + 1];
            value = (int)(gains[segment] + ((gains[segment + 1] - (long)gains[segment]) * (absolute - from) / Math.Max(1, to - from)));
        }

        double v = value / divisor;
        return scale == 1 ? v : v * scale;
    }
}

/// <summary>
/// The Delay Llama as a stream (Pulse, plan/pulse/segments-on-demand.md T6): the very arithmetic of <see cref="DelayLlama.Render"/> and
/// <see cref="DelayLlamaRenderer"/> one sample at a time, in the same order of every addition, so the samples are the take's bit for bit.
/// The grains of a voice that are still ringing, the voice's envelope, glide, vibrato and random stream, the echo lines and the leveler are the state
/// (<see cref="SaveState"/>); a start inside the take needs it, so <see cref="SkipTo"/> says false except at the first frame.
/// </summary>
internal sealed class LlamaStream : ISeekableInstrument, IWindowedInstrument, IFloatInstrument
{
    private const int Chunk = 512;
    private const double Feedback = 0.45;

    private readonly RenderRequest request;
    private readonly byte[]? notesBytes;
    private readonly DelayLlama.Settings settings;
    private readonly int rate;
    private readonly int length;
    private readonly bool silent;
    private readonly bool stereo;
    private readonly DelayLlama.Note[] notes;
    private readonly int[] canon;
    private readonly LlamaCurve? vowelCurve, voiceCurve, mouthCurve;
    private readonly Curves curves;
    private readonly double[]? bend;
    private readonly double[] window, breath;
    private readonly int grainLength;
    private readonly LlamaVoice[] voices;
    private readonly double[] panLeft, panRight, spreadAt;
    private readonly double share;
    private readonly bool echoOn;
    private readonly int tapLeft, tapRight;
    private readonly double[] lineLeft, lineRight;
    private readonly int[] owners = new int[Chunk];
    private long ownersFrom = -Chunk;
    private readonly double attackCoefficient, releaseCoefficient;
    private double gain, level, envelope;
    private DelayLlama.OutputStage stage;

    private LlamaStream(RenderRequest request, byte[]? notesBytes, DelayLlama.Settings settings, Curves curves, LlamaCurve? vowelCurve, LlamaCurve? voiceCurve,
        LlamaCurve? mouthCurve, int length, bool silent, DelayLlama.Note[]? given = null, double[]? givenBend = null)
    {
        this.request = request;
        this.notesBytes = notesBytes;
        this.settings = settings;
        this.curves = curves;
        this.vowelCurve = vowelCurve;
        this.voiceCurve = voiceCurve;
        this.mouthCurve = mouthCurve;
        this.length = length;
        this.silent = silent;
        rate = request.SampleRate;
        stereo = settings.Unison > 1 || settings.Echo > 0 || curves.Echo is not null;
        notes = silent ? [] : [.. (given ?? [.. DelayLlama.NotesOf(notesBytes, request)]).Where(n => n.Length > 0).OrderBy(n => n.Start)];
        Dictionary<(long, long, int, int, int), int> first = [];
        canon = new int[notes.Length];
        for (int k = 0; k < notes.Length; k++)
        {
            DelayLlama.Note n = notes[k];
            canon[k] = first.TryAdd((n.Start, n.Length, n.Pitch, n.Velocity, n.Fine), k) ? k : first[(n.Start, n.Length, n.Pitch, n.Velocity, n.Fine)];
        }

        // the bend of the notes (the curve of the clip, the bend of a note): Build makes it over the whole take, so it is made once here, only when something bends
        bend = given is not null ? givenBend : notesBytes is not null && notesBytes.AsSpan().IndexOf("\"bend\""u8) >= 0
            ? PitchBend.Curve(notesBytes, request.FirstBar, request.SamplesPerBar, rate, length, request.BeatsPerBarDecimal)
            : null;
        grainLength = Math.Max(16, (int)(rate * 0.02));
        window = new double[grainLength];
        breath = new double[grainLength];
        int attack = Math.Max(1, (int)(rate * 0.0018)), releaseStart = (int)(rate * 0.013), releaseLength = Math.Max(1, (int)(rate * 0.007));
        double period1 = rate * 0.000202, period2 = rate * 0.000263;
        for (int i = 0; i < grainLength; i++)
        {
            window[i] = i < attack ? 0.5 * (1 - EngineMath.Cos(Math.PI * i / attack))
                : i >= releaseStart ? 0.5 * (1 - EngineMath.Cos(Math.PI * (releaseLength + i - releaseStart) / releaseLength))
                : 1;
            breath[i] = (EngineMath.Sin(2 * Math.PI * i / period1) * EngineMath.Exp(-50 * Math.PI * 3 * i / rate))
                + (EngineMath.Sin(2 * Math.PI * i / period2) * EngineMath.Exp(-50 * Math.PI * 3.5 * i / rate));
        }

        int count = Math.Clamp(settings.Unison, 1, 7);
        voices = new LlamaVoice[silent ? 0 : count];
        panLeft = new double[count];
        panRight = new double[count];
        spreadAt = new double[count];
        share = 1 / Math.Sqrt(count);
        for (int v = 0; v < voices.Length; v++)
        {
            double spread = count == 1 ? 0 : (v / (double)(count - 1) * 2) - 1;
            double pan = spread * Math.Clamp(settings.Spread, 0, 1);
            spreadAt[v] = spread;
            panLeft[v] = EngineMath.Cos((pan + 1) * Math.PI / 4);
            panRight[v] = EngineMath.Sin((pan + 1) * Math.PI / 4);
            voices[v] = new LlamaVoice(this, request.Seed + ((ulong)v * 7919), spread);
        }

        echoOn = settings.Echo > 0 || curves.Echo is not null;
        tapLeft = (int)(rate * 0.3096);
        tapRight = (int)(rate * 0.3984);
        lineLeft = echoOn ? new double[tapLeft] : [];
        lineRight = echoOn ? new double[tapRight] : [];
        attackCoefficient = 1 - EngineMath.Exp(-1 / (rate * 0.01));
        releaseCoefficient = 1 - EngineMath.Exp(-1 / (rate * 0.25));
        Reset();
    }

    /// <summary>The settings and curves a block reads, as <see cref="DelayLlamaRenderer"/> reads them; the curves of a point list keep their points only.</summary>
    internal sealed class Curves
    {
        public LlamaCurve? Vibrato { get; init; }

        public LlamaCurve? VibratoHz { get; init; }

        public LlamaCurve? Breath { get; init; }

        public LlamaCurve? DetuneCents { get; init; }

        public LlamaCurve? Spread { get; init; }

        public LlamaCurve? Echo { get; init; }

        public LlamaCurve? GainDb { get; init; }

        public LlamaCurve? Leveler { get; init; }

        public LlamaCurve? GlideMs { get; init; }

        public LlamaCurve? AttackMs { get; init; }

        public LlamaCurve? DecayMs { get; init; }

        public LlamaCurve? Sustain { get; init; }

        public LlamaCurve? ReleaseMs { get; init; }
    }

    /// <summary>Makes the twin of a delay-llama block, or null when Build refuses the block or reads something the twin cannot (a control, a second input).</summary>
    /// <param name="request">The block as the twin's device runs it.</param>
    /// <param name="notes">The notes of the block's input, or null.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The stream, or null.</returns>
    public static LlamaStream? Of(RenderRequest request, byte[]? notes, long length)
    {
        ArgumentNullException.ThrowIfNull(request);
        BlockNode block = request.Block;
        // a control is worked out before the twin is made (SteeredValues.Apply), as Build does before the block renders; what is still a control or a second input here plays the take
        if (block.ControlRefs.Count > 0 || block.Froms.Any(f => !f.Disabled && f.Input != "notes")) return null;
        string Text(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : request.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (ParameterNames.Any(n => ControlBinding.Is(Text(n)) && ControlBinding.Points(Text(n)).Count == 0)) return null;
        try
        {
            int total = checked((int)length);
            if (Text("enabled") == "off") return new LlamaStream(request, notes, new DelayLlama.Settings(), new Curves(), null, null, null, total, true);
            DelayLlama.Settings defaults = new();
            DelayLlama.Settings settings = DelayLlama.Read(Text);
            (double vowel, _) = DelayLlama.Shape(Text("vowel"), defaults.Vowel, request, 0, vowel: true);
            (double voice, _) = DelayLlama.Shape(Text("voice"), defaults.Voice, request, 0);
            (double mouth, _) = DelayLlama.Shape(Text("mouth"), defaults.Mouth, request, 0);
            // limit: the block's own line, else its version (LlamaLimit, as DelayLlamaRenderer)
            settings = settings with { Vowel = vowel, Voice = voice, Mouth = mouth, Knee = LlamaLimit.IsLegacy(block, request.AmpleVersion) };
            Curves curves = new()
            {
                Vibrato = LlamaCurve.Follow(Text("vibrato"), request, 0, 100, 0.01),
                VibratoHz = LlamaCurve.Follow(Text("vibrato_rate"), request, 0.5, 12),
                Breath = LlamaCurve.Follow(Text("breath"), request, 0, 100, 0.01),
                DetuneCents = LlamaCurve.Follow(Text("detune"), request, 0, 100),
                Spread = LlamaCurve.Follow(Text("spread"), request, 0, 100, 0.01),
                Echo = LlamaCurve.Follow(Text("echo"), request, 0, 100, 0.01),
                GainDb = LlamaCurve.Follow(Text("gain"), request, -48, 12),
                Leveler = LlamaCurve.Follow(Text("leveler"), request, 0, 100, 0.01),
                GlideMs = LlamaCurve.Follow(Text("glide"), request, 0, 2000),
                AttackMs = LlamaCurve.Follow(Text("attack"), request, 0, 5000),
                DecayMs = LlamaCurve.Follow(Text("decay"), request, 0, 5000),
                Sustain = LlamaCurve.Follow(Text("sustain"), request, 0, 100, 0.01),
                ReleaseMs = LlamaCurve.Follow(Text("release"), request, 0, 8000),
            };
            return new LlamaStream(request, notes, settings, curves, LlamaCurve.Shape(Text("vowel"), request), LlamaCurve.Shape(Text("voice"), request),
                LlamaCurve.Shape(Text("mouth"), request), total, false);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;   // Build refuses the block too (a malformed curve): its take says why
        }
    }

    /// <summary>
    /// The voice of a Delay Llama channel of a sequencer: its settings and notes are the channel's (no block text, no curves), its bend is the notes' bends in semitones at
    /// every sample. The seed is the request's (the sequencer gives the channel's own).
    /// </summary>
    /// <param name="request">The sequencer's request with the channel's seed.</param>
    /// <param name="settings">The channel's settings.</param>
    /// <param name="notes">The channel's notes.</param>
    /// <param name="bend">The bend at every sample, or null.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The stream.</returns>
    internal static LlamaStream OfChannel(RenderRequest request, DelayLlama.Settings settings, IReadOnlyList<DelayLlama.Note> notes, double[]? bend, int length) =>
        new(request, null, settings, new Curves(), null, null, null, length, false, [.. notes], bend);

    /// <summary>The next frame of the voice in doubles (left, right) before any rounding; zero past the end. The notes that own each frame are made a chunk at a time, no allocation.</summary>
    /// <returns>The frame.</returns>
    internal (double Left, double Right) StepNext()
    {
        if (silent || Position >= length)
        {
            Position++;
            return (0, 0);
        }

        if (Position < ownersFrom || Position >= ownersFrom + Chunk)
        {
            FillOwners(Position, Chunk);
            ownersFrom = Position;
        }

        (double left, double right) = Step(Position, owners[(int)(Position - ownersFrom)]);
        Position++;
        return (left, right);
    }

    /// <summary>The parameters whose text can be a curve or a control.</summary>
    public static IReadOnlyList<string> ParameterNames { get; } =
        ["vowel", "voice", "mouth", "glide", "vibrato", "vibrato_rate", "breath", "detune", "spread", "echo", "gain", "leveler", "attack", "decay", "sustain", "release"];

    /// <inheritdoc/>
    public string BlockType => "delay-llama";

    /// <inheritdoc/>
    public int Channels => stereo ? 2 : 1;

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position { get; private set; }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity) => false;

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
    }

    /// <inheritdoc/>
    public void Restart() => SkipTo(0);

    /// <inheritdoc/>
    public bool SkipTo(long frame)
    {
        Reset();
        Position = frame;
        return frame == 0;
    }

    private void Reset()
    {
        foreach (LlamaVoice v in voices) v.Reset();
        Array.Clear(lineLeft);
        Array.Clear(lineRight);
        envelope = 0;
        ownersFrom = -Chunk;
        stage = new DelayLlama.OutputStage(settings.Knee, rate);
        gain = EngineMath.Pow(10, Math.Clamp(settings.GainDb, -48, 12) / 20);
        level = Math.Clamp(settings.Leveler, 0, 1);
        Position = 0;
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            FillOwners(Position, n);
            for (int f = 0; f < n; f++, Position++)
            {
                int at = (done + f) * channels;
                if (silent || Position >= length)
                {
                    for (int c = 0; c < channels; c++) interleaved[at + c] = 0;
                    continue;
                }

                (double left, double right) = Step(Position, owners[f]);
                int l = Round(left), r = Round(right);
                interleaved[at] = l;
                for (int c = 1; c < channels; c++) interleaved[at + c] = stereo && c == 1 ? r : l;
            }

            done += n;
        }
    }

    /// <inheritdoc/>
    public bool GivesFloat => FloatTake.Makes("delay-llama", false, request.FloatMode);

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            FillOwners(Position, n);
            for (int f = 0; f < n; f++, Position++)
            {
                int at = (done + f) * channels;
                if (silent || Position >= length)
                {
                    for (int c = 0; c < channels; c++) interleaved[at + c] = 0;
                    continue;
                }

                // the build's float take: the same scale (1.0 is 32767 of 32768), nothing rounded
                (double left, double right) = Step(Position, owners[f]);
                float l = (float)(left * 32767.0 / 32768.0), r = (float)(right * 32767.0 / 32768.0);
                interleaved[at] = l;
                for (int c = 1; c < channels; c++) interleaved[at + c] = stereo && c == 1 ? r : l;
            }

            done += n;
        }
    }

    // the take's own conversion of a sample (DelayLlamaRenderer): rounded to even, clipped to 16 bits
    private static int Round(double v) => (short)Math.Clamp(Math.Round(v * 32767), short.MinValue, short.MaxValue);

    // the note that sounds at every frame of the chunk: the last one in the order of the start that has not ended, as Build's owner map is made
    private void FillOwners(long from, int n)
    {
        Array.Fill(owners, -1, 0, n);
        long end = from + n;
        for (int k = 0; k < notes.Length; k++)
        {
            DelayLlama.Note note = notes[k];
            if (Math.Max(0, note.Start) >= end) break;
            long lo = Math.Max(Math.Max(0, note.Start), from), hi = Math.Min(Math.Min(length, note.Start + note.Length), end);
            for (long i = lo; i < hi; i++) owners[i - from] = canon[k];
        }
    }

    // one frame: the voices summed in Build's order, the echo on the sum, then the gain, the leveler and the soft limit
    private (double Left, double Right) Step(long i, int now)
    {
        double left = 0, right = 0;
        for (int v = 0; v < voices.Length; v++)
        {
            double one = voices[v].Step(i, now);
            double gl = panLeft[v], gr = panRight[v];
            if (curves.Spread is { } spreadCurve)
            {
                double panNow = spreadAt[v] * Math.Clamp(spreadCurve.At(i), 0, 1);
                gl = EngineMath.Cos((panNow + 1) * Math.PI / 4);
                gr = EngineMath.Sin((panNow + 1) * Math.PI / 4);
            }

            left += one * gl * share * Math.Sqrt(2);
            right += one * gr * share * Math.Sqrt(2);
        }

        if (echoOn)
        {
            double amount = curves.Echo is { } echoCurve ? Math.Clamp(echoCurve.At(i), 0, 1) : Math.Clamp(settings.Echo, 0, 1);
            int slotLeft = (int)(i % tapLeft), slotRight = (int)(i % tapRight);
            double heardLeft = i >= tapLeft ? lineLeft[slotLeft] : 0, heardRight = i >= tapRight ? lineRight[slotRight] : 0;
            lineLeft[slotLeft] = (left * amount) + (i >= tapLeft ? heardLeft * Feedback : 0);
            lineRight[slotRight] = (right * amount) + (i >= tapRight ? heardRight * Feedback : 0);
            left += heardLeft;
            right += heardRight;
        }

        if (curves.GainDb is { } gainCurve) gain = EngineMath.Pow(10, Math.Clamp(gainCurve.At(i), -48, 12) / 20);
        if (curves.Leveler is { } levelerCurve) level = Math.Clamp(levelerCurve.At(i), 0, 1);
        double l = left * gain, r = right * gain, peak = Math.Max(Math.Abs(l), Math.Abs(r));
        envelope += (peak > envelope ? attackCoefficient : releaseCoefficient) * (peak - envelope);
        double turn = envelope > 0.3 ? 0.3 / envelope : 1;
        double g = 1 - (level * (1 - turn));
        return stage.Next(l * g, r * g);
    }

    /// <inheritdoc/>
    public long[] SaveState()
    {
        List<long> state = [voices.Length, grainLength, lineLeft.Length, lineRight.Length];
        foreach (LlamaVoice v in voices) v.Save(state);
        foreach (double d in lineLeft) state.Add(BitConverter.DoubleToInt64Bits(d));
        foreach (double d in lineRight) state.Add(BitConverter.DoubleToInt64Bits(d));
        state.Add(BitConverter.DoubleToInt64Bits(envelope));
        state.Add(BitConverter.DoubleToInt64Bits(gain));
        state.Add(BitConverter.DoubleToInt64Bits(level));
        (double stageEnvelope, int stageHolding, double kneePeak) = stage.State;
        state.Add(BitConverter.DoubleToInt64Bits(stageEnvelope));
        state.Add(stageHolding);
        state.Add(BitConverter.DoubleToInt64Bits(kneePeak));
        return [.. state];
    }

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length < 4 || values[0] != voices.Length || values[1] != grainLength || values[2] != lineLeft.Length || values[3] != lineRight.Length)
        {
            throw new ArgumentException("the state is not this voice's: its shape differs");
        }

        int at = 4;
        foreach (LlamaVoice v in voices) v.Load(values, ref at);
        for (int k = 0; k < lineLeft.Length; k++) lineLeft[k] = BitConverter.Int64BitsToDouble(values[at++]);
        for (int k = 0; k < lineRight.Length; k++) lineRight[k] = BitConverter.Int64BitsToDouble(values[at++]);
        envelope = BitConverter.Int64BitsToDouble(values[at++]);
        gain = BitConverter.Int64BitsToDouble(values[at++]);
        level = BitConverter.Int64BitsToDouble(values[at++]);
        double savedEnvelope = BitConverter.Int64BitsToDouble(values[at++]);
        int savedHolding = (int)values[at++];
        stage.Restore((savedEnvelope, savedHolding, BitConverter.Int64BitsToDouble(values[at++])));
    }

    /// <inheritdoc/>
    public string Window(long from, long to, int bar)
    {
        StringBuilder sb = new("llama|");
        // a curve is read at its place in the song, so the same notes at another bar are another sound
        Func<string, string> text = name => request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty;
        if (ParameterNames.Any(n => Automation.Is(text(n).Trim().Trim('"')))) sb.Append("bar=").Append(bar).Append(';');
        // the limit can follow the song's version and not a line of the block: a window made with the knee of ample 2 is not one of the clean limit
        if (!settings.Knee) sb.Append("clean;");
        foreach (DelayLlama.Note n in notes)
        {
            if (Math.Max(0, n.Start) >= to || n.Start + n.Length <= from) continue;
            sb.Append(n.Start).Append(',').Append(n.Length).Append(',').Append(n.Pitch).Append(',').Append(n.Velocity).Append(',').Append(n.Fine).Append(';');
        }

        // a bend is made over the whole take from the notes' own text: any change of the notes, and the bar, count (rare, so not narrowed)
        if (bend is not null && notesBytes is not null) sb.Append("bend=").Append(Convert.ToHexString(SHA256.HashData(notesBytes))).Append(';').Append(bar);
        return sb.ToString();
    }

    /// <summary>One unison voice of <see cref="DelayLlama"/>: the loop body of its Voice function, one sample at a time.</summary>
    private sealed class LlamaVoice(LlamaStream owner, ulong seed, double spreadPosition)
    {
        private const int None = -1;
        private const int Lost = -2;
        private readonly double[] grains = new double[owner.grainLength];
        private uint rng;
        private double vibratoPhase, jitter, glideFrom, glideTo, pitch, lastQuantised, lastFrequency, envelope, level, sinceGrain, attackStep, decayStep, releaseStep, sustainNow;
        private long glideStart, noteSince;
        private int glideLength, jitterCounter, stage, current;
        private readonly int jitterPeriod = Math.Max(1, (int)(owner.rate * 0.104));

        private double Random()
        {
            unchecked
            {
                rng = (rng * 1103515245u) + 12345u;
            }

            return ((rng >> 16) & 0x7FFF) / 32768.0;
        }

        public void Reset()
        {
            DelayLlama.Settings s = owner.settings;
            int rate = owner.rate;
            Array.Clear(grains);
            rng = (uint)(seed ^ (seed >> 32)) | 1;
            vibratoPhase = Random() * 2 * Math.PI;
            jitter = 1;
            glideFrom = glideTo = double.NaN;
            pitch = 60;
            lastQuantised = double.NaN;
            lastFrequency = 440;
            glideStart = 0;
            glideLength = Math.Max(1, (int)(s.GlideMs * rate / 1000));
            jitterCounter = 0;
            envelope = 0;
            level = 0;
            stage = 0;
            noteSince = 0;
            current = None;
            sinceGrain = double.MaxValue;
            attackStep = 1 / Math.Max(1, s.AttackMs * rate / 1000);
            decayStep = 1 / Math.Max(1, s.DecayMs * rate / 1000);
            releaseStep = 1 / Math.Max(1, s.ReleaseMs * rate / 1000);
            sustainNow = s.Sustain;
        }

        public double Step(long i, int now)
        {
            DelayLlama.Settings s = owner.settings;
            Curves curves = owner.curves;
            int rate = owner.rate;
            if (now != current)
            {
                if (now >= 0)
                {
                    DelayLlama.Note note = owner.notes[now];
                    // the times and the sustain are read at the start of each note: a curve changes them through the song, not inside one note
                    glideLength = Math.Max(1, (int)(LlamaCurve.At(curves.GlideMs, i, s.GlideMs) * rate / 1000));
                    attackStep = 1 / Math.Max(1, LlamaCurve.At(curves.AttackMs, i, s.AttackMs) * rate / 1000);
                    decayStep = 1 / Math.Max(1, LlamaCurve.At(curves.DecayMs, i, s.DecayMs) * rate / 1000);
                    releaseStep = 1 / Math.Max(1, LlamaCurve.At(curves.ReleaseMs, i, s.ReleaseMs) * rate / 1000);
                    sustainNow = Math.Clamp(LlamaCurve.At(curves.Sustain, i, s.Sustain), 0, 1);
                    double target = note.Pitch + (note.Fine / 100.0);
                    bool legato = current != None && stage is 1 or 2 or 3;
                    if (legato && (curves.GlideMs is not null || s.GlideMs > 0))
                    {
                        glideFrom = pitch;
                        glideTo = target;
                        glideStart = i;
                    }
                    else
                    {
                        pitch = target;
                        glideFrom = glideTo = double.NaN;
                        stage = 1;
                        noteSince = i;
                    }

                    if (!legato) noteSince = i;
                    level = 0.35 + (0.65 * note.Velocity / 127.0);
                }
                else
                {
                    stage = stage == 0 ? 0 : 4;
                }

                current = now;
            }

            if (!double.IsNaN(glideTo))
            {
                double t = Math.Min(1, (i - glideStart) / (double)glideLength);
                pitch = glideFrom + ((glideTo - glideFrom) * (t * t * (3 - (2 * t))));   // an eased slide
                if (t >= 1) glideFrom = glideTo = double.NaN;
            }

            switch (stage)
            {
                case 1:
                    envelope += attackStep;
                    if (envelope >= 1) { envelope = 1; stage = 2; }
                    break;
                case 2:
                    envelope -= decayStep * (1 - sustainNow);
                    if (envelope <= sustainNow) { envelope = sustainNow; stage = 3; }
                    break;
                case 4:
                    envelope -= releaseStep;
                    if (envelope <= 0) { envelope = 0; stage = 0; }
                    break;
            }

            if (++jitterCounter >= jitterPeriod)
            {
                jitterCounter = 0;
                jitter = 0.9 + (Random() * 0.2);
            }

            vibratoPhase += 2 * Math.PI * LlamaCurve.At(curves.VibratoHz, i, s.VibratoHz) * jitter / rate;
            double onset = Math.Min(1, (i - noteSince) / (rate * 0.3));
            double vibrato = ((0.04 + (LlamaCurve.At(curves.Vibrato, i, s.Vibrato) * 0.6)) * onset) * EngineMath.Sin(vibratoPhase);
            if (stage == 0)
            {
                sinceGrain = double.MaxValue;
                return Take(i);
            }

            double sung = pitch + (spreadPosition * LlamaCurve.At(curves.DetuneCents, i, s.DetuneCents) / 100) + vibrato + (owner.bend is null ? 0 : owner.bend[i]);
            double quantised = Math.Floor((sung - 12) * 32) / 32 + 12;
            if (quantised != lastQuantised)
            {
                lastQuantised = quantised;
                lastFrequency = 440 * EngineMath.Exp2((quantised - 69) / 12);
            }

            double frequency = lastFrequency;
            double periodSamples = Math.Max(1, rate / frequency);
            sinceGrain++;
            if (sinceGrain < periodSamples) return Take(i);
            double overshoot = Math.Min(1, sinceGrain - periodSamples);
            sinceGrain = overshoot;
            double vowel = LlamaCurve.At(owner.vowelCurve, i, s.Vowel), size = LlamaCurve.At(owner.voiceCurve, i, s.Voice);
            double open = Math.Clamp(LlamaCurve.At(owner.mouthCurve, i, s.Mouth), 0, 1);
            double scale = (size * 0.5) + 0.75;
            double f1 = DelayLlama.Formant(0, vowel) * scale * (0.75 + (0.45 * open)), f2 = DelayLlama.Formant(1, vowel) * scale, f3 = DelayLlama.Formant(2, vowel) * scale;
            double breathAmount = LlamaCurve.At(curves.Breath, i, s.Breath) * (1.2 - (0.7 * open));
            double compensate = Math.Clamp(((sung - 12) * (-1.0 / 72)) + 2, 0.1, 3);
            double amplitude = 0.5 * compensate * envelope * level * (0.45 + (0.55 * open));
            Damped one = Damped.Start(f1, Bandwidths[0], overshoot, rate), two = Damped.Start(f2, Bandwidths[1], overshoot, rate), three = Damped.Start(f3, Bandwidths[2], overshoot, rate);
            double twoLevel = 0.6 + (0.4 * open);
            int size2 = grains.Length;
            int slot = (int)(i % size2);
            int count = (int)Math.Min(size2, owner.length - i);
            for (int k = 0; k < count; k++)
            {
                double sample = one.Im + (two.Im * twoLevel) + (three.Im * 0.8) + (owner.breath[k] * breathAmount);
                grains[slot] += sample * owner.window[k] * amplitude;
                if (++slot == size2) slot = 0;
                one.Step();
                two.Step();
                three.Step();
            }

            return Take(i);
        }

        // the frame is complete: every grain that reaches it has been added, in the order the grains started
        private double Take(long i)
        {
            int slot = (int)(i % grains.Length);
            double value = grains[slot];
            grains[slot] = 0;
            return value;
        }

        public void Save(List<long> state)
        {
            state.Add(rng);
            foreach (double d in new[] { vibratoPhase, jitter, glideFrom, glideTo, pitch, lastQuantised, lastFrequency, envelope, level, sinceGrain, attackStep, decayStep, releaseStep, sustainNow })
            {
                state.Add(BitConverter.DoubleToInt64Bits(d));
            }

            state.AddRange([glideStart, noteSince, glideLength, jitterCounter, stage]);
            // the note that sounds is told by what it is, not by its place in the list (so an edit elsewhere in the list does not make this state another one)
            if (current >= 0)
            {
                DelayLlama.Note n = owner.notes[current];
                state.AddRange([1, n.Start, n.Length, n.Pitch, n.Velocity, n.Fine]);
            }
            else
            {
                state.AddRange([current == Lost ? 2 : 0, 0, 0, 0, 0, 0]);
            }

            foreach (double d in grains) state.Add(BitConverter.DoubleToInt64Bits(d));
        }

        public void Load(long[] values, ref int at)
        {
            rng = (uint)values[at++];
            double[] d = new double[14];
            for (int k = 0; k < d.Length; k++) d[k] = BitConverter.Int64BitsToDouble(values[at++]);
            (vibratoPhase, jitter, glideFrom, glideTo, pitch, lastQuantised, lastFrequency, envelope, level, sinceGrain, attackStep, decayStep, releaseStep, sustainNow) =
                (d[0], d[1], d[2], d[3], d[4], d[5], d[6], d[7], d[8], d[9], d[10], d[11], d[12], d[13]);
            glideStart = values[at++];
            noteSince = values[at++];
            glideLength = (int)values[at++];
            jitterCounter = (int)values[at++];
            stage = (int)values[at++];
            long kind = values[at++];
            long start = values[at++], len = values[at++], pitchOf = values[at++], velocity = values[at++], fine = values[at++];
            current = kind == 0 ? None : Lost;
            if (kind == 1)
            {
                for (int k = 0; k < owner.notes.Length; k++)
                {
                    DelayLlama.Note n = owner.notes[k];
                    if (n.Start == start && n.Length == len && n.Pitch == pitchOf && n.Velocity == velocity && n.Fine == fine)
                    {
                        current = owner.canon[k];
                        break;
                    }
                }
            }

            for (int k = 0; k < grains.Length; k++) grains[k] = BitConverter.Int64BitsToDouble(values[at++]);
        }
    }

    private static readonly double[] Bandwidths = [32.5, 47.5, 62.5];

    // a damped sine sin(w n + p) e^(-d n) as a rotating complex number (DelayLlama.Damped: the same arithmetic)
    private struct Damped
    {
        private double re;
        private double im;
        private double rotRe;
        private double rotIm;

        internal readonly double Im => im;

        internal static Damped Start(double hz, double bandwidth, double offset, int rate)
        {
            double w = 2 * Math.PI * hz / rate, d = Math.PI * bandwidth / rate, size = EngineMath.Exp(-d * offset), shrink = EngineMath.Exp(-d);
            return new Damped { re = size * EngineMath.Cos(w * offset), im = size * EngineMath.Sin(w * offset), rotRe = shrink * EngineMath.Cos(w), rotIm = shrink * EngineMath.Sin(w) };
        }

        internal void Step()
        {
            double nextRe = (re * rotRe) - (im * rotIm);
            im = (re * rotIm) + (im * rotRe);
            re = nextRe;
        }
    }
}
