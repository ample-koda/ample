using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>An effect that can say how much it turned the sound down in the last frames it ran (the compressor, the duck; the live meter of a panel).</summary>
public interface IGainReductionMeter
{
    /// <summary>Gets the lowest gain the effect applied in the last buffer it ran, in Q15 (32768: no reduction). Written by the thread that runs it.</summary>
    int LastGainQ15 { get; }
}

/// <summary>
/// An effect that works buffer by buffer with its state kept between buffers (Fuse and later Pulse, plan/native-studio-fuse.md 3.4, plan/pulse W2). The samples are the
/// integers of the engine (16-bit values in an int), interleaved; a twin that is marked <see cref="Exact"/> gives the same samples as the offline render of the block when
/// it is fed the same input at the same rate, because it runs the engine's own arithmetic and clips where the engine writes its take.
/// </summary>
public interface IStreamingEffect
{
    /// <summary>Gets the block type.</summary>
    string BlockType { get; }

    /// <summary>Gets whether the output equals the offline render sample for sample (same input, same rate).</summary>
    bool Exact { get; }

    /// <summary>Gets the delay the effect adds, in frames (a look-ahead: the limiter); the chain runs the take that far ahead.</summary>
    int LatencyFrames { get; }

    /// <summary>Processes the next frames in place (interleaved channels).</summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="frames">How many frames.</param>
    void Process(Span<int> interleaved, int frames);

    /// <summary>Processes the next frames, which start at a frame of the take (an automated value follows the song from there; W59).</summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="takeFrame">The frame of the take the first one is, at the device rate.</param>
    void Process(Span<int> interleaved, int frames, long takeFrame) => Process(interleaved, frames);

    /// <summary>Forgets the state (a seek: what rang before is gone).</summary>
    void Reset();
}

/// <summary>An effect with a second sound input that only listens (a sidechain key, W52): the key's frames come with every buffer, at the same take frames.</summary>
public interface IKeyedStreamingEffect : IStreamingEffect
{
    /// <summary>Processes the next frames with the key's frames of the same moment (interleaved, the same channel count).</summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="key">The key's samples.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="takeFrame">The frame of the take the first one is.</param>
    void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame);
}

/// <summary>The streaming twins of the engine's effects that exist so far, and the rule that says when a block can use one.</summary>
public static partial class StreamingEffects
{
    /// <summary>The block types with a streaming twin.</summary>
    public static IReadOnlyCollection<string> Types { get; }
        = ["volume", "eq", "delay", "width", "bitcrusher", "distortion",
        "filter", "gate", "reverb", "compressor", "deesser", "pan", "chorus", "flanger", "phaser", "tremolo", "peq", "limiter", "duck", "master",
        "meter", "fade", "pitch", "stretch", "normalize", "scratch", "shift", "denoise", "splitter", "crossfade", "cut", "region-merge", "vocoder",
        "convolution"];

