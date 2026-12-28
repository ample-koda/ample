using Ample.Audio.Engine;
using Ample.Speech;

namespace Ample.Audio.Streaming;

/// <summary>An effect that can say how much it turned the sound down in the last frames it ran (the compressor, the duck; the live meter of a panel).</summary>
public interface IGainReductionMeter
{
    /// <summary>Gets the lowest gain the effect applied in the last buffer it ran, in Q15 (32768: no reduction). Written by the thread that runs it.</summary>
    int LastGainQ15 { get; }
}

/// <summary>The sections of a 2.0 effect and what its template says about them, for its live twin.</summary>
/// <param name="Sections">The sections written in the block.</param>
/// <param name="Specs">The sections of the template.</param>
public sealed record EffectSections(IReadOnlyList<Ample.Language.SectionNode> Sections, IReadOnlyList<Ample.Language.SectionSpec> Specs);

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

/// <summary>
/// A twin that takes new values while it keeps what rings (plan/pulse/segments-on-demand.md phase 2): a knob that turns does not cut the tail and does not
/// make the twin again. The new values come from a twin that <see cref="StreamingEffects.Create"/> made from the new text, so the parameters are read in
/// one place. Call it on the thread that calls Process, between two buffers: it copies a few fields and allocates nothing.
/// </summary>
public interface IRetunableEffect : IStreamingEffect
{
    /// <summary>Takes the values of <paramref name="fresh"/> and keeps the own state (filter memories, rings, envelopes, the position).</summary>
    /// <param name="fresh">A twin of the same type made from the new values (it is not used afterwards).</param>
    /// <returns>False, with nothing changed, when the new values need another shape of state (a delay length, the channels, on or off): the caller
    /// then makes a whole twin again with <see cref="StreamingEffects.Create"/> (never installs <paramref name="fresh"/> when it was made with
    /// <c>valuesOnly</c>: such a twin throws when it is processed). A twin behind another rate (<c>OffRateStream</c>, W62) is not retunable: it is
    /// made again.</returns>
    bool TryRetune(IStreamingEffect fresh);
}

/// <summary>A twin whose whole state can be saved and put back (plan/pulse/segments-on-demand.md phase 3, checkpoints): after RestoreState the next
/// frames are exactly those the saved twin would have made. The state is everything that changes while it plays (rings, filter memories, envelopes,
/// counters of frames, LFO positions, ramps); the values that do not change are not in it (a checkpoint is only used by a twin made from the same values).</summary>
public interface IStatefulEffect : IStreamingEffect
{
    /// <summary>Saves the state.</summary>
    /// <returns>A copy (not a view); call it off the audio thread or between buffers.</returns>
    long[] SaveState();

    /// <summary>Puts a saved state back.</summary>
    /// <param name="state">What <see cref="SaveState"/> of a twin of the same shape gave.</param>
    /// <exception cref="ArgumentException">The length does not fit this twin.</exception>
    void RestoreState(long[] state);
}

/// <summary>A keyed effect that also reads and gives floats (ample 3): the key's samples are floats too (a 16-bit key is the steps divided by 32768).</summary>
public interface IFloatKeyedStreamingEffect : IKeyedStreamingEffect, IFloatStreamingEffect
{
    /// <summary>Processes the next frames as floats with the key's frames of the same moment (interleaved, the same channel count).</summary>
    /// <param name="interleaved">The samples.</param>
    /// <param name="key">The key's samples.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="takeFrame">The frame of the take the first one is.</param>
    void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame);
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

    /// <summary>Gets or sets the length of the key in frames (the take frame behind its last one), or -1 when it is not known or has no end.</summary>
    /// <remarks>Build reads a key as long as the sound: a shorter key is 0 after its end and a key filter runs only over the key's own frames. A twin that
    /// filters the key must stop at this frame and treat what follows as 0, or the filter would ring out into the silence.</remarks>
    long KeyFrames
    {
        get => -1;
        set { }
    }
}

/// <summary>The streaming twins of the engine's effects that exist so far, and the rule that says when a block can use one.</summary>
public static partial class StreamingEffects
{
    /// <summary>The block types with a streaming twin.</summary>
    public static IReadOnlyCollection<string> Types => withExtended;

    /// <summary>Gets the block types a program added with <see cref="Extend"/> and what their twin is.</summary>
    public static IReadOnlyDictionary<string, string> ExtendedLabels => extendedLabels;

    /// <summary>
    /// Makes the twin of a block type that <see cref="Extend"/> added: the text of a parameter, the rate, the timing, whether a key is connected and where the twin is
    /// made. It gives the twin, or null (the take plays). Only a program that sets it has those twins.
    /// </summary>
    public static Func<Func<string, string>, int, StreamTiming?, bool, EffectHost, IStreamingEffect?>? ExtendedTwin { get; set; }

    /// <summary>
    /// Makes the twin that reads an extra output of an extended block type (a plugin's <c>out2</c> to <c>out5</c>): as <see cref="ExtendedTwin"/>, with the output
    /// name last. Null (or a null answer) means that output plays from its take.
    /// </summary>
    public static Func<Func<string, string>, int, StreamTiming?, bool, EffectHost, string, IStreamingEffect?>? ExtendedAuxTwin { get; set; }

    /// <summary>Adds block types whose twin <see cref="ExtendedTwin"/> makes.</summary>
    /// <param name="labels">The block types, each with what the twin is (shown as the reason it plays live).</param>
    public static void Extend(IReadOnlyDictionary<string, string> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        extendedLabels = labels;
        withExtended = [.. CoreTypes, .. labels.Keys];
    }

    private static readonly string[] CoreTypes = ["volume", "eq", "delay", "width", "bitcrusher", "distortion",
        "filter", "gate", "reverb", "compressor", "deesser", "pan", "chorus", "flanger", "phaser", "tremolo", "peq", "limiter", "duck", "master",
        "meter", "fade", "pitch", "stretch", "normalize", "scratch", "shift", "denoise", "splitter", "crossfade", "cut", "region-merge", "vocoder",
        "convolution", "basskit", "orbitkick", "galactic", "mda-leslie", "mda-loudness", "mda-subsynth", "tape", "talkbox"];

    private static IReadOnlyCollection<string> withExtended = CoreTypes;
    private static IReadOnlyDictionary<string, string> extendedLabels = new Dictionary<string, string>();

