using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>The twins of the blocks with a second sound input (W5, W24, W29) and of the convolution (W28).</summary>
public static partial class StreamingEffects
{
    /// <summary>The longest block of a live convolution, in frames: the engine's block is the look-ahead, and twice it is what a seek must warm up.</summary>
    public const int MaxConvolutionBlock = 32768;

    /// <summary>
    /// The second sound input of a block type that has one (W5): it runs beside the chain at the same take frames as a key does (the key of a compressor, a gate, a limiter or a plugin, the
    /// vocoder's voice, the crossfade's b); the other sound input is the chain. Null for every other type.
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>The engine's name of the second input, or null.</returns>
    public static string? SecondInput(string blockType) => blockType switch
    {
        "compressor" or "gate" or "limiter" or "plugin-effect" => "key",
        "vocoder" => "modulator",
        "talkbox" => "modulator",
        "crossfade" => "b",
        _ => null,
    };

    /// <summary>
    /// Whether a block type is made live from something the host reads or measures first (a normalize's gain, a denoise's noise floor, a vocoder's scales
    /// from its inputs' takes, a convolution's impulse response from its file): the plan checks it with <see cref="MeasuredReason"/>.
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>True when the host makes its twin from what it measured.</returns>
    public static bool Measured(string blockType) => blockType is "normalize" or "denoise" or "vocoder" or "convolution";

    /// <summary>Why a block that the host makes from what it measures cannot run live with these values, or null when it can (the plan's check).</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="keyed">Whether its second sound input is connected.</param>
    /// <param name="songRate">The song's rate.</param>
    /// <param name="partitioned">True when a long response may play cut in short pieces (an approximation): its length is then no reason.</param>
    /// <returns>The reason (after the block name), or null.</returns>
    public static string? MeasuredReason(string blockType, Func<string, string> text, bool keyed, int songRate, bool partitioned = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (T("enabled") == "off") return null;
        if (blockType == "vocoder" && !keyed) return "has no voice on its modulator: it plays from its take.";
        IEnumerable<string> moving = blockType switch
        {
            "vocoder" => Engine.Vocoder.VocoderCurves.Ranges.Select(p => p.Name),
            "convolution" => ["mix", "level"],
            _ => [],
        };
        if (moving.Any(name => Fades.Is(T(name)) || ControlBinding.Is(T(name))))
        {
            return "has a fade or a control on a value that follows curves only: it plays from its take.";
        }

        if (blockType == "convolution" && !partitioned && ConvolutionBlockBound(text, songRate) > MaxConvolutionBlock)
        {
            double most = (double)MaxConvolutionBlock / songRate;
            return string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"convolves in blocks as long as its impulse response, which may be longer than {most:0.00} s (set length to at most that for a live twin): it plays from its take.");
        }