    /// <summary>Whether the engine gives a mono input a stereo output for this block (pan, and the reverb and chorus that widen it); every other block keeps mono mono.</summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>True when the block's output is stereo also for a mono input.</returns>
    /// <param name="text">The block's parameters (a tremolo widens only as an auto-pan).</param>
    public static bool WidensMono(string blockType, Func<string, string>? text = null) =>
        blockType is "pan" or "reverb" or "chorus" or "fade" or "crossfade" or "cut" or "region-merge"
        || blockType == "volume"   // the engine always writes the volume's sound as stereo (VolumeRenderer, StereoWav.Encode), also when it is off
        || (blockType == "tremolo" && (text?.Invoke("mode") ?? string.Empty).Trim().Trim('"') == "autopan")
        || (blockType == "shift" && (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') != "off")   // the shift writes a stereo take (Z63)
        || (blockType == "splitter" && (text?.Invoke("channels") ?? string.Empty).Trim().Trim('"') == "stereo");   // its sound, made stereo (A01)

    /// <summary>
    /// Whether the engine gives a mono output for this block whatever comes in (Z87): a splitter's left and right are one channel of its input each, and its
    /// sound is summed to mono with <c>channels mono</c>.
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="output">The output that is read (null: the block's main sound).</param>
    /// <returns>True when the output is mono.</returns>
    public static bool NarrowsToMono(string blockType, Func<string, string>? text, string? output) =>
        (blockType is "splitter" or "volume" && output is "left" or "right")   // a volume's left and right outputs are one channel each, as a splitter's
        || (blockType == "splitter" && (text?.Invoke("channels") ?? string.Empty).Trim().Trim('"') == "mono");

    /// <summary>Whether the engine sees a mono sound after a block (the input of the next one), from whether it saw one before it (W48, Z87).</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="output">The output of the block that is read (null: its main sound).</param>
    /// <param name="monoInput">Whether the block's input is mono.</param>
    /// <param name="channelMode">The channel mode of the block (A01): mono or stereo decide the answer, auto leaves it to the block and its input.</param>
    /// <returns>True when its output, as read, is mono.</returns>
    public static bool MonoAfter(string blockType, Func<string, string>? text, string? output, bool monoInput, string channelMode = "auto") =>
        channelMode == "mono" || (channelMode != "stereo" && (NarrowsToMono(blockType, text, output) || (monoInput && !WidensMono(blockType, text))));

    /// <summary>
    /// Makes the streaming twin of a block with its parameters, or null when there is none for these parameters (an automated value, a synced delay, another type):
    /// the block then plays from its take.
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The text of a parameter as the engine reads it (the block's value, else the template default; empty when neither).</param>
    /// <param name="sampleRate">The rate of the samples.</param>
    /// <param name="channels">The channels (1 or 2).</param>
    /// <param name="monoInput">Whether the engine sees a mono input here (a mono take and no block before that widens it): the pan then uses the mono table.</param>
    /// <param name="timing">Where the take sits in the song; without it an automated value has no twin.</param>
    /// <param name="keyed">Whether a key (sidechain) is connected: the compressor's detector then listens to it (an <see cref="IKeyedStreamingEffect"/>).</param>
    /// <param name="approximate">Whether a twin that is not exact may be made where an exact one is too costly (W11: the pitch shift); it says so in
    /// <see cref="IStreamingEffect.Exact"/>.</param>
    /// <param name="output">The output of the block that the chain reads (Z87: a splitter's left or right), or null for its main sound.</param>
    /// <returns>The effect, or null.</returns>
    /// <remarks>At a device rate other than the song's (W62) every twin that changes the sound is marked not exact: it runs the engine's arithmetic on a
    /// resampled take, which is close to the resampled build but not equal to it.</remarks>
    public static IStreamingEffect? Create(
        string blockType, Func<string, string> text, int sampleRate, int channels, bool monoInput = false, StreamTiming? timing = null, bool keyed = false,
        bool approximate = false, string? output = null)
    {
        IStreamingEffect? made = blockType == "splitter"
            ? Splitter(text, channels, monoInput, output)
            : CreateAtSongRate(blockType, text, sampleRate, channels, monoInput, timing, keyed, approximate, output);
        bool offRate = timing is not null && timing.DeviceRate != timing.SongRate;
        return made is null or PassStream or ChannelStream || !offRate ? made : new OffRateStream(made);
    }

    // rounding legacy is version 1.0 of eq, filter and reverb: no extra bits in the filter states
    private static int Bits(Func<string, string> text) => text("rounding") == "legacy" ? 0 : Ample.Language.Rounding.Precise;

    private static IStreamingEffect? CreateAtSongRate(
        string blockType, Func<string, string> text, int sampleRate, int channels, bool monoInput, StreamTiming? timing, bool keyed, bool approximate,
        string? output = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (Automation.Is(T("enabled"))) return null;
        bool off = T("enabled") == "off";
        int c = Math.Clamp(channels, 1, 2);
        switch (blockType)
        {
            case "volume":
                {
                    string[] names = ["left_gain", "right_gain"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    // the outputs as the model names them (spec/templates/volume.json internalName): mixed and out are the sound, left and right one side
                    int pick = output switch { null or "mixed" or "out" or "audio" => -1, "left" => 0, "right" => 1, _ => -2 };
                    if (pick == -2) return null;   // render and region are not a live sound
                    bool mono = T("mono") == "on", leftOn = T("left") != "off", rightOn = T("right") != "off";
                    int Gain(string n) => FixedAudio.GainFromCentiDb(Ample.Language.Decibels.Hundredths(T(n), 0));
                    // a mono chain has one side: a sound whose sides differ (a side off, other gains per side) plays from its take there
                    if (c == 1 && pick < 0 && !off && (!leftOn || !rightOn || Gain("left_gain") != Gain("right_gain"))) return null;
                    LiveCurve? curve = null;
                    if (!off && Automation.Is(T("gain")))
                    {
                        // auto(bar:dB, ...) or a fade: one gain per song sample (W59)
                        curve = LiveCurve.Of(T("gain"), timing, FixedAudio.GainFromCentiDb, fades: true, scale: 100);
                        if (curve is null) return null;
                    }

                    return new GainStream(off, curve is null ? Gain("gain") : 32768, Gain("left_gain"), Gain("right_gain"), c)
                    {
                        Curve = curve,
                        Timing = timing,
                        Mono = mono,
                        LeftOn = leftOn,
                        RightOn = rightOn,
                        Pick = pick,
                    };
                }

            case "eq":
                {
                    string[] names = ["low", "mid", "high", "low_hz", "high_hz"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int Db(string n) => FixedAudio.GainFromCentiDb(Math.Clamp(Ample.Language.Decibels.Hundredths(T(n), 0), -1200, 1200));
                    int lowHz = Math.Clamp(Ample.Language.Decibels.Hundredths(T("low_hz"), 25000), 4000, 200000),
                        highHz = Math.Clamp(Ample.Language.Decibels.Hundredths(T("high_hz"), 300000), 100000, 1200000);
                    if (lowHz > highHz) (lowHz, highHz) = (highHz, lowHz);
                    return new EqStream(off, Db("low"), Db("mid"), Db("high"), AudioEffects.CutoffCoefficientCenti(lowHz, sampleRate), AudioEffects.CutoffCoefficientCenti(highHz, sampleRate), c)
                    { Fine = Bits(T) };
                }

            case "delay":
                {
                    string[] names = ["time", "feedback"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int length = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Ample.Language.Decibels.Hundredths(T("time"), 25000), 100, 200000), sampleRate));
                    double cycles = AudioEffects.FilterLfoCycles(T("sync"));
                    if (cycles > 0)
                    {
                        // on the beat (W58): a whole number of samples of the bar at the song's rate, as the engine (exact when the device plays at that rate)
                        if (timing is null) return null;
                        int synced = Math.Max(1, (int)Math.Round(timing.SamplesPerBar / (cycles * timing.BeatsPerBar / 4.0)));
                        length = timing.DeviceRate == timing.SongRate ? synced : Math.Max(1, (int)((long)synced * timing.DeviceRate / timing.SongRate));
                    }

                    if (!MixOf(T("mix"), 30, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    return new DelayStream(off, length, Math.Clamp(Ample.Language.Decibels.Hundredths(T("feedback"), 3500), 0, 9000), mix, c) { MixCurve = mixCurve, Timing = timing };
                }

            case "width":
                {
                    if (Automation.Is(T("width"))) return null;
                    return new WidthStream(off, Math.Clamp(Ample.Language.Decibels.Hundredths(T("width"), 10000), 0, 20000), c);
                }

            case "bitcrusher":
                {
                    string[] names = ["bits", "downsample"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    if (!MixOf(T("mix"), 100, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    return new CrushStream(off, Math.Clamp(AudioEffects.Read(T("bits"), 8), 2, 16), Math.Clamp(AudioEffects.Read(T("downsample"), 1), 1, 64), mix, c)
                    {
                        MixCurve = mixCurve,
                        Timing = timing,
                    };
                }

            case "distortion":
                {
                    string[] names = ["drive", "tone", "level", "mix"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int Number(string n, int fallback) =>
                        Ample.Language.Decibels.Is("distortion", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
                    int drive = Math.Clamp(Number("drive", 1200), 0, 3600);
                    long gain = 32768;
                    for (int left = drive; left > 0; left -= 1200) gain = gain * FixedAudio.GainFromCentiDb(Math.Min(left, 1200)) >> 15;
                    int level = FixedAudio.GainFromCentiDb(Math.Clamp(Number("level", 0), -2400, 1200));
                    long tone = AudioEffects.CutoffCoefficientCenti(Math.Clamp(Ample.Language.Decibels.Hundredths(T("tone"), 800000), 50000, 1600000), sampleRate);
                    return new DistortionStream(off, gain, T("mode") == "hard", level, tone, Math.Clamp(Ample.Language.Decibels.Hundredths(T("mix"), 10000), 0, 10000), c);
                }

            case "filter":
                {
                    // the plain filter keeps the two one-pole stages; an automated cutoff, the wobble, resonance, band pass, notch or a steeper slope take the
                    // engine's other path, a cutoff per sample and the two-pole filter with a peak (W50, W59)
                    bool cutoffAutomated = Automation.Is(T("cutoff")), resonanceAutomated = Automation.Is(T("resonance"));
                    string typeText = T("type");
                    if (typeText is not ("" or "lowpass" or "highpass" or "bandpass" or "notch")) return null;
                    int passes = Engine.ResonantFilter.PassesOf(T("slope"));
                    double resonance = resonanceAutomated ? 0 : Math.Clamp(
                        double.TryParse(T("resonance").Replace("%", string.Empty, StringComparison.Ordinal).Trim(), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double resonanceValue) ? resonanceValue : 0,
                        0,
                        100);
                    double lfoCycles = AudioEffects.FilterLfoCycles(T("lfo_rate"));
                    double lfoDepth = Math.Clamp(Ample.Language.Decibels.Hundredths(T("lfo_depth"), 0), 0, 800) / 100.0;
                    bool lfoOn = lfoCycles > 0 && lfoDepth > 0;
                    bool other = cutoffAutomated || lfoOn || resonance > 0 || resonanceAutomated || typeText is "bandpass" or "notch" || passes > 1;
                    int hz = Math.Clamp(Ample.Language.Decibels.Hundredths(T("cutoff"), 100000), 2000, 2000000);   // hundredths of a hertz
                    bool high = typeText == "highpass";
                    if (!other || off)
                    {
                        int stageHz = high ? AudioEffects.HighPairCenti(hz) : AudioEffects.PairCenti(hz, sampleRate);
                        return new FilterStream(off, high, AudioEffects.CutoffCoefficientCenti(stageHz, sampleRate), c) { Fine = Bits(T) };
                    }

                    if ((cutoffAutomated || resonanceAutomated || lfoOn) && timing is null) return null;
                    LiveCurve? cutoffs = null, resonances = null;
                    if (cutoffAutomated && (cutoffs = LiveCurve.OfCenti(T("cutoff"), timing, 20, 20000)) is null) return null;
                    if (resonanceAutomated && (resonances = LiveCurve.OfCenti(T("resonance"), timing, 0, 100)) is null) return null;
                    return new FilterSweepStream(
                        hz, cutoffs, Engine.ResonantFilter.ShapeOf(typeText), high, passes, resonance, resonances,
                        lfoOn ? lfoCycles * (timing?.BeatsPerBar ?? 4) / 4.0 : 0, lfoDepth, T("lfo_shape"), sampleRate, c, timing)
                    { Fine = Bits(T) };
                }

            case "peq":
                {
                    // the engine reads the leading number of each value (a unit or a curve text gives the default), as here
                    List<(double B0, double B1, double B2, double A1, double A2)> bands = [];
                    for (int n = 1; n <= PeqRenderer.Bands && !off; n++)
                    {
                        if (T($"band{n}_enabled") == "off") continue;
                        string type = T($"band{n}_type");
                        double gain = Math.Clamp(ExtraEffect.NumberOf(T($"band{n}_gain"), 0), -24, 24);
                        if (type is not ("notch" or "lowcut" or "highcut") && gain == 0) continue;
                        double bandHz = Math.Clamp(ExtraEffect.NumberOf(T($"band{n}_hz"), 1000), 20, 20000);
                        bands.Add(PeqRenderer.Coefficients(type, bandHz, gain, Math.Clamp(ExtraEffect.NumberOf(T($"band{n}_q"), 1), 0.1, 18), sampleRate));
                    }

                    return new PeqStream([.. bands], c);
                }

            case "gate":
                {
                    string[] names = ["threshold", "attack", "hold", "release"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int Number(string n, int fallback) =>
                        Ample.Language.Decibels.Is("gate", n) || Ample.Language.Fine.Is("gate", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
                    long threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(Number("threshold", -5000), -8000, 0)) * 32767 >> 15;
                    int attack = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("attack", 500), 100, 20000), sampleRate));
                    int hold = Ample.Language.Fine.Samples(Math.Clamp(Number("hold", 8000), 0, 100000), sampleRate);
                    int release = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("release", 15000), 500, 200000), sampleRate));
                    return new GateStream(off, threshold, attack, hold, release, c) { Fine = T("envelope") == "legacy" ? 0 : 16 };
                }

            case "reverb":
                {
                    string[] names = ["size", "decay"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    if (!MixOf(T("mix"), 25, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    return new ReverbStream(off, Math.Clamp(Ample.Language.Decibels.Hundredths(T("size"), 5000), 100, 10000),
                        Math.Clamp(Ample.Language.Decibels.Hundredths(T("decay"), 6000), 0, 9500), mix, sampleRate, c)
                    {
                        Fine = Bits(T),
                        MixCurve = mixCurve,
                        Timing = timing,
                    };
                }

            case "compressor":
                {
                    // a key input (sidechain) is fed by FuseChain as a second take (W52); an automated threshold follows the song per sample, as the engine's
                    string[] names = ["ratio", "attack", "release", "makeup"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    LiveCurve? thresholds = null;
                    if (!off && Automation.Is(T("threshold")))
                    {
                        thresholds = LiveCurve.Of(T("threshold"), timing,
                            v => (int)((long)FixedAudio.GainFromCentiDb(Math.Clamp(v, -6000, 0)) * 32767 >> 15), fades: false, scale: 100);
                        if (thresholds is null) return null;
                    }

                    int keyHz = keyed ? Ample.Language.Decibels.Hundredths(T("keyFilter"), 0) : 0;   // hundredths of a hertz
                    int Number(string n, int fallback) =>
                        Ample.Language.Decibels.Is("compressor", n) || Ample.Language.Fine.Is("compressor", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
                    long threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(Number("threshold", -1800), -6000, 0)) * 32767 >> 15;
                    int attack = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("attack", 1000), 100, 50000), sampleRate));
                    int release = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("release", 12000), 500, 200000), sampleRate));
                    int makeup = FixedAudio.GainFromCentiDb(Math.Clamp(Number("makeup", 0), 0, 1200));
                    return new CompressorStream(off, threshold, Math.Clamp(Number("ratio", 400), 100, 2000), attack, release, makeup, c)
                    {
                        Fine = T("envelope") == "legacy" ? 0 : 16,
                        Thresholds = thresholds,
                        Timing = timing,
                        KeyFilter = keyHz > 0 ? AudioEffects.CutoffCoefficientCenti(keyHz, sampleRate) : 0,
                    };
                }

            case "deesser":
                {
                    string[] names = ["frequency", "threshold", "ratio"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int Number(string n, int fallback) =>
                        Ample.Language.Decibels.Is("deesser", n) || Ample.Language.Fine.Is("deesser", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
                    int hz = Math.Clamp(Number("frequency", 600000), 200000, Math.Max(2001, (sampleRate / 2) - 100) * 100);
                    long threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(Number("threshold", -3000), -6000, 0)) * 32767 >> 15;
                    return new DeEssStream(
                        off, AudioEffects.CutoffCoefficientCenti(hz, sampleRate), threshold, Math.Clamp(Number("ratio", 400),
                          100, 2000), Math.Max(1, sampleRate / 2000), Math.Max(1, sampleRate / 50), c)
                    { Fine = T("envelope") == "legacy" ? 0 : 16 };
                }

            case "pan":
                {
                    if (!off && Automation.Is(T("pan")))
                    {
                        // auto(bar:pan, ...): one gain per side and song sample, from the table the input asks for (W59)
                        static int Clamped(int v) => Math.Clamp(v, -PanTable.Range * 100, PanTable.Range * 100);
                        int Balanced(int gain, int centre) => monoInput ? gain : (int)Math.Min(32768, (long)gain * 32768 / centre);
                        int LeftOf(int v) => Balanced(PanTable.LeftGainCenti(Clamped(v)), PanTable.LeftGain(0));
                        int RightOf(int v) => Balanced(PanTable.RightGainCenti(Clamped(v)), PanTable.RightGain(0));
                        LiveCurve? leftCurve = LiveCurve.Of(T("pan"), timing, LeftOf, fades: false, scale: 100);
                        LiveCurve? rightCurve = LiveCurve.Of(T("pan"), timing, RightOf, fades: false, scale: 100);
                        if (leftCurve is null || rightCurve is null) return null;
                        return new PanStream(off, 32768, 32768, c) { Curves = (leftCurve, rightCurve), Timing = timing };
                    }

                    int pan = Math.Clamp(Ample.Language.Decibels.Hundredths(T("pan"), 0), -(PanTable.Range * 100), (PanTable.Range * 100));
                    if (monoInput) return new PanStream(off, PanTable.LeftGainCenti(pan), PanTable.RightGainCenti(pan), c);   // a mono input: the equal-power table
                    int left = (int)Math.Min(32768, (long)PanTable.LeftGainCenti(pan) * 32768 / PanTable.LeftGain(0));     // a stereo input is balanced
                    int right = (int)Math.Min(32768, (long)PanTable.RightGainCenti(pan) * 32768 / PanTable.RightGain(0));
                    return new PanStream(off, left, right, c);
                }

            case "chorus":
            case "flanger":
                {
                    bool chorus = blockType == "chorus";
                    string[] names = chorus ? ["depth", "period"] : ["depth", "period", "feedback"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    if (!MixOf(T("mix"), 50, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    int depth = chorus ? Math.Clamp(Ample.Language.Decibels.Hundredths(T("depth"), 500), 100, 1500)
                        : Math.Clamp(Ample.Language.Decibels.Hundredths(T("depth"), 200), 100, 300);
                    int period = Math.Clamp(Ample.Language.Decibels.Hundredths(T("period"), chorus ? 150000 : 200000), 10000, 1000000);
                    int feedback = chorus ? 0 : Math.Clamp(Ample.Language.Decibels.Hundredths(T("feedback"), 5000), 0, 9000);
                    return new ModDelayStream(blockType, off, sampleRate, chorus ? 20 : 3, depth, period, feedback, mix, c, rightAhead: chorus)
                    {
                        MixCurve = mixCurve,
                        Timing = timing,
                    };
                }

            case "phaser":
                {
                    string[] names = ["stages", "period"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    if (!MixOf(T("mix"), 50, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    int period = Math.Max(2, Ample.Language.Fine.Samples(Math.Clamp(Ample.Language.Decibels.Hundredths(T("period"), 250000), 10000, 1000000), sampleRate));
                    return new PhaserStream(off, Math.Clamp(AudioEffects.Read(T("stages"), 4), 2, 8), period, mix, c) { MixCurve = mixCurve, Timing = timing };
                }

            case "tremolo":
                {
                    // the wave follows the song sample, so a tremolo needs to know where the take sits
                    if (timing is null) return null;
                    double Num(string n, double fallback) => ExtraEffect.NumberOf(T(n), fallback);
                    double hz = Math.Clamp(Num("rate", 4), 0.05, 40);
                    string sync = T("sync");
                    int division = 0;
                    bool synced = sync.Contains('/', StringComparison.Ordinal)
                        && int.TryParse(sync.Split('/')[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out division) && division > 0;
                    if (synced && sync != "off") hz = timing.SongRate / (timing.SamplesPerBar * 4.0 / timing.BeatsPerBar / division);
                    string shape = T("shape");
                    double stepLength = shape == "gate" && synced ? timing.SamplesPerBar * 4.0 / timing.BeatsPerBar / division : timing.SamplesPerBar / (4.0 * timing.BeatsPerBar);
                    return new TremoloStream(
                        off, T("mode") == "autopan", Math.Clamp(Num("depth", 50), 0, 100) / 100, hz, Num("phase", 0) / 360, shape, shape == "gate" ? T("pattern") : string.Empty,
                        stepLength, c, timing);
                }

            case "master":
                {
                    // the master's look-ahead limiter (ceiling, 100 ms release, 5 ms look-ahead), as the engine's LimitAudio; a slice of the song plays from its take
                    if (T("slice_from").Length > 0 || T("slice_to").Length > 0) return null;
                    string ceilingText = T("limiter").Length > 0 ? T("limiter") : "-1 dB";
                    int ceilingDb = Math.Clamp(Ample.Language.Decibels.Hundredths(ceilingText, -100), -1200, 0);
                    long ceiling = (long)FixedAudio.GainFromCentiDb(ceilingDb) * 32767 >> 15;
                    return new LimiterStream(false, ceiling, Math.Max(1, 5 * sampleRate / 1000), Math.Max(1, 100 * sampleRate / 1000), c);
                }

            case "limiter":
                {
                    string[] names = ["ceiling", "lookahead", "release"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int Number(string n, int fallback) =>
                        Ample.Language.Decibels.Is("limiter", n) || Ample.Language.Fine.Is("limiter", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
                    long ceiling = (long)FixedAudio.GainFromCentiDb(Math.Clamp(Number("ceiling", -100), -2400, 0)) * 32767 >> 15;
                    int look = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("lookahead", 500), 100, 2000), sampleRate));
                    int release = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("release", 10000), 1000, 100000), sampleRate));
                    return new LimiterStream(off, ceiling, look, release, c);
                }

            case "duck":
                {
                    // the dips sit on the step grid from the start of the take; a song whose take does not start at bar 1 still lines up, the grid counts from the take
                    if (timing is null) return null;
                    int depth = Math.Clamp(Ample.Language.Decibels.Hundredths(T("depth"), 1000), 0, 4000);
                    int release = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Ample.Language.Decibels.Hundredths(T("release"), 16000), 1000, 200000), sampleRate));
                    string pattern = T("pattern").Replace("|", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
                    if (pattern.Length == 0) pattern = "x...x...x...x...";
                    int attack = Math.Max(1, sampleRate * 4 / 1000);
                    release = Math.Max(release, attack + 1);
                    int stepLength = Math.Max(1, (int)(timing.SamplesPerBar / (4.0 * timing.BeatsPerBar)));
                    return new DuckStream(off, FixedAudio.GainFromCentiDb(-depth), attack, release, stepLength, pattern, c);
                }

            case "meter":
                return new PassStream("meter");   // the meter passes its input on as it is; its report is an analysis of the whole take (W30)

            case "fade":
                {
                    // the fade block: the fade engine's amount per song sample, both sides; its output is always stereo (W24)
                    if (off) return new PassStream("fade");
                    string expression = Fades.Expression(T("direction") == "in", T("start"), T("length"), T("shape"));
                    return LiveCurve.Of(expression, timing, v => v, fades: true) is { } amount ? new FadeStream(amount, timing!, c) : null;
                }

            case "pitch":
                {
                    // the engine leaves the sound as it is at 0 semitones; a constant shift has an approximation (W11, W29); so has a pitch curve (W34)
                    if (Automation.Is(T("semitones"))) return off ? new PassStream("pitch") : approximate ? PitchCurve(T, sampleRate, c, timing) : null;
                    int cents = double.TryParse(T("semitones"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double st)
                        ? (int)Math.Round(st * 100)
                        : 0;
                    cents = Math.Clamp(cents, -2400, 2400);
                    if (off || cents == 0) return new PassStream("pitch");
                    return approximate ? new PitchApproxStream(cents, sampleRate, c) : null;
                }

            case "stretch":
                {
                    // speed 100 leaves the sound as it is; another speed reads the input at another pace, so the output is not where the song is (W29)
                    if (Automation.Is(T("speed"))) return null;
                    return off || Math.Clamp(Ample.Language.Decibels.Hundredths(T("speed"), 10000), 2500, 40000) == 10000 ? new PassStream("stretch") : null;
                }

            case "scratch":
                // Z63: the engine's steps with a look-ahead (a spin back reads up to four times the depth ahead)
                return off ? new PassStream("scratch") : Scratch(T, sampleRate, c, timing);

            case "shift":
                // Z63: later by up to two seconds is a delay line; earlier, or further, plays from its take
                return off ? new PassStream("shift") : Shift(T, sampleRate, c, timing);

            case "crossfade":
                // W24: a and b (the second input) at the same take frames; off gives a as it is
                return off ? new PassStream("crossfade") : Crossfade(T, c, timing);

            case "cut":
                // W24: the stretch read a look-ahead of its start ahead; a loop or the last seconds play from the take
                return off ? new PassStream("cut") : Cut(T, sampleRate, c);

            case "region-merge":
                // W24: the body alone is the body (a region input is not a live sound: the plan plays the block from its take then)
                return new PassStream("region-merge");

            case "normalize":
                // one gain from the whole input: only with a cached analysis of the input's take (W30, see Normalize); off passes the input on
                return off ? new PassStream("normalize") : null;

            default:
                return null;
        }
    }

    /// <summary>Why a block of this type plays from its take in Fuse (W24, W29, W30), or null when the type is not one of those (plan/pulse/fuse-dsp-types.md).</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <returns>The reason (a sentence part after the block name), or null.</returns>
    public static string? TakeReason(string blockType, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        return blockType switch
        {
            "pitch" when Automation.Is(T("semitones")) => "bends its pitch along a curve that its approximation cannot follow (further than two octaves, or not readable): it plays from its take.",
            "pitch" => "shifts its pitch and its live twin is only an approximation, which is off for it: it plays from its take.",
            "stretch" => "reads its input at another speed (or along a speed curve), so the frame it plays drifts from the song without bound "
                + "(the future when faster, the past when slower): it plays from its take.",
            "granular" => "takes its grains from anywhere in the whole input (scatter is a share of its length) and needs that length to place them: it plays from its take.",
            "autotune" => "follows the pitch over the whole input (and finds the key from it): it plays from its take.",
            "denoise" => "learns the noise from its whole input, which could not be measured: it plays from its take.",
            "reverse" => "starts with the end of its input (its first frame is the input's last, so it needs the whole future): it plays from its take.",
            "rewind" => "jumps back and forward in its input by seconds (a jump forward needs the future, a jump back seconds of the past): it plays from its take.",
            "chop" => "cuts its slices from the level of the whole input: it plays from its take.",
            "shift" => "moves its input earlier, or more than two seconds later: it plays from its take.",
            "cut" => "repeats its stretch (loop on) or keeps the last seconds, which needs the input's length: it plays from its take.",
            "trim" => "finds where the sound is from its whole input and its take is shorter than the input: it plays from its take.",
            "join" => "plays its inputs one after the other, each later than the song by the inputs before it: it plays from its take.",
            "crossfade" => "has only its b connected: it plays from its take.",
            "region-merge" => "adds a region (the joins of a loop), which is not a live sound: it plays from its take.",
            "convolution" => "has no impulse response that could be read: it plays from its take.",
            "vocoder" => "has no voice on its modulator, or its inputs could not be measured: it plays from its take.",
            "normalize" => "needs the level of its whole input, which could not be measured: it plays from its take.",
            _ => null,
        };
    }

    /// <summary>
    /// How long a block of this type remembers its input, in frames: the pre-roll that warms its state up after a seek (W66), at most two seconds.
    /// 0 for a block whose sound at a frame needs only that frame (a gain, a pan, a fade).
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="sampleRate">The rate.</param>
    /// <returns>The frames.</returns>
    public static int MemoryOf(string blockType, Func<string, string> text, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        int Ms(int ms) => (int)Math.Min(2L * sampleRate, (long)ms * sampleRate / 1000);
        int Read(string name, int fallback) => AudioEffects.Read(T(name), fallback);
        static int Echoes(int feedback) => feedback <= 0 ? 1 : (int)Math.Ceiling(Math.Log(0.001) / Math.Log(Math.Min(90, feedback) / 100.0)) + 1;
        return blockType switch
        {
            "delay" => T("sync").Length > 0 && T("sync") != "off" ? Ms(2000) : Ms(Math.Clamp(Read("time", 250), 1, 2000) * Echoes(Math.Clamp(Read("feedback", 35), 0, 90))),
            "reverb" => Ms(2000),
            "flanger" => Ms(20 * Echoes(Math.Clamp(Read("feedback", 50), 0, 90))),
            "chorus" => Ms(40),
            "compressor" or "gate" or "deesser" or "limiter" or "master" => Ms(Math.Clamp(Read("attack", 10), 0, 500) + Math.Clamp(Read("hold", 0), 0, 1000)
                + Math.Clamp(Read("release", 150), 0, 2000) + 20),
            "eq" or "peq" or "filter" or "distortion" or "phaser" => Ms(50),
            "pitch" => Ms(50),
            "scratch" => Ms(1000),   // reads back to the start of its step (a twelfth of a bar)
            "shift" => T("beats").Trim('0', '.', '-', '+').Length > 0 ? Ms(2000) : Ms((int)Math.Min(2000, Math.Ceiling(Math.Max(0, ExtraEffect.NumberOf(T("seconds"), 0) * 1000)) + 1)),
            "denoise" => Math.Min(2 * sampleRate, (2 * DenoiseRenderer.N) + (32 * DenoiseRenderer.Hop)),   // a frame, and the slow fall of its gains
            "convolution" => Math.Min(2 * sampleRate, (2 * ConvolutionBlockBound(text, sampleRate)) + Ms((int)Math.Clamp(ExtraEffect.NumberOf(T("predelay"), 0), 0, 500))),
            "vocoder" => Ms((10 * (int)Math.Clamp(ExtraEffect.NumberOf(T("release"), 70), 1, 2000)) + 100),   // the band followers fall with the release
            _ => 0,
        };
    }

    /// <summary>The analysis a normalize needs, measured once on the take of its input (W30): the peak and the integrated loudness.</summary>
    /// <param name="input">The channels of the input take (one for a mono take).</param>
    /// <param name="rate">The rate of the take.</param>
    /// <returns>The analysis.</returns>
    public static NormalizeAnalysis Analyse(short[][] input, int rate)
    {
        ArgumentNullException.ThrowIfNull(input);
        bool stereo = input.Length > 1;
        double peak = NormalizeRenderer.PeakOf(input[0], input[^1], stereo);
        return new NormalizeAnalysis(peak, Loudness.IntegratedLufs(stereo ? [input[0], input[1]] : [input[0]], rate));
    }

    /// <summary>
    /// The normalize as a live gain from a cached analysis of its input's take (W30): the engine's one gain, applied and rounded per sample. Exact while the
    /// blocks below it play as they were built; when one of them changes live, the gain is the one of the take until the next Listen.
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="analysis">The analysis of its input.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="timing">Where the take sits (for the rate rule of W62), or null.</param>
    /// <returns>The effect.</returns>
    public static IStreamingEffect Normalize(Func<string, string> text, NormalizeAnalysis analysis, int channels, StreamTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(analysis);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (T("enabled") == "off") return new PassStream("normalize");
        double g = NormalizeRenderer.GainOf(
            analysis.Peak, () => analysis.Lufs, T("mode"), ExtraEffect.NumberOf(T("peak"), -1), ExtraEffect.NumberOf(T("loudness"), -18), ExtraEffect.NumberOf(T("max_gain"), 48));
        IStreamingEffect made = new NormalizeStream(g, Math.Clamp(channels, 1, 2));
        return timing is not null && timing.DeviceRate != timing.SongRate ? new OffRateStream(made) : made;
    }

    /// <summary>
    /// The mix of an effect: a plain percent, or the engine's automated mix (W59), where the effect runs fully wet (mix 100) and dry and wet are blended per
    /// sample by the percent of the curve. False when the automated text cannot be followed live.
    /// </summary>
    private static bool MixOf(string text, int fallback, StreamTiming? timing, out int mix, out LiveCurve? curve)
    {
        curve = null;
        mix = Math.Clamp(Ample.Language.Decibels.Hundredths(text, fallback * 100), 0, 10000);   // hundredths of a percent
        if (!Automation.Is(text)) return true;
        curve = LiveCurve.OfMix(text, timing);
        mix = 10000;
        return curve is not null;
    }

    /// <summary>
    /// The chorus and the flanger as the engine's modulated delay: a triangle swings the delay around its base (the take frame drives it, so the swing is where the
    /// song is), the sound between two delayed samples is interpolated in 1/256, with feedback through the second ring; the chorus's right side is a quarter period ahead.
    /// </summary>
    private sealed class ModDelayStream : IStreamingEffect
    {
        private readonly bool off;
        private readonly long baseSamples;
        private readonly long depth;
        private readonly int period;
        private readonly int feedback;
        private readonly int mix;
        private readonly int channels;
        private readonly bool rightAhead;
        private readonly int size;
        private readonly int[][] xs;
        private readonly int[][] ws;

        public ModDelayStream(string type, bool off, int rate, int baseMs, int depthMs, int periodMs, int feedback, int mix, int channels, bool rightAhead)
        {
            BlockType = type;
            this.off = off;
            period = Math.Max(2, Ample.Language.Fine.Samples(periodMs, rate));   // hundredths of a ms
            baseSamples = (long)baseMs * rate / 1000;
            depth = Ample.Language.Fine.Samples(depthMs, rate);
            this.feedback = feedback;
            this.mix = mix;
            this.channels = channels;
            this.rightAhead = rightAhead;
            size = (int)(baseSamples + depth) + 4;
            xs = [new int[size], new int[size]];
            ws = [new int[size], new int[size]];
        }

        private long take;

        public LiveCurve? MixCurve { get; init; }

        public StreamTiming? Timing { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        // the percent of an automated mix at a frame of the take, or -1 when the mix is a plain number
        private int MixAt(long frame) => MixCurve is { } m && Timing is { } t ? m.At(t.SongSample(frame)) : -1;

        public string BlockType { get; }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                long i = first + f;
                int p = MixAt(i), slot = (int)(i % size);
                for (int ch = 0; ch < channels; ch++)
                {
                    int at = (f * channels) + ch, x = interleaved[at];
                    long offset = rightAhead && ch == 1 ? (long)period / 4 : 0;
                    long modulation = ((AudioEffects.Triangle(i + offset, period) - 16384L) * depth * 256) >> 14;
                    long delayQ8 = Math.Max(2 * 256, (baseSamples * 256) + modulation);
                    long position = (i * 256) - delayQ8;
                    long delayed = 0;
                    xs[ch][slot] = x;
                    if (position >= 0)
                    {
                        long index = position >> 8;
                        int frac = (int)(position & 255);
                        int[] source = feedback > 0 ? ws[ch] : xs[ch];
                        delayed = ((source[(int)(index % size)] * (long)(256 - frac)) + (source[(int)((index + 1) % size)] * (long)frac)) >> 8;
                    }

                    ws[ch][slot] = (int)(x + (delayed * feedback / 10000));
                    int y = (int)(((long)x * (10000 - mix) / 10000) + (delayed * mix / 10000));
                    interleaved[at] = p < 0 ? FixedAudio.Clip(y) : Blend(x, y, p);
                }
            }
        }

        public void Reset()
        {
            take = 0;
            foreach (int[] r in xs) Array.Clear(r);
            foreach (int[] r in ws) Array.Clear(r);
        }
    }

    /// <summary>The phaser: a chain of first-order all-passes whose coefficient a triangle swings (driven by the take frame), mixed with the dry sound; state per channel.</summary>
    private sealed class PhaserStream(bool off, int stages, int period, int mix, int channels) : IStreamingEffect
    {
        private readonly long[][] x1 = [new long[stages], new long[stages]];
        private readonly long[][] y1 = [new long[stages], new long[stages]];

        private long take;

        public LiveCurve? MixCurve { get; init; }

        public StreamTiming? Timing { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        // the percent of an automated mix at a frame of the take, or -1 when the mix is a plain number
        private int MixAt(long frame) => MixCurve is { } m && Timing is { } t ? m.At(t.SongSample(frame)) : -1;

        public string BlockType => "phaser";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                long i = first + f;
                int p = MixAt(i);
                long a = 3277 + (AudioEffects.Triangle(i, period) * 26000L >> 15);
                for (int ch = 0; ch < channels; ch++)
                {
                    int at = (f * channels) + ch, x = interleaved[at];
                    long v = x;
                    for (int s = 0; s < stages; s++)
                    {
                        long o = (-a * v >> 15) + x1[ch][s] + (a * y1[ch][s] >> 15);
                        x1[ch][s] = v;
                        y1[ch][s] = o;
                        v = o;
                    }

                    int y = (int)(((long)x * (10000 - mix) / 10000) + (v * mix / 10000));
                    interleaved[at] = p < 0 ? FixedAudio.Clip(y) : Blend(x, y, p);
                }
            }
        }

        public void Reset()
        {
            take = 0;
            foreach (long[] r in x1) Array.Clear(r);
            foreach (long[] r in y1) Array.Clear(r);
        }
    }

    /// <summary>
    /// The tremolo (and auto-pan) as the engine computes it in doubles: the low-frequency wave at the song sample (a sine, triangle, square or a gate pattern),
    /// one gain for both sides or opposite gains for the auto-pan, rounded and clipped per sample.
    /// </summary>
    private sealed class TremoloStream(bool off, bool pan, double depth, double hz, double phase0, string shape, string pattern, double stepLength, int channels, StreamTiming timing)
        : IStreamingEffect
    {
        private long take;

        public string BlockType => "tremolo";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            int rate = timing.SongRate;
            for (int f = 0; f < frames; f++)
            {
                long song = timing.SongSample(first + f);
                double t = (song * hz / rate) + phase0;
                double frac = t - Math.Floor(t);
                double lfo = shape == "gate" ? TremoloRenderer.GateLevel(pattern, song, stepLength, rate) : shape switch
                {
                    "triangle" => (4 * Math.Abs(frac - 0.5)) - 1,
                    "square" => frac < 0.5 ? 1 : -1,
                    _ => EngineMath.Sin(2 * Math.PI * frac),
                };
                double up = 1 - (depth * (1 - lfo) / 2);
                int i = f * channels;
                if (pan && channels > 1)
                {
                    double right = 1 - (depth * (1 + lfo) / 2);
                    interleaved[i] = FixedAudio.Clip((long)Math.Round(interleaved[i] * up));
                    interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(interleaved[i + 1] * right));
                }
                else
                {
                    for (int ch = 0; ch < channels; ch++) interleaved[i + ch] = FixedAudio.Clip((long)Math.Round(interleaved[i + ch] * up));
                }
            }
        }

        public void Reset() => take = 0;
    }

    /// <summary>
    /// The filter on the engine's other path: a cutoff per sample (a curve and/or the tempo-synced wobble, both at the song sample) through the two one-pole stages,
    /// or through the two-pole state-variable filter (resonance, band pass, notch) in one to four passes; state per channel and pass.
    /// </summary>
    private sealed class FilterSweepStream : IStreamingEffect
    {
        private readonly int hz;
        private readonly LiveCurve? cutoffs;
        private readonly int shape;
        private readonly bool high;
        private readonly int passes;
        private readonly LiveCurve? resonances;
        private readonly double lfoCycles;
        private readonly double lfoDepth;
        private readonly string lfoShape;
        private readonly int rate;
        private readonly int channels;
        private readonly StreamTiming? timing;
        private readonly bool resonant;
        private readonly double[][] ic1;
        private readonly double[][] ic2;
        private readonly long[] first = new long[2];
        private readonly long[] second = new long[2];
        private readonly long[] inFirst = new long[2];
        private readonly long[] inSecond = new long[2];
        private double k;
        private int lastResonance = -1;
        private int last = -1;
        private long a;
        private long take;

        public int Fine { get; init; }

        public FilterSweepStream(
            int hz, LiveCurve? cutoffs, int shape, bool high, int passes, double resonance, LiveCurve? resonances, double lfoCycles, double lfoDepth, string lfoShape, int rate,
            int channels, StreamTiming? timing)
        {
            this.hz = hz;
            this.cutoffs = cutoffs;
            this.shape = shape;
            this.high = high;
            this.passes = passes;
            this.resonances = resonances;
            this.lfoCycles = lfoCycles;
            this.lfoDepth = lfoDepth;
            this.lfoShape = lfoShape;
            this.rate = rate;
            this.channels = channels;
            this.timing = timing;
            resonant = resonance > 0 || resonances is not null || shape >= Engine.ResonantFilter.BandPass || passes > 1;
            k = 1 / Engine.ResonantFilter.QOf(resonance);
            ic1 = [new double[passes], new double[passes]];
            ic2 = [new double[passes], new double[passes]];
        }

        public string BlockType => "filter";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long start = take;
            take += frames;
            for (int f = 0; f < frames; f++)
            {
                long song = timing?.SongSample(start + f) ?? (start + f);
                int cutoff = cutoffs?.At(song) ?? hz;
                if (lfoCycles > 0)
                {
                    // the cutoff is the lowest point of the swing; the wave lifts it by up to lfo_depth octaves
                    double cycle = (song / (double)timing!.SamplesPerBar * lfoCycles) % 1.0;
                    double wave = lfoShape switch
                    {
                        "triangle" => cycle < 0.5 ? cycle * 2 : 2 - (cycle * 2),
                        "saw" => cycle,
                        "square" => cycle < 0.5 ? 0 : 1,
                        _ => 0.5 - (0.5 * EngineMath.Cos(2 * Math.PI * cycle)),
                    };
                    cutoff = AudioEffects.Swung(cutoff, EngineMath.Pow(2, lfoDepth * wave));
                }

                if (resonant)
                {
                    Resonant(interleaved, f, cutoff, song);
                    continue;
                }

                if (cutoff != last)
                {
                    last = cutoff;
                    a = AudioEffects.CutoffCoefficientCenti(high ? AudioEffects.HighPairCenti(cutoff) : AudioEffects.PairCenti(cutoff, rate), rate);
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    if (high)
                    {
                        long stage = AudioEffects.HighPassStep(x, a, ref inFirst[ch], ref first[ch], Fine);
                        interleaved[i] = FixedAudio.Clip((int)AudioEffects.HighPassStep(stage, a, ref inSecond[ch], ref second[ch], Fine));
                    }
                    else
                    {
                        first[ch] += a * (((long)x << Fine) - first[ch]) >> 15;
                        second[ch] += a * ((AudioEffects.Rounded(first[ch], Fine) << Fine) - second[ch]) >> 15;
                        interleaved[i] = FixedAudio.Clip((int)AudioEffects.Rounded(second[ch], Fine));
                    }
                }
            }
        }

        public void Reset()
        {
            take = 0;
            last = -1;
            foreach (double[] r in ic1) Array.Clear(r);
            foreach (double[] r in ic2) Array.Clear(r);
            Array.Clear(first);
            Array.Clear(second);
            Array.Clear(inFirst);
            Array.Clear(inSecond);
        }

        private void Resonant(Span<int> interleaved, int f, int cutoff, long song)
        {
            if (resonances is not null)
            {
                int percent = resonances.At(song);
                if (percent != lastResonance)
                {
                    lastResonance = percent;
                    k = 1 / Engine.ResonantFilter.QOf(percent / 100.0);   // hundredths
                }
            }

            double g = EngineMath.Tan(Math.PI * Math.Min(cutoff / 100.0, rate * 0.45) / rate);
            double a1 = 1 / (1 + (g * (g + k))), a2 = g * a1, a3 = g * a2;
            for (int ch = 0; ch < channels; ch++)
            {
                int i = (f * channels) + ch, x = interleaved[i];
                for (int p = 0; p < passes; p++)
                {
                    double v3 = x - ic2[ch][p], v1 = (a1 * ic1[ch][p]) + (a2 * v3), v2 = ic2[ch][p] + (a2 * ic1[ch][p]) + (a3 * v3);
                    ic1[ch][p] = (2 * v1) - ic1[ch][p];
                    ic2[ch][p] = (2 * v2) - ic2[ch][p];
                    double o = shape switch
                    {
                        Engine.ResonantFilter.HighPass => x - (k * v1) - v2,
                        Engine.ResonantFilter.BandPass => k * v1,
                        Engine.ResonantFilter.Notch => x - (k * v1),
                        _ => v2,
                    };
                    x = (int)Math.Clamp(Math.Round(o), int.MinValue / 2, int.MaxValue / 2);
                }

                interleaved[i] = FixedAudio.Clip(x);
            }
        }
    }

    /// <summary>The parametric eq: its active bands as biquads in a row, in doubles as the engine, state per channel and band.</summary>
    private sealed class PeqStream((double B0, double B1, double B2, double A1, double A2)[] bands, int channels) : IStreamingEffect
    {
        private readonly double[][] state = [new double[bands.Length * 4], new double[bands.Length * 4]];

        public string BlockType => "peq";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (bands.Length == 0) return;
            for (int f = 0; f < frames; f++)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double v = interleaved[i];
                    double[] s = state[ch];
                    for (int n = 0; n < bands.Length; n++)
                    {
                        (double b0, double b1, double b2, double a1, double a2) = bands[n];
                        int at = n * 4;
                        double o = (b0 * v) + (b1 * s[at]) + (b2 * s[at + 1]) - (a1 * s[at + 2]) - (a2 * s[at + 3]);
                        s[at + 1] = s[at];
                        s[at] = v;
                        s[at + 3] = s[at + 2];
                        s[at + 2] = o;
                        v = o;
                    }

                    interleaved[i] = FixedAudio.Clip((long)Math.Round(v));
                }
            }
        }