    /// <summary>Whether the engine gives a mono input a stereo output for this block (pan, and the reverb and chorus that widen it); every other block keeps mono mono.</summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>True when the block's output is stereo also for a mono input.</returns>
    /// <param name="text">The block's parameters (a tremolo widens only as an auto-pan).</param>
    public static bool WidensMono(string blockType, Func<string, string>? text = null) =>
        blockType is "pan" or "reverb" or "chorus" or "fade" or "crossfade" or "cut" or "region-merge"
        || (blockType == "tape" && (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') != "off")   // the build writes a stereo take
        || blockType == "volume"   // the engine always writes the volume's sound as stereo (VolumeRenderer, StereoWav.Encode), also when it is off
        || (blockType == "galactic" && (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') != "off")   // its room is stereo from a mono source
        || (blockType == "tremolo" && (text?.Invoke("mode") ?? string.Empty).Trim().Trim('"') == "autopan")
        || (blockType == "shift" && (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') != "off")   // the shift writes a stereo take (Z63)
        || (blockType == "mda-leslie" && (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') != "off")   // two rotors, always stereo
        || (blockType == "mda-loudness" && (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') != "off")   // always stereo (MdaLoudnessRenderer)
        || (blockType == "mda-subsynth" && (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') != "off")   // always stereo (MdaSubSynthRenderer)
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
    /// <param name="sections">The sections of a 2.0 block, or null (SectionsWidenMono).</param>
    public static bool MonoAfter(string blockType, Func<string, string>? text, string? output, bool monoInput, string channelMode = "auto", EffectSections? sections = null) =>
        channelMode == "mono" || (channelMode != "stereo" && (NarrowsToMono(blockType, text, output)
            || (monoInput && !WidensMono(blockType, text) && !SectionsWidenMono(blockType, text, sections))));

    /// <summary>
    /// Whether a 2.0 block writes a mono input as stereo where its 1.x form does not (Effects.DelayWithSections): a delay with taps, a mode other than mono or a pan.
    /// The reverb and chorus 2.0 widen as their 1.x forms do; the dynamics and the eqs keep the channels they get.
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="sections">The sections, or null for a 1.x block.</param>
    /// <returns>True when the output is stereo whatever comes in.</returns>
    public static bool SectionsWidenMono(string blockType, Func<string, string>? text, EffectSections? sections)
    {
        if (blockType != "delay" || sections is not { Sections.Count: > 0 } s || (text?.Invoke("enabled") ?? string.Empty).Trim().Trim('"') == "off") return false;
        try
        {
            var patch = Ample.Audio.Voice.SynthPatchReader.ReadDelay("delay", s.Sections, s.Specs, 120);   // the tempo moves times only
            return patch.Taps is not null || patch.Mode != "mono" || patch.Pan != 0;
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return false;   // the build refuses the block; nothing plays after it
        }
    }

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
    /// <param name="valuesOnly">Whether the twin is made only to hand its values to <see cref="IRetunableEffect.TryRetune"/>: the delay and the reverb then
    /// skip their rings (large arrays that would be dropped at once) and must not be processed.</param>
    /// <param name="sections">The sections of the block and what its template says about them (a 2.0 effect), or null.</param>
    /// <param name="host">The project folder and the block; only the block types of <see cref="Extend"/> read it (a twin that runs a program).</param>
    /// <returns>The effect, or null.</returns>
    /// <remarks>At a device rate other than the song's (W62) every twin that changes the sound is marked not exact: it runs the engine's arithmetic on a
    /// resampled take, which is close to the resampled build but not equal to it.</remarks>
    public static IStreamingEffect? Create(
        string blockType, Func<string, string> text, int sampleRate, int channels, bool monoInput = false, StreamTiming? timing = null, bool keyed = false,
        bool approximate = false, string? output = null, bool valuesOnly = false, EffectSections? sections = null, EffectHost? host = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        // a block type a program added (the plugin effect): its twin needs the project and the block, so without them there is none
        if (extendedLabels.ContainsKey(blockType))
        {
            // an extra output bus of the plugin (out2 to out5) is read by a twin of its own that never runs the plugin; without one it plays from its take
            if (output is not null && output != "audio")
            {
                return host is null || valuesOnly ? null : ExtendedAuxTwin?.Invoke(text, sampleRate, timing, keyed, host, output);
            }

            return host is null || valuesOnly ? null : ExtendedTwin?.Invoke(text, sampleRate, timing, keyed, host);
        }

        (text, timing, sections) = OnClock(text, timing, sections);
        IStreamingEffect? two = null;
        if (sections is { Sections.Count: > 0 } && SectionEffects.Contains(blockType))
        {
            if (!SectionTwins.Contains(blockType)) return null;   // a 2.0 without a live form plays its take
            two = Sectioned(blockType, text, sampleRate, channels, sections, timing, monoInput, keyed, output);
            if (two is Refused) return null;
        }

        IStreamingEffect? made = two ?? (blockType == "splitter"
            ? Splitter(text, channels, monoInput, output, timing)
            : CreateAtSongRate(blockType, text, sampleRate, channels, monoInput, timing, keyed, approximate, output, valuesOnly));
        // ample 3: these types keep a float take only after a float input, as v0.3.0; a sectioned block is float by type, as its Build path is, and so is a
        // plain filter (only the moving filter twin is gated)
        if (two is null && made is IInputGatedFloat gated && timing is { } song
            && TakePrecision.NeedsFloatInput(blockType, Ample.Language.AmpleVersions.FloatRuleVersion(text("takes"), song.AmpleVersion)))
        {
            gated.InputGated = true;
        }

        bool offRate = timing is not null && timing.DeviceRate != timing.SongRate;
        return made is null or PassStream or ChannelStream || !offRate ? made : new OffRateStream(made);
    }

    /// <summary>The 2.0 effects (with sections) that have a live twin; the others play their take.</summary>
    public static readonly IReadOnlySet<string> SectionTwins = new HashSet<string>(StringComparer.Ordinal)
    {
        "width", "chorus", "delay", "reverb", "compressor", "gate", "limiter", "peq", "eq", "distortion", "bitcrusher",
    };

    /// <summary>The 2.0 effects whose sections the flat twins cannot read: without a twin of their own they play their take.</summary>
    public static readonly IReadOnlySet<string> SectionEffects = new HashSet<string>(StringComparer.Ordinal)
    {
        "delay", "reverb", "width", "compressor", "chorus", "peq", "eq", "limiter", "gate", "distortion", "bitcrusher",
    };

    /// <summary>Why a 2.0 effect with these values has no live twin, or null when it has one (or is not a 2.0 effect).</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The text of a parameter as the engine reads it.</param>
    /// <param name="sampleRate">The rate of the samples.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="sections">The sections of the block and its template.</param>
    /// <param name="timing">Where the take sits in the song.</param>
    /// <param name="keyed">Whether a key (sidechain) is connected.</param>
    /// <param name="output">The output of the block the chain reads, or null for its main sound.</param>
    /// <returns>The reason (it starts with a verb: "has", "uses", "plays"), or null.</returns>
    public static string? SectionedReason(
        string blockType, Func<string, string> text, int sampleRate, int channels, EffectSections? sections, StreamTiming? timing, bool keyed = false,
        string? output = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (sections is not { Sections.Count: > 0 } || !SectionEffects.Contains(blockType)) return null;
        if (SectionReason(blockType) is { } none) return "has " + none + ": it plays from its take.";
        return Sectioned(blockType, text, sampleRate, channels, sections, timing, false, keyed, output) is Refused refused ? refused.Why : null;
    }

    /// <summary>Why a 2.0 effect plays its take live, or null when it has a twin.</summary>
    /// <param name="blockType">The block type.</param>
    /// <returns>The reason, or null.</returns>
    public static string? SectionReason(string blockType) =>
        SectionEffects.Contains(blockType) && !SectionTwins.Contains(blockType) ? $"no live form for {blockType} 2.0 yet" : null;

    // the twin of a 2.0 effect, or null where its flat twin plays the same (off, or a mono chain); a value with a curve has no twin yet
    private static IStreamingEffect? Sectioned(
        string blockType, Func<string, string> text, int sampleRate, int channels, EffectSections s, StreamTiming? timing, bool monoInput, bool keyed, string? output)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (T("enabled") == "off") return null;   // the build passes it through as 1.x does
        if (channels < 2 && blockType is not ("distortion" or "bitcrusher")) return blockType == "width" ? null : Refused.Mono;
        switch (blockType)
        {
            case "delay":
                return timing is null ? Refused.NoTiming : DelayTwoTwin(T, sampleRate, s, timing);

            case "peq":
                {
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadPeq("peq", s.Sections, s.Specs);
                    if (patch.Linear) return Refused.Linear;
                    bool moving = false;
                    var bands = PeqRenderer.BandsOf("peq", patch, T, (value, _, _) => Moving(value, ref moving));
                    if (moving) return Refused.Instance;
                    bool stereo = !monoInput;
                    return new PeqTwoStream("peq", () => new PeqRenderer.Live(bands, stereo, patch.OutputGainDb, sampleRate), stereo) { Floats = FloatsOf("peq", timing) };
                }

            case "eq":
                {
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadEq("eq", s.Sections, s.Specs);
                    bool moving = false;
                    var bands = PeqRenderer.EqBands(patch, T, (value, _, _) => Moving(value, ref moving), 0);
                    if (moving) return Refused.Instance;
                    bool stereo = !monoInput;
                    return new PeqTwoStream("eq", () => new PeqRenderer.Live(bands, stereo, patch.OutputGainDb, sampleRate), stereo) { Floats = FloatsOf("eq", timing) };
                }

            case "limiter":
                {
                    if (output is not (null or "audio" or "out")) return Refused.Output;   // the model names the main output "out", a song "audio"
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadLimiter("limiter", s.Sections, s.Specs);
                    string[] lanesOf = ["ceiling", "release", "lookahead"];
                    if (lanesOf.Any(n => Automation.Is(T(n))) || Automation.Is(patch.Gain.Trim().Trim('"')) || Automation.Is(patch.Mix.Trim().Trim('"')))
                    {
                        return Refused.Instance;
                    }

                    double gain = Math.Clamp(Ample.Language.Decibels.Hundredths(patch.Gain, 0) / 100.0, -12, 36);
                    double mix = Math.Clamp(Ample.Language.Decibels.Hundredths(patch.Mix, 10000), 0, 10000) / 10000.0;
                    double ceiling = Math.Clamp(Ample.Language.Decibels.Hundredths(T("ceiling"), -100) / 100.0, -24, 0);
                    double release = Math.Clamp(Ample.Language.Decibels.Hundredths(T("release"), 10000) / 100.0, 1, 4000);
                    double lookahead = Math.Clamp(Ample.Language.Decibels.Hundredths(T("lookahead"), 500) / 100.0, 0, 100);
                    LaneValues v = new($"limiter|{patch with { Gain = string.Empty, Mix = string.Empty }}|{monoInput}|{ceiling}|{release}|{lookahead}|{keyed}", gain, mix);
                    LimiterTwo.Lanes lanes = new(_ => v.V[0], _ => v.V[1]);
                    return new DynamicsTwoStream(
                        "limiter", () => new LimiterTwo.Live(patch, monoInput ? 1 : 2, ceiling, release, lookahead, lanes, sampleRate), keyed, v)
                    {
                        Floats = FloatsOf("limiter", timing),
                    };
                }

            case "gate":
                {
                    if (output is not (null or "audio" or "out")) return Refused.Output;   // the model names the main output "out", a song "audio"
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadGate("gate", s.Sections, s.Specs);
                    if (Automation.Is(T("threshold")) || Automation.Is(patch.Mix.Trim().Trim('"'))) return Refused.Instance;
                    double threshold = Math.Clamp(Ample.Language.Decibels.Hundredths(T("threshold"), -5000) / 100.0, -80, 0);
                    double mix = Math.Clamp(Ample.Language.Decibels.Hundredths(patch.Mix, 10000), 0, 10000) / 10000.0;
                    double attack = Math.Clamp(Ample.Language.Decibels.Hundredths(T("attack"), 500) / 100.0, 0, 200);
                    double hold = Math.Clamp(Ample.Language.Decibels.Hundredths(T("hold"), 8000) / 100.0, 0, 4000);
                    double release = Math.Clamp(Ample.Language.Decibels.Hundredths(T("release"), 15000) / 100.0, 1, 4000);
                    LaneValues v = new($"gate|{patch with { Mix = string.Empty }}|{monoInput}|{attack}|{hold}|{release}|{keyed}", threshold, mix);
                    GateTwo.Lanes lanes = new(_ => v.V[0], _ => v.V[1]);
                    return new DynamicsTwoStream("gate", () => new GateTwo.Live(patch, monoInput ? 1 : 2, attack, hold, release, lanes, sampleRate), keyed, v)
                    {
                        Floats = FloatsOf("gate", timing),
                    };
                }

            case "compressor":
                {
                    if (output is not (null or "audio" or "out")) return Refused.Output;   // the model names the main output "out", a song "audio"
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadCompressor("compressor", s.Sections, s.Specs);
                    if (T("mode") == "nectar") patch = patch with { Mode = "nectar" };
                    string[] lanesOf = ["threshold", "ratio", "attack", "release", "makeup"];
                    if (lanesOf.Any(n => Automation.Is(T(n))) || Automation.Is(patch.Mix.Trim().Trim('"'))) return Refused.Instance;
                    double Lane(string name, double min, double max, int fallback) => Math.Clamp(Ample.Language.Decibels.Hundredths(T(name), fallback) / 100.0, min, max);
                    double threshold = Lane("threshold", -60, 0, -1800), ratio = Lane("ratio", 0.4, 30, 400), attack = Lane("attack", 0, 500, 1000);
                    double release = Lane("release", 1, 4000, 12000), makeup = Lane("makeup", -30, 30, 0);
                    double mix = Math.Clamp(Ample.Language.Decibels.Hundredths(patch.Mix, 10000), 0, 10000) / 10000.0;
                    double lowCut = keyed ? Math.Max(patch.KeyLowCutHz, Ample.Language.Decibels.Hundredths(T("keyFilter"), 0) / 100.0) : patch.KeyLowCutHz;
                    LaneValues v = new($"compressor|{patch with { Mix = string.Empty }}|{monoInput}|{lowCut}|{keyed}", threshold, ratio, attack, release, makeup, mix);
                    CompressorTwo.Lanes lanes = new(_ => v.V[0], _ => v.V[1], _ => v.V[2], _ => v.V[3], _ => v.V[4], _ => v.V[5]);
                    return new DynamicsTwoStream("compressor", () => new CompressorTwo.Live(patch, monoInput ? 1 : 2, lowCut, lanes, sampleRate), keyed, v)
                    {
                        Floats = FloatsOf("compressor", timing),
                    };
                }

            case "distortion":
                {
                    // saturation { model ... }: an Airwindows model with its knobs (all constant numbers, so a knob turned on the panel retunes it); model ample is the flat twin
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadDistortion("distortion", s.Sections, s.Specs);
                    if (patch.Knobs is null) return null;
                    return new SaturationTwoStream(patch.Model, new LaneValues($"distortion|{patch.Model}|{channels}", patch.Knobs), channels, sampleRate) { Floats = FloatsOf("distortion", timing) };
                }

            case "bitcrusher":
                {
                    // crusher { model bitglitter }: an Airwindows lo-fi model with its knobs (all constant numbers, so a knob turned on the panel retunes it); model ample is the flat twin
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadBitcrusher("bitcrusher", s.Sections, s.Specs);
                    if (patch.Knobs is null) return null;
                    return new LofiTwoStream(patch.Model, new LaneValues($"bitcrusher|{patch.Model}|{channels}", patch.Knobs), channels, sampleRate) { Floats = FloatsOf("bitcrusher", timing) };
                }

            case "reverb":
                {
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadReverb("reverb", s.Sections, s.Specs);
                    string f = patch.Freeze.Trim();
                    // the measured room (model nectar): its rooms one frame at a time, the lines on the song clock; a curve on size, mix or freeze plays the take
                    // (Freeverb follows its freeze curve)
                    if (patch.Nectar is { } nectar)
                    {
                        if (timing is null) return Refused.NoTiming;
                        return WithFloats(new NectarTwoStream(nectar, sampleRate, timing.FirstSample), "reverb", timing);
                    }

                    if (patch.KCyberCity is { } city) return WithFloats(KCyberCityStream.Make(city, sampleRate), "reverb", timing);
                    if (patch.AlienSpaceship is { } alien) return WithFloats(AlienSpaceshipStream.Make(alien, sampleRate), "reverb", timing);
                    if (patch.Freeverb is { } free) return WithFloats(FreeverbStream.For(free, timing, sampleRate), "reverb", timing) ?? Refused.NoTiming;
                    if (Automation.Is(T("size")) || Automation.Is(T("mix")) || Automation.Is(f)) return Refused.Instance;
                    double size = Math.Clamp(Ample.Language.Decibels.Hundredths(T("size"), 5000), 100, 10000) / 100.0;
                    double mix = Math.Clamp(Ample.Language.Decibels.Hundredths(T("mix"), 2500), 0, 10000) / 10000.0;
                    double freeze = f.Length == 0 || f == "off" ? 0 : f == "on" ? 1 : Math.Clamp(Ample.Language.Decibels.Hundredths(f, 0), 0, 10000) / 10000.0;
                    return new ReverbTwoStream(patch, size, new LaneValues($"reverb|{patch with { Freeze = string.Empty }}|{size}", mix, freeze), sampleRate) { Floats = FloatsOf("reverb", timing) };
                }

            case "chorus":
                {
                    // the build reads depth, period and mix of the block next to its sections; a curve on any of them plays the take
                    string depth = T("depth");
                    if (timing is null) return Refused.NoTiming;
                    double tempo = sampleRate * 60.0 * timing.BeatsPerBar / timing.SamplesPerBar;
                    var read = Ample.Audio.Voice.SynthPatchReader.ReadChorus("chorus", s.Sections, s.Specs, tempo);
                    if (read.IsEnsemble) return WithFloats(StereoEnsembleStream.Make(read, sampleRate), "chorus", timing);   // reads only its section: no flat value, no curve

                    if (Automation.Is(depth) || Automation.Is(T("period")) || Automation.Is(T("mix"))) return Refused.Instance;
                    double bpm = sampleRate * 60.0 * timing.BeatsPerBar / timing.SamplesPerBar;
                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadChorus("chorus", s.Sections, s.Specs, bpm);
                    double fixedDepth = Math.Clamp(Ample.Language.Decibels.Hundredths(depth, 500) / 100.0, 0, 30);
                    double fixedPeriod = Math.Clamp(Ample.Language.Decibels.Hundredths(T("period"), 150000) / 100.0, 100, 10000);
                    double mix = Math.Clamp(Ample.Language.Decibels.Hundredths(T("mix"), 5000), 0, 10000) / 10000.0;
                    long songStart = timing.FirstSample;
                    LaneValues v = new($"chorus|{patch}|{songStart}", fixedDepth, fixedPeriod, mix);
                    ChorusTwo.Lanes lanes = new(_ => v.V[0], _ => v.V[1], _ => v.V[2], false);
                    return new ChorusTwoStream(new ChorusTwo.Core(patch, lanes, sampleRate, songStart), v) { Floats = FloatsOf("chorus", timing) };
                }

            case "width":
                {
                    // the build reads the width of the image section (0 to 1000 %); the flat width is not read
                    string width = s.Sections.FirstOrDefault(x => x.Kind == "image")?.Parameters.LastOrDefault(p => p.Name == "width")?.Value.Trim().Trim('"') ?? "100";
                    if (Automation.Is(width)) return Refused.Instance;
                    if (!double.TryParse(width.TrimEnd('%').Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double fixedWidth)
                        || fixedWidth is < 0 or > 1000)
                    {
                        return Refused.Instance;
                    }

                    var patch = Ample.Audio.Voice.SynthPatchReader.ReadWidth("width", s.Sections, s.Specs);
                    return new WidthTwoStream(patch, new LaneValues($"width|{patch}", fixedWidth), sampleRate) { Floats = FloatsOf("width", timing) };
                }

            default:
                return Refused.Instance;
        }
    }

    // a value that follows a curve: the twin plays fixed values only
    private static double[]? Moving(string value, ref bool moving)
    {
        if (Automation.Is(value.Trim().Trim('"'))) moving = true;
        return null;
    }

    // rounding legacy is version 1.0 of eq, filter and reverb: no extra bits in the filter states
    private static int Bits(Func<string, string> text) => text("rounding") == "legacy" ? 0 : Ample.Language.Rounding.Precise;

    private static IStreamingEffect? CreateAtSongRate(
        string blockType, Func<string, string> text, int sampleRate, int channels, bool monoInput, StreamTiming? timing, bool keyed, bool approximate,
        string? output = null, bool valuesOnly = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (Automation.Is(T("enabled"))) return null;
        bool off = T("enabled") == "off";
        int c = Math.Clamp(channels, 1, 2);
        switch (blockType)
        {
            case "mda-leslie":
                {
                    var mda = MdaLeslie(text, off, sampleRate, c, valuesOnly);
                    if (mda is not null) mda.Floats = FloatsOf("mda-leslie", timing);
                    return mda;
                }

            case "mda-loudness":
                return MdaLoudness(text, off, sampleRate, c, valuesOnly, FloatsOf("mda-loudness", timing));
            case "mda-subsynth":
                {
                    var mda = MdaSubSynth(text, off, sampleRate, c, valuesOnly);
                    if (mda is not null) mda.Floats = FloatsOf("mda-subsynth", timing);
                    return mda;
                }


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

                    // the fader (Fader, as VolumeRenderer): a fixed one is folded into the gain, a moving one is read per song sample
                    Fader? fader;
                    try
                    {
                        fader = off ? null : Fader.Of(T("fader"), T("fader-curve"), timing?.SamplesPerBar ?? 1, timing?.SongRate ?? 44100);
                    }
                    catch (Ample.Core.Abstractions.AmpleException)
                    {
                        return null;   // the build reports the malformed fader
                    }

                    int still = fader?.Fixed ?? 32768;
                    if (fader?.Fixed is not null) fader = null;
                    else if (fader is not null && timing is null) return null;
                    int fixedGain = curve is null ? (int)((long)Gain("gain") * still / 32768) : 32768;
                    return new GainStream(off, fixedGain, Gain("left_gain"), Gain("right_gain"), c)
                    {
                        Floats = timing is { } ample && FloatTake.Makes("volume", false, ample.FloatMode),   // takes float: float in, float out, no clip
                        Curve = curve,
                        CurveFader = curve is null ? 32768 : still,
                        Fader = fader,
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
                    { Fine = Bits(T), Floats = FloatsOf("eq", timing) };
                }

            case "delay":
                {
                    string[] names = ["time", "feedback"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int length = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Ample.Language.Decibels.Hundredths(T("time"), 25000), 100, 200000), sampleRate));
                    double cycles = AudioEffects.FilterLfoCycles(AudioEffects.DelaySync(T("sync")).Note);
                    if (cycles > 0)
                    {
                        // on the beat (W58): a whole number of samples of the bar at the song's rate, as the engine (exact when the device plays at that rate)
                        if (timing is null) return null;
                        if (timing.Span is not null)
                        {
                            if (!MixOf(T("mix"), 30, timing, out int share, out LiveCurve? shares)) return null;
                            return off ? Pass("delay", timing)
                                : ClockedDelay(T("sync"), Math.Clamp(Ample.Language.Decibels.Hundredths(T("feedback"), 3500), 0, 9000), share, shares, c, timing);
                        }

                        int synced = Math.Max(1, (int)Math.Round(timing.SamplesPerBar / (cycles * timing.BeatsPerBar / 4.0)));
                        length = timing.DeviceRate == timing.SongRate ? synced : Math.Max(1, (int)((long)synced * timing.DeviceRate / timing.SongRate));
                    }

                    if (!MixOf(T("mix"), 30, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    return new DelayStream(off, length, Math.Clamp(Ample.Language.Decibels.Hundredths(T("feedback"), 3500), 0, 9000), mix, c, valuesOnly)
                    {
                        MixCurve = mixCurve,
                        Timing = timing,
                        Floats = FloatsOf("delay", timing),
                    };
                }

            case "width":
                {
                    if (Automation.Is(T("width"))) return null;
                    return new WidthStream(off, Math.Clamp(Ample.Language.Decibels.Hundredths(T("width"), 10000), 0, 20000), c)
                    {
                        Floats = timing is { } ample && FloatTake.Makes("width", false, ample.FloatMode),   // takes float: float in and out, no clip
                    };
                }

            case "basskit":
                return BassKitTwin(text, sampleRate, c, off, timing is { } basskit && FloatTake.Makes("basskit", false, basskit.FloatMode));

            case "orbitkick":
                return OrbitKickTwin(text, sampleRate, c, off, timing is { } orbit && FloatTake.Makes("orbitkick", false, orbit.FloatMode));
            case "galactic":
                return GalacticTwin(text, sampleRate, c, off, valuesOnly, timing);
            case "tape":
                return TapeTwin(text, sampleRate, c, off, timing);
            case "bitcrusher":
                {
                    string[] names = ["bits", "downsample"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    if (!MixOf(T("mix"), 100, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    return new CrushStream(off, Math.Clamp(AudioEffects.Read(T("bits"), 8), 2, 16), Math.Clamp(AudioEffects.Read(T("downsample"), 1), 1, 64), mix, c)
                    {
                        Floats = FloatsOf("bitcrusher", timing),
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
                    // ample 3: 4x (DistortionOversampler); the readers write the block's word or the one its version plays (OversampleOf)
                    bool oversample = !Ample.Language.DistortionVersions.IsLegacyOversample(text("oversample"), timing?.AmpleVersion ?? Ample.Language.AmpleVersions.Current);
                    int dirtMix = Math.Clamp(Ample.Language.Decibels.Hundredths(T("mix"), 10000), 0, 10000);
                    double driveD = 1;
                    for (int left = drive; left > 0; left -= 1200) driveD *= FixedAudio.GainFromCentiDb(Math.Min(left, 1200)) / 32768.0;
                    return new DistortionStream(off, gain, T("mode") == "hard", level, tone, dirtMix, c, oversample)
                    {
                        Floats = FloatsOf("distortion", timing),
                        DriveD = driveD,
                    };
                }

            case "filter":
                {
                    // a filter 2.0 (a written model: FilterVersions.IsTwo) builds through Effects.FilterTwo with its model, drive, gain, vowel and 2.0 types;
                    // this twin is the 1.x filter and would play another sound, so it plays from its take (TakeReason)
                    if (!off && T("model").Length > 0) return null;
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
                    if (Automation.Is(T("lfo_depth"))) return null;   // the engine follows a curve on the wobble's depth; this twin reads one depth
                    double lfoDepth = Math.Clamp(Ample.Language.Decibels.Hundredths(T("lfo_depth"), 0), 0, 800) / 100.0;
                    bool lfoOn = lfoCycles > 0 && lfoDepth > 0;
                    bool other = cutoffAutomated || lfoOn || resonance > 0 || resonanceAutomated || typeText is "bandpass" or "notch" || passes > 1;
                    int hz = Math.Clamp(Ample.Language.Decibels.Hundredths(T("cutoff"), 100000), 2000, 2000000);   // hundredths of a hertz
                    bool high = typeText == "highpass";
                    if (!other || off)
                    {
                        int stageHz = high ? AudioEffects.HighPairCenti(hz) : AudioEffects.PairCenti(hz, sampleRate);
                        return new FilterStream(off, high, AudioEffects.CutoffCoefficientCenti(stageHz, sampleRate), c) { Fine = Bits(T), Floats = FloatsOf("filter", timing) };
                    }

                    if ((cutoffAutomated || resonanceAutomated || lfoOn) && timing is null) return null;
                    LiveCurve? cutoffs = null, resonances = null;
                    if (cutoffAutomated && (cutoffs = LiveCurve.OfCenti(T("cutoff"), timing, 20, 20000)) is null) return null;
                    if (resonanceAutomated && (resonances = LiveCurve.OfCenti(T("resonance"), timing, 0, 100)) is null) return null;
                    return new FilterSweepStream(
                        hz, cutoffs, Engine.ResonantFilter.ShapeOf(typeText), high, passes, resonance, resonances,
                        lfoOn ? lfoCycles * (timing?.BeatsPerBar ?? 4) / 4.0 : 0, lfoDepth, T("lfo_shape"), sampleRate, c, timing)
                    { Fine = Bits(T), Floats = FloatsOf("filter", timing) };
                }

            case "peq":
                {
                    // a curve on a band's gain, frequency or q is followed per sample by the engine; these coefficients are fixed, so the block plays its take
                    for (int n = 1; n <= PeqRenderer.Bands; n++)
                    {
                        if (Automation.Is(T($"band{n}_gain")) || Automation.Is(T($"band{n}_hz")) || Automation.Is(T($"band{n}_q"))) return null;
                    }

                    // a unit after a number is read as the number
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

                    return new PeqStream([.. bands], c) { Floats = FloatsOf("peq", timing) };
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
                    return new GateStream(off, threshold, attack, hold, release, c)
                    {
                        Fine = T("envelope") == "legacy" ? 0 : 16,
                        Floats = FloatsOf("gate", timing),
                        Keyed = keyed && T(Ample.Language.KeyInput.Parameter) != Ample.Language.KeyInput.Legacy,
                    };
                }

            case "reverb":
                {
                    string[] names = ["size", "decay"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    if (!MixOf(T("mix"), 25, timing, out int mix, out LiveCurve? mixCurve)) return null;
                    return new ReverbStream(off, Math.Clamp(Ample.Language.Decibels.Hundredths(T("size"), 5000), 100, 10000),
                        Math.Clamp(Ample.Language.Decibels.Hundredths(T("decay"), 6000), 0, 9500), mix, sampleRate, c, valuesOnly)
                    {
                        Fine = Bits(T),
                        Floats = FloatsOf("reverb", timing),
                        MixCurve = mixCurve,
                        Timing = timing,
                    };
                }

            case "compressor":
                {
                    // a key input (sidechain) is fed by FuseChain as a second take (W52); an automated threshold follows the song per sample, as the engine's
                    string[] names = ["ratio", "attack", "release", "makeup", "knee"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    if (!off && CompressorLaw(T)) return null;   // mode nectar, reduction db or a knee: the law of the build has no live twin (TakeReason)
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
                        Floats = FloatsOf("compressor", timing),
                        Thresholds = thresholds,
                        Timing = timing,
                        KeyFilter = keyHz > 0 ? AudioEffects.CutoffCoefficientCenti(keyHz, sampleRate) : 0,
                    };
                }

            case "deesser":
                {
                    if (T("model") == "mda") return WithFloats(MdaDeEssTwin(T, c, off), "deesser", timing);
                    string[] names = ["frequency", "threshold", "ratio"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int Number(string n, int fallback) =>
                        Ample.Language.Decibels.Is("deesser", n) || Ample.Language.Fine.Is("deesser", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
                    int hz = Math.Clamp(Number("frequency", 600000), 200000, Math.Max(2001, (sampleRate / 2) - 100) * 100);
                    long threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(Number("threshold", -3000), -6000, 0)) * 32767 >> 15;
                    return new DeEssStream(
                        off, AudioEffects.CutoffCoefficientCenti(hz, sampleRate), threshold, Math.Clamp(Number("ratio", 400),
                          100, 2000), Math.Max(1, sampleRate / 2000), Math.Max(1, sampleRate / 50), c)
                    { Fine = T("envelope") == "legacy" ? 0 : 16, Floats = FloatsOf("deesser", timing) };
                }

            case "talkbox":
                return TalkBoxTwin(T, sampleRate, c, keyed, approximate, off, timing);

            case "pan":
                {
                    // model mda-roundpan: the mda RoundPan (StreamingRoundPan.cs); the AMPLE pan below is the default and reads no angle or turn
                    if (Ample.Language.PanVersions.IsRoundPan(T("model")))
                    {
                        (float angle, float turn) = MdaRoundPanCore.KnobsOf(T("angle"), T("turn"));
                        return WithFloats(new RoundPanStream(off, sampleRate, angle, turn, channels), "pan", timing);
                    }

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
                        return new PanStream(off, 32768, 32768, c) { Curves = (leftCurve, rightCurve), Timing = timing, Floats = FloatsOf("pan", timing) };
                    }

                    int pan = Math.Clamp(Ample.Language.Decibels.Hundredths(T("pan"), 0), -(PanTable.Range * 100), (PanTable.Range * 100));
                    // a mono input: the equal-power table
                    if (monoInput) return new PanStream(off, PanTable.LeftGainCenti(pan), PanTable.RightGainCenti(pan), c) { Floats = FloatsOf("pan", timing) };
                    int left = (int)Math.Min(32768, (long)PanTable.LeftGainCenti(pan) * 32768 / PanTable.LeftGain(0));     // a stereo input is balanced
                    int right = (int)Math.Min(32768, (long)PanTable.RightGainCenti(pan) * 32768 / PanTable.RightGain(0));
                    return new PanStream(off, left, right, c) { Floats = FloatsOf("pan", timing) };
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
                        Floats = FloatsOf(blockType, timing),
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
                    return new PhaserStream(off, Math.Clamp(AudioEffects.Read(T("stages"), 4), 2, 8), period, mix, c)
                    {
                        Floats = FloatsOf("phaser", timing),
                        MixCurve = mixCurve,
                        Timing = timing,
                    };
                }

            case "tremolo":
                {
                    // the wave follows the song sample, so a tremolo needs to know where the take sits
                    if (timing is null) return null;
                    // a curve on rate, depth, phase or width plays from its take (the build reads it per sample)
                    string[] names = ["rate", "depth", "phase", "width"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    double Num(string n, double fallback) => ExtraEffect.NumberOf(T(n), fallback);
                    double hz = Math.Clamp(Num("rate", 4), 0.05, 40);
                    double? period = TremoloMath.SyncedPeriod(T("sync"), timing.SamplesPerBar * 4.0 / timing.BeatsPerBar);
                    if (period is double samples) hz = timing.SongRate / samples;
                    string shape = T("shape");
                    double stepLength = shape == "gate" && period is double step ? step : timing.SamplesPerBar / (4.0 * timing.BeatsPerBar);
                    return new TremoloStream(
                        off, T("mode") == "autopan", Math.Clamp(Num("depth", 50), 0, 100) / 100, hz, Num("phase", 0) / 360, shape, shape == "gate" ? T("pattern") : string.Empty,
                        stepLength, c, timing)
                    {
                        EqualPower = T("law") == "equal-power",
                        Synced = period is not null,
                        Width = Math.Clamp(Num("width", 100), 0, 100) / 100,
                        Floats = FloatsOf("tremolo", timing),
                    };
                }

            case "master":
                {
                    // the master's look-ahead limiter (ceiling, 100 ms release, 5 ms look-ahead), as the engine's LimitAudio; a slice of the song plays from its take
                    if (T("slice_from").Length > 0 || T("slice_to").Length > 0) return null;
                    string ceilingText = T("limiter").Length > 0 ? T("limiter") : "-1 dB";
                    int ceilingDb = Math.Clamp(Ample.Language.Decibels.Hundredths(ceilingText, -100), -1200, 0);
                    long ceiling = (long)FixedAudio.GainFromCentiDb(ceilingDb) * 32767 >> 15;
                    (int masterLook, int masterRelease) = MasterLimiterTimes(sampleRate);
                    LimiterStream sixteen = new(false, ceiling, masterLook, masterRelease, c);
                    // takes float: a float mix is limited in float and rounded once with dither, as the build's master (FloatMaster)
                    // ample 3: the master keeps the float take (no rounding, no dither), as FloatMaster.RenderFloat
                    return timing is { FloatTakes: true } ? new FloatMasterTwin(sixteen, ceilingDb, sampleRate, c, timing, TakePrecision.Makes("master", false, timing.FloatMode)) : sixteen;
                }

            case "limiter":
                {
                    string[] names = ["ceiling", "lookahead", "release"];
                    if (names.Any(n => Automation.Is(T(n)))) return null;
                    int Number(string n, int fallback) =>
                        Ample.Language.Decibels.Is("limiter", n) || Ample.Language.Fine.Is("limiter", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
                    long ceiling = (long)FixedAudio.GainFromCentiDb(Math.Clamp(Number("ceiling", -100), -2400, 0)) * 32767 >> 15;
                    (int look, int release) = LimiterTimes(T, sampleRate);
                    return new LimiterStream(off, ceiling, look, release, c)
                    {
                        Floats = FloatsOf("limiter", timing),
                        Keyed = keyed && T(Ample.Language.KeyInput.Parameter) != Ample.Language.KeyInput.Legacy,
                    };
                }

            case "duck":
                {
                    // the dips sit on the step grid from the start of the take; a song whose take does not start at bar 1 still lines up, the grid counts from the take
                    if (timing is null) return null;
                    if (Automation.Is(T("depth")) || Automation.Is(T("release"))) return null;   // a depth or release curve plays from its take
                    int depth = Math.Clamp(Ample.Language.Decibels.Hundredths(T("depth"), 1000), 0, 4000);
                    int release = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Ample.Language.Decibels.Hundredths(T("release"), 16000), 1000, 200000), sampleRate));
                    string pattern = T("pattern").Replace("|", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
                    if (pattern.Length == 0) pattern = "x...x...x...x...";
                    int attack = Math.Max(1, sampleRate * 4 / 1000);
                    release = Math.Max(release, attack + 1);
                    int stepLength = Math.Max(1, (int)(timing.SamplesPerBar / (4.0 * timing.BeatsPerBar)));
                    return new DuckStream(off, FixedAudio.GainFromCentiDb(-depth), attack, release, stepLength, pattern, c) { Floats = FloatsOf("duck", timing), Steps = timing.Span };
                }

            case "meter":
                return new PassStream("meter");   // the meter passes its input on as it is; its report is an analysis of the whole take (W30)

            case "fade":
                {
                    // the fade block: the fade engine's amount per song sample, both sides; its output is always stereo (W24)
                    if (off) return Pass("fade", timing);
                    string expression = Fades.Expression(T("direction") == "in", T("start"), T("length"), T("shape"));
                    return LiveCurve.Of(expression, timing, v => v, fades: true) is { } amount ? new FadeStream(amount, timing!, c) { Floats = FloatsOf("fade", timing) } : null;
                }

            case "ringmod":
                {
                    // the build adds the tone's phase up frame by frame from the start of the block, which a jump cannot repeat bit for bit: only an
                    // approximation (Pulse adaptive), with the phase of a steady tone worked out at the jump; notes, curves and the wobble play the take
                    if (off) return new PassStream("ringmod") { Floats = FloatsOf("ringmod", timing) };
                    if (!approximate || timing is null) return null;
                    return Ringmod(T, sampleRate, c, timing);
                }

            case "pitch":
                {
                    if (T("method") == "repsycho") return off ? Pass("pitch", timing) : WithFloats(MdaRePsychoTwin(T, c), "pitch", timing);
                    // the engine leaves the sound as it is at 0 semitones; a constant shift has an approximation (W11, W29); so has a pitch curve (W34)
                    if (Automation.Is(T("semitones"))) return off ? Pass("pitch", timing) : approximate ? PitchCurve(T, sampleRate, c, timing) : null;
                    int cents = double.TryParse(T("semitones"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double st)
                        ? (int)Math.Round(st * 100)
                        : 0;
                    cents = Math.Clamp(cents, -2400, 2400);
                    if (off || cents == 0) return Pass("pitch", timing);
                    return approximate ? new PitchApproxStream(cents, sampleRate, c) { Floats = FloatsOf("pitch", timing) } : null;
                }

            case "stretch":
                {
                    // speed 100 leaves the sound as it is; another speed reads the input at another pace, so the output is not where the song is (W29)
                    if (Automation.Is(T("speed"))) return null;
                    return off || Math.Clamp(Ample.Language.Decibels.Hundredths(T("speed"), 10000), 2500, 40000) == 10000 ? Pass("stretch", timing) : null;
                }

            case "scratch":
                // Z63: the engine's steps with a look-ahead (a spin back reads up to four times the depth ahead)
                return off ? Pass("scratch", timing) : Scratch(T, sampleRate, c, timing);

            case "shift":
                // Z63: later by up to two seconds is a delay line; earlier, or further, plays from its take
                return off ? Pass("shift", timing) : Shift(T, sampleRate, c, timing);

            case "crossfade":
                // W24: a and b (the second input) at the same take frames; off gives a as it is
                return off ? Pass("crossfade", timing) : Crossfade(T, c, timing);

            case "cut":
                // W24: the stretch read a look-ahead of its start ahead; a loop or the last seconds play from the take
                return off ? Pass("cut", timing) : Cut(T, sampleRate, c, timing);

            case "region-merge":
                // W24: the body alone is the body (a region input is not a live sound: the plan plays the block from its take then)
                return new PassStream("region-merge") { Floats = FloatsOf("region-merge", timing) };

            case "normalize":
                // one gain from the whole input: only with a cached analysis of the input's take (W30, see Normalize); off passes the input on
                return off ? Pass("normalize", timing) : null;

            case "reverse" or "trim":
                // A5: these read their whole input (the end first, the sound's start), which a frame-by-frame twin cannot: they play from their take;
                // a block that is off leaves its input as it is (Build gives the input back), which is exact. A chop has no enabled word, so nothing here
                return off ? Pass(blockType, timing) : null;

            case "rewind":
                // A5: a jump back or forward needs the input's past or future (the take); with no event, and not the fx sound (which Build refuses
                // without an fx input), Build reads every frame of its input at its own place, which is the input as it is
                // (its region output, the scratches alone, is not the input: that link plays the take)
                if (output is not (null or "audio" or "out")) return null;
                return off || (string.IsNullOrWhiteSpace(T("events").Replace(';', ' ')) && T("sound") != "fx") ? Pass("rewind", timing) : null;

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
            "ringmod" when T("enabled") != "off" => "adds its tone's phase up from the start of the block, which a jump cannot repeat bit for bit "
                + "(an approximation plays it where one is allowed): it plays from its take.",
            "convolution" => "has no impulse response that could be read: it plays from its take.",
            "talkbox" => "has no voice on its modulator, changes a value over time, or brings its voice to the level of the whole voice (level matched)"
                + " where neither that level was measured nor an approximation is allowed: it plays from its take.",
            "vocoder" => "has no voice on its modulator, or its inputs could not be measured: it plays from its take.",
            "normalize" => "needs the level of its whole input, which could not be measured: it plays from its take.",
            "compressor" when T("enabled") != "off" && CompressorLaw(T) =>
                "uses mode nectar, reduction db or a knee, which the live compressor does not follow: it plays from its take.",
            "filter" when T("model").Length > 0 => "is a filter 2.0 (it writes a model) and its live twin is the 1.x filter: it plays from its take.",
            _ => null,
        };
    }

    // the warm-up of the mda SubSynth's filters in frames: 40 / filti (the one-pole coefficient of the tune), at most two seconds
    private static int SubSynthWarm(Func<string, string> text, int sampleRate)
    {
        float[] knobs = MdaSubSynthRenderer.KnobsOf(n => text(n), sampleRate);
        double filti = (int)(3.5 * knobs[0]) == 3 ? 0.018f : (float)DeterministicMath.Exp10(-3.0 + (2.0 * knobs[2]));
        return (int)Math.Min(2L * sampleRate, (long)Math.Ceiling(40 / filti));
    }

    // whether a compressor takes the law path of the build (AudioEffects.Compress: mode nectar, reduction db or a knee over 0)
    private static bool CompressorLaw(Func<string, string> t) =>
        t("mode") == "nectar" || t("reduction") == "db" || Ample.Language.Decibels.Hundredths(t("knee"), 0) > 0;

    /// <summary>
    /// How many echoes of a feedback loop are heard until they fall below <paramref name="floor"/> (counting the first), from the feedback in percent (at most 90):
    /// a planning length (the warm-up of a delay, where a quick start begins), counted in the engine's own maths so it is the same on every machine (#2515).
    /// </summary>
    /// <param name="feedback">The feedback in percent.</param>
    /// <param name="floor">The level the echoes fall below (0.001 is -60 dB).</param>
    /// <returns>The echoes, at least 1.</returns>
    internal static int EchoesFor(int feedback, double floor) =>
        feedback <= 0 ? 1 : (int)Math.Ceiling(EngineMath.Log(floor) / EngineMath.Log(Math.Min(90, feedback) / 100.0)) + 1;

    // the look-ahead and release of a limiter block's twin, in frames
    private static (int Look, int Release) LimiterTimes(Func<string, string> T, int sampleRate)
    {
        int Number(string n, int fallback) =>
            Ample.Language.Decibels.Is("limiter", n) || Ample.Language.Fine.Is("limiter", n) ? Ample.Language.Decibels.Hundredths(T(n), fallback) : AudioEffects.Read(T(n), fallback);
        int look = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("lookahead", 500), 100, 2000), sampleRate));
        int release = Math.Max(1, Ample.Language.Fine.Samples(Math.Clamp(Number("release", 10000), 1000, 100000), sampleRate));
        return (look, release);
    }

    // the master's look-ahead limiter: 5 ms look-ahead, 100 ms release (the engine's LimitAudio)
    private static (int Look, int Release) MasterLimiterTimes(int sampleRate) => (Math.Max(1, 5 * sampleRate / 1000), Math.Max(1, 100 * sampleRate / 1000));

    /// <summary>
    /// The frames after which a limiter twin is in the same state whatever it held before: its gain comes back from no gain at all to full in whole steps of at least
    /// one (LimiterStream: <c>previous + max(1, (32768 - previous) / release)</c>), and the look-ahead window is filled once more. A warm-up of that length after a seek
    /// is exact; the compressor rule (attack + release) gave 180 ms for the master, whose gain comes back in about 300 ms (2026-12-16).
    /// </summary>
    /// <param name="times">The look-ahead and the release in frames.</param>
    /// <returns>The frames.</returns>
    internal static int LimiterMemory((int Look, int Release) times)
    {
        long previous = 0, frames = 0;
        while (previous < 32768)
        {
            previous += Math.Max(1, (32768 - previous) / times.Release);
            frames++;
        }

        return (int)Math.Min(int.MaxValue, frames + (2L * times.Look) + 2);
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
        // a planning length, the same on every machine (#2515): EchoesFor
        static int Echoes(int feedback) => EchoesFor(feedback, 0.001);
        return blockType switch
        {
            "delay" => T("sync").Length > 0 && T("sync") != "off" ? Ms(2000) : Ms(Math.Clamp(Read("time", 250), 1, 2000) * Echoes(Math.Clamp(Read("feedback", 35), 0, 90))),
            "reverb" or "basskit" or "orbitkick" or "galactic" => Ms(2000),
            "tape" => Ms(50),   // the flutter delay (up to 11 ms) and the head bump's band-pass ring out
            "flanger" => Ms(20 * Echoes(Math.Clamp(Read("feedback", 50), 0, 90))),
            "chorus" => Ms(40),
            "mda-loudness" => Ms(250),   // two one-pole stages per side, the slowest at 23 Hz: 250 ms is 36 time constants, past the float's last bit
            // the filters: 40 time constants of the slowest (a low tune), at least 500 ms; the divider and the phase are state (a saved state is exact,
            // a warm-up is near)
            "mda-subsynth" => Math.Max(Ms(500), SubSynthWarm(text, sampleRate)),
            "mda-leslie" => Ms(100),   // a horn delay of 200 frames and the crossover; the rotors follow the time (MdaLeslieCore.StartAt)
            // a limiter twin (LimiterStream) comes back from any gain reduction in at most LimiterMemory frames: its own times, not those of a compressor
            "limiter" => Math.Min(2 * sampleRate, LimiterMemory(LimiterTimes(T, sampleRate))),
            "master" => Math.Min(2 * sampleRate, LimiterMemory(MasterLimiterTimes(sampleRate))),
            "compressor" or "gate" or "deesser" => Ms(Math.Clamp(Read("attack", 10), 0, 500) + Math.Clamp(Read("hold", 0), 0, 1000)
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
    /// <param name="math">The maths of the normalize block.</param>
    /// <returns>The analysis.</returns>
    public static NormalizeAnalysis Analyse(float[][] input, int rate, SampleMath math)
    {
        ArgumentNullException.ThrowIfNull(input);
        double peak = 0;
        foreach (float[] channel in input) foreach (float v in channel) peak = Math.Max(peak, Math.Abs((double)v) * 32768.0);
        double? lufs = input[0].Length < rate * 400 / 1000
            ? null
            : Loudness.IntegratedLufsOfWeighted([.. input.Select(c => Loudness.KWeight([.. c.Select(v => (double)v)], rate, math))], rate, math);
        return new NormalizeAnalysis(peak, lufs);
    }

    /// <summary>The analysis of a take for the normalize twin: its peak and its integrated loudness.</summary>
    /// <param name="input">The channels of the take.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="math">The maths of the normalize block.</param>
    /// <returns>The analysis.</returns>
    public static NormalizeAnalysis Analyse(short[][] input, int rate, SampleMath math)
    {
        ArgumentNullException.ThrowIfNull(input);
        bool stereo = input.Length > 1;
        double peak = NormalizeRenderer.PeakOf(input[0], input[^1], stereo);
        return new NormalizeAnalysis(peak, Loudness.IntegratedLufs(stereo ? [input[0], input[1]] : [input[0]], rate, math));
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
        if (T("enabled") == "off") return Pass("normalize", timing);
        string mode = T("mode");
        double peak = ExtraEffect.NumberOf(T("peak"), -1), loudness = ExtraEffect.NumberOf(T("loudness"), -18), most = NormalizeRenderer.MaxGainOf(ExtraEffect.NumberOf(T("max_gain"), 48));
        SampleMath math = SampleMath.Of(text);
        double GainOf(NormalizeAnalysis a) => NormalizeRenderer.GainOf(a.Peak, () => a.Lufs, mode, peak, loudness, most, math);
        NormalizeStream stream = new(analysis.Later is null ? GainOf(analysis) : 1, Math.Clamp(channels, 1, 2), timing, analysis.Later is not null)
        {
            Floats = FloatsOf("normalize", timing),
        };
        analysis.Later?.When(measured => stream.Retarget(GainOf(measured)));   // off the audio thread: the gain moves on the next bar line
        IStreamingEffect made = stream;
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
    private sealed partial class ModDelayStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly double[][] xsF, wsF;
        private readonly bool off;
        private long baseSamples;
        private long depth;
        private int period;
        private int feedback;
        private int mix;
        private Ramp mixRamp;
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
            xsF = [new double[size], new double[size]];
            wsF = [new double[size], new double[size]];
        }

        /// <summary>Gets a value indicating whether the effect reads and gives floats (ample 3, a fixed mix), as the build's ModDelayD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            int plain = PlainFrames(frames, first);
            for (int f = 0; f < plain; f++)
            {
                long i = first + f;
                int slot = Wrap(i, size), mx = mixRamp.Next(mix);
                int pm = MixAt(i);
                if (pm >= 0) mx = pm;   // an automated mix: the build's blend in doubles
                for (int ch = 0; ch < channels; ch++)
                {
                    // the build's ModDelayD: the same delay time and LFO, the interpolation and the mix in double at the 16-bit scale
                    int at = (f * channels) + ch;
                    double x = interleaved[at] * 32768.0;
                    long offset = rightAhead && ch == 1 ? (long)period / 4 : 0;
                    long modulation = ((AudioEffects.Triangle(Wrap(i + offset, period), period) - 16384L) * depth * 256) >> 14;
                    long delayQ8 = Math.Max(2 * 256, (baseSamples * 256) + modulation);
                    long position = (i * 256) - delayQ8;
                    double delayed = 0;
                    xsF[ch][slot] = x;
                    if (position >= 0)
                    {
                        long index = position >> 8;
                        int frac = (int)(position & 255);
                        double[] source = feedback > 0 ? wsF[ch] : xsF[ch];
                        delayed = ((source[Wrap(index, size)] * (256 - frac)) + (source[Wrap(index + 1, size)] * frac)) / 256.0;
                    }

                    wsF[ch][slot] = x + (delayed * feedback / 10000.0);
                    interleaved[at] = (float)(((x * (10000 - mx) / 10000.0) + (delayed * mx / 10000.0)) / 32768.0);
                }
            }

            if (plain < frames) FastFloat(interleaved[(plain * channels)..], frames - plain, first + plain);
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

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not ModDelayStream o || o.BlockType != BlockType || o.off != off || o.channels != channels ||
                o.rightAhead != rightAhead || o.size != size || o.MixCurve is not null || MixCurve is not null) return false;
            mixRamp.Retune(mix, o.mix);
            (baseSamples, depth, period, feedback, mix) = (o.baseSamples, o.depth, o.period, o.feedback, o.mix);
            return true;
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            if (off) return;
            int plain = PlainFrames(frames, first);
            for (int f = 0; f < plain; f++)
            {
                long i = first + f;
                int p = MixAt(i), slot = Wrap(i, size), mx = mixRamp.Next(mix);
                for (int ch = 0; ch < channels; ch++)
                {
                    int at = (f * channels) + ch, x = interleaved[at];
                    long offset = rightAhead && ch == 1 ? (long)period / 4 : 0;
                    long modulation = ((AudioEffects.Triangle(Wrap(i + offset, period), period) - 16384L) * depth * 256) >> 14;
                    long delayQ8 = Math.Max(2 * 256, (baseSamples * 256) + modulation);
                    long position = (i * 256) - delayQ8;
                    long delayed = 0;
                    xs[ch][slot] = x;
                    if (position >= 0)
                    {
                        long index = position >> 8;
                        int frac = (int)(position & 255);
                        int[] source = feedback > 0 ? ws[ch] : xs[ch];
                        delayed = ((source[Wrap(index, size)] * (long)(256 - frac)) + (source[Wrap(index + 1, size)] * (long)frac)) >> 8;
                    }

                    ws[ch][slot] = (int)(x + (delayed * feedback / 10000));
                    int y = (int)(((long)x * (10000 - mx) / 10000) + (delayed * mx / 10000));
                    interleaved[at] = p < 0 ? FixedAudio.Clip(y) : Blend(x, y, p);
                }
            }

            if (plain < frames) FastSteps(interleaved[(plain * channels)..], frames - plain, first + plain);
        }

        // a place in a ring of n for a frame that may be below 0 (Fuse hands the take frame minus its look-ahead, #2569); the same as % for a frame of 0 or more
        private static int Wrap(long frame, int n) => (int)(((frame % n) + n) % n);

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref baseSamples); io.Io(ref depth); io.Io(ref period); io.Io(ref feedback); io.Io(ref mix); io.Io(ref mixRamp); io.Io(ref take); io.Io(xs); io.Io(ws); io.Io(xsF); io.Io(wsF);
        }

        public void Reset()
        {
            take = 0;
            mixRamp.Left = 0;
            foreach (int[] r in xs) Array.Clear(r);
            foreach (int[] r in ws) Array.Clear(r);
            foreach (double[] r in xsF) Array.Clear(r);
            foreach (double[] r in wsF) Array.Clear(r);
        }
    }

    /// <summary>The phaser: a chain of first-order all-passes whose coefficient a triangle swings (driven by the take frame), mixed with the dry sound; state per channel.</summary>
    private sealed class PhaserStream(bool off, int stages, int period, int mix, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly double[][] x1F = [new double[stages], new double[stages]];
        private readonly double[][] y1F = [new double[stages], new double[stages]];
        private readonly bool off = off;
        private readonly int stages = stages;
        private readonly int channels = channels;
        private int period = period, mix = mix;
        private Ramp mixRamp;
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

        /// <summary>Gets a value indicating whether the phaser reads and gives floats (ample 3, a fixed mix), as the build's PhaseD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                long i = first + f;
                int mx = mixRamp.Next(mix);
                int pm = MixAt(i);
                if (pm >= 0) mx = pm;
                long a = 3277 + (AudioEffects.Triangle(i, period) * 26000L >> 15);
                for (int ch = 0; ch < channels; ch++)
                {
                    // the build's PhaseD: the same Q15 all-pass coefficient, the stages kept as they are, in doubles of the 16-bit scale
                    int at = (f * channels) + ch;
                    double x = interleaved[at] * 32768.0, v = x;
                    for (int s = 0; s < stages; s++)
                    {
                        double o = (-a * v / 32768.0) + x1F[ch][s] + (a * y1F[ch][s] / 32768.0);
                        x1F[ch][s] = v;
                        y1F[ch][s] = o;
                        v = o;
                    }

                    interleaved[at] = (float)(((x * (10000 - mx) / 10000.0) + (v * mx / 10000.0)) / 32768.0);
                }
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not PhaserStream o || o.off != off || o.stages != stages || o.channels != channels || o.MixCurve is not null || MixCurve is not null) return false;
            mixRamp.Retune(mix, o.mix);
            (period, mix) = (o.period, o.mix);
            return true;
        }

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
                int p = MixAt(i), mx = mixRamp.Next(mix);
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

                    int y = (int)(((long)x * (10000 - mx) / 10000) + (v * mx / 10000));
                    interleaved[at] = p < 0 ? FixedAudio.Clip(y) : Blend(x, y, p);
                }
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref period); io.Io(ref mix); io.Io(ref mixRamp); io.Io(ref take); io.Io(x1); io.Io(y1); io.Io(x1F); io.Io(y1F);
        }

        public void Reset()
        {
            take = 0;
            mixRamp.Left = 0;
            foreach (long[] r in x1) Array.Clear(r);
            foreach (long[] r in y1) Array.Clear(r);
            foreach (double[] r in x1F) Array.Clear(r);
            foreach (double[] r in y1F) Array.Clear(r);
        }
    }

    /// <summary>
    /// The tremolo (and auto-pan) as the engine computes it in doubles: the low-frequency wave at the song sample (a sine, triangle, square, saw or a gate
    /// pattern), one gain for both sides or opposite gains for the auto-pan (linear or equal-power, a stereo input narrowed to its width first), rounded and
    /// clipped per sample.
    /// </summary>
    private sealed class TremoloStream(bool off, bool pan, double depth, double hz, double phase0, string shape, string pattern, double stepLength, int channels, StreamTiming timing)
        : IStatefulEffect, IFloatStreamingEffect
    {
        private long take;

        /// <summary>Gets a value indicating whether the tremolo reads and gives floats (ample 3): the build's float path, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            int rate = timing.SongRate;
            for (int f = 0; f < frames; f++)
            {
                long song = timing.SongSample(first + f);
                double steady = Steady(timing, song);
                double t = ((Synced ? steady : song) * hz / rate) + phase0;
                double lfo = shape == "gate" ? TremoloRenderer.GateLevel(pattern, steady, stepLength, rate) : TremoloMath.Wave(shape, t - Math.Floor(t));
                int i = f * channels;
                if (pan && channels > 1)
                {
                    (double gl, double gr) = TremoloMath.PanGains(depth, lfo, EqualPower);
                    double a = interleaved[i] * 32768.0, b = interleaved[i + 1] * 32768.0;
                    (a, b) = TremoloMath.Narrow(a, b, Width);
                    interleaved[i] = (float)(a * gl / 32768.0);
                    interleaved[i + 1] = (float)(b * gr / 32768.0);
                }
                else
                {
                    double up = 1 - (depth * (1 - lfo) / 2);
                    for (int ch = 0; ch < channels; ch++) interleaved[i + ch] = (float)(interleaved[i + ch] * 32768.0 * up / 32768.0);
                }
            }
        }

        /// <summary>Gets a value indicating whether the rate is a note value, which follows the tempo; a rate in Hz stays seconds.</summary>
        public bool Synced { get; init; }

        /// <summary>Gets the equal-power pan law (law equal-power) instead of the linear one.</summary>
        public bool EqualPower { get; init; }

        /// <summary>Gets the width a stereo input is narrowed to before the autopan, 0..1.</summary>
        public double Width { get; init; } = 1;

        public string BlockType => "tremolo";

        // the wave is a function of the take frame, so the position is all there is
        public long[] SaveState() => StateIo.Save(io => io.Io(ref take));

        public void RestoreState(long[] state) => StateIo.Restore(state, io => io.Io(ref take));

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
                double steady = Steady(timing, song);
                double t = ((Synced ? steady : song) * hz / rate) + phase0;
                double lfo = shape == "gate" ? TremoloRenderer.GateLevel(pattern, steady, stepLength, rate) : TremoloMath.Wave(shape, t - Math.Floor(t));
                int i = f * channels;
                if (pan && channels > 1)
                {
                    (double gl, double gr) = TremoloMath.PanGains(depth, lfo, EqualPower);
                    double a = interleaved[i], b = interleaved[i + 1];
                    (a, b) = TremoloMath.Narrow(a, b, Width);   // a mono input has the same sample on both sides here, which narrowing leaves as it is
                    interleaved[i] = FixedAudio.Clip((long)Math.Round(a * gl));
                    interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(b * gr));
                }
                else
                {
                    double up = 1 - (depth * (1 - lfo) / 2);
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
    private sealed class FilterSweepStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly double[] firstF = new double[2], secondF = new double[2], inFirstF = new double[2], inSecondF = new double[2];
        private readonly bool high;
        private readonly int passes;
        private readonly int rate;
        private readonly int channels;
        private int hz;
        private LiveCurve? cutoffs;
        private int shape;
        private LiveCurve? resonances;
        private double lfoCycles;
        private double lfoDepth;
        private string lfoShape;
        private StreamTiming? timing;
        private Ramp glide;          // P1c: a turned cutoff moves over Ramp.Frames frames
        private double kFrom;        // P1c: a turned resonance too, from kFrom
        private int kLeft;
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
        private int tanCutoff = int.MinValue;   // the cutoff tanOfCutoff belongs to (a cache, not state)
        private double tanOfCutoff;

        // where the wobble is, in cycles: by the bar, or by the quarter notes that went by in a song whose tempo changes (as the renderer)
        private double CyclesOf(long song) =>
            timing!.Span is { } span ? span.Clock.QuartersAt(song) / timing.BeatsPerBar * lfoCycles : song / (double)timing.SamplesPerBar * lfoCycles;

        // the same tangent for the same cutoff (hundredths of a hertz): a moving cutoff stays on one value for many frames, and EngineMath.Tan is slow
        private double TanOf(int cutoff)
        {
            if (cutoff != tanCutoff)
            {
                tanCutoff = cutoff;
                tanOfCutoff = EngineMath.Tan(Math.PI * Math.Min(cutoff / 100.0, rate * 0.45) / rate);
            }

            return tanOfCutoff;
        }
        private long a;
        private long take;

        public int Fine { get; init; }

        /// <summary>Gets a value indicating whether the filter reads and gives floats (ample 3): the build's sweep in doubles, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long start = takeFrame >= 0 ? takeFrame : take;
            take = start + frames;
            for (int f = 0; f < frames; f++)
            {
                long song = timing?.SongSample(start + f) ?? (start + f);
                int cutoff = cutoffs?.At(song) ?? (glide.Left == 0 ? hz : glide.Next(hz));
                if (lfoCycles > 0)
                {
                    double cycle = CyclesOf(song) % 1.0;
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
                    ResonantFloat(interleaved, f, cutoff, song);
                    continue;
                }

                if (cutoff != last)
                {
                    last = cutoff;
                    a = AudioEffects.CutoffCoefficientCenti(high ? AudioEffects.HighPairCenti(cutoff) : AudioEffects.PairCenti(cutoff, rate), rate);
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0, y;
                    if (high)
                    {
                        long b = 32768 - a, g = (32768 + b) >> 1;
                        double stage = ((g * (x - inFirstF[ch])) + (b * firstF[ch])) / 32768.0;
                        inFirstF[ch] = x;
                        firstF[ch] = stage;
                        y = ((g * (stage - inSecondF[ch])) + (b * secondF[ch])) / 32768.0;
                        inSecondF[ch] = stage;
                        secondF[ch] = y;
                    }
                    else
                    {
                        double k = a / 32768.0;
                        firstF[ch] += k * (x - firstF[ch]);
                        secondF[ch] += k * (firstF[ch] - secondF[ch]);
                        y = secondF[ch];
                    }

                    interleaved[i] = (float)(y / 32768.0);
                }
            }
        }

        private void ResonantFloat(Span<float> interleaved, int f, int cutoff, long song)
        {
            if (resonances is not null)
            {
                int percent = resonances.At(song);
                if (percent != lastResonance)
                {
                    lastResonance = percent;
                    k = 1 / Engine.ResonantFilter.QOf(percent / 100.0);
                }
            }

            double g = TanOf(cutoff);
            double kHeard = k;
            if (kLeft > 0)
            {
                kHeard = KNow();
                kLeft--;
            }

            double a1 = 1 / (1 + (g * (g + kHeard))), a2 = g * a1, a3 = g * a2;
            for (int ch = 0; ch < channels; ch++)
            {
                int i = (f * channels) + ch;
                double x = interleaved[i] * 32768.0;
                for (int p = 0; p < passes; p++)
                {
                    double v3 = x - ic2[ch][p], v1 = (a1 * ic1[ch][p]) + (a2 * v3), v2 = ic2[ch][p] + (a2 * ic1[ch][p]) + (a3 * v3);
                    ic1[ch][p] = Engine.Vanishing.Settled((2 * v1) - ic1[ch][p]);
                    ic2[ch][p] = Engine.Vanishing.Settled((2 * v2) - ic2[ch][p]);
                    x = shape switch
                    {
                        Engine.ResonantFilter.HighPass => x - (kHeard * v1) - v2,
                        Engine.ResonantFilter.BandPass => kHeard * v1,
                        Engine.ResonantFilter.Notch => x - (kHeard * v1),
                        _ => v2,
                    };
                }

                interleaved[i] = (float)(x / 32768.0);
            }
        }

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

        // P1b: new values on the same memories; the path (one-pole or resonant, low or high on the one-pole path), the passes and the scale stay
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not FilterSweepStream o || o.resonant != resonant || o.high != high || o.passes != passes || o.channels != channels || o.rate != rate
                || o.Fine != Fine)
            {
                return false;
            }

            if (cutoffs is null && o.cutoffs is null) glide.Retune(hz, o.hz);
            if (resonances is null && o.resonances is null && o.k != k)
            {
                kFrom = KNow();
                kLeft = Ramp.Frames;
            }

            (hz, cutoffs, shape, resonances, lfoCycles, lfoDepth, lfoShape, timing, k) =
                (o.hz, o.cutoffs, o.shape, o.resonances, o.lfoCycles, o.lfoDepth, o.lfoShape, o.timing, o.k);
            last = -1;
            lastResonance = -1;
            return true;
        }

        private double KNow() => kLeft == 0 ? k : kFrom + ((k - kFrom) * (Ramp.Frames - kLeft) / Ramp.Frames);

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
                int cutoff = cutoffs?.At(song) ?? (glide.Left == 0 ? hz : glide.Next(hz));
                if (lfoCycles > 0)
                {
                    // the cutoff is the lowest point of the swing; the wave lifts it by up to lfo_depth octaves
                    double cycle = CyclesOf(song) % 1.0;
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

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state)
        {
            StateIo.Restore(state, Walk);
            // derived from the cutoff and the resonance of the next frame (a, k): asked for again, with the same result as a twin that ran on
            last = -1;
            lastResonance = -1;
        }

        // Changes while it plays: the position, the one-pole memories (first, second, inFirst, inSecond) and the two-pole memories (ic1, ic2).
        // Derived caches, not state: last, a (from the cutoff) and lastResonance. hz and k with their glides are set by TryRetune; the rest are values.
        private void Walk(StateIo io)
        {
            io.Io(ref take); io.Io(ic1); io.Io(ic2); io.Io(first); io.Io(second); io.Io(inFirst); io.Io(inSecond);
            io.Io(firstF); io.Io(secondF); io.Io(inFirstF); io.Io(inSecondF);
            io.Io(ref hz); io.Io(ref k); io.Io(ref glide); io.Io(ref kFrom); io.Io(ref kLeft);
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
            Array.Clear(firstF);
            Array.Clear(secondF);
            Array.Clear(inFirstF);
            Array.Clear(inSecondF);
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

            double g = TanOf(cutoff);
            double kHeard = k;
            if (kLeft > 0)
            {
                kHeard = KNow();
                kLeft--;
            }

            double a1 = 1 / (1 + (g * (g + kHeard))), a2 = g * a1, a3 = g * a2;
            for (int ch = 0; ch < channels; ch++)
            {
                int i = (f * channels) + ch, x = interleaved[i];
                for (int p = 0; p < passes; p++)
                {
                    double v3 = x - ic2[ch][p], v1 = (a1 * ic1[ch][p]) + (a2 * v3), v2 = ic2[ch][p] + (a2 * ic1[ch][p]) + (a3 * v3);
                    ic1[ch][p] = PeqStream.Settled((2 * v1) - ic1[ch][p]);   // a subnormal memory: see PeqStream.Settled (each pass rounds to a whole step)
                    ic2[ch][p] = PeqStream.Settled((2 * v2) - ic2[ch][p]);
                    double o = shape switch
                    {
                        Engine.ResonantFilter.HighPass => x - (kHeard * v1) - v2,
                        Engine.ResonantFilter.BandPass => kHeard * v1,
                        Engine.ResonantFilter.Notch => x - (kHeard * v1),
                        _ => v2,
                    };
                    x = (int)Math.Clamp(Math.Round(o), int.MinValue / 2, int.MaxValue / 2);
                }

                interleaved[i] = FixedAudio.Clip(x);
            }
        }
    }

    /// <summary>The parametric eq: its active bands as biquads in a row, in doubles as the engine, state per channel and band.</summary>
    private sealed class PeqStream((double B0, double B1, double B2, double A1, double A2)[] bands, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly (double B0, double B1, double B2, double A1, double A2)[] bands = bands;
        private readonly int channels = channels;
        private readonly double[][] state = [new double[bands.Length * 4], new double[bands.Length * 4]];

        public string BlockType => "peq";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not PeqStream o || o.channels != channels || o.bands.Length != bands.Length) return false;
            // P1c: from the coefficients heard now to the new ones over Ramp.Frames frames, a step every GlideStep frames; a straight line between two
            // stable biquads stays stable (the stable (a1, a2) are a triangle, which is convex)
            Array.Copy(glideLeft > 0 ? now : bands, from, bands.Length);
            Array.Copy(o.bands, bands, bands.Length);
            glideLeft = Ramp.Frames;
            return true;
        }

        private const int GlideStep = 16;
        private readonly (double B0, double B1, double B2, double A1, double A2)[] from = new (double, double, double, double, double)[bands.Length];
        private readonly (double B0, double B1, double B2, double A1, double A2)[] now = new (double, double, double, double, double)[bands.Length];
        private int glideLeft;

        // the coefficients of the next GlideStep frames while a glide runs
        private (double B0, double B1, double B2, double A1, double A2)[] Heard(int frame)
        {
            if (glideLeft == 0) return bands;
            if (frame % GlideStep == 0 || glideLeft == Ramp.Frames)
            {
                double w = Math.Min(1, (Ramp.Frames - glideLeft + GlideStep) / (double)Ramp.Frames);
                for (int n = 0; n < bands.Length; n++)
                {
                    var (x, y) = (from[n], bands[n]);
                    now[n] = (x.B0 + ((y.B0 - x.B0) * w), x.B1 + ((y.B1 - x.B1) * w), x.B2 + ((y.B2 - x.B2) * w), x.A1 + ((y.A1 - x.A1) * w), x.A2 + ((y.A2 - x.A2) * w));
                }
            }

            return now;
        }

        /// <summary>Gets a value indicating whether the equalizer reads and gives floats (ample 3), as the build's RunD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (bands.Length == 0) return;
            for (int f = 0; f < frames; f++)
            {
                var heard = Heard(f);
                if (glideLeft > 0) glideLeft--;
                for (int ch = 0; ch < channels; ch++)
                {
                    // the same biquads in doubles of the 16-bit scale, without the rounding and the clip
                    int i = (f * channels) + ch;
                    double v = interleaved[i] * 32768.0;
                    double[] s = state[ch];
                    for (int n = 0; n < bands.Length; n++)
                    {
                        (double b0, double b1, double b2, double a1, double a2) = heard[n];
                        int at = n * 4;
                        double o = Engine.Vanishing.Settled((b0 * v) + (b1 * s[at]) + (b2 * s[at + 1]) - (a1 * s[at + 2]) - (a2 * s[at + 3]));
                        s[at + 1] = s[at];
                        s[at] = v;
                        s[at + 3] = s[at + 2];
                        s[at + 2] = o;
                        v = o;
                    }

                    interleaved[i] = (float)(v / 32768.0);
                }
            }
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (bands.Length == 0) return;
            for (int f = 0; f < frames; f++)
            {
                var heard = Heard(f);
                if (glideLeft > 0) glideLeft--;
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double v = interleaved[i];
                    double[] s = state[ch];
                    for (int n = 0; n < bands.Length; n++)
                    {
                        (double b0, double b1, double b2, double a1, double a2) = heard[n];
                        int at = n * 4;
                        double o = (b0 * v) + (b1 * s[at]) + (b2 * s[at + 1]) - (a1 * s[at + 2]) - (a2 * s[at + 3]);
                        o = Settled(o);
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

        // After sound and then silence the biquads ring down into subnormal numbers (below 2.2e-308) and stay there in a tiny limit cycle, never reaching 0, and
        // every step on a subnormal is many times slower: 45 times in a probe, most of the 4.3 s the peq of Transcendence's sun_presence chain took. In the
        // 16-bit path such a value is set to 0, and no sample changes: while the input is silent every output rounds to 0 either way, and once a sample comes
        // in (a whole step times a coefficient: a normal number, hundreds of powers of ten larger) a subnormal is below half a unit of the last place of the
        // sum and adds nothing to it. The float path has its own limit, Vanishing.Settled: there the sign of a zero can differ in silence, never a value (#3448).
        internal static double Settled(double o) => double.IsSubnormal(o) ? 0 : o;

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(bands); io.Io(state); io.Io(from); io.Io(now); io.Io(ref glideLeft);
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
    private sealed class LimiterStream : IRetunableEffect, IStatefulEffect, IFloatKeyedStreamingEffect
    {
        private double[] needF = [], floorsF = [];
        private double[][] delayedF = [];
        private double previousF = 1, sumF;
        private readonly bool off;
        private long ceiling;
        private readonly int look;
        private int release;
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
            needF = new double[look + 2];
            floorsF = new double[look];
            delayedF = [new double[look + 1], new double[look + 1]];
        }

        /// <summary>Gets a value indicating whether the limiter reads and gives floats (ample 3), as the build's LimitD.</summary>
        public bool Floats { get; init; }

        /// <summary>Gets a value indicating whether a connected key decides (<see cref="Ample.Language.KeyInput"/>).</summary>
        public bool Keyed { get; init; }

        public long KeyFrames { get; set; } = -1;

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ProcessFloat(interleaved, default, frames, takeFrame);

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            if (off) return;
            bool keyed = Keyed && key.Length >= frames * channels;
            int size = look + 2;
            double ceilingD = ceiling, smallest = 1.0 / 32768.0;
            for (int f = 0; f < frames; f++, t++)
            {
                // the build's LimitD in doubles of the 16-bit scale: the same minima over the look-ahead and their running mean, no stepping of the gain
                int at = f * channels;
                double level = 0;
                for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((!keyed ? interleaved[at + ch] : KeyFrames < 0 || takeFrame + f < KeyFrames ? key[at + ch] : 0f) * 32768.0));
                double wanted = level > ceilingD ? ceilingD / level : 1;
                previousF = wanted < previousF ? wanted : Math.Min(wanted, previousF + Math.Max(smallest, (1 - previousF) / release));
                while (tail > head && needF[(int)((tail - 1) % size)] >= previousF) tail--;
                queueIndex[(int)(tail % size)] = t;
                needF[(int)(tail % size)] = previousF;
                tail++;
                while (queueIndex[(int)(head % size)] < t - look) head++;
                double floor = needF[(int)(head % size)];
                int slot = (int)(t % look);
                if (t >= look) sumF -= floorsF[slot];
                floorsF[slot] = floor;
                sumF += floor;
                double gain = sumF / look;
                int write = (int)(t % (look + 1)), read = (int)((t + 1) % (look + 1));
                for (int ch = 0; ch < channels; ch++)
                {
                    delayedF[ch][write] = interleaved[at + ch] * 32768.0;
                    interleaved[at + ch] = t >= look ? (float)(delayedF[ch][read] * gain / 32768.0) : 0f;
                }
            }
        }

        public string BlockType => "limiter";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not LimiterStream o || o.off != off || o.look != look || o.channels != channels || o.Keyed != Keyed) return false;
            (ceiling, release) = (o.ceiling, o.release);
            return true;
        }