        return null;
    }

    /// <summary>The longest look-ahead a block that the host makes from what it measures can have, in frames, before it is made (the budget, W6).</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="songRate">The song's rate.</param>
    /// <returns>The frames.</returns>
    public static int MeasuredLatency(string blockType, Func<string, string> text, int songRate)
    {
        ArgumentNullException.ThrowIfNull(text);
        if ((text("enabled") ?? string.Empty).Trim().Trim('"') == "off") return 0;
        return blockType switch
        {
            "denoise" => DenoiseRenderer.N - 1,
            "normalize" when NormalizeLimits(text) => MasterLimiterTimes(songRate).Look,
            "convolution" => 2 * ConvolutionBlockBound(text, songRate),   // Z98: convolved on a worker, its frames go out two blocks later
            _ => 0,
        };
    }

    /// <summary>The engine's block for the longest impulse response the length allows (the real one is this or shorter, for a shorter file).</summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="songRate">The rate the response is read at.</param>
    /// <returns>The frames.</returns>
    public static int ConvolutionBlockBound(Func<string, string> text, int songRate)
    {
        ArgumentNullException.ThrowIfNull(text);
        int maxLength = (int)(Math.Clamp(ExtraEffect.NumberOf((text("length") ?? string.Empty).Trim().Trim('"'), 3), 0.05, 20) * songRate);
        return Dsp.NextPow2(Math.Max(maxLength, 4096));
    }

    /// <summary>
    /// The convolution as a live twin (W28): the engine's blocks of the take, each convolved with the same spectrum when its last frame has come in
    /// (<see cref="ConvolutionImpulse"/>), overlap-added and blended per sample as Build does, on a worker; the look-ahead is two blocks (Z98). When the
    /// budget set <see cref="ConvolutionPartition"/> (the exact look-ahead does not fit the limit), the partitioned approximation with a look-ahead of one
    /// partition instead.
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="impulse">The impulse response, read by the host.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="timing">Where the take sits (for the rate rule of W62), or null.</param>
    /// <param name="worker">False: every block is convolved on the audio thread when it is needed (the late path, for a test).</param>
    /// <param name="anyBlock">True: no limit on the block (the segment planner works off the audio thread, where the look-ahead of a long response costs nothing).</param>
    /// <returns>The effect, or null when its block is longer than <see cref="MaxConvolutionBlock"/> (and <paramref name="anyBlock"/> is false).</returns>
    public static IStreamingEffect? Convolution(
        Func<string, string> text, ConvolutionImpulse impulse, int channels, StreamTiming? timing = null, bool worker = true, bool anyBlock = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(impulse);
        if ((text("enabled") ?? string.Empty).Trim().Trim('"') == "off" || impulse.Passes) return Pass("convolution", timing);
        int partition = (int)Math.Clamp(ExtraEffect.NumberOf((text(ConvolutionPartition) ?? string.Empty).Trim(), 0), 0, MaxConvolutionBlock);
        ConvolutionBlend? blend = null;
        if (Automation.Is((text("mix") ?? string.Empty).Trim().Trim('"')) || Automation.Is((text("level") ?? string.Empty).Trim().Trim('"')))
        {
            blend = ConvolutionBlend.Of(text, impulse, timing);
            if (blend is null) return null;
        }

        IStreamingEffect made;
        if (partition > 0) made = new PartitionedConvolutionStream(impulse, Math.Clamp(channels, 1, 2), partition, FloatsOf("convolution", timing), blend);
        else if (impulse.Block > MaxConvolutionBlock && !anyBlock) return null;
        else made = new ConvolutionStream(impulse, Math.Clamp(channels, 1, 2), worker, FloatsOf("convolution", timing), blend);
        return timing is not null && timing.DeviceRate != timing.SongRate ? new OffRateStream(made) : made;
    }

    /// <summary>
    /// The vocoder as a live twin (W29): the carrier is the chain, the voice comes as the second input at the same take frames, the engine's bank runs a
    /// frame at a time (<see cref="Vocoder.Bank"/>) and the measured scales give the level. With other
    /// values than the scales were measured with it plays on the scales there are, while its own are measured; null when nothing can measure them.
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="input">The measured inputs.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="timing">Where the take sits (for the rate rule of W62), or null.</param>
    /// <returns>The effect, or null.</returns>
    /// <param name="later">Where the measured input lands when this one is provisional (<see cref="VocoderInput.Provisional"/>), or null.</param>
    public static IStreamingEffect? Vocoder(Func<string, string> text, VocoderInput input, int channels, StreamTiming? timing = null, NormalizeLater? later = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(input);
        if ((text("enabled") ?? string.Empty).Trim().Trim('"') == "off") return Pass("vocoder", timing);
        VocoderValues values = VocoderValues.Of(text);
        VocoderMotion? motion = VocoderMotion.Of(text, timing, out bool refused);
        if (refused) return null;
        double[] units = [.. input.Units];
        bool known = later is null && values.Key == input.Values.Key;
        if (!known && later is null && input.Again?.TryKnown(values.Key, out double[] found) == true) (known, units) = (true, found);
        if (!known && later is null && input.Again is null) return null;   // the scales belong to other settings: measure again
        VocoderStream made = new(input.Rate, values.Settings, input.Seed, units, motion, Math.Clamp(channels, 1, 2), timing, !known) { Floats = FloatsOf("vocoder", timing) };
        void Take(VocoderInput real)
        {
            // off the audio thread: on the next bar line
            if (real.Values.Key == values.Key) made.Retarget(real.Units);
            else real.Again?.Ask(values, made.Retarget);
        }

        if (later is not null) later.When(measured => { if (measured.Vocoder is { } real) Take(real); });
        else if (!known) Take(input);
        return timing is not null && timing.DeviceRate != timing.SongRate ? new OffRateStream(made) : made;
    }

    // the crossfade: a faded out and b (the second input) faded in by the fade engine's amounts per song sample; null without the song's clock
    private static CrossfadeStream? Crossfade(Func<string, string> T, int c, StreamTiming? timing)
    {
        string start = T("start"), span = T("length"), shape = T("shape");
        LiveCurve? outCurve = LiveCurve.Of(Fades.Expression(false, start, span, shape), timing, v => v, fades: true);
        LiveCurve? inCurve = LiveCurve.Of(Fades.Expression(true, start, span, shape), timing, v => v, fades: true);
        return outCurve is null || inCurve is null ? null : new CrossfadeStream(outCurve, inCurve, timing!, c) { Floats = FloatsOf("crossfade", timing) };
    }

    // the cut without a loop: the stretch from its start plays from frame 0, so the twin reads its input that far ahead (a look-ahead of the start); a loop,
    // or the last seconds (which need the input's length), play from the take
    private static CutStream? Cut(Func<string, string> T, int sampleRate, int c, StreamTiming? timing)
    {
        if (T("loop") == "on" || AudioCut.Seconds(T("last")) is > 0) return null;
        (int from, int to) = AudioCut.Range(int.MaxValue, sampleRate, T("start"), T("end"), T("first"), T("last"));
        return new CutStream(from, to, c) { Floats = FloatsOf("cut", timing) };
    }

    // the pitch curve as the delay-line approximation of a constant shift (W34) whose speed follows the curve; null past two octaves either way
    private static PitchApproxStream? PitchCurve(Func<string, string> T, int sampleRate, int c, StreamTiming? timing)
    {
        if (timing is null) return null;
        int range = Math.Clamp(Ample.Language.Decibels.Hundredths(T("range"), 0), 0, 4800);
        int CentsOf(int value) => range > 0 ? (int)((long)Math.Clamp(value, -10000, 10000) * range / 10000) : Math.Clamp(value, -4800, 4800);   // value in hundredths
        try
        {
            IReadOnlyList<(long Sample, int Value)> points = Automation.ParseSamples(T("semitones"), timing.SamplesPerBar, timing.SongRate, 100);
            if (points.Count == 0 || points.Any(p => Math.Abs(CentsOf(p.Value)) > 2400)) return null;
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }

        if (LiveCurve.Of(T("semitones"), timing, CentsOf, fades: false, scale: 100) is not { } curve) return null;
        return new PitchApproxStream(0, sampleRate, c) { Curve = curve, Timing = timing, Floats = FloatsOf("pitch", timing) };
    }

    /// <summary>The crossfade (W24): two inputs at the same take frames, each times its amount, summed and clipped as Build does.</summary>
    private sealed class CrossfadeStream(LiveCurve outCurve, LiveCurve inCurve, StreamTiming timing, int channels) : IFloatKeyedStreamingEffect
    {
        private long take;

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's float steps, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ProcessFloat(interleaved, [], frames, takeFrame);

        // ample 3: a faded out and b faded in by the same amounts, summed in float as the build does
        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            take = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                long song = timing.SongSample(takeFrame + f);
                float fadeOut = outCurve.At(song) / 32768f, fadeIn = inCurve.At(song) / 32768f;
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    interleaved[i] = (interleaved[i] * fadeOut) + ((key.Length > i ? key[i] : 0f) * fadeIn);
                }
            }
        }

        public string BlockType => "crossfade";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, [], frames, take);

        public void Process(Span<int> interleaved, int frames, long takeFrame) => Process(interleaved, [], frames, takeFrame);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            take = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                long song = timing.SongSample(takeFrame + f);
                int fadeOut = outCurve.At(song), fadeIn = inCurve.At(song);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    interleaved[i] = CrossfadeRenderer.Mix(interleaved[i], fadeOut, key.Length > i ? key[i] : 0, fadeIn);
                }
            }
        }

        public void Reset() => take = 0;
    }

    /// <summary>The cut without a loop (W24): output frame o is input frame o + start while that lies in the stretch, else silence; no state, so a seek is exact.</summary>
    private sealed class CutStream(int from, int to, int channels) : IStreamingEffect, IFloatStreamingEffect
    {
        private long take;

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's float steps, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame < 0) takeFrame = take;
            take = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                long at = takeFrame + f;
                if (at >= from && at < to) continue;
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = 0f;
            }
        }

        public string BlockType => "cut";

        public bool Exact => true;

        public int LatencyFrames => from;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, take);

        // the frames come in at the input's take frames, the look-ahead (the start) ahead of the frame that goes out, so the input frame is the one to keep
        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                long at = takeFrame + f;
                if (at >= from && at < to) continue;
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = 0;
            }
        }

        public void Reset() => take = 0;
    }

    /// <summary>
    /// The vocoder (W29): the carrier in the chain and the voice beside it, the engine's bank a frame at a time, the measured scale and the mix, rounded as
    /// Build rounds. The noise of the consonants is at the take frame (two draws per frame from the seed), so a seek finds the same noise.
    /// </summary>
    internal sealed class VocoderStream : IFloatKeyedStreamingEffect, IStatefulEffect
    {
        /// <summary>Gets a value indicating whether the vocoder reads and gives floats (ample 3): nothing rounded or clipped on the way out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ProcessFloat(interleaved, default, frames, takeFrame);

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            if (takeFrame != expected)
            {
                bank.Reset();
                bank.SkipNoise(takeFrame);
                tuned = false;
            }

            if (Interlocked.Exchange(ref wanted, null) is { } asked)
            {
                pending = asked;
                startAt = NextLine(takeFrame);
            }

            expected = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                if (pending is not null && takeFrame + f >= startAt)
                {
                    scales = pending;
                    pending = null;
                }

                int at = f * channels;
                double left = key.Length > at ? key[at] * 32768.0 : 0, right = key.Length > at + channels - 1 ? key[at + channels - 1] * 32768.0 : left;
                for (int ch = 0; ch < channels; ch++) x[ch] = interleaved[at + ch] * 32768.0;
                if (motion is not null) Move(takeFrame + f);
                bank.Step(VocoderRenderer.VoiceOf(left, right, true), x.AsSpan(0, channels), y.AsSpan(0, channels));
                for (int ch = 0; ch < channels; ch++)
                {
                    double scale = scales[Math.Min(ch, scales.Length - 1)] * gainNow;
                    interleaved[at + ch] = (float)(Engine.Vocoder.LimitedD(Mixed(x[ch], y[ch], scale)) / 32768.0);
                }
            }
        }

        private readonly Vocoder.Settings settings;
        private readonly VocoderMotion? motion;
        private readonly int rate;
        private readonly double fixedGain;
        private readonly int channels;
        private readonly StreamTiming? timing;
        private double mixNow;
        private double gainNow;
        private int gainCenti = int.MinValue;
        private bool tuned;   // whether the bands stand where the curves have them (false after a jump and after a restored state)
        private double[] scales;   // at 0 dB: the gain is put on them
        private double[]? wanted;   // scales asked for by Retarget (made off the audio thread), taken by the audio thread
        private double[]? pending;   // taken, waiting for the bar line
        private long startAt = -1;
        private bool measured;
        private readonly Vocoder.Bank bank;
        private readonly double[] x = new double[2];
        private readonly double[] y = new double[2];
        private long expected = -1;

        public VocoderStream(
            int rate, Vocoder.Settings settings, ulong seed, double[] units, VocoderMotion? motion, int channels, StreamTiming? timing = null, bool provisional = false)
        {
            (this.rate, this.settings, this.motion, this.channels, this.timing) = (rate, settings, motion, channels, timing);
            scales = units;
            // as the build: next to a curve on the mix or the gain a fixed mix is read in percent
            mixNow = Math.Clamp(motion is { Mix: null, Gain: not null } ? settings.Mix * 100 / 100 : settings.Mix, 0, 1);
            gainNow = fixedGain = Engine.Vocoder.GainOf(settings.GainDb, settings);
            measured = !provisional;
            bank = new Vocoder.Bank(rate, settings, seed, channels);
        }

        public string BlockType => "vocoder";

        public bool Exact => Volatile.Read(ref measured);

        /// <summary>Gets the scales that are applied now (the test seam).</summary>
        internal IReadOnlyList<double> Scales => [.. scales.Select(v => v * fixedGain)];

        /// <summary>The measured scales: they play from the next bar line of the song (at once without a timing, or after a jump).</summary>
        /// <param name="next">The scales of each carrier channel, at 0 dB.</param>
        public void Retarget(IReadOnlyList<double> next)
        {
            ArgumentNullException.ThrowIfNull(next);
            Interlocked.Exchange(ref wanted, [.. next]);
            Volatile.Write(ref measured, true);
        }

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, [], frames, expected < 0 ? 0 : expected);

        public void Process(Span<int> interleaved, int frames, long takeFrame) => Process(interleaved, [], frames, takeFrame);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            if (takeFrame != expected)
            {
                bank.Reset();
                bank.SkipNoise(takeFrame);
                tuned = false;
            }

            if (Interlocked.Exchange(ref wanted, null) is { } asked)
            {
                pending = asked;
                startAt = NextLine(takeFrame);
            }

            expected = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                if (pending is not null && takeFrame + f >= startAt)
                {
                    scales = pending;
                    pending = null;
                }

                int at = f * channels;
                int left = key.Length > at ? key[at] : 0, right = key.Length > at + channels - 1 ? key[at + channels - 1] : left;
                for (int ch = 0; ch < channels; ch++) x[ch] = interleaved[at + ch];
                if (motion is not null) Move(takeFrame + f);
                bank.Step(VocoderRenderer.VoiceOf(left, right, true), x.AsSpan(0, channels), y.AsSpan(0, channels));
                for (int ch = 0; ch < channels; ch++)
                {
                    double scale = scales[Math.Min(ch, scales.Length - 1)] * gainNow;
                    interleaved[at + ch] = Engine.Vocoder.Limited(Mixed(x[ch], y[ch], scale));
                }
            }
        }

        // what the curves give at a frame: the bands every CurveBlock frames (after a jump those of the block it lands in), the hiss, the mix and the gain every frame
        private void Move(long frame)
        {
            VocoderMotion now = motion!;
            if (now.Retunes && (!tuned || frame % Engine.Vocoder.CurveBlock == 0))
            {
                long at = Song(frame - (frame % Engine.Vocoder.CurveBlock));
                bank.Tune(rate, now.Low?.At(at) / 100.0 ?? settings.LowHz, now.High?.At(at) / 100.0 ?? settings.HighHz,
                    (now.Width?.At(at) / 100.0 ?? (settings.Width * 100)) / 100, now.Shift?.At(at) / 100.0 ?? settings.ShiftSemitones);
                tuned = true;
            }

            long here = Song(frame);
            if (now.Sibilance is not null) bank.Sibilance = Math.Clamp(now.Sibilance.At(here) / 100.0 / 100, 0, 1);
            if (now.Mix is not null) mixNow = Math.Clamp(now.Mix.At(here) / 100.0 / 100, 0, 1);
            if (now.Gain is not null && now.Gain.At(here) is int centi && centi != gainCenti)
            {
                gainCenti = centi;
                gainNow = Engine.Vocoder.GainOf(centi / 100.0, settings);
            }
        }

        private long Song(long frame) => timing!.SongSample(frame);

        private double Mixed(double dry, double vocoded, double scale) => (dry * (1 - mixNow)) + (vocoded * scale * mixNow);

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // the position, and every running value of the bank (the noise stream and the detector included); the scale and settings come with the twin
        private void Walk(StateIo io)
        {
            io.Io(ref expected);
            double[] v = new double[bank.StateLength];
            bank.Export(v);
            for (int i = 0; i < v.Length; i++) io.Io(ref v[i]);
            if (io.Loading) bank.Import(v);
            if (io.Loading) tuned = false;
        }

        public void Reset()
        {
            expected = -1;
            bank.Reset();
            if (pending is not null) scales = pending;   // a jump does not wait for a bar line: the measured scales play from the new place
            pending = null;
        }

        // the first frame at or after a frame that is on a bar line of the song (at once when the device runs at another rate)
        private long NextLine(long frame)
        {
            if (timing is { Song: { } clock }) return NextBarLine(clock, timing, frame);
            if (timing is null || timing.SamplesPerBar <= 0 || timing.DeviceRate != timing.SongRate) return frame;
            long song = timing.SongSample(frame);
            return frame + ((timing.SamplesPerBar - (song % timing.SamplesPerBar)) % timing.SamplesPerBar);
        }
    }
}