        public void Reset()
        {
            foreach (double[] s in state) Array.Clear(s);
        }
    }

    /// <summary>
    /// The look-ahead limiter (W54) as the engine computes it, one sample at a time: the gain each sample needs (with the release), its minimum over the last
    /// look-ahead + 1 samples (a monotonic queue) and the mean of the last look-ahead minima; the output is the input of look-ahead samples ago times that gain,
    /// so the twin has a latency of look-ahead frames (the chain runs the take that far ahead and drops its first frames).
    /// </summary>
    private sealed class LimiterStream : IStreamingEffect
    {
        private readonly bool off;
        private readonly long ceiling;
        private readonly int look;
        private readonly int release;
        private readonly int channels;
        private readonly long[] queueIndex;
        private readonly long[] queueNeed;
        private readonly long[] floors;
        private readonly int[][] delayed;
        private long head;
        private long tail;
        private long previous = 32768;
        private long sum;
        private long t;

        public LimiterStream(bool off, long ceiling, int look, int release, int channels)
        {
            this.off = off;
            this.ceiling = ceiling;
            this.look = look;
            this.release = release;
            this.channels = channels;
            queueIndex = new long[look + 2];
            queueNeed = new long[look + 2];
            floors = new long[look];
            delayed = [new int[look + 1], new int[look + 1]];
        }

        public string BlockType => "limiter";

        public bool Exact => true;

        public int LatencyFrames => off ? 0 : look;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            int size = look + 2;
            for (int f = 0; f < frames; f++, t++)
            {
                int at = f * channels;
                long level = 0;
                for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((long)interleaved[at + ch]));
                long wanted = level > ceiling ? ceiling * 32768 / level : 32768;
                previous = wanted < previous ? wanted : Math.Min(wanted, previous + Math.Max(1, (32768 - previous) / release));
                while (tail > head && queueNeed[(int)((tail - 1) % size)] >= previous) tail--;
                queueIndex[(int)(tail % size)] = t;
                queueNeed[(int)(tail % size)] = previous;
                tail++;
                while (queueIndex[(int)(head % size)] < t - look) head++;
                long floor = queueNeed[(int)(head % size)];
                int slot = (int)(t % look);
                if (t >= look) sum -= floors[slot];
                floors[slot] = floor;
                sum += floor;
                long gain = sum / look;   // the mean of the minima of the samples after the one that comes out now
                int write = (int)(t % (look + 1)), read = (int)((t + 1) % (look + 1));   // read: the input of look samples ago
                for (int ch = 0; ch < channels; ch++)
                {
                    int x = interleaved[at + ch];
                    delayed[ch][write] = x;
                    interleaved[at + ch] = t >= look ? FixedAudio.Clip((int)((long)delayed[ch][read] * gain >> 15)) : 0;
                }
            }
        }

        public void Reset()
        {
            head = tail = 0;
            previous = 32768;
            sum = 0;
            t = 0;
            Array.Clear(floors);
            foreach (int[] d in delayed) Array.Clear(d);
        }
    }

    /// <summary>
    /// The duck: on every step of the pattern marked x the gain dips to the depth over about 4 ms and comes back over the release, the lowest dip wins where they
    /// overlap; the grid counts from the take's first frame, as the engine's.
    /// </summary>
    private sealed class DuckStream(bool off, int floor, int attack, int release, int stepLength, string pattern, int channels) : IStreamingEffect, IGainReductionMeter
    {
        private long take;
        private int lastGain = 32768;

        public int LastGainQ15 => Volatile.Read(ref lastGain);

        public string BlockType => "duck";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            int lowest = 32768;
            for (int f = 0; f < frames; f++)
            {
                long at = first + f;
                int gain = 32768;
                for (long step = Math.Max(0, (at - release + 1 + stepLength - 1) / stepLength); step * stepLength <= at; step++)
                {
                    if (pattern[(int)(step % pattern.Length)] != 'x') continue;
                    long i = at - (step * stepLength);
                    if (i >= release) continue;
                    int g = i < attack
                        ? 32768 - (int)((long)(32768 - floor) * i / attack)
                        : floor + (int)((long)(32768 - floor) * (i - attack) / Math.Max(1, release - attack));
                    if (g < gain) gain = g;
                }

                if (gain < lowest) lowest = gain;
                for (int ch = 0; ch < channels; ch++)
                {
                    int x = (f * channels) + ch;
                    interleaved[x] = FixedAudio.Clip((long)interleaved[x] * gain >> 15);
                }
            }

            Volatile.Write(ref lastGain, lowest);   // the live meter of the panel
        }

        public void Reset() => take = 0;
    }

    // Z87: the splitter as the engine writes it (SplitterRenderer, ChannelMode): left and right are one channel of its input as a mono take (a mono
    // input gives the same on both), its sound is its input, summed to mono (the integer mean, as ChannelMode) with channels mono; stereo only copies a
    // mono sound into two equal channels, which the chain already plays
    private static IStreamingEffect? Splitter(Func<string, string> text, int channels, bool monoInput, string? output)
    {
        ArgumentNullException.ThrowIfNull(text);
        int c = Math.Clamp(channels, 1, 2);
        string mode = (text("channels") ?? string.Empty).Trim().Trim('"');
        return output switch
        {
            "left" => c == 1 || monoInput ? new PassStream("splitter") : new ChannelStream(0),
            "right" => c == 1 || monoInput ? new PassStream("splitter") : new ChannelStream(1),
            null or "audio" => mode == "mono" && c == 2 && !monoInput ? new ChannelStream(-1) : new PassStream("splitter"),
            _ => null,
        };
    }

    /// <summary>
    /// One channel of a stereo input on both sides (Z87: a splitter's left with 0, its right with 1), or with -1 the engine's mono sum of the two
    /// (<c>(left + right) / 2</c>, truncated as ChannelMode divides): exact at any rate, the samples are only moved.
    /// </summary>
    private sealed class ChannelStream(int pick) : IStreamingEffect
    {
        public string BlockType => "splitter";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int l = interleaved[2 * f], r = interleaved[(2 * f) + 1];
                int v = pick switch { 0 => l, 1 => r, _ => (l + r) / 2 };
                interleaved[2 * f] = v;
                interleaved[(2 * f) + 1] = v;
            }
        }

        public void Reset()
        {
        }
    }

    /// <summary>A block that leaves its input as it is for these parameters (a meter, a pitch of 0, a speed of 100, a block that is off): exact at any rate.</summary>
    private sealed class PassStream(string blockType) : IStreamingEffect
    {
        public string BlockType => blockType;

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }

    /// <summary>The fade block: the fade engine's amount (Q15) at the song sample, both sides, truncated as the engine divides.</summary>
    private sealed class FadeStream(LiveCurve amount, StreamTiming timing, int channels) : IStreamingEffect
    {
        private long take;

        public string BlockType => "fade";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            for (int f = 0; f < frames; f++)
            {
                long a = amount.At(timing.SongSample(first + f));
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    interleaved[i] = FixedAudio.Clip(interleaved[i] * a / 32768);
                }
            }
        }

        public void Reset() => take = 0;
    }

    /// <summary>The normalize with its gain from a cached analysis (W30): each sample times the gain, rounded as the engine rounds.</summary>
    private sealed class NormalizeStream(double gain, int channels) : IStreamingEffect
    {
        public string BlockType => "normalize";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            for (int i = 0; i < frames * channels; i++) interleaved[i] = FixedAudio.Clip((long)Math.Round(interleaved[i] * gain));
        }

        public void Reset()
        {
        }
    }

    /// <summary>
    /// An approximation of the pitch shift (W11, W29): the classic delay-line shifter, two read heads half a window apart that glide through a 40 ms window at the
    /// pitch ratio, each faded by a triangle so their sum is constant. The engine's shift (granular, wsola, voice) stretches the whole input first, so this is
    /// never its samples; it keeps the pitch, the level and the timing within about half a window. Marked not exact.
    /// </summary>
    private sealed class PitchApproxStream : IStreamingEffect
    {
        private readonly int window;
        private readonly int size;
        private readonly double step;
        private readonly int channels;
        private readonly int[][] ring;
        private long written;
        private double delay;
        private long take;
        private int lastCents;
        private double lastStep;

        public PitchApproxStream(int cents, int rate, int channels)
        {
            window = Math.Max(64, rate * 40 / 1000);
            size = window + 4;
            step = 1 - Math.Pow(2, cents / 1200.0);   // how much the delay changes per sample: a higher pitch reads faster, so the delay shrinks
            this.channels = channels;
            ring = [new int[size], new int[size]];
            delay = window / 2.0;
        }

        public string BlockType => "pitch";

        public bool Exact => false;

        public int LatencyFrames => window / 2;

        // W34: a pitch curve (cents per song sample); the speed of the heads follows it
        public LiveCurve? Curve { get; init; }

        public StreamTiming? Timing { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++, take++)
            {
                int slot = (int)(written % size);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch];
                double d1 = delay, d2 = (delay + (window / 2.0)) % window;
                double g1 = 1 - Math.Abs((2 * d1 / window) - 1), g2 = 1 - Math.Abs((2 * d2 / window) - 1);
                for (int ch = 0; ch < channels; ch++)
                {
                    double y = (Tap(ring[ch], d1) * g1) + (Tap(ring[ch], d2) * g2);
                    interleaved[(f * channels) + ch] = FixedAudio.Clip((long)Math.Round(y));
                }

                written++;
                delay += StepAt(take);
                if (delay < 0) delay += window;
                else if (delay >= window) delay -= window;
            }
        }

        // how much the delay changes at a take frame: the constant step, or the step of the curve's cents there (computed again only when they change)
        private double StepAt(long frame)
        {
            if (Curve is not { } curve || Timing is not { } timing) return step;
            int cents = curve.At(timing.SongSample(frame));
            if (cents != lastCents)
            {
                lastCents = cents;
                lastStep = 1 - Math.Pow(2, cents / 1200.0);
            }

            return lastStep;
        }

        // the sound d samples ago, read between two samples (nothing before the first one written)
        private double Tap(int[] r, double d)
        {
            double at = written - d;
            if (at < 0) return 0;
            long whole = (long)at;
            double frac = at - whole;
            int a = r[(int)(whole % size)];
            int b = whole + 1 <= written ? r[(int)((whole + 1) % size)] : a;
            return a + ((b - a) * frac);
        }

        public void Reset()
        {
            written = 0;
            delay = window / 2.0;
            foreach (int[] r in ring) Array.Clear(r);
        }
    }

    /// <summary>
    /// A twin at a device rate other than the song's (W62): the same arithmetic on the resampled take, so close to the resampled build but not equal to it;
    /// it says so. The measured residuals are in plan/pulse/fuse-dsp-types.md.
    /// </summary>
    private sealed class OffRateStream(IStreamingEffect inner) : IKeyedStreamingEffect
    {
        public string BlockType => inner.BlockType;

        public bool Exact => false;

        public int LatencyFrames => inner.LatencyFrames;

        public void Process(Span<int> interleaved, int frames) => inner.Process(interleaved, frames);

        public void Process(Span<int> interleaved, int frames, long takeFrame) => inner.Process(interleaved, frames, takeFrame);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            if (inner is IKeyedStreamingEffect keyed) keyed.Process(interleaved, key, frames, takeFrame);
            else inner.Process(interleaved, frames, takeFrame);
        }

        public void Reset() => inner.Reset();
    }

    // the engine's blend of an automated mix (Effect.Blend), clipped where the engine writes the take
    private static int Blend(int dry, int wet, int percent) => FixedAudio.Clip((int)((((long)dry * (10000 - percent)) + ((long)wet * percent)) / 10000));

    /// <summary>The pan: one gain per side (Q15), from the equal-power table for a mono input or as a balance for a stereo one.</summary>
    private sealed class PanStream(bool off, int left, int right, int channels) : IStreamingEffect
    {
        private long at;

        public (LiveCurve Left, LiveCurve Right)? Curves { get; init; }

        public StreamTiming? Timing { get; init; }

        public string BlockType => "pan";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            at = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long start = at;
            at += frames;
            if (off || channels < 2) return;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2, l = left, r = right;
                if (Curves is { } c && Timing is { } t)
                {
                    long song = t.SongSample(start + f);
                    l = c.Left.At(song);
                    r = c.Right.At(song);
                }

                interleaved[i] = FixedAudio.Clip(PanTable.Apply(interleaved[i], l));
                interleaved[i + 1] = FixedAudio.Clip(PanTable.Apply(interleaved[i + 1], r));
            }
        }

        public void Reset() => at = 0;
    }

    /// <summary>The compressor linked over the channels (the louder one leads), as the engine runs it without a key: the envelope carries over between buffers.</summary>
    private sealed class CompressorStream(bool off, long threshold, int ratio, int attack, int release, int makeup, int channels) : IKeyedStreamingEffect, IGainReductionMeter
    {
        private readonly long[] keyLow = new long[2];
        private long follow;
        private long take;
        private int lastGain = 32768;

        public int LastGainQ15 => Volatile.Read(ref lastGain);

        public int Fine { get; init; }

        public LiveCurve? Thresholds { get; init; }

        public StreamTiming? Timing { get; init; }

        // the one-pole low pass whose rest (the key above keyFilter Hz) drives the detector; 0: the whole key
        public long KeyFilter { get; init; }

        public string BlockType => "compressor";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames) => Run(interleaved, default, frames);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            take = takeFrame;
            Run(interleaved, key, frames);
        }

        public void Reset()
        {
            follow = 0;
            take = 0;
            Array.Clear(keyLow);
        }

        private void Run(Span<int> interleaved, ReadOnlySpan<int> key, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            long lowest = 32768;
            bool keyed = key.Length >= frames * channels;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                long level = 0;
                if (keyed)
                {
                    // the key's louder channel (after the key filter), as the engine's sidechain
                    for (int ch = 0; ch < channels; ch++)
                    {
                        int k = key[at + ch];
                        if (KeyFilter > 0)
                        {
                            keyLow[ch] += KeyFilter * (k - keyLow[ch]) >> 15;
                            k -= (int)keyLow[ch];
                        }

                        level = Math.Max(level, Math.Abs(k));
                    }
                }
                else
                {
                    for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((long)interleaved[at + ch]));
                }

                follow += ((level << Fine) - follow) / ((level << Fine) > follow ? attack : release);
                long env = follow >> Fine;
                long gain = 32768;
                long limit = Thresholds is { } t && Timing is { } timing ? t.At(timing.SongSample(first + f)) : threshold;
                if (env > limit && env > 0) gain = (limit + ((env - limit) * 100 / ratio)) * 32768 / env;
                if (gain < lowest) lowest = gain;
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = FixedAudio.Clip((int)((((long)interleaved[at + ch] * gain) >> 15) * makeup >> 15));
            }

            Volatile.Write(ref lastGain, (int)Math.Max(0, lowest));   // the live meter of the panel: the true reduction, not in minus out
        }
    }

    /// <summary>The de-esser: the part above the frequency (the input minus a one-pole low pass) is compressed, linked, and added back; filter and envelope carry over.</summary>
    private sealed class DeEssStream(bool off, long a, long threshold, int ratio, int attack, int release, int channels) : IStreamingEffect
    {
        private readonly long[] low = new long[2];
        private readonly int[] lows = new int[2];
        private long follow;

        public int Fine { get; init; }

        public string BlockType => "deesser";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                long level = 0;
                for (int ch = 0; ch < channels; ch++)
                {
                    int x = interleaved[at + ch];
                    low[ch] += a * (x - low[ch]) >> 15;
                    lows[ch] = (int)low[ch];
                    level = Math.Max(level, Math.Abs((long)x - lows[ch]));
                }

                follow += ((level << Fine) - follow) / ((level << Fine) > follow ? attack : release);
                long env = follow >> Fine;
                long gain = 32768;
                if (env > threshold && env > 0) gain = (threshold + ((env - threshold) * 100 / ratio)) * 32768 / env;
                for (int ch = 0; ch < channels; ch++)
                {
                    long high = interleaved[at + ch] - lows[ch];
                    interleaved[at + ch] = FixedAudio.Clip((int)(lows[ch] + (high * gain >> 15)));
                }
            }
        }

        public void Reset()
        {
            follow = 0;
            Array.Clear(low);
            Array.Clear(lows);
        }
    }

    /// <summary>
    /// The room in the way of Freeverb as the engine builds it: the lows taken out (160 Hz), eight damped combs in parallel and four all-passes in a row, per channel;
    /// the right channel's rings are a little longer (also for a mono input: the engine gives a mono source a stereo tail).
    /// </summary>
    private sealed class ReverbStream : IStreamingEffect
    {
        private static readonly int[] CombBase = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
        private static readonly int[] AllPassBase = [556, 441, 341, 225];
        private const long Damping = 9830;
        private readonly bool off;
        private readonly int mix;
        private readonly int channels;
        private readonly long feedback;
        private readonly long gain;
        private readonly long lowCoefficient;
        private readonly long[][][] combs;
        private readonly long[][] stores;
        private readonly int[][] combAt;
        private readonly long[][][] passes;
        private readonly int[][] passAt;
        private readonly long[] low = new long[2];

        public ReverbStream(bool off, int size, int decay, int mix, int rate, int channels)
        {
            this.off = off;
            this.mix = mix;
            this.channels = channels;
            feedback = 22938 + (9175L * decay / 9500);
            double g = feedback / 32768.0;
            gain = (long)Math.Round(32768 * Math.Sqrt(0.5 * (1 - (g * g)) / CombBase.Length));
            lowCoefficient = AudioEffects.CutoffCoefficient(160, rate);
            combs = new long[2][][];
            passes = new long[2][][];
            stores = [new long[CombBase.Length], new long[CombBase.Length]];
            combAt = [new int[CombBase.Length], new int[CombBase.Length]];
            passAt = [new int[AllPassBase.Length], new int[AllPassBase.Length]];
            for (int side = 0; side < 2; side++)
            {
                int spread = side == 1 ? 23 : 0;
                combs[side] = [.. CombBase.Select(b => new long[(int)Math.Max(1, (long)(b + spread) * rate * (6000 + size) / (44100L * 11000))])];
                passes[side] = [.. AllPassBase.Select(b => new long[(int)Math.Max(1, (long)(b + spread) * rate / 44100)])];
            }
        }

        private long take;

        public LiveCurve? MixCurve { get; init; }

        public StreamTiming? Timing { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        // the percent of an automated mix at a frame of the take, or -1 when the mix is a plain number
        private int MixAt(long frame) => MixCurve is { } m && Timing is { } t ? m.At(t.SongSample(frame)) : -1;

        public string BlockType => "reverb";

        public int Fine { get; init; }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                int p = MixAt(first + f);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    long raised = (long)x << Fine;
                    low[ch] += lowCoefficient * (raised - low[ch]) >> 15;
                    long feed = (raised - low[ch]) * gain >> 15;
                    long wet = 0;
                    long[][] rings = combs[ch];
                    for (int k = 0; k < rings.Length; k++)
                    {
                        long[] ring = rings[k];
                        int at = combAt[ch][k];
                        long delayed = ring[at];
                        stores[ch][k] = ((delayed * (32768 - Damping)) + (stores[ch][k] * Damping)) >> 15;
                        ring[at] = feed + (stores[ch][k] * feedback >> 15);
                        wet += delayed;
                        combAt[ch][k] = at + 1 == ring.Length ? 0 : at + 1;
                    }

                    long[][] alls = passes[ch];
                    for (int k = 0; k < alls.Length; k++)
                    {
                        long[] ring = alls[k];
                        int at = passAt[ch][k];
                        long delayed = ring[at];
                        long input = wet;
                        wet = delayed - input;
                        ring[at] = input + (delayed >> 1);
                        passAt[ch][k] = at + 1 == ring.Length ? 0 : at + 1;
                    }

                    wet = AudioEffects.Rounded(wet, Fine);
                    interleaved[i] = p < 0 ? FixedAudio.Clip((int)Math.Clamp(x + (wet * mix / 10000), int.MinValue, int.MaxValue)) : Blend(x, (int)Math.Clamp(x + wet, int.MinValue, int.MaxValue), p);
                }
            }
        }

        public void Reset()
        {
            take = 0;
            Array.Clear(low);
            foreach (long[][] side in combs) foreach (long[] r in side) Array.Clear(r);
            foreach (long[][] side in passes) foreach (long[] r in side) Array.Clear(r);
            foreach (long[] st in stores) Array.Clear(st);
            foreach (int[] a in combAt) Array.Clear(a);
            foreach (int[] a in passAt) Array.Clear(a);
        }
    }

    /// <summary>The noise gate, linked over the channels as the engine runs it: the envelope, the hold count and the gain carry over between buffers.</summary>
    private sealed class GateStream(bool off, long threshold, int attack, int hold, int release, int channels) : IStreamingEffect
    {
        private long volume;
        private long follow;
        private int open;

        public int Fine { get; init; }

        public string BlockType => "gate";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                long level = 0;
                for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((long)interleaved[at + ch]));
                long raised = level << Fine;
                follow = raised > follow ? raised : follow - (follow / Math.Max(1, release / 4));
                long env = follow >> Fine;
                if (env > threshold) open = hold;
                else if (open > 0) open--;
                long target = (open > 0 || env > threshold ? 32768L : 0) << Fine;
                volume += target > volume ? Math.Max(1, (target - volume) / attack) : (target - volume) / release;
                volume = Math.Clamp(volume, 0, 32768L << Fine);
                long gain = volume >> Fine;
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = FixedAudio.Clip((int)((long)interleaved[at + ch] * gain >> 15));
            }
        }

        public void Reset()
        {
            volume = 0;
            follow = 0;
            open = 0;
        }
    }

    /// <summary>The plain filter: two one-pole low passes in a row, or two one-pole high passes, with the engine's pair cutoffs; state per channel.</summary>
    private sealed class FilterStream(bool off, bool high, long a, int channels) : IStreamingEffect
    {
        private readonly long[] first = new long[2];
        private readonly long[] second = new long[2];
        private readonly long[] inFirst = new long[2];
        private readonly long[] inSecond = new long[2];

        public string BlockType => "filter";

        public int Fine { get; init; }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    if (high)
                    {
                        long stage = AudioEffects.HighPassStep(x, a, ref inFirst[ch], ref first[ch], Fine);
                        interleaved[i] = FixedAudio.Clip((int)AudioEffects.HighPassStep(stage, a, ref inSecond[ch], ref second[ch], Fine));
                    }
                    else
                    {
                        first[ch] += a * (((long)x << Fine) - first[ch]) >> 15;
                        second[ch] += a * ((AudioEffects.Rounded(first[ch], Fine) << Fine) - second[ch]) >> 15;
                        interleaved[i] = FixedAudio.Clip((int)AudioEffects.Rounded(second[ch], Fine));
                    }
                }
            }
        }

        public void Reset()
        {
            Array.Clear(first);
            Array.Clear(second);
            Array.Clear(inFirst);
            Array.Clear(inSecond);
        }
    }

    /// <summary>Mid/side width as the engine computes it: 100 percent leaves the image, 0 folds to mono, 200 doubles the side.</summary>
    private sealed class WidthStream(bool off, int width, int channels) : IStreamingEffect
    {
        public string BlockType => "width";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off || channels < 2) return;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                long mid = (interleaved[i] + (long)interleaved[i + 1]) >> 1;
                long side = (interleaved[i] - (long)interleaved[i + 1]) * width / 20000;
                interleaved[i] = FixedAudio.Clip(mid + side);
                interleaved[i + 1] = FixedAudio.Clip(mid - side);
            }
        }

        public void Reset()
        {
        }
    }

    /// <summary>The bitcrusher: fewer bits and a held sample every <c>downsample</c> samples counted from the start of the take, blended by mix.</summary>
    private sealed class CrushStream(bool off, int bits, int hold, int mix, int channels) : IStreamingEffect
    {
        private readonly int[] held = new int[2];

        private long take;

        public LiveCurve? MixCurve { get; init; }

        public StreamTiming? Timing { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        // the percent of an automated mix at a frame of the take, or -1 when the mix is a plain number
        private int MixAt(long frame) => MixCurve is { } m && Timing is { } t ? m.At(t.SongSample(frame)) : -1;

        public string BlockType => "bitcrusher";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            int shift = 16 - bits;
            for (int f = 0; f < frames; f++)
            {
                int p = MixAt(first + f);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    // the hold counts from the take's start (the take frame), so after a seek it holds on the same samples as the build (W66)
                    if ((first + f) % hold == 0) held[ch] = (x >> shift) << shift;
                    interleaved[i] = p < 0 ? FixedAudio.Clip(((long)x * (10000 - mix) / 10000) + ((long)held[ch] * mix / 10000)) : Blend(x, held[ch], p);
                }
            }
        }

        public void Reset()
        {
            take = 0;
            Array.Clear(held);
        }
    }

    /// <summary>The distortion: four shaped points per sample (less aliasing), the tone low-pass, the level, then the dry and wet blend; state per channel.</summary>
    private sealed class DistortionStream(bool off, long gain, bool hard, int level, long tone, int mix, int channels) : IStreamingEffect
    {
        private readonly long[] previous = new long[2];
        private readonly long[] state = new long[2];

        public string BlockType => "distortion";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    long sum = 0;
                    for (int k = 1; k <= 4; k++)
                    {
                        long v = (previous[ch] + ((x - previous[ch]) * k >> 2)) * gain >> 15;
                        sum += hard ? Math.Clamp(v, -32767, 32767) : v * 32767 / (32768 + Math.Abs(v));
                    }

                    previous[ch] = x;
                    int driven = (int)(sum >> 2);
                    state[ch] += tone * (driven - state[ch]) >> 15;
                    int wet = (int)((long)(int)state[ch] * level >> 15);
                    interleaved[i] = FixedAudio.Clip((((long)x * (10000 - mix)) + ((long)wet * mix)) / 10000);
                }
            }
        }

        public void Reset()
        {
            Array.Clear(previous);
            Array.Clear(state);
        }
    }

    /// <summary>The volume block: the gain and the gain per side, as the engine multiplies them.</summary>
    private sealed class GainStream(bool off, int gain, int leftBase, int rightBase, int channels) : IStreamingEffect
    {
        public string BlockType => "volume";

        public bool Exact => true;

        public int LatencyFrames => 0;

        private long at;

        public LiveCurve? Curve { get; init; }

        public StreamTiming? Timing { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            at = takeFrame;
            Process(interleaved, frames);
        }

        /// <summary>Gets a value indicating whether both sides become their mean before the gain (the engine's <c>mono on</c>).</summary>
        public bool Mono { get; init; }

        /// <summary>Gets a value indicating whether the left side is heard (<c>left off</c> writes silence there).</summary>
        public bool LeftOn { get; init; } = true;

        /// <summary>Gets a value indicating whether the right side is heard.</summary>
        public bool RightOn { get; init; } = true;

        /// <summary>Gets the output that is read: -1 the stereo sound, 0 the left output, 1 the right one (a mono file of that side, on both sides of the chain).</summary>
        public int Pick { get; init; } = -1;

        public void Process(Span<int> interleaved, int frames)
        {
            long start = at;
            at += frames;
            if (off)
            {
                // the engine leaves the sound as it is; its left or right output is still one side of it
                if (Pick >= 0 && channels > 1)
                {
                    for (int f = 0; f < frames; f++) interleaved[(2 * f) + 1 - Pick] = interleaved[(2 * f) + Pick];
                }

                return;
            }

            long left = (long)gain * leftBase, right = (long)gain * rightBase;
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                if (Curve is { } curve && Timing is { } t)
                {
                    int g = curve.At(t.SongSample(start + f));
                    left = (long)g * leftBase;
                    right = (long)g * rightBase;
                }

                // the engine's order (VolumeRenderer): the mean of both sides, then each side's gain, a side that is off is silence
                int l = interleaved[i], r = channels > 1 ? interleaved[i + 1] : l;
                if (Mono) l = r = (l + r) / 2;
                int outLeft = LeftOn ? FixedAudio.Clip(l * left / (32768L * 32768)) : 0;
                int outRight = RightOn ? FixedAudio.Clip(r * right / (32768L * 32768)) : 0;
                if (Pick == 0) outRight = outLeft;
                else if (Pick == 1) outLeft = outRight;
                interleaved[i] = outLeft;
                if (channels > 1) interleaved[i + 1] = outRight;
            }
        }

        public void Reset() => at = 0;
    }

    /// <summary>The three-band eq: two one-pole low passes split the sound, each band is scaled (Q15), the state of the poles is kept per channel.</summary>
    private sealed class EqStream(bool off, int low, int mid, int high, long lowCoefficient, long highCoefficient, int channels) : IStreamingEffect
    {
        private readonly long[] a = new long[2];
        private readonly long[] b = new long[2];

        public string BlockType => "eq";

        public int Fine { get; init; }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    a[ch] += lowCoefficient * (((long)x << Fine) - a[ch]) >> 15;
                    b[ch] += highCoefficient * (((long)x << Fine) - b[ch]) >> 15;
                    long bandLow = AudioEffects.Rounded(a[ch], Fine), under = AudioEffects.Rounded(b[ch], Fine), bandMid = under - bandLow, bandHigh = x - under;
                    interleaved[i] = FixedAudio.Clip((bandLow * low + (bandMid * mid) + (bandHigh * high)) >> 15);
                }
            }
        }

        public void Reset()
        {
            Array.Clear(a);
            Array.Clear(b);
        }
    }

    /// <summary>The echo: the input and the echo of a delay length ago, with feedback, added to the dry sound by mix; two rings per channel hold the past.</summary>
    private sealed class DelayStream : IStreamingEffect
    {
        private readonly bool off;
        private readonly int length;
        private readonly int feedback;
        private readonly int mix;
        private readonly int channels;
        private readonly int[][] input;
        private readonly int[][] echo;
        private long at;

        public DelayStream(bool off, int length, int feedback, int mix, int channels)
        {
            this.off = off;
            this.length = length;
            this.feedback = feedback;
            this.mix = mix;
            this.channels = channels;
            input = [new int[length], new int[length]];
            echo = [new int[length], new int[length]];
        }

        private long take;

        public LiveCurve? MixCurve { get; init; }

        public StreamTiming? Timing { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        // the percent of an automated mix at a frame of the take, or -1 when the mix is a plain number
        private int MixAt(long frame) => MixCurve is { } m && Timing is { } t ? m.At(t.SongSample(frame)) : -1;

        public string BlockType => "delay";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            for (int f = 0; f < frames; f++, at++)
            {
                int p = MixAt(first + f);
                int slot = (int)(at % length);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    int e = at >= length ? input[ch][slot] + (int)((long)echo[ch][slot] * feedback / 10000) : 0;   // the ring holds the input and the echo of one delay ago
                    input[ch][slot] = x;
                    echo[ch][slot] = e;
                    interleaved[i] = p < 0 ? FixedAudio.Clip(x + ((long)e * mix / 10000)) : Blend(x, x + e, p);
                }
            }
        }

        public void Reset()
        {
            take = 0;
            at = 0;
            foreach (int[] r in input) Array.Clear(r);
            foreach (int[] r in echo) Array.Clear(r);
        }
    }
}