        public bool Exact => true;

        public int LatencyFrames => off ? 0 : look;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, default, frames, -1);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            if (off) return;
            bool keyed = Keyed && key.Length >= frames * channels;
            int size = look + 2;
            for (int f = 0; f < frames; f++, t++)
            {
                int at = f * channels;
                long level = 0;
                for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((long)(!keyed ? interleaved[at + ch] : KeyFrames < 0 || takeFrame + f < KeyFrames ? key[at + ch] : 0)));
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

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref ceiling); io.Io(ref release); io.Io(queueIndex); io.Io(queueNeed); io.Io(floors); io.Io(delayed);
            io.Io(ref head); io.Io(ref tail); io.Io(ref previous); io.Io(ref sum); io.Io(ref t);
            io.Io(needF); io.Io(floorsF); io.Io(delayedF); io.Io(ref previousF); io.Io(ref sumF);
        }

        public void Reset()
        {
            head = tail = 0;
            previous = 32768;
            sum = 0;
            t = 0;
            previousF = 1;
            sumF = 0;
            Array.Clear(floors);
            Array.Clear(needF);
            Array.Clear(floorsF);
            foreach (int[] d in delayed) Array.Clear(d);
            foreach (double[] d in delayedF) Array.Clear(d);
        }
    }

    /// <summary>
    /// The duck: on every step of the pattern marked x the gain dips to the depth over about 4 ms and comes back over the release, the lowest dip wins where they
    /// overlap; the grid counts from the take's first frame, as the engine's.
    /// </summary>
    private sealed class DuckStream(bool off, int floor, int attack, int release, int stepLength, string pattern, int channels) : IStreamingEffect, IGainReductionMeter, IFloatStreamingEffect
    {
        private long take;

        /// <summary>Gets a value indicating whether the duck reads and gives floats (ample 3): the same Q15 gain curve on the float samples.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            int lowest = 32768;
            for (int f = 0; f < frames; f++)
            {
                long at = first + f;
                int gain = 32768;
                for (long step = FirstStep(at); StepAt(step) <= at; step++)
                {
                    if (pattern[(int)(step % pattern.Length)] != 'x') continue;
                    long i = at - StepAt(step);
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
                    interleaved[x] = (float)((double)interleaved[x] * gain / 32768.0);
                }
            }

            Volatile.Write(ref lastGain, lowest);
        }
        private int lastGain = 32768;

        /// <summary>Gets the bars of the block in a song whose tempo or meter changes: a step is a sixteenth note on its clock.</summary>
        public SongSpan? Steps { get; init; }

        private long StepAt(long step) => Steps is { } span ? BarSteps.Quarter(span, step / 4.0) : step * stepLength;

        // the first step whose dip can still be heard at a frame; on a clock one step earlier than its place says (the place is rounded)
        private long FirstStep(long at) => Steps is { } span
            ? Math.Max(0, (long)(span.Clock.QuartersAt(Math.Max(0, at - release)) * 4) - 1)
            : Math.Max(0, (at - release + 1 + stepLength - 1) / stepLength);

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
                for (long step = FirstStep(at); StepAt(step) <= at; step++)
                {
                    if (pattern[(int)(step % pattern.Length)] != 'x') continue;
                    long i = at - StepAt(step);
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
    private static IStreamingEffect? Splitter(Func<string, string> text, int channels, bool monoInput, string? output, StreamTiming? timing)
    {
        ArgumentNullException.ThrowIfNull(text);
        int c = Math.Clamp(channels, 1, 2);
        string mode = (text("channels") ?? string.Empty).Trim().Trim('"');
        return output switch
        {
            "left" => c == 1 || monoInput ? Pass("splitter", timing) : new ChannelStream(0) { Floats = FloatsOf("splitter", timing) },
            "right" => c == 1 || monoInput ? Pass("splitter", timing) : new ChannelStream(1) { Floats = FloatsOf("splitter", timing) },
            null or "audio" => mode == "mono" && c == 2 && !monoInput ? new ChannelStream(-1) { Floats = FloatsOf("splitter", timing) } : Pass("splitter", timing),
            _ => null,
        };
    }

    /// <summary>
    /// One channel of a stereo input on both sides (Z87: a splitter's left with 0, its right with 1), or with -1 the engine's mono sum of the two
    /// (<c>(left + right) / 2</c>, truncated as ChannelMode divides): exact at any rate, the samples are only moved.
    /// </summary>
    private sealed class ChannelStream(int pick) : IStreamingEffect, IFloatStreamingEffect
    {

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's float steps, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        // ample 3: the same pick of a side, or the build's mean of the two floats (ChannelMode)
        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            for (int f = 0; f < frames; f++)
            {
                float l = interleaved[2 * f], r = interleaved[(2 * f) + 1];
                float v = pick switch { 0 => l, 1 => r, _ => (float)((l + (double)r) / 2) };
                interleaved[2 * f] = v;
                interleaved[(2 * f) + 1] = v;
            }
        }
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

    // a pass-through that keeps floats where the block's take is float in this song (ample 3)
    private static PassStream Pass(string blockType, StreamTiming? timing) => new(blockType) { Floats = FloatsOf(blockType, timing) };

    /// <summary>A block that leaves its input as it is for these parameters (a meter, a pitch of 0, a speed of 100, a block that is off): exact at any rate.</summary>
    private sealed class PassStream(string blockType) : IStreamingEffect, IFloatStreamingEffect
    {
        /// <summary>Gets a value indicating whether the pass carries floats on as they are (ample 3: a float chain keeps its floats through it).</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
        }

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
    private sealed class FadeStream(LiveCurve amount, StreamTiming timing, int channels) : IStatefulEffect, IFloatStreamingEffect
    {
        private long take;

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's float steps, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        // ample 3: the build's float fade, each sample times the amount (Q15) divided by 32768 as a float
        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            long first = take;
            take += frames;
            for (int f = 0; f < frames; f++)
            {
                float gain = amount.At(timing.SongSample(first + f)) / 32768f;
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] *= gain;
            }
        }

        // the gain is a function of the take frame, so the position is all there is
        public long[] SaveState() => StateIo.Save(io => io.Io(ref take));

        public void RestoreState(long[] state) => StateIo.Restore(state, io => io.Io(ref take));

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

    /// <summary>
    /// The normalize with its gain from a cached analysis (W30): each sample times the gain, rounded as the engine rounds. A provisional one (Pulse, the take of
    /// its input not built yet) plays at 0 dB; when the measurement lands (<see cref="Retarget"/>, any thread) the gain moves to it in
    /// <see cref="RampMs"/> from the next bar line, so the level step is a short fade on the beat. Nothing is allocated on the audio thread.
    /// </summary>
    internal sealed class NormalizeStream(double gain, int channels, StreamTiming? timing = null, bool provisional = false) : IStreamingEffect, IFloatStreamingEffect
    {
        /// <summary>The length of the move to a measured gain, in milliseconds.</summary>
        public const int RampMs = 50;

        private const long NoTarget = long.MinValue;
        private long wanted = NoTarget;   // the bits of a gain asked for by Retarget, read by the audio thread
        private double now = gain;
        private double from;
        private double to;
        private long startAt = -1;   // the frame the move starts at (a bar line), or -1
        private int rampLeft;
        private long take;
        private bool measured = !provisional;

        public string BlockType => "normalize";

        public bool Exact => Volatile.Read(ref measured);

        public int LatencyFrames => 0;

        /// <summary>Gets the gain that is applied now (the test seam).</summary>
        internal double Gain => now;

        private int RampFrames => Math.Max(1, (timing?.DeviceRate ?? 44100) * RampMs / 1000);

        /// <summary>The measured gain: the move to it starts on the next bar line (at once without a timing).</summary>
        /// <param name="next">The gain.</param>
        public void Retarget(double next)
        {
            Interlocked.Exchange(ref wanted, BitConverter.DoubleToInt64Bits(next));
            Volatile.Write(ref measured, true);
        }

        /// <summary>Gets a value indicating whether the normalize reads and gives floats (ample 3): the same gain, no rounding and no clip.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long asked = Interlocked.Exchange(ref wanted, NoTarget);
            if (asked != NoTarget)
            {
                to = BitConverter.Int64BitsToDouble(asked);
                startAt = NextLine(take);
            }

            for (int f = 0; f < frames; f++)
            {
                if (startAt >= 0 && take + f >= startAt)
                {
                    startAt = -1;
                    from = now;
                    rampLeft = RampFrames;
                }

                if (rampLeft > 0)
                {
                    rampLeft--;
                    now = to + ((from - to) * rampLeft / RampFrames);
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    interleaved[i] = (float)(interleaved[i] * now);
                }
            }

            take += frames;
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long asked = Interlocked.Exchange(ref wanted, NoTarget);
            if (asked != NoTarget)
            {
                to = BitConverter.Int64BitsToDouble(asked);
                startAt = NextLine(take);
            }

            for (int f = 0; f < frames; f++)
            {
                if (startAt >= 0 && take + f >= startAt)
                {
                    startAt = -1;
                    from = now;
                    rampLeft = RampFrames;
                }

                if (rampLeft > 0)
                {
                    rampLeft--;
                    now = to + ((from - to) * rampLeft / RampFrames);
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    interleaved[i] = FixedAudio.Clip((long)Math.Round(interleaved[i] * now));
                }
            }

            take += frames;
        }

        public void Reset()
        {
            take = 0;
            if (rampLeft > 0 || startAt >= 0) now = to;   // a jump does not wait for a bar line: the measured gain plays from the new place
            rampLeft = 0;
            startAt = -1;
        }

        // the first frame of the take at or after a frame that is on a bar line of the song
        private long NextLine(long frame)
        {
            if (timing is null) return frame;
            if (timing.Song is { } clock) return NextBarLine(clock, timing, frame);
            if (timing.SamplesPerBar <= 0) return frame;
            long song = timing.SongSample(frame);
            long rest = (timing.SamplesPerBar - (song % timing.SamplesPerBar)) % timing.SamplesPerBar;
            return frame + (timing.DeviceRate == timing.SongRate ? rest : rest * timing.DeviceRate / Math.Max(1, timing.SongRate));
        }
    }

    /// <summary>
    /// An approximation of the pitch shift (W11, W29): the classic delay-line shifter, two read heads half a window apart that glide through a 40 ms window at the
    /// pitch ratio, each faded by a triangle so their sum is constant. The engine's shift (granular, wsola, voice) stretches the whole input first, so this is
    /// never its samples; it keeps the pitch, the level and the timing within about half a window. Marked not exact.
    /// </summary>
    private sealed class PitchApproxStream : IStreamingEffect, IFloatStreamingEffect
    {
        private readonly int window;
        private readonly int size;
        private readonly double step;
        private readonly int channels;
        private readonly double[][] ring;
        private long written;
        private double delay;
        private long take;
        private int lastCents;
        private double lastStep;

        public PitchApproxStream(int cents, int rate, int channels)
        {
            window = Math.Max(64, rate * 40 / 1000);
            size = window + 4;
            // an approximation, never a take: the engine's own maths (#2515)
            step = 1 - EngineMath.Exp2(cents / 1200.0);   // how much the delay changes per sample: a higher pitch reads faster, so the delay shrinks
            this.channels = channels;
            ring = [new double[size], new double[size]];
            delay = window / 2.0;
        }

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the same approximation, no 16-bit step on the way in or out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            for (int f = 0; f < frames; f++, take++)
            {
                int slot = (int)(written % size);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch] * 32768.0;
                double d1 = delay, d2 = (delay + (window / 2.0)) % window;
                double g1 = 1 - Math.Abs((2 * d1 / window) - 1), g2 = 1 - Math.Abs((2 * d2 / window) - 1);
                for (int ch = 0; ch < channels; ch++)
                {
                    double y = (Tap(ring[ch], d1) * g1) + (Tap(ring[ch], d2) * g2);
                    interleaved[(f * channels) + ch] = (float)(y / 32768.0);
                }

                written++;
                delay += StepAt(take);
                if (delay < 0) delay += window;
                else if (delay >= window) delay -= window;
            }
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
                lastStep = 1 - EngineMath.Exp2(cents / 1200.0);
            }

            return lastStep;
        }

        // the sound d samples ago, read between two samples (nothing before the first one written)
        private double Tap(double[] r, double d)
        {
            double at = written - d;
            if (at < 0) return 0;
            long whole = (long)at;
            double frac = at - whole;
            double a = r[(int)(whole % size)];
            double b = whole + 1 <= written ? r[(int)((whole + 1) % size)] : a;
            return a + ((b - a) * frac);
        }

        public void Reset()
        {
            written = 0;
            delay = window / 2.0;
            foreach (double[] r in ring) Array.Clear(r);
        }
    }

    /// <summary>
    /// A twin at a device rate other than the song's (W62): the same arithmetic on the resampled take, so close to the resampled build but not equal to it;
    /// it says so. The measured residuals are in plan/pulse/fuse-dsp-types.md.
    /// </summary>
    private sealed class OffRateStream(IStreamingEffect inner) : IFloatKeyedStreamingEffect
    {
        internal IStreamingEffect Inner => inner;

        // ample 3: the float interface of the inner effect is passed on as it is (this wrapper changes nothing in the samples)
        public bool GivesFloat => inner is IFloatStreamingEffect f && f.GivesFloat;

        public bool TakesFloat(bool inputFloat) => inner is IFloatStreamingEffect f && f.TakesFloat(inputFloat);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ((IFloatStreamingEffect)inner).ProcessFloat(interleaved, frames, takeFrame);

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            if (inner is IFloatKeyedStreamingEffect keyed) keyed.ProcessFloat(interleaved, key, frames, takeFrame);
            else ((IFloatStreamingEffect)inner).ProcessFloat(interleaved, frames, takeFrame);
        }

        public string BlockType => inner.BlockType;

        public bool Exact => false;

        public int LatencyFrames => inner.LatencyFrames;

        public void Process(Span<int> interleaved, int frames) => inner.Process(interleaved, frames);

        public void Process(Span<int> interleaved, int frames, long takeFrame) => inner.Process(interleaved, frames, takeFrame);

        public long KeyFrames
        {
            get => inner is IKeyedStreamingEffect keyed ? keyed.KeyFrames : -1;
            set { if (inner is IKeyedStreamingEffect keyed) keyed.KeyFrames = value; }
        }

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            if (inner is IKeyedStreamingEffect keyed) keyed.Process(interleaved, key, frames, takeFrame);
            else inner.Process(interleaved, frames, takeFrame);
        }

        public void Reset() => inner.Reset();
    }

    /// <summary>
    /// A value that multiplies the sound directly and changes by a retune: it runs linearly from the old value to the new one over <see cref="Frames"/>
    /// frames, so a knob that turns does not zipper (plan/pulse/segments-on-demand.md, 23). The target stays in the twin's own field; <c>Left</c> 0 is the
    /// plain path (Build's exact one). No allocation.
    /// </summary>
    private struct Ramp
    {
        public const int Frames = 256;

        public int From;
        public int Left;

        /// <summary>Gets the value of the frame that was handed out last (the target when no ramp runs).</summary>
        public readonly int Now(int target) => Left == 0 ? target : From + (int)((long)(target - From) * (Frames - Left) / Frames);

        /// <summary>Gets the value for the next frame and moves on by one frame.</summary>
        public int Next(int target)
        {
            if (Left == 0) return target;
            Left--;
            return From + (int)((long)(target - From) * (Frames - Left) / Frames);
        }

        /// <summary>Starts a ramp from where the value is now to <paramref name="next"/> when it is another value than <paramref name="old"/>.</summary>
        public void Retune(int old, int next)
        {
            if (old == next) return;
            From = Now(old);
            Left = Frames;
        }
    }

    /// <summary>Walks the fields of a twin once for counting, saving or restoring, so the three can never disagree about the layout.</summary>
    private sealed class StateIo
    {
        private readonly long[]? buf;
        private readonly bool load;
        private int pos;

        private StateIo(long[]? buf, bool load) => (this.buf, this.load) = (buf, load);

        public static long[] Save(Action<StateIo> walk)
        {
            StateIo count = new(null, false);
            walk(count);
            long[] result = new long[count.pos];
            walk(new StateIo(result, false));
            return result;
        }

        public static void Restore(long[] state, Action<StateIo> walk)
        {
            ArgumentNullException.ThrowIfNull(state);
            StateIo count = new(null, false);
            walk(count);
            if (count.pos != state.Length) throw new ArgumentException($"the state has {state.Length} values, this twin needs {count.pos}", nameof(state));
            walk(new StateIo(state, true));
        }

        /// <summary>Gets a value indicating whether this walk puts values back (so a twin that copies its state to a scratch array writes it back only then).</summary>
        public bool Loading => load;

        public void Io(ref long v)
        {
            if (buf is null) pos++;
            else if (load) v = buf[pos++];
            else buf[pos++] = v;
        }

        public void Io(ref int v)
        {
            long x = v;
            Io(ref x);
            if (load) v = (int)x;
        }

        public void Io(ref bool v)
        {
            long x = v ? 1 : 0;
            Io(ref x);
            if (load) v = x != 0;
        }

        public void Io(ref Ramp r)
        {
            Io(ref r.From);
            Io(ref r.Left);
        }

        public void Io(ref double v)
        {
            long x = BitConverter.DoubleToInt64Bits(v);
            Io(ref x);
            if (load) v = BitConverter.Int64BitsToDouble(x);
        }

        public void Io(long[] a)
        {
            for (int i = 0; i < a.Length; i++) Io(ref a[i]);
        }

        public void Io(int[] a)
        {
            for (int i = 0; i < a.Length; i++) Io(ref a[i]);
        }

        public void Io(double[] a)
        {
            for (int i = 0; i < a.Length; i++) Io(ref a[i]);
        }

        public void Io(long[][] a)
        {
            foreach (long[] x in a) Io(x);
        }

        public void Io(int[][] a)
        {
            foreach (int[] x in a) Io(x);
        }

        public void Io(double[][] a)
        {
            foreach (double[] x in a) Io(x);
        }

        public void Io(long[][][] a)
        {
            foreach (long[][] x in a) Io(x);
        }

        public void Io((double B0, double B1, double B2, double A1, double A2)[] bands)
        {
            for (int i = 0; i < bands.Length; i++)
            {
                (double b0, double b1, double b2, double a1, double a2) = bands[i];
                Io(ref b0);
                Io(ref b1);
                Io(ref b2);
                Io(ref a1);
                Io(ref a2);
                if (load) bands[i] = (b0, b1, b2, a1, a2);
            }
        }
    }

    // the engine's blend of an automated mix (Effect.Blend), clipped where the engine writes the take
    private static int Blend(int dry, int wet, int percent) => FixedAudio.Clip((int)((((long)dry * (10000 - percent)) + ((long)wet * percent)) / 10000));

    /// <summary>The pan: one gain per side (Q15), from the equal-power table for a mono input or as a balance for a stereo one.</summary>
    // whether the take of this block type is float in this song (ample 3): the twin then reads and gives floats
    // the ring mod of a steady tone (RingmodRenderer.Carrier): written values, else the preset's, else the template's; null for notes, a curve or a wobble
    private static RingmodStream? Ringmod(Func<string, string> T, int sampleRate, int c, StreamTiming timing)
    {
        string preset = T("preset");
        string S(string name, string fallback)
        {
            string written = T(name);
            if (written.Length > 0) return written;
            return Engine.RingmodRenderer.Presets.TryGetValue(preset, out IReadOnlyDictionary<string, string>? values) && values.TryGetValue(name, out string? value)
                ? value : fallback;
        }

        string frequency = S("frequency", "440 Hz"), ratio = S("ratio", "1"), mix = S("mix", "100 %"), rate = S("wobble_rate", "0 Hz"), depth = S("wobble_depth", "0 %");
        if (S("follow", "off") == "notes" || new[] { frequency, ratio, mix, rate, depth }.Any(Automation.Is)) return null;
        if (ExtraEffect.NumberOf(rate, 0) > 0 && ExtraEffect.NumberOf(depth, 0) > 0) return null;
        double hz = Math.Clamp(ExtraEffect.NumberOf(frequency, 440), Engine.RingmodRenderer.MinHz, Engine.RingmodRenderer.MaxHz);
        double share = Math.Clamp(ExtraEffect.NumberOf(mix, 100), 0, 100) / 100;
        long origin = timing.FirstSample;
        return new RingmodStream(hz, S("shape", "sine") == "square", share, origin, sampleRate, c) { Floats = FloatsOf("ringmod", timing) };
    }

    // a steady ring mod: the tone at the take frame, its phase added up as the build does and worked out in closed form after a jump (so not exact)
    private sealed class RingmodStream(double hz, bool square, double mix, long origin, int rate, int channels) : IFloatStreamingEffect
    {
        private double phase;
        private long next = -1;

        public bool Floats { get; init; }

        public string BlockType => "ringmod";

        public bool Exact => false;

        public int LatencyFrames => 0;

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, Math.Max(0, next));

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            Seek(takeFrame);
            for (int f = 0; f < frames; f++)
            {
                double gain = Step();
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = FixedAudio.Clip((long)Math.Round(interleaved[(f * channels) + ch] * gain));
            }
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            Seek(takeFrame);
            for (int f = 0; f < frames; f++)
            {
                double gain = Step();
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = (float)(interleaved[(f * channels) + ch] * 32768.0 * gain / 32768.0);
            }
        }

        public void Reset() => next = -1;

        private void Seek(long takeFrame)
        {
            if (takeFrame == next) return;
            double start = (origin + takeFrame) * hz / rate;
            phase = start - Math.Floor(start);
            next = takeFrame;
        }

        private double Step()
        {
            double tone = square ? (phase < 0.5 ? 1 : -1) : EngineMath.Sin(2 * Math.PI * phase);
            phase += hz / rate;
            phase -= Math.Floor(phase);
            next++;
            return Voice.RingMod.Gain(tone, mix);
        }
    }

    private static bool FloatsOf(string blockType, StreamTiming? timing) => timing is { } ample && FloatTake.Makes(blockType, false, ample.FloatMode);

    private sealed class PanStream(bool off, int left, int right, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly bool off = off;
        private readonly int channels = channels;
        private int left = left, right = right;
        private Ramp leftRamp, rightRamp;
        private long at;

        public (LiveCurve Left, LiveCurve Right)? Curves { get; init; }

        public StreamTiming? Timing { get; init; }

        /// <summary>Gets a value indicating whether the pan reads and gives floats (ample 3, <see cref="FloatTake.Makes(string, bool, FloatMode)"/>), as the build's FloatPan.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long start = takeFrame >= 0 ? takeFrame : at;
            at = start + frames;
            if (off || channels < 2) return;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2, l = leftRamp.Next(left), r = rightRamp.Next(right);
                if (Curves is { } c && Timing is { } t)
                {
                    long song = t.SongSample(start + f);
                    l = c.Left.At(song);
                    r = c.Right.At(song);
                }

                // the build's FloatPan: the sample times the Q15 gain in double, divided by 32768, no clip
                interleaved[i] = (float)((double)interleaved[i] * l / 32768.0);
                interleaved[i + 1] = (float)((double)interleaved[i + 1] * r / 32768.0);
            }
        }

        public string BlockType => "pan";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not PanStream o || o.off != off || o.channels != channels || o.Curves is not null || Curves is not null) return false;
            leftRamp.Retune(left, o.left);
            rightRamp.Retune(right, o.right);
            (left, right) = (o.left, o.right);
            return true;
        }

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
                int i = f * 2, l = leftRamp.Next(left), r = rightRamp.Next(right);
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

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref left); io.Io(ref right); io.Io(ref leftRamp); io.Io(ref rightRamp); io.Io(ref at);
        }

        public void Reset()
        {
            at = 0;
            leftRamp.Left = 0;
            rightRamp.Left = 0;
        }
    }

    /// <summary>The compressor linked over the channels (the louder one leads), as the engine runs it without a key: the envelope carries over between buffers.</summary>
    private sealed class CompressorStream(bool off, long threshold, int ratio, int attack, int release, int makeup, int channels)
        : IFloatKeyedStreamingEffect, IRetunableEffect, IStatefulEffect, IGainReductionMeter
    {
        private readonly bool off = off;
        private readonly int channels = channels;
        private readonly double[] keyLowF = new double[2];
        private double followF;
        private long threshold = threshold;
        private int ratio = ratio, attack = attack, release = release, makeup = makeup;
        private Ramp makeupRamp;
        private readonly long[] keyLow = new long[2];
        private long follow;
        private long take;
        private int lastGain = 32768;

        public int LastGainQ15 => Volatile.Read(ref lastGain);

        public int Fine { get; init; }

        public LiveCurve? Thresholds { get; init; }

        public StreamTiming? Timing { get; init; }

        /// <summary>Gets a value indicating whether the compressor reads and gives floats (ample 3, no key), as the build's CompressD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ProcessFloat(interleaved, default, frames, takeFrame);

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            double lowest = 1, limit16 = threshold;
            bool keyed = key.Length >= frames * channels;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                double level = 0;
                if (keyed && (KeyFrames < 0 || first + f < KeyFrames))
                {
                    // the key's louder channel (after the key filter), as the engine's sidechain
                    for (int ch = 0; ch < channels; ch++)
                    {
                        double k = key[at + ch] * 32768.0;
                        if (KeyFilter > 0)
                        {
                            keyLowF[ch] += KeyFilter / 32768.0 * (k - keyLowF[ch]);
                            k -= keyLowF[ch];
                        }

                        level = Math.Max(level, Math.Abs(k));
                    }
                }
                else if (!keyed)
                {
                    for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs(interleaved[at + ch] * 32768.0));
                }

                followF += (level - followF) / (level > followF ? attack : release);
                double env = followF, gain = 1;
                double limit = Thresholds is { } t && Timing is { } timing ? t.At(timing.SongSample(first + f)) : limit16;
                if (env > limit && env > 0) gain = (limit + ((env - limit) * 100.0 / ratio)) / env;
                lowest = Math.Min(lowest, gain);
                double mk = makeupRamp.Next(makeup) / 32768.0;
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = (float)(interleaved[at + ch] * 32768.0 * gain * mk / 32768.0);
            }

            Volatile.Write(ref lastGain, (int)Math.Max(0, lowest * 32768));
        }

        // the one-pole low pass whose rest (the key above keyFilter Hz) drives the detector; 0: the whole key
        public long KeyFilter { get; init; }

        public long KeyFrames { get; set; } = -1;

        public string BlockType => "compressor";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not CompressorStream o || o.off != off || o.channels != channels ||
                o.Fine != Fine || o.KeyFilter != KeyFilter || o.Thresholds is not null || Thresholds is not null) return false;
            makeupRamp.Retune(makeup, o.makeup);
            (threshold, ratio, attack, release, makeup) = (o.threshold, o.ratio, o.attack, o.release, o.makeup);
            return true;
        }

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

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref threshold); io.Io(ref ratio); io.Io(ref attack); io.Io(ref release); io.Io(ref makeup); io.Io(ref makeupRamp);
            io.Io(keyLow); io.Io(keyLowF); io.Io(ref follow); io.Io(ref followF); io.Io(ref take);   // lastGain is only the panel's meter of the last buffer
        }

        public void Reset()
        {
            follow = 0;
            followF = 0;
            take = 0;
            makeupRamp.Left = 0;
            Array.Clear(keyLow);
            Array.Clear(keyLowF);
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
                if (keyed && (KeyFrames < 0 || first + f < KeyFrames))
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
                else if (!keyed)
                {
                    for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((long)interleaved[at + ch]));
                }

                follow += ((level << Fine) - follow) / ((level << Fine) > follow ? attack : release);
                long env = follow >> Fine;
                long gain = 32768;
                long limit = Thresholds is { } t && Timing is { } timing ? t.At(timing.SongSample(first + f)) : threshold;
                if (env > limit && env > 0) gain = (limit + ((env - limit) * 100 / ratio)) * 32768 / env;
                if (gain < lowest) lowest = gain;
                int mk = makeupRamp.Next(makeup);
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = FixedAudio.Clip((int)((((long)interleaved[at + ch] * gain) >> 15) * mk >> 15));
            }

            Volatile.Write(ref lastGain, (int)Math.Max(0, lowest));   // the live meter of the panel: the true reduction, not in minus out
        }
    }

    /// <summary>The de-esser: the part above the frequency (the input minus a one-pole low pass) is compressed, linked, and added back; filter and envelope carry over.</summary>
    private sealed class DeEssStream(bool off, long a, long threshold, int ratio, int attack, int release, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly bool off = off;
        private readonly int channels = channels;
        private readonly double[] lowF = new double[2];
        private double followF;
        private long a = a, threshold = threshold;
        private int ratio = ratio, attack = attack, release = release;
        private readonly long[] low = new long[2];
        private readonly int[] lows = new int[2];
        private long follow;

        public int Fine { get; init; }

        /// <summary>Gets a value indicating whether the de-esser reads and gives floats (ample 3), as the build's DeEssD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (off) return;
            double k = a / 32768.0, limit = threshold;
            Span<double> x = stackalloc double[2];
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                double level = 0;
                for (int ch = 0; ch < channels; ch++)
                {
                    x[ch] = interleaved[at + ch] * 32768.0;
                    lowF[ch] += k * (x[ch] - lowF[ch]);
                    level = Math.Max(level, Math.Abs(x[ch] - lowF[ch]));
                }

                followF += (level - followF) / (level > followF ? attack : release);
                double gain = 1;
                if (followF > limit && followF > 0) gain = (limit + ((followF - limit) * 100.0 / ratio)) / followF;
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = (float)((lowF[ch] + ((x[ch] - lowF[ch]) * gain)) / 32768.0);
            }
        }

        public string BlockType => "deesser";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not DeEssStream o || o.off != off || o.channels != channels || o.Fine != Fine) return false;
            (a, threshold, ratio, attack, release) = (o.a, o.threshold, o.ratio, o.attack, o.release);
            return true;
        }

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

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref a); io.Io(ref threshold); io.Io(ref ratio); io.Io(ref attack); io.Io(ref release); io.Io(low); io.Io(lows); io.Io(ref follow);
            io.Io(lowF); io.Io(ref followF);
        }

        public void Reset()
        {
            follow = 0;
            followF = 0;
            Array.Clear(lowF);
            Array.Clear(low);
            Array.Clear(lows);
        }
    }

    /// <summary>
    /// The room in the way of Freeverb as the engine builds it: the lows taken out (160 Hz), eight damped combs in parallel and four all-passes in a row, per channel;
    /// the right channel's rings are a little longer (also for a mono input: the engine gives a mono source a stereo tail).
    /// </summary>
    private sealed partial class ReverbStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private double[][][] combsF = [], passesF = [];
        private readonly double[][] storesF = [new double[8], new double[8]];
        private readonly double[] lowF = new double[2];
        // made only to hand its values to TryRetune (no rings): it refuses to play and to be retuned, so it can never be the twin that is installed
        private bool ValuesOnly { get; }

        private static readonly int[] CombBase = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
        private static readonly int[] AllPassBase = [556, 441, 341, 225];
        private const long Damping = 9830;
        private readonly bool off;
        private int mix;
        private Ramp mixRamp;
        private readonly int channels;
        private long feedback;
        private long gain;
        private readonly long lowCoefficient;
        private readonly long[][][] combs;
        private readonly int[][] combLengths;
        private readonly long[][] stores;
        private readonly int[][] combAt;
        private readonly long[][][] passes;
        private readonly int[][] passAt;
        private readonly long[] low = new long[2];

        public ReverbStream(bool off, int size, int decay, int mix, int rate, int channels, bool valuesOnly = false)
        {
            ValuesOnly = valuesOnly;
            this.off = off;
            this.mix = mix;
            this.channels = channels;
            feedback = 22938 + (9175L * decay / 9500);
            double g = feedback / 32768.0;
            gain = (long)Math.Round(32768 * Math.Sqrt(0.5 * (1 - (g * g)) / CombBase.Length));
            lowCoefficient = AudioEffects.CutoffCoefficient(160, rate);
            combs = new long[2][][];
            combLengths = new int[2][];
            passes = new long[2][][];
            stores = [new long[CombBase.Length], new long[CombBase.Length]];
            combAt = [new int[CombBase.Length], new int[CombBase.Length]];
            passAt = [new int[AllPassBase.Length], new int[AllPassBase.Length]];
            for (int side = 0; side < 2; side++)
            {
                int spread = side == 1 ? 23 : 0;
                combLengths[side] = [.. CombBase.Select(b => (int)Math.Max(1, (long)(b + spread) * rate * (6000 + size) / (44100L * 11000)))];
                combs[side] = valuesOnly ? [] : [.. combLengths[side].Select(n => new long[n])];   // a values-only twin has no rings
                passes[side] = [.. AllPassBase.Select(b => new long[(int)Math.Max(1, (long)(b + spread) * rate / 44100)])];
            }

            combsF = [.. combLengths.Select(side => valuesOnly ? [] : side.Select(n => new double[n]).ToArray())];
            passesF = [.. passes.Select(side => valuesOnly ? [] : side.Select(r => new double[r.Length]).ToArray())];   // a values-only twin has no float rings either
        }

        /// <summary>Gets a value indicating whether the reverb reads and gives floats (ample 3, a fixed mix), as the build's ReverbD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (ValuesOnly) throw new InvalidOperationException("a values-only twin has no rings: it only hands its values to TryRetune");
            take = takeFrame >= 0 ? takeFrame + frames : take + frames;
            if (off) return;
            double gainD = gain / 32768.0, feedbackD = feedback / 32768.0, damping = Damping / 32768.0, k0 = lowCoefficient / 32768.0;
            int plain = PlainFrames(frames);
            for (int f = 0; f < plain; f++)
            {
                int mx = mixRamp.Next(mix);
                int pm = MixAt(take - frames + f);
                if (pm >= 0) mx = pm;
                for (int ch = 0; ch < channels; ch++)
                {
                    // the build's ReverbD: the same combs and all-passes in doubles of the 16-bit scale, nothing rounded
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0;
                    lowF[ch] = Engine.Vanishing.Settled(lowF[ch] + (k0 * (x - lowF[ch])));
                    double feed = (x - lowF[ch]) * gainD, wet = 0;
                    double[][] rings = combsF[ch];
                    for (int k = 0; k < rings.Length; k++)
                    {
                        double[] ring = rings[k];
                        int at = combAt[ch][k];
                        double delayed = ring[at];
                        storesF[ch][k] = Engine.Vanishing.Settled((delayed * (1 - damping)) + (storesF[ch][k] * damping));
                        ring[at] = feed + (storesF[ch][k] * feedbackD);
                        wet += delayed;
                        combAt[ch][k] = at + 1 == ring.Length ? 0 : at + 1;
                    }

                    double[][] alls = passesF[ch];
                    for (int k = 0; k < alls.Length; k++)
                    {
                        double[] ring = alls[k];
                        int at = passAt[ch][k];
                        double delayed = ring[at], input = wet;
                        wet = delayed - input;
                        ring[at] = Engine.Vanishing.Settled(input + (delayed * 0.5));
                        passAt[ch][k] = at + 1 == ring.Length ? 0 : at + 1;
                    }

                    interleaved[i] = (float)((x + (wet * mx / 10000.0)) / 32768.0);
                }
            }

            for (int ch = 0; plain < frames && ch < channels; ch++) FastFloat(interleaved[(plain * channels)..], frames - plain, ch);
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

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (ValuesOnly || fresh is not ReverbStream o || o.off != off || o.channels != channels || o.Fine != Fine || o.MixCurve is not null || MixCurve is not null) return false;
            for (int side = 0; side < 2; side++)
            {
                for (int k = 0; k < combLengths[side].Length; k++)
                {
                    if (o.combLengths[side][k] != combLengths[side][k]) return false;
                }
            }

            mixRamp.Retune(mix, o.mix);
            (mix, feedback, gain) = (o.mix, o.feedback, o.gain);
            return true;
        }

        public int Fine { get; init; }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (ValuesOnly) throw new InvalidOperationException("a values-only twin has no rings: it only hands its values to TryRetune");
            long first = take;
            take += frames;
            if (off) return;
            int plain = PlainFrames(frames);
            for (int f = 0; f < plain; f++)
            {
                int p = MixAt(first + f), mx = mixRamp.Next(mix);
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
                    interleaved[i] = p < 0 ? FixedAudio.Clip((int)Math.Clamp(x + (wet * mx / 10000), int.MinValue, int.MaxValue)) : Blend(x, (int)Math.Clamp(x + wet, int.MinValue, int.MaxValue), p);
                }
            }

            for (int ch = 0; plain < frames && ch < channels; ch++) FastSteps(interleaved[(plain * channels)..], frames - plain, ch);
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            if (ValuesOnly) throw new InvalidOperationException("a values-only twin has no state");
            io.Io(ref mix); io.Io(ref mixRamp); io.Io(ref feedback); io.Io(ref gain); io.Io(ref take); io.Io(low); io.Io(combs); io.Io(stores);
            io.Io(combAt); io.Io(passes); io.Io(passAt);
            io.Io(storesF); io.Io(lowF);
            foreach (double[][] side in combsF) io.Io(side);
            foreach (double[][] side in passesF) io.Io(side);
        }

        public void Reset()
        {
            take = 0;
            mixRamp.Left = 0;
            Array.Clear(low);
            foreach (long[][] side in combs) foreach (long[] r in side) Array.Clear(r);
            foreach (long[][] side in passes) foreach (long[] r in side) Array.Clear(r);
            foreach (long[] st in stores) Array.Clear(st);
            foreach (double[] st in storesF) Array.Clear(st);
            Array.Clear(lowF);
            foreach (double[][] side in combsF) foreach (double[] r in side) Array.Clear(r);
            foreach (double[][] side in passesF) foreach (double[] r in side) Array.Clear(r);
            foreach (int[] a in combAt) Array.Clear(a);
            foreach (int[] a in passAt) Array.Clear(a);
        }
    }

    /// <summary>The noise gate, linked over the channels as the engine runs it: the envelope, the hold count and the gain carry over between buffers.</summary>
    private sealed class GateStream(bool off, long threshold, int attack, int hold, int release, int channels) : IRetunableEffect, IStatefulEffect, IFloatKeyedStreamingEffect
    {
        private readonly bool off = off;
        private readonly int channels = channels;
        private double followF, volumeF;
        private long threshold = threshold;
        private int attack = attack, hold = hold, release = release;
        private long volume;
        private long follow;
        private int open;

        public int Fine { get; init; }

        /// <summary>Gets a value indicating whether the gate reads and gives floats (ample 3), as the build's GateD.</summary>
        public bool Floats { get; init; }

        /// <summary>Gets a value indicating whether a connected key decides (<see cref="Ample.Language.KeyInput"/>).</summary>
        public bool Keyed { get; init; }

        public long KeyFrames { get; set; } = -1;

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ProcessFloat(interleaved, default, frames, takeFrame);

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            if (off) return;
            bool keyed = Keyed && key.Length >= frames * channels;
            double smallest = 1.0 / (32768.0 * 65536.0), level16 = threshold;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                double level = 0;
                for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((!keyed ? interleaved[at + ch] : KeyFrames < 0 || takeFrame + f < KeyFrames ? key[at + ch] : 0f) * 32768.0));
                followF = level > followF ? level : followF - (followF / Math.Max(1, release / 4));
                if (followF > level16) open = hold;
                else if (open > 0) open--;
                double target = open > 0 || followF > level16 ? 1.0 : 0.0;
                volumeF += target > volumeF ? Math.Max(smallest, (target - volumeF) / attack) : (target - volumeF) / release;
                volumeF = Math.Clamp(volumeF, 0, 1);
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = (float)(interleaved[at + ch] * 32768.0 * volumeF / 32768.0);
            }
        }

        public string BlockType => "gate";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not GateStream o || o.off != off || o.channels != channels || o.Fine != Fine || o.Keyed != Keyed) return false;
            (threshold, attack, hold, release) = (o.threshold, o.attack, o.hold, o.release);
            return true;
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, default, frames, -1);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            if (off) return;
            bool keyed = Keyed && key.Length >= frames * channels;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                long level = 0;
                for (int ch = 0; ch < channels; ch++) level = Math.Max(level, Math.Abs((long)(!keyed ? interleaved[at + ch] : KeyFrames < 0 || takeFrame + f < KeyFrames ? key[at + ch] : 0)));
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

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref threshold); io.Io(ref attack); io.Io(ref hold); io.Io(ref release); io.Io(ref volume); io.Io(ref follow); io.Io(ref open); io.Io(ref followF); io.Io(ref volumeF);
        }

        public void Reset()
        {
            volume = 0;
            follow = 0;
            followF = 0;
            volumeF = 0;
            open = 0;
        }
    }

    /// <summary>The plain filter: two one-pole low passes in a row, or two one-pole high passes, with the engine's pair cutoffs; state per channel.</summary>
    private sealed class FilterStream(bool off, bool high, long a, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly double[] stateF = new double[8];
        private readonly bool off = off;
        private readonly bool high = high;
        private readonly int channels = channels;
        private long a = a;
        private readonly long[] first = new long[2];
        private readonly long[] second = new long[2];
        private readonly long[] inFirst = new long[2];
        private readonly long[] inSecond = new long[2];

        public string BlockType => "filter";

        /// <summary>Gets a value indicating whether the filter reads and gives floats (ample 3), as the build's FilterD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                long c = glide.Left == 0 ? a : glide.Next((int)a);
                double k = c / 32768.0;
                long b = 32768 - c, g = (32768 + b) >> 1;
                for (int ch = 0; ch < channels; ch++)
                {
                    // the build's FilterD: two stages in double at the 16-bit scale; stateF holds, per channel, the two stages (low pass: one value each; high pass: in and out each)
                    int i = (f * channels) + ch, s = ch * 4;
                    double x = interleaved[i] * 32768.0, y;
                    if (high)
                    {
                        double o1 = Engine.Vanishing.Settled(((g * (x - stateF[s])) + (b * stateF[s + 1])) / 32768.0);
                        stateF[s] = x;
                        stateF[s + 1] = o1;
                        y = Engine.Vanishing.Settled(((g * (o1 - stateF[s + 2])) + (b * stateF[s + 3])) / 32768.0);
                        stateF[s + 2] = o1;
                        stateF[s + 3] = y;
                    }
                    else
                    {
                        stateF[s] = Engine.Vanishing.Settled(stateF[s] + (k * (x - stateF[s])));
                        stateF[s + 1] = Engine.Vanishing.Settled(stateF[s + 1] + (k * (stateF[s] - stateF[s + 1])));
                        y = stateF[s + 1];
                    }

                    interleaved[i] = (float)(y / 32768.0);
                }
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not FilterStream o || o.off != off || o.high != high || o.channels != channels || o.Fine != Fine) return false;
            glide.Retune((int)a, (int)o.a);   // P1c: the coefficient moves over Ramp.Frames frames, so a turned cutoff does not click
            a = o.a;
            return true;
        }

        private Ramp glide;

        public int Fine { get; init; }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                long c = glide.Left == 0 ? a : glide.Next((int)a);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    if (high)
                    {
                        long stage = AudioEffects.HighPassStep(x, c, ref inFirst[ch], ref first[ch], Fine);
                        interleaved[i] = FixedAudio.Clip((int)AudioEffects.HighPassStep(stage, c, ref inSecond[ch], ref second[ch], Fine));
                    }
                    else
                    {
                        first[ch] += c * (((long)x << Fine) - first[ch]) >> 15;
                        second[ch] += c * ((AudioEffects.Rounded(first[ch], Fine) << Fine) - second[ch]) >> 15;
                        interleaved[i] = FixedAudio.Clip((int)AudioEffects.Rounded(second[ch], Fine));
                    }
                }
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref a); io.Io(first); io.Io(second); io.Io(inFirst); io.Io(inSecond); io.Io(stateF); io.Io(ref glide);
        }

        public void Reset()
        {
            Array.Clear(first);
            Array.Clear(second);
            Array.Clear(inFirst);
            Array.Clear(stateF);
            Array.Clear(inSecond);
        }
    }

    /// <summary>Mid/side width as the engine computes it: 100 percent leaves the image, 0 folds to mono, 200 doubles the side.</summary>
    // a 2.0 effect whose values the twin cannot play (a curve): Create gives null for it
    // a twin whose float switch is set after it is made (the room models)
    private interface IFloatable
    {
        bool Floats { get; set; }
    }

    private static IStreamingEffect? WithFloats(IStreamingEffect? twin, string type, StreamTiming? timing)
    {
        if (twin is IFloatable f) f.Floats = FloatsOf(type, timing);
        return twin;
    }

    private sealed class Refused(string why) : IStreamingEffect
    {
        public static readonly Refused Instance = new("uses a value that changes over time: it plays from its take.");

        public static readonly Refused NoTiming = new("has no live form without the song's timing: it plays from its take.");

        public static readonly Refused Mono = new("has no live form on a mono chain: it plays from its take.");

        public static readonly Refused Output = new("has no live form for this output: it plays from its take.");

        public static readonly Refused Linear = new("has no live form in linear phase: it plays from its take.");

        public string Why => why;

        public string BlockType => string.Empty;

        public bool Exact => false;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => throw new InvalidOperationException("not a twin");

        public void Reset()
        {
        }
    }

    // P1b of plan/pulse-live: the values the lanes of a 2.0 twin read every frame. A knob that turns copies the new values in and the core keeps its
    // rings, filters and envelopes; the shape is the text of everything else the core was made from, and a twin of another shape is made again.
    // The values are saved with the state (as the 1.x twins save what TryRetune sets); the shape is a text, which StateWalk leaves out.
    private sealed class LaneValues
    {
        private readonly string shape;

        public LaneValues(string shape, params double[] values)
        {
            this.shape = shape;
            V = values;
        }

        public double[] V { get; }

        // on the audio thread: no allocation
        public bool TakeFrom(LaneValues fresh)
        {
            if (fresh.V.Length != V.Length || !string.Equals(fresh.shape, shape, StringComparison.Ordinal)) return false;
            fresh.V.AsSpan().CopyTo(V);
            return true;
        }
    }

    // width 2.0 (the image section): the frames of the build's WidthTwo, rounded as the build rounds its output
    private sealed class WidthTwoStream(Ample.Audio.Voice.WidthPatch patch, LaneValues values, int rate) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IInputGatedFloat
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double left = interleaved[i] * 32768.0, right = interleaved[i + 1] * 32768.0;
                two.Next(ref left, ref right, values.V[0]);
                interleaved[i] = (float)(left / 32768.0);
                interleaved[i + 1] = (float)(right / 32768.0);
            }
        }

        private readonly WidthTwo two = new(patch, rate);
        private readonly LaneValues values = values;

        public bool TryRetune(IStreamingEffect fresh) => fresh is WidthTwoStream other && values.TakeFrom(other.values);

        public string BlockType => "width";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double left = interleaved[i], right = interleaved[i + 1];
                two.Next(ref left, ref right, values.V[0]);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(left));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(right));
            }
        }

        public void Reset() => two.Reset();

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        private void Walk(StateIo io)
        {
            (double low1, double low2) = two.State;
            io.Io(ref low1); io.Io(ref low2);
            two.State = (low1, low2);
            io.Io(ref values.V[0]);
        }
    }

    // delay 2.0 with fixed values: the build's DelayTwo.Core (or its taps), read as Effects.DelayWithSections reads them
    private static IStreamingEffect DelayTwoTwin(Func<string, string> T, int rate, EffectSections s, StreamTiming timing)
    {
        double bpm = rate * 60.0 * timing.BeatsPerBar / timing.SamplesPerBar;
        var patch = Ample.Audio.Voice.SynthPatchReader.ReadDelay("delay", s.Sections, s.Specs, bpm);
        if (Automation.Is(T("mix")) || Automation.Is(T("feedback")) || Automation.Is(patch.Freeze.Trim())) return Refused.Instance;
        string sync = AudioEffects.DelaySync(T("sync")).Note;
        double shared;
        if (sync.Length > 0 && sync != "off")
        {
            shared = Math.Round(Math.Min(Ample.Audio.Voice.SynthPatchReader.MaxEchoMs, Ample.Audio.Voice.Modulators.SyncedSeconds(sync, bpm) * 1000) * rate / 1000.0);
        }
        else
        {
            if (Automation.Is(T("time"))) return Refused.Instance;
            shared = Ample.Language.DelayTime.Samples(T("time"), rate, T(Ample.Language.DelayTime.Parameter).Trim().Trim('"') == Ample.Language.DelayTime.Legacy);
        }

        long songStart = timing.FirstSample;
        double mix = Math.Clamp(Ample.Language.Decibels.Hundredths(T("mix"), 3000), 0, 10000) / 10000.0;
        if (patch.Taps is { } taps)
        {
            double every = taps.TimeMs > 0 ? Math.Round(taps.TimeMs * rate / 1000.0) : shared;
            if (every * taps.Count * 1000.0 / rate > Ample.Audio.Voice.SynthPatchReader.MaxTapSpanMs) return Refused.Instance;   // the build refuses it
            LaneValues tv = new($"taps|{taps}|{patch.Dry}|{every}|{songStart}", mix);
            return new DelayTwoStream(() => new DelayTwo.TapsCore(taps, patch.Dry, _ => tv.V[0], rate, every, songStart), tv) { Floats = FloatsOf("delay", timing) };
        }

        double longest = Math.Max(shared, Math.Max(patch.LeftMs, patch.RightMs) * rate / 1000.0);
        double Side(double ms) => ms > 0 ? Math.Round(ms * rate / 1000.0) : shared;
        double left = Side(patch.LeftMs), right = Side(patch.RightMs);
        double feedback = Math.Clamp(Ample.Language.Decibels.Hundredths(T("feedback"), 3500), 0, 9000) / 10000.0;
        string f = patch.Freeze.Trim();
        double freeze = f.Length == 0 || f == "off" ? 0 : f == "on" ? 1 : Math.Clamp(Ample.Language.Decibels.Hundredths(f, 0), 0, 10000) / 10000.0;
        LaneValues v = new($"delay|{patch with { Freeze = string.Empty }}|{left}|{right}|{longest}|{songStart}", feedback, mix, freeze);
        DelayTwo.Lanes lanes = new(_ => left, _ => right, _ => v.V[0], _ => v.V[1], _ => v.V[2]);
        return new DelayTwoStream(() => new DelayTwo.Core(patch, lanes, rate, longest, songStart), v) { Floats = FloatsOf("delay", timing) };
    }

    // delay 2.0: the frames of a core of the build at the frames of the take; a seek makes the core again (its lines and filters start empty)
    private sealed class DelayTwoStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double inL = interleaved[i] * 32768.0, inR = interleaved[i + 1] * 32768.0;
                (double left, double right) = core is not null ? core.Next(take + f, inL, inR) : taps!.Next(take + f, inL, inR);
                interleaved[i] = (float)(left / 32768.0);
                interleaved[i + 1] = (float)(right / 32768.0);
            }

            take += frames;
        }

        private readonly Func<object> make;
        private readonly LaneValues values;
        private DelayTwo.Core? core;
        private DelayTwo.TapsCore? taps;
        private long take;

        public DelayTwoStream(Func<DelayTwo.Core> make, LaneValues values)
        {
            this.make = make;
            this.values = values;
            core = make();
        }

        public DelayTwoStream(Func<DelayTwo.TapsCore> make, LaneValues values)
        {
            this.make = make;
            this.values = values;
            taps = make();
        }

        public bool TryRetune(IStreamingEffect fresh) => fresh is DelayTwoStream other && values.TakeFrom(other.values);

        public string BlockType => "delay";

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double left, double right) = core is not null ? core.Next(take + f, interleaved[i], interleaved[i + 1]) : taps!.Next(take + f, interleaved[i], interleaved[i + 1]);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(left));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(right));
            }

            take += frames;
        }

        public void Reset()
        {
            object fresh = make();
            core = fresh as DelayTwo.Core;
            taps = fresh as DelayTwo.TapsCore;
            take = 0;
        }
    }

    // compressor 2.0: the build's detector, curve and smoothing (CompressorTwo.Live), the sound held back by the look-ahead; a mono input is one channel
    private sealed class DynamicsTwoStream : IFloatKeyedStreamingEffect, IGainReductionMeter, IRetunableEffect, IStatefulEffect
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ProcessFloat(interleaved, default, frames, takeFrame);

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> keyFrames, int frames, long takeFrame)
        {
            take = takeFrame;
            double most = 0;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                long t = take + f;
                x[0] = interleaved[i] * 32768.0;
                x[1] = interleaved[i + 1] * 32768.0;
                double[]? heard = null;
                if (keyed)
                {
                    bool inside = keyFrames.Length > i + 1 && (KeyFrames < 0 || t < KeyFrames);
                    key[0] = inside ? keyFrames[i] * 32768.0 : 0;
                    key[1] = inside ? keyFrames[i + 1] * 32768.0 : 0;
                    heard = key;
                }

                core.Next(t, x, heard, output);
                most = Math.Max(most, core.LastReductionDb);
                interleaved[i] = (float)(output[0] / 32768.0);
                interleaved[i + 1] = (float)(output[core.Channels > 1 ? 1 : 0] / 32768.0);
            }

            take += frames;
            Volatile.Write(ref lastGain, (int)Math.Clamp(Math.Round(32768 * EngineMath.Exp10(-most / 20)), 0, 32768));
        }

        private readonly Func<ILiveDynamics> make;
        private readonly LaneValues values;
        private readonly bool keyed;
        private readonly double[] x, key, output;
        private ILiveDynamics core;
        private long take;
        private int lastGain = 32768;

        public DynamicsTwoStream(string type, Func<ILiveDynamics> make, bool keyed, LaneValues values)
        {
            BlockType = type;
            this.make = make;
            this.values = values;
            this.keyed = keyed;
            core = make();
            x = new double[2];
            key = new double[2];
            output = new double[2];
        }

        public string BlockType { get; }

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => core.Latency;

        public long KeyFrames { get; set; } = -1;

        public int LastGainQ15 => Volatile.Read(ref lastGain);

        public bool TryRetune(IStreamingEffect fresh) => fresh is DynamicsTwoStream other && values.TakeFrom(other.values);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Run(interleaved, default, frames, false);
        }

        public void Process(Span<int> interleaved, int frames) => Run(interleaved, default, frames, false);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> keyFrames, int frames, long takeFrame)
        {
            take = takeFrame;
            Run(interleaved, keyFrames, frames, true);
        }

        private void Run(Span<int> interleaved, ReadOnlySpan<int> keyFrames, int frames, bool withKey)
        {
            double most = 0;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                long t = take + f;
                x[0] = interleaved[i];
                x[1] = interleaved[i + 1];
                double[]? heard = null;
                if (keyed)
                {
                    // the build reads the key as long as it is and 0 after its end
                    bool inside = withKey && (KeyFrames < 0 || t < KeyFrames);
                    key[0] = inside ? keyFrames[i] : 0;
                    key[1] = inside ? keyFrames[i + 1] : 0;
                    heard = key;
                }

                core.Next(t, x, heard, output);
                most = Math.Max(most, core.LastReductionDb);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(output[0]));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(output[core.Channels > 1 ? 1 : 0]));
            }

            take += frames;
            Volatile.Write(ref lastGain, (int)Math.Clamp(Math.Round(32768 * EngineMath.Exp10(-most / 20)), 0, 32768));
        }

        public void Reset()
        {
            core = make();
            take = 0;
        }
    }

    // distortion 2.0 (saturation { model density3 | purestdrive | mackity | tube2 }): the build's AirwindowsSaturation one frame at a time, rounded as the build rounds its output
    private sealed class SaturationTwoStream(string model, LaneValues values, int channels, int rate) : IRetunableEffect, IFloatStreamingEffect, IStatefulEffect
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            core.Begin();
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                double l = interleaved[i], r = channels > 1 ? interleaved[i + 1] : l;
                core.Next(ref l, ref r);
                interleaved[i] = (float)l;
                if (channels > 1) interleaved[i + 1] = (float)r;
            }
        }

        private readonly LaneValues values = values;   // the knobs, in the order of the plugin's parameters
        private readonly Ample.Audio.Engine.AirwindowsSaturation core = new(model, rate, values.V);

        public string BlockType => "distortion";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TryRetune(IStreamingEffect fresh) => fresh is SaturationTwoStream other && values.TakeFrom(other.values);

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public void Process(Span<int> interleaved, int frames)
        {
            core.Begin();   // the knobs may have turned since the last buffer
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                double l = interleaved[i] / 32768.0, r = channels > 1 ? interleaved[i + 1] / 32768.0 : l;
                core.Next(ref l, ref r);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                if (channels > 1) interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }
        }

        public void Reset() => core.Reset();
    }

    // bitcrusher 2.0 (crusher { model bitglitter }): the build's AirwindowsLofi one frame at a time, rounded as the build rounds its output
    private sealed class LofiTwoStream(string model, LaneValues values, int channels, int rate) : IRetunableEffect, IFloatStreamingEffect, IInputGatedFloat, IStatefulEffect
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            core.Begin();
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                double l = interleaved[i], r = channels > 1 ? interleaved[i + 1] : l;
                core.Next(ref l, ref r);
                interleaved[i] = (float)l;
                if (channels > 1) interleaved[i + 1] = (float)r;
            }
        }

        private readonly LaneValues values = values;   // the knobs, in the order of the plugin's parameters
        private readonly Ample.Audio.Engine.AirwindowsLofi core = new(model, rate, values.V);

        public string BlockType => "bitcrusher";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TryRetune(IStreamingEffect fresh) => fresh is LofiTwoStream other && values.TakeFrom(other.values);

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public void Process(Span<int> interleaved, int frames)
        {
            core.Begin();   // the knobs may have turned since the last buffer
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                double l = interleaved[i] / 32768.0, r = channels > 1 ? interleaved[i + 1] / 32768.0 : l;
                core.Next(ref l, ref r);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                if (channels > 1) interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }
        }

        public void Reset() => core.Reset();
    }

    // reverb 2.0: a room per side as the build makes them, its width and its mix, rounded as the build rounds its output
    private sealed class ReverbTwoStream(Ample.Audio.Voice.ReverbPatch patch, double size, LaneValues values, int rate) : IRetunableEffect, IFloatStreamingEffect, IStatefulEffect
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double dryL = interleaved[i] * 32768.0, dryR = interleaved[i + 1] * 32768.0;
                double wetL = left.Next(take + f, dryL), wetR = right.Next(take + f, dryR), mix = values.V[0];
                if (patch.Width != 1)
                {
                    double mid = (wetL + wetR) / 2, side = (wetL - wetR) / 2 * patch.Width;
                    wetL = mid + side;
                    wetR = mid - side;
                }

                interleaved[i] = (float)(((dryL * patch.Dry) + (wetL * mix)) / 32768.0);
                interleaved[i + 1] = (float)(((dryR * patch.Dry) + (wetR * mix)) / 32768.0);
            }

            take += frames;
        }

        private readonly LaneValues values = values;   // mix, freeze
        private readonly ReverbTwo.Room left = new(patch, rate, size, false, _ => values.V[1]), right = new(patch, rate, size, true, _ => values.V[1]);
        private long take;

        public bool TryRetune(IStreamingEffect fresh) => fresh is ReverbTwoStream other && values.TakeFrom(other.values);

        public string BlockType => "reverb";

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double dryL = interleaved[i], dryR = interleaved[i + 1];
                double wetL = left.Next(take + f, dryL), wetR = right.Next(take + f, dryR), mix = values.V[0];
                if (patch.Width != 1)
                {
                    double mid = (wetL + wetR) / 2, side = (wetL - wetR) / 2 * patch.Width;
                    wetL = mid + side;
                    wetR = mid - side;
                }

                interleaved[i] = FixedAudio.Clip((long)Math.Round((dryL * patch.Dry) + (wetL * mix)));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round((dryR * patch.Dry) + (wetR * mix)));
            }

            take += frames;
        }

        public void Reset()
        {
            left.Reset();
            right.Reset();
            take = 0;
        }
    }

    // reverb 2.0, room { model freeverb }: Jezar's Freeverb one frame at a time, the build's floats (ReverbFreeverb). The five knobs and a fixed freeze
    // are live values (a turn keeps the tail); a freeze curve is read at the song sample of each frame as the build reads it (CurveReader.PerSample).
    private sealed class FreeverbStream(LlamaCurve? freezeCurve, StreamTiming? timing, LaneValues values, int rate)
        : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IFloatable
    {
        /// <summary>Gets or sets a value indicating whether the twin reads and gives floats (ample 3): the build's model in full scale, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            double[] v = values.V;
            if (!made || v[0] != used[0] || v[1] != used[1] || v[2] != used[2] || v[3] != used[3] || v[4] != used[4])
            {
                plain = ReverbFreeverb.Coefficients(v[0], v[1], v[2], v[3], v[4], false);
                held = ReverbFreeverb.Coefficients(v[0], v[1], v[2], v[3], v[4], true);
                for (int k = 0; k < 5; k++) used[k] = v[k];
                made = true;
            }

            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double level = freezeCurve is null ? v[5] : freezeCurve.At(timing!.SongSample(take + f) - ((long)(timing.FirstBar - 1) * timing.SamplesPerBar)) / 100;
                var c = ReverbFreeverb.Frozen(level) ? held : plain;
                float inL = interleaved[i], inR = interleaved[i + 1];
                (float l, float r) = model.Next(inL, inR, c.Feedback, c.Damp1, c.Damp2, c.Gain, c.Wet1, c.Wet2, c.Dry);
                interleaved[i] = (float)l;
                interleaved[i + 1] = (float)r;
            }

            take += frames;
        }

        private readonly LaneValues values = values;   // room-size, damping, width, wet, dry, freeze
        private readonly ReverbFreeverb.Model model = new(rate);
        private readonly double[] used = new double[5];
        private (float Feedback, float Damp1, float Damp2, float Gain, float Wet1, float Wet2, float Dry) plain, held;
        private bool made;
        private long take;

        public static FreeverbStream? Make(Ample.Audio.Voice.FreeverbKnobs knobs, StreamTiming? timing, int rate)
        {
            (LlamaCurve? curve, double freeze, bool ok) = Freeze(knobs.Freeze, timing);
            if (!ok) return null;
            string f = knobs.Freeze.Trim();
            LaneValues v = new($"reverb-freeverb|{rate}|{(curve is null ? string.Empty : f)}", knobs.RoomSize, knobs.Damping, knobs.Width, knobs.Wet, knobs.Dry, freeze);
            return new FreeverbStream(curve, timing, v, rate);
        }

        /// <summary>The twin of a Freeverb room of either flavour (the STK one has a stream of its own), or null when its freeze curve cannot be followed.</summary>
        /// <param name="knobs">The knobs.</param>
        /// <param name="timing">The song's timing.</param>
        /// <param name="rate">The sample rate.</param>
        /// <returns>The twin or null.</returns>
        public static IStreamingEffect? For(Ample.Audio.Voice.FreeverbKnobs knobs, StreamTiming? timing, int rate) =>
            knobs.Flavour == "stk" ? FreeverbStkStream.Make(knobs, timing, rate) : Make(knobs, timing, rate);

        internal static (LlamaCurve? Curve, double Level, bool Ok) Freeze(string text, StreamTiming? timing)
        {
            string f = text.Trim();
            if (Automation.Is(f))
            {
                if (timing is null) return (null, 0, false);
                LlamaCurve? curve = LlamaCurve.Follow(f, timing.SamplesPerBar, timing.SongRate, timing.FirstBar, 0, 100);
                return (curve, 0, curve is not null);
            }

            return (null, f.Length == 0 || f == "off" ? 0 : f == "on" ? 1 : Math.Clamp(Ample.Language.Decibels.Hundredths(f, 0), 0, 10000) / 10000.0, true);
        }

        public bool TryRetune(IStreamingEffect fresh) => fresh is FreeverbStream other && values.TakeFrom(other.values);

        public string BlockType => "reverb";

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            double[] v = values.V;
            if (!made || v[0] != used[0] || v[1] != used[1] || v[2] != used[2] || v[3] != used[3] || v[4] != used[4])
            {
                plain = ReverbFreeverb.Coefficients(v[0], v[1], v[2], v[3], v[4], false);
                held = ReverbFreeverb.Coefficients(v[0], v[1], v[2], v[3], v[4], true);
                for (int k = 0; k < 5; k++) used[k] = v[k];
                made = true;
            }

            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double level = freezeCurve is null ? v[5] : freezeCurve.At(timing!.SongSample(take + f) - ((long)(timing.FirstBar - 1) * timing.SamplesPerBar)) / 100;
                var c = ReverbFreeverb.Frozen(level) ? held : plain;
                float inL = (float)(interleaved[i] / 32768.0), inR = (float)(interleaved[i + 1] / 32768.0);
                (float l, float r) = model.Next(inL, inR, c.Feedback, c.Damp1, c.Damp2, c.Gain, c.Wet1, c.Wet2, c.Dry);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }

            take += frames;
        }

        public void Reset()
        {
            model.Clear();
            take = 0;
        }
    }

    // the STK flavour of Freeverb (freeverb { flavour stk }): the doubles of ReverbFreeverbStk.Process frame by frame, the knobs turn live and keep the tail
    private sealed class FreeverbStkStream(LlamaCurve? freezeCurve, StreamTiming? timing, LaneValues values, int rate)
        : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IFloatable
    {
        /// <summary>Gets or sets a value indicating whether the twin reads and gives floats (ample 3): the build's model in full scale, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            double[] v = values.V;
            if (!made || v[0] != used[0] || v[1] != used[1] || v[2] != used[2] || v[3] != used[3])
            {
                plain = ReverbFreeverbStk.Update(v[0], v[1], v[2], v[3], false);
                held = ReverbFreeverbStk.Update(v[0], v[1], v[2], v[3], true);
                for (int k = 0; k < 4; k++) used[k] = v[k];
                made = true;
            }

            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double level = freezeCurve is null ? v[4] : freezeCurve.At(timing!.SongSample(take + f) - ((long)(timing.FirstBar - 1) * timing.SamplesPerBar)) / 100;
                (double l, double r) = model.Next(interleaved[i], interleaved[i + 1], ReverbFreeverb.Frozen(level) ? held : plain);
                interleaved[i] = (float)l;
                interleaved[i + 1] = (float)r;
            }

            take += frames;
        }

        private readonly LaneValues values = values;   // room-size, damping, width, mix, freeze
        private readonly ReverbFreeverbStk.Model model = new(rate);
        private readonly double[] used = new double[4];
        private ReverbFreeverbStk.Coefficients plain, held;
        private bool made;
        private long take;

        public static FreeverbStkStream? Make(Ample.Audio.Voice.FreeverbKnobs knobs, StreamTiming? timing, int rate)
        {
            (LlamaCurve? curve, double level, bool ok) = FreeverbStream.Freeze(knobs.Freeze, timing);
            if (!ok) return null;
            string shape = $"reverb-freeverb-stk|{rate}|{(curve is null ? string.Empty : knobs.Freeze.Trim())}";
            return new FreeverbStkStream(curve, timing, new LaneValues(shape, knobs.RoomSize, knobs.Damping, knobs.Width, knobs.Mix, level), rate);
        }

        public bool TryRetune(IStreamingEffect fresh) => fresh is FreeverbStkStream other && values.TakeFrom(other.values);

        public string BlockType => "reverb";

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            double[] v = values.V;
            if (!made || v[0] != used[0] || v[1] != used[1] || v[2] != used[2] || v[3] != used[3])
            {
                plain = ReverbFreeverbStk.Update(v[0], v[1], v[2], v[3], false);
                held = ReverbFreeverbStk.Update(v[0], v[1], v[2], v[3], true);
                for (int k = 0; k < 4; k++) used[k] = v[k];
                made = true;
            }

            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double level = freezeCurve is null ? v[4] : freezeCurve.At(timing!.SongSample(take + f) - ((long)(timing.FirstBar - 1) * timing.SamplesPerBar)) / 100;
                (double l, double r) = model.Next(interleaved[i] / 32768.0, interleaved[i + 1] / 32768.0, ReverbFreeverb.Frozen(level) ? held : plain);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }

            take += frames;
        }

        public void Reset()
        {
            model.Clear();
            take = 0;
        }
    }

    // reverb 2.0, room { model kcybercity }: Airwindows kCyberCity one frame at a time, the plugin's doubles (ReverbKCyberCity). The three knobs are live
    // values (a turn keeps the tail, as the plugin does between blocks); the state holds the delay lines and the noise generators of the room.
    private sealed class KCyberCityStream(LaneValues values, int rate) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IFloatable
    {
        /// <summary>Gets or sets a value indicating whether the twin reads and gives floats (ample 3): the build's model in full scale, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            double[] v = values.V;
            model.Set(v[0], v[1], v[2], rate);
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double l, double r) = model.Next(interleaved[i], interleaved[i + 1]);
                interleaved[i] = (float)l;
                interleaved[i + 1] = (float)r;
            }
        }

        private readonly LaneValues values = values;   // regen, position, dry-wet
        private readonly ReverbKCyberCity.Model model = new();

        public static KCyberCityStream Make(Ample.Audio.Voice.KCyberCityKnobs knobs, int rate) =>
            new(new LaneValues($"reverb-kcybercity|{rate}", knobs.Regen, knobs.Position, knobs.DryWet), rate);

        public bool TryRetune(IStreamingEffect fresh) => fresh is KCyberCityStream other && values.TakeFrom(other.values);

        public string BlockType => "reverb";

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame) => Process(interleaved, frames);

        public void Process(Span<int> interleaved, int frames)
        {
            double[] v = values.V;
            model.Set(v[0], v[1], v[2], rate);
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double l, double r) = model.Next(interleaved[i] / 32768.0, interleaved[i + 1] / 32768.0);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }
        }

        public void Reset() => model.Reset();
    }

    // chorus 2.0: the frames of the build's ChorusTwo.Core at the frames of the take, rounded as the build rounds its output
    // peq and eq 2.0: the build's bands one frame at a time on the frames of the take; a jump makes the filters again (they start empty)
    private sealed class PeqTwoStream(string type, Func<PeqRenderer.Live> make, bool stereo) : IStatefulEffect, IFloatStreamingEffect, IInputGatedFloat
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame != take) core = make();
            take = takeFrame;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double left = interleaved[i] * 32768.0, right = interleaved[i + 1] * 32768.0;
                core.Next(take + f, ref left, ref right);
                interleaved[i] = (float)(left / 32768.0);
                interleaved[i + 1] = stereo ? (float)(right / 32768.0) : interleaved[i];
            }

            take += frames;
        }

        private PeqRenderer.Live core = make();
        private long take;

        public string BlockType => type;

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (takeFrame != take) core = make();
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                double left = interleaved[i], right = interleaved[i + 1];
                core.Next(take + f, ref left, ref right);
                int l = FixedAudio.Clip((long)Math.Round(left));
                interleaved[i] = l;
                interleaved[i + 1] = stereo ? FixedAudio.Clip((long)Math.Round(right)) : l;
            }

            take += frames;
        }

        public void Reset()
        {
            core = make();
            take = 0;
        }
    }

    private sealed class ChorusTwoStream(ChorusTwo.Core core, LaneValues values) : IRetunableEffect, IFloatStreamingEffect, IStatefulEffect
    {
        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's core in the 16-bit scale, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double left, double right) = core.Next(take + f, interleaved[i] * 32768.0, interleaved[i + 1] * 32768.0);
                interleaved[i] = (float)(left / 32768.0);
                interleaved[i + 1] = (float)(right / 32768.0);
            }

            take += frames;
        }

        private readonly LaneValues values = values;
        private long take;

        public bool TryRetune(IStreamingEffect fresh) => fresh is ChorusTwoStream other && values.TakeFrom(other.values);

        public string BlockType => "chorus";

        public bool Exact => true;

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double left, double right) = core.Next(take + f, interleaved[i], interleaved[i + 1]);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(left));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(right));
            }

            take += frames;
        }

        public void Reset()
        {
            core.Reset();
            take = 0;
        }
    }

    private sealed class WidthStream(bool off, int width, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IInputGatedFloat
    {
        private readonly bool off = off;
        private readonly int channels = channels;
        private int width = width;
        private Ramp widthRamp;
        public string BlockType => "width";

        /// <summary>Gets a value indicating whether the width reads and gives float takes (ample 3, <see cref="FloatTake.Makes(string, bool, FloatMode)"/>), as the build's width.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        // the build's float width (Effect.WidthD): double at the 16-bit scale, no rounding and no clip; a mono take passes as it is
        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (off || channels < 2) return;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2, w = widthRamp.Next(width);
                double left = interleaved[i] * 32768.0, right = interleaved[i + 1] * 32768.0;
                double mid = (left + right) / 2, side = (left - right) * w / 20000.0;
                interleaved[i] = (float)((mid + side) / 32768.0);
                interleaved[i + 1] = (float)((mid - side) / 32768.0);
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not WidthStream o || o.off != off || o.channels != channels || o.Floats != Floats) return false;
            widthRamp.Retune(width, o.width);
            width = o.width;
            return true;
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off || channels < 2) return;
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2, w = widthRamp.Next(width);
                long mid = (interleaved[i] + (long)interleaved[i + 1]) >> 1;
                long side = (interleaved[i] - (long)interleaved[i + 1]) * w / 20000;
                interleaved[i] = FixedAudio.Clip(mid + side);
                interleaved[i + 1] = FixedAudio.Clip(mid - side);
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref width); io.Io(ref widthRamp);
        }

        public void Reset() => widthRamp.Left = 0;
    }

    /// <summary>The bitcrusher: fewer bits and a held sample every <c>downsample</c> samples counted from the start of the take, blended by mix.</summary>
    private sealed class CrushStream(bool off, int bits, int hold, int mix, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IInputGatedFloat
    {
        private readonly double[] heldF = new double[2];
        private readonly bool off = off;
        private readonly int channels = channels;
        private int bits = bits, hold = hold, mix = mix;
        private Ramp mixRamp;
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

        /// <summary>Gets a value indicating whether the bitcrusher reads and gives floats (ample 3, a fixed mix), as the build's CrushD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            if (off) return;
            double grid = 1 << (16 - bits);
            for (int f = 0; f < frames; f++)
            {
                int mx = mixRamp.Next(mix);
                int pm = MixAt(first + f);
                if (pm >= 0) mx = pm;
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0;
                    if ((first + f) % hold == 0) heldF[ch] = Math.Floor(x / grid) * grid;
                    interleaved[i] = (float)(((x * (10000 - mx) / 10000.0) + (heldF[ch] * mx / 10000.0)) / 32768.0);
                }
            }
        }

        public string BlockType => "bitcrusher";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not CrushStream o || o.off != off || o.channels != channels || o.MixCurve is not null || MixCurve is not null) return false;
            mixRamp.Retune(mix, o.mix);
            (bits, hold, mix) = (o.bits, o.hold, o.mix);
            return true;
        }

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
                int p = MixAt(first + f), mx = mixRamp.Next(mix);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    // the hold counts from the take's start (the take frame), so after a seek it holds on the same samples as the build (W66)
                    if ((first + f) % hold == 0) held[ch] = (x >> shift) << shift;
                    interleaved[i] = p < 0 ? FixedAudio.Clip(((long)x * (10000 - mx) / 10000) + ((long)held[ch] * mx / 10000)) : Blend(x, held[ch], p);
                }
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref bits); io.Io(ref hold); io.Io(ref mix); io.Io(ref mixRamp); io.Io(held); io.Io(heldF); io.Io(ref take);
        }

        public void Reset()
        {
            take = 0;
            mixRamp.Left = 0;
            Array.Clear(held);
            Array.Clear(heldF);
        }
    }

    /// <summary>
    /// The distortion: the shaping at four times the rate (<see cref="DistortionOversampler"/>, ample 3; its output and the dry sound are
    /// <see cref="DistortionOversampler.Latency"/> frames late) or the four points on a line of ample-legacy-v0.2.2, then the tone low-pass, the level, then the
    /// dry and wet blend; state per channel.
    /// </summary>
    private sealed class DistortionStream(bool off, long gain, bool hard, int level, long tone, int mix, int channels, bool oversample) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        // float state (ample 3): the build's DistortionOversampler.RunD one sample at a time, per channel
        private readonly double[][] inputsF = [new double[50], new double[50]], pointsF = [new double[200], new double[200]];
        private readonly double[][] dryF = [new double[DistortionOversampler.Latency + 1], new double[DistortionOversampler.Latency + 1]];
        private readonly int[] inputAtF = new int[2], pointAtF = new int[2];
        private readonly double[] previousF = new double[2], stateF = new double[2];
        private readonly bool off = off;
        private readonly int channels = channels;
        private readonly bool oversample = oversample;
        private readonly DistortionOversampler[] shapers = oversample ? [new(), new()] : [];
        private long t;
        private long gain = gain, tone = tone;
        private bool hard = hard;
        private int level = level, mix = mix;
        private Ramp levelRamp, mixRamp;
        private readonly long[] previous = new long[2];
        private readonly long[] state = new long[2];

        public string BlockType => "distortion";

        /// <summary>Gets a value indicating whether the distortion reads and gives floats (ample 3, fixed values, a fixed mix), as the build's DistortionD.</summary>
        public bool Floats { get; init; }

        /// <summary>Gets the drive as the build's DistortionD reads it (a product of 12 dB stages in double, 1 is 0 dB).</summary>
        public double DriveD { get; set; } = 1;

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (off) return;
            double k = tone / 32768.0;
            for (int f = 0; f < frames; f++, t++)
            {
                bool ready = !oversample || t >= DistortionOversampler.Latency;
                double lv = levelRamp.Next(level) / 32768.0, mx = mixRamp.Next(mix);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0, driven, dry;
                    if (oversample)
                    {
                        // RunD: the 25-tap up filters, the shaper at four times the rate and the 97-tap down filter, in doubles; the output is Latency samples late
                        double[] inputs = inputsF[ch], points = pointsF[ch];
                        int inputAt = inputAtF[ch], pointAt = pointAtF[ch];
                        inputs[inputAt] = x;
                        inputs[inputAt + 25] = x;
                        int newest = inputAt + 25;
                        for (int phase = 0; phase < 4; phase++)
                        {
                            int[] taps = DistortionOversampler.Up[phase];
                            double sum = 0;
                            for (int m = 0; m < taps.Length; m++) sum += taps[m] / 65536.0 * inputs[newest - m];
                            double driven4 = sum * DriveD;
                            double shaped = hard ? Math.Clamp(driven4, -32767.0, 32767.0) : driven4 * 32767.0 / (32768.0 + Math.Abs(driven4));
                            points[pointAt + phase] = shaped;
                            points[pointAt + phase + 100] = shaped;
                        }

                        int centre = pointAt + 100;
                        double acc = 0;
                        for (int j = 0; j < DistortionOversampler.Down.Length; j++) acc += DistortionOversampler.Down[j] / 65536.0 * points[centre - j];
                        inputAtF[ch] = inputAt == 24 ? 0 : inputAt + 1;
                        pointAtF[ch] = pointAt == 96 ? 0 : pointAt + 4;
                        driven = acc;
                        int slot = (int)(t % (DistortionOversampler.Latency + 1)), old = (int)((t + 1) % (DistortionOversampler.Latency + 1));
                        dryF[ch][slot] = x;
                        dry = dryF[ch][old];
                    }
                    else
                    {
                        double sum = 0;
                        for (int j = 1; j <= 4; j++)
                        {
                            double v = (previousF[ch] + ((x - previousF[ch]) * j / 4)) * DriveD;
                            sum += hard ? Math.Clamp(v, -32767.0, 32767.0) : v * 32767.0 / (32768.0 + Math.Abs(v));
                        }

                        previousF[ch] = x;
                        driven = sum / 4;
                        dry = x;
                    }

                    if (!ready)
                    {
                        interleaved[i] = 0;
                        continue;
                    }

                    stateF[ch] += k * (driven - stateF[ch]);
                    interleaved[i] = (float)(((dry * (10000 - mx)) + (stateF[ch] * lv * mx)) / 10000 / 32768.0);
                }
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not DistortionStream o || o.off != off || o.channels != channels || o.oversample != oversample || o.Floats != Floats) return false;
            levelRamp.Retune(level, o.level);
            mixRamp.Retune(mix, o.mix);
            (gain, hard, level, tone, mix) = (o.gain, o.hard, o.level, o.tone, o.mix);
            DriveD = o.DriveD;
            return true;
        }

        public bool Exact => true;

        public int LatencyFrames => off || !oversample ? 0 : DistortionOversampler.Latency;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            if (oversample)
            {
                ProcessOversampled(interleaved, frames);
                return;
            }

            for (int f = 0; f < frames; f++)
            {
                int lv = levelRamp.Next(level), mx = mixRamp.Next(mix);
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
                    int wet = (int)((long)(int)state[ch] * lv >> 15);
                    interleaved[i] = FixedAudio.Clip((((long)x * (10000 - mx)) + ((long)wet * mx)) / 10000);
                }
            }
        }

        // the first Latency frames give the samples before the take (silence out, no filter state); then the build's sample of Latency frames ago
        private void ProcessOversampled(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++, t++)
            {
                bool ready = t >= DistortionOversampler.Latency;
                int lv = ready ? levelRamp.Next(level) : level, mx = ready ? mixRamp.Next(mix) : mix;
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    DistortionOversampler shaper = shapers[ch];
                    int driven = shaper.Step(interleaved[i], gain, hard);
                    if (!ready)
                    {
                        interleaved[i] = 0;
                        continue;
                    }

                    state[ch] += tone * (driven - state[ch]) >> 15;
                    int wet = (int)((long)(int)state[ch] * lv >> 15);
                    interleaved[i] = FixedAudio.Clip((((long)shaper.Dry * (10000 - mx)) + ((long)wet * mx)) / 10000);
                }
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref gain); io.Io(ref tone); io.Io(ref hard); io.Io(ref level); io.Io(ref mix); io.Io(ref levelRamp); io.Io(ref mixRamp);
            io.Io(previous); io.Io(state); io.Io(ref t);
            io.Io(inputsF); io.Io(pointsF); io.Io(dryF); io.Io(inputAtF); io.Io(pointAtF); io.Io(previousF); io.Io(stateF);
            foreach (DistortionOversampler shaper in shapers)
            {
                io.Io(shaper.Inputs); io.Io(shaper.Points); io.Io(ref shaper.InputAt); io.Io(ref shaper.PointAt);
            }
        }

        public void Reset()
        {
            levelRamp.Left = 0;
            mixRamp.Left = 0;
            Array.Clear(previous);
            Array.Clear(state);
            foreach (double[] r in inputsF) Array.Clear(r);
            foreach (double[] r in pointsF) Array.Clear(r);
            foreach (double[] r in dryF) Array.Clear(r);
            Array.Clear(inputAtF);
            Array.Clear(pointAtF);
            Array.Clear(previousF);
            Array.Clear(stateF);
            t = 0;
            foreach (DistortionOversampler shaper in shapers) shaper.Reset();
        }
    }

    /// <summary>The volume block: the gain and the gain per side, as the engine multiplies them.</summary>
    private sealed class GainStream(bool off, int gain, int leftBase, int rightBase, int channels) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly bool off = off;
        private readonly int channels = channels;
        private int gain = gain, leftBase = leftBase, rightBase = rightBase;
        private Ramp gainRamp, leftRamp, rightRamp;
        public string BlockType => "volume";

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not GainStream o || o.off != off || o.channels != channels || o.Mono != Mono || o.Floats != Floats ||
                o.LeftOn != LeftOn || o.RightOn != RightOn || o.Pick != Pick || o.Curve is not null || Curve is not null || o.Fader is not null || Fader is not null)
            {
                return false;
            }

            gainRamp.Retune(gain, o.gain);
            leftRamp.Retune(leftBase, o.leftBase);
            rightRamp.Retune(rightBase, o.rightBase);
            (gain, leftBase, rightBase) = (o.gain, o.leftBase, o.rightBase);
            return true;
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        private long at;

        public LiveCurve? Curve { get; init; }

        public StreamTiming? Timing { get; init; }

        /// <summary>Gets the fixed fader (Q15) that multiplies an automated gain per sample, as the build does.</summary>
        public int CurveFader { get; init; } = 32768;

        /// <summary>Gets the moving fader, read per song sample; null when the fader is fixed (folded into the gain) or not written.</summary>
        public Fader? Fader { get; init; }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            at = takeFrame;
            Process(interleaved, frames);
        }

        /// <summary>Gets a value indicating whether the volume reads and gives floats (ample 2, <see cref="FloatTake.Makes(string, bool, FloatMode)"/>), as the build's volume.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long start = takeFrame >= 0 ? takeFrame : at;
            at = start + frames;
            if (off)
            {
                // the engine passes the float take on as it is; its left or right output is still one side of it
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
                if (gainRamp.Left > 0 || leftRamp.Left > 0 || rightRamp.Left > 0)
                {
                    int rg = gainRamp.Next(gain);
                    left = (long)rg * leftRamp.Next(leftBase);
                    right = (long)rg * rightRamp.Next(rightBase);
                }

                if (Curve is { } curve && Timing is { } t)
                {
                    int g = curve.At(t.SongSample(start + f));
                    left = (long)g * leftBase;
                    right = (long)g * rightBase;
                }

                // the build's order (VolumeRenderer, floats): the mean of both sides, then one factor per side in double, no clip
                double l = interleaved[i], r = channels > 1 ? interleaved[i + 1] : l;
                if (Mono) l = r = (l + r) / 2;
                float outLeft = LeftOn ? (float)(l * left / (32768.0 * 32768.0)) : 0f;
                float outRight = RightOn ? (float)(r * right / (32768.0 * 32768.0)) : 0f;
                if (Pick == 0) outRight = outLeft;
                else if (Pick == 1) outLeft = outRight;
                interleaved[i] = outLeft;
                if (channels > 1) interleaved[i + 1] = outRight;
            }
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
                int level = gain;
                if (gainRamp.Left > 0 || leftRamp.Left > 0 || rightRamp.Left > 0)
                {
                    int rg = level = gainRamp.Next(gain);
                    left = (long)rg * leftRamp.Next(leftBase);
                    right = (long)rg * rightRamp.Next(rightBase);
                }

                if (Curve is { } curve && Timing is { } t)
                {
                    long g = curve.At(t.SongSample(start + f));
                    if (CurveFader != 32768) g = g * CurveFader / 32768;
                    if (Fader is { } moving) g = g * moving.At(t.SongSample(start + f)) / 32768;
                    left = g * leftBase;
                    right = g * rightBase;
                }
                else if (Fader is { } moving && Timing is { } at)
                {
                    long g = (long)level * moving.At(at.SongSample(start + f)) / 32768;
                    left = g * leftBase;
                    right = g * rightBase;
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

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref gain); io.Io(ref leftBase); io.Io(ref rightBase); io.Io(ref gainRamp); io.Io(ref leftRamp); io.Io(ref rightRamp); io.Io(ref at);
        }

        public void Reset()
        {
            at = 0;
            gainRamp.Left = 0;
            leftRamp.Left = 0;
            rightRamp.Left = 0;
        }
    }

    /// <summary>The three-band eq: two one-pole low passes split the sound, each band is scaled (Q15), the state of the poles is kept per channel.</summary>
    private sealed class EqStream(bool off, int low, int mid, int high, long lowCoefficient, long highCoefficient, int channels)
        : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IInputGatedFloat
    {
        private readonly long[] a = new long[2];
        private readonly double[] af = new double[2], bf = new double[2];
        private readonly long[] b = new long[2];
        private readonly bool off = off;
        private readonly int channels = channels;
        private int low = low, mid = mid, high = high;
        private long lowCoefficient = lowCoefficient, highCoefficient = highCoefficient;

        public string BlockType => "eq";

        /// <summary>Gets a value indicating whether the eq reads and gives floats (ample 3), as the build's EqD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                int lo = low, mi = mid, hi = high;
                long lc = lowCoefficient, hc = highCoefficient;
                if ((glides[0].Left | glides[1].Left | glides[2].Left | glides[3].Left | glides[4].Left) != 0)
                {
                    lo = glides[0].Next(low);
                    mi = glides[1].Next(mid);
                    hi = glides[2].Next(high);
                    lc = glides[3].Next((int)lowCoefficient);
                    hc = glides[4].Next((int)highCoefficient);
                }

                // the build's EqD: doubles of the 16-bit scale, the Q15 numbers divided by 32768, nothing rounded or clipped
                double kLow = lc / 32768.0, kHigh = hc / 32768.0, gLow = lo / 32768.0, gMid = mi / 32768.0, gHigh = hi / 32768.0;
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0;
                    af[ch] = Engine.Vanishing.Settled(af[ch] + (kLow * (x - af[ch])));
                    bf[ch] = Engine.Vanishing.Settled(bf[ch] + (kHigh * (x - bf[ch])));
                    double y = (af[ch] * gLow) + ((bf[ch] - af[ch]) * gMid) + ((x - bf[ch]) * gHigh);
                    interleaved[i] = (float)(y / 32768.0);
                }
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not EqStream o || o.off != off || o.channels != channels || o.Fine != Fine) return false;
            // P1c: the gains and the two coefficients move over Ramp.Frames frames, so a turned knob does not click
            glides[0].Retune(low, o.low);
            glides[1].Retune(mid, o.mid);
            glides[2].Retune(high, o.high);
            glides[3].Retune((int)lowCoefficient, (int)o.lowCoefficient);
            glides[4].Retune((int)highCoefficient, (int)o.highCoefficient);
            (low, mid, high, lowCoefficient, highCoefficient) = (o.low, o.mid, o.high, o.lowCoefficient, o.highCoefficient);
            return true;
        }

        private readonly Ramp[] glides = new Ramp[5];

        public int Fine { get; init; }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                int lo = low, mi = mid, hi = high;
                long lc = lowCoefficient, hc = highCoefficient;
                if ((glides[0].Left | glides[1].Left | glides[2].Left | glides[3].Left | glides[4].Left) != 0)
                {
                    lo = glides[0].Next(low);
                    mi = glides[1].Next(mid);
                    hi = glides[2].Next(high);
                    lc = glides[3].Next((int)lowCoefficient);
                    hc = glides[4].Next((int)highCoefficient);
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    a[ch] += lc * (((long)x << Fine) - a[ch]) >> 15;
                    b[ch] += hc * (((long)x << Fine) - b[ch]) >> 15;
                    long bandLow = AudioEffects.Rounded(a[ch], Fine), under = AudioEffects.Rounded(b[ch], Fine), bandMid = under - bandLow, bandHigh = x - under;
                    interleaved[i] = FixedAudio.Clip((bandLow * lo + (bandMid * mi) + (bandHigh * hi)) >> 15);
                }
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            io.Io(ref low); io.Io(ref mid); io.Io(ref high); io.Io(ref lowCoefficient); io.Io(ref highCoefficient); io.Io(a); io.Io(b); io.Io(af); io.Io(bf);
            for (int g = 0; g < glides.Length; g++) io.Io(ref glides[g]);
        }

        public void Reset()
        {
            Array.Clear(a);
            Array.Clear(b);
            Array.Clear(af);
            Array.Clear(bf);
        }
    }

    /// <summary>The echo: the input and the echo of a delay length ago, with feedback, added to the dry sound by mix; two rings per channel hold the past.</summary>
    private sealed class DelayStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private double[][] inputF = [], echoF = [];
        // made only to hand its values to TryRetune (no rings): it refuses to play and to be retuned, so it can never be the twin that is installed
        private bool ValuesOnly { get; }

        private readonly bool off;
        private readonly int length;
        private int feedback;
        private int mix;
        private Ramp mixRamp;
        private readonly int channels;
        private readonly int[][] input;
        private readonly int[][] echo;
        private long at;

        public DelayStream(bool off, int length, int feedback, int mix, int channels, bool valuesOnly = false)
        {
            ValuesOnly = valuesOnly;
            this.off = off;
            this.length = length;
            this.feedback = feedback;
            this.mix = mix;
            this.channels = channels;
            input = valuesOnly ? [] : [new int[length], new int[length]];   // a values-only twin has no rings: it only hands its values to TryRetune
            echo = valuesOnly ? [] : [new int[length], new int[length]];
            inputF = valuesOnly ? [] : [new double[length], new double[length]];
            echoF = valuesOnly ? [] : [new double[length], new double[length]];
        }

        /// <summary>Gets a value indicating whether the delay reads and gives floats (ample 3, a fixed mix), as the build's DelayD.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (ValuesOnly) throw new InvalidOperationException("a values-only twin has no rings: it only hands its values to TryRetune");
            take = takeFrame >= 0 ? takeFrame + frames : take + frames;
            if (off) return;
            for (int f = 0; f < frames; f++, at++)
            {
                int mx = mixRamp.Next(mix);
                int pm = MixAt(take - frames + f);
                if (pm >= 0) mx = pm;
                int slot = (int)(at % length);
                for (int ch = 0; ch < channels; ch++)
                {
                    // the build's DelayD: the echo is the input and the echo of one delay ago times the feedback, in doubles of the 16-bit scale
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0;
                    double e = at >= length ? inputF[ch][slot] + (echoF[ch][slot] * feedback / 10000.0) : 0;
                    inputF[ch][slot] = x;
                    echoF[ch][slot] = e;
                    interleaved[i] = (float)((x + (e * mx / 10000.0)) / 32768.0);
                }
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

        public string BlockType => "delay";

        // feedback and mix change at once; a new length would need another ring (the caller makes the twin again)
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (ValuesOnly || fresh is not DelayStream o || o.off != off || o.length != length || o.channels != channels || o.MixCurve is not null || MixCurve is not null) return false;
            mixRamp.Retune(mix, o.mix);
            (feedback, mix) = (o.feedback, o.mix);
            return true;
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            if (ValuesOnly) throw new InvalidOperationException("a values-only twin has no rings: it only hands its values to TryRetune");
            long first = take;
            take += frames;
            if (off) return;
            for (int f = 0; f < frames; f++, at++)
            {
                int p = MixAt(first + f), mx = mixRamp.Next(mix);
                int slot = (int)(at % length);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i];
                    int e = at >= length ? input[ch][slot] + (int)((long)echo[ch][slot] * feedback / 10000) : 0;   // the ring holds the input and the echo of one delay ago
                    input[ch][slot] = x;
                    echo[ch][slot] = e;
                    interleaved[i] = p < 0 ? FixedAudio.Clip(x + ((long)e * mx / 10000)) : Blend(x, x + e, p);
                }
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        // every field that Process changes or TryRetune sets, in one order for saving and restoring
        private void Walk(StateIo io)
        {
            if (ValuesOnly) throw new InvalidOperationException("a values-only twin has no state");
            io.Io(ref feedback); io.Io(ref mix); io.Io(ref mixRamp); io.Io(ref at); io.Io(ref take); io.Io(input); io.Io(echo); io.Io(inputF); io.Io(echoF);
        }

        public void Reset()
        {
            take = 0;
            at = 0;
            mixRamp.Left = 0;
            foreach (int[] r in input) Array.Clear(r);
            foreach (int[] r in echo) Array.Clear(r);
            foreach (double[] r in inputF) Array.Clear(r);
            foreach (double[] r in echoF) Array.Clear(r);
        }
    }
}
