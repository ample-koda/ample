using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>What the sections of a <c>delay</c> 2.0 block say (plan instrument-depth M13).</summary>
/// <param name="Mode">mono, stereo, pingpong, inverted, cross or alternate.</param>
/// <param name="LeftMs">The time of the left side, or 0 for the block's time or sync.</param>
/// <param name="RightMs">As <paramref name="LeftMs"/>.</param>
/// <param name="Pan">The balance of the echoes, -1..1.</param>
/// <param name="Count">The number of echoes, 0 for as many as the feedback gives.</param>
/// <param name="Dry">The level of the sound itself.</param>
/// <param name="Input">The level into the echoes.</param>
/// <param name="LowCutHz">0 is off.</param>
/// <param name="HighCutHz">0 is off.</param>
/// <param name="Saturation">0..1.</param>
/// <param name="WobbleHz">The speed of the change of the time.</param>
/// <param name="WobbleMs">How far it moves.</param>
/// <param name="Duck">0..1.</param>
/// <param name="DuckReleaseMs">How fast the echoes come back.</param>
/// <param name="Freeze">off, on, a percent or a curve: how far new sound is kept out and the echoes are held.</param>
/// <param name="Taps">The taps section, or null when it is off (count 0).</param>
public sealed record DelayPatch(
    string Mode = "stereo", double LeftMs = 0, double RightMs = 0, double Pan = 0, int Count = 0, double Dry = 1, double Input = 1, double LowCutHz = 0,
    double HighCutHz = 0, double Saturation = 0, double WobbleHz = 0, double WobbleMs = 0, double Duck = 0, double DuckReleaseMs = 200, string Freeze = "off",
    DelayTaps? Taps = null)
{
    /// <summary>Gets the left time in quarter notes when it is written as a note value, else 0: an echo that follows the tempo (<see cref="Ample.Audio.Engine.SyncedDelay"/>).</summary>
    public double LeftQuarters { get; init; }

    /// <summary>Gets the right time in quarter notes, as <see cref="LeftQuarters"/>.</summary>
    public double RightQuarters { get; init; }

    /// <summary>Gets the time of the taps in quarter notes, as <see cref="LeftQuarters"/>.</summary>
    public double TapQuarters { get; init; }
}

/// <summary>The taps section of a delay 2.0: a fixed number of echoes, each a copy of the sound (laws L1-L3).</summary>
/// <param name="Count">The number of echoes, 1 to 32.</param>
/// <param name="TimeMs">The time between two echoes, or 0 for the block's time or sync.</param>
/// <param name="GainStepDb">The level of each echo against the one before, in dB.</param>
/// <param name="Pan">Where the sound and the first step start, -1..1.</param>
/// <param name="PanStep">How far each echo moves, -2..2; the place is clamped to -1..1.</param>
/// <param name="PitchStepCents">The pitch of each echo against the one before.</param>
public sealed record DelayTaps(int Count, double TimeMs, double GainStepDb, double Pan, double PanStep, double PitchStepCents);

/// <summary>The knobs of Airwindows kCyberCity (<c>room { model kcybercity }</c>), 0..1 as the plugin's parameters.</summary>
/// <param name="Regen">How long the room holds its tail (the plugin's Regen).</param>
/// <param name="Position">Which of 28 arrangements of the early reflections (the plugin's Positin).</param>
/// <param name="DryWet">0 only the sound itself, 1 only the room.</param>
public sealed record KCyberCityKnobs(double Regen = 0.5, double Position = 1, double DryWet = 0.5);

public static partial class SynthPatchReader
{
    /// <summary>The longest echo time of the delay 2.0, in ms.</summary>
    public const double MaxEchoMs = 10000;

    /// <summary>The longest span of the taps (count x time), in ms: the ring of the delay holds that much sound.</summary>
    public const double MaxTapSpanMs = 30000;

    // one section of an effect, written once at most
    private static Reader Single(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, string kind)
    {
        if (sections.Count(s => s.Kind == kind) > 1) throw new AmpleException("AMP5351", $"{block}: there is more than one {kind} section");
        return For(block, specs, kind, One(sections, kind));
    }

    // whether a time is a note value or a number of bars
    private static bool IsNoteValue(string text) =>
        text.Contains('/', StringComparison.Ordinal) || text.EndsWith("bar", StringComparison.Ordinal) || text.EndsWith("bars", StringComparison.Ordinal);

    // the quarter notes of a time that is a note value (EchoTime has read it already, so it is one), or 0
    private static double Quarters(Reader r, string name) => r.Text(name) is { Length: > 0 } text && IsNoteValue(text) ? Modulators.SyncedSeconds(text, 60) : 0;

    // a time as milliseconds (375 ms) or a note value at the song's tempo (1/8d); 0 when empty
    private static double EchoTime(Reader r, string name, double bpm, double max = MaxEchoMs, int beatsPerBar = 4)
    {
        string text = r.Text(name);
        if (text.Length == 0) return 0;
        double ms;
        if (IsNoteValue(text))
        {
            try
            {
                ms = Modulators.SyncedSeconds(text, bpm, beatsPerBar) * 1000;
            }
            catch (ArgumentException e)
            {
                throw r.Fail(e.Message);
            }
        }
        else
        {
            string number = UnitValues.Normalize(text, "ms").Trim();
            if (number.EndsWith("ms", StringComparison.OrdinalIgnoreCase)) number = number[..^2].Trim();
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out ms)) throw r.Fail($"{name} {text} is not a time in ms or a note value");
        }

        return ms >= 1 && ms <= max ? ms : throw r.Fail($"{name} {text} is outside 1 to {max.ToString(CultureInfo.InvariantCulture)} ms");
    }

    /// <summary>The options of the echo section a taps section does not use (it places and counts its own echoes); only dry is used.</summary>
    internal static readonly string[] TapsIgnore = ["mode", "left", "right", "pan", "count"];

    /// <summary>Reads the sections of a delay.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <param name="bpm">The tempo, for note values.</param>
    /// <returns>The settings.</returns>
    public static DelayPatch ReadDelay(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, double bpm)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        Reader e = Single(block, sections, specs, "echo"), l = Single(block, sections, specs, "loop"), w = Single(block, sections, specs, "wobble"),
            d = Single(block, sections, specs, "duck");
        double count = e.Num("count");
        if (count != Math.Floor(count)) throw e.Fail("count is a whole number");
        Reader t = Single(block, sections, specs, "taps");
        double taps = t.Num("count");
        if (taps != Math.Floor(taps)) throw t.Fail("count is a whole number");
        DelayTaps? tapped = null;
        if (taps > 0)
        {
            if (sections.Any(s => s.Kind is "loop" or "wobble" or "duck")) throw t.Fail("taps cannot be combined with the loop, wobble or duck section");
            string? unused = TapsIgnore.FirstOrDefault(e.Written);
            if (unused is not null) throw t.Fail($"taps does not use echo {unused} (only dry): leave it out");
            tapped = new DelayTaps((int)taps, EchoTime(t, "time", bpm), t.Num("gain-step"), ReadPercent(t, "pan"), ReadPercent(t, "pan-step"), t.Num("pitch-step"));
        }

        return new DelayPatch(
            e.Choice("mode"), EchoTime(e, "left", bpm), EchoTime(e, "right", bpm), ReadPercent(e, "pan"), (int)count, ReadPercent(e, "dry"), ReadPercent(l, "input"),
            l.Num("low-cut"), l.Num("high-cut"), ReadPercent(l, "saturation"), w.Num("rate"), w.Num("depth"), ReadPercent(d, "amount"), d.Num("release"), l.Text("freeze"),
            tapped)
        {
            LeftQuarters = Quarters(e, "left"),
            RightQuarters = Quarters(e, "right"),
            TapQuarters = tapped is null ? 0 : Quarters(t, "time"),
        };
    }
}

/// <summary>What the sections of a <c>reverb</c> 2.0 block say (plan instrument-depth M13).</summary>
/// <param name="Seconds">The time the tail takes to fall by 60 dB.</param>
/// <param name="PreDelayMs">How long before the room answers.</param>
/// <param name="Damping">How much sooner the highs die, 0..1.</param>
/// <param name="Diffusion">How much the echoes are smeared, 0..1.</param>
/// <param name="Dry">The level of the sound itself.</param>
/// <param name="LowCutHz">Taken off what goes into the room; 0 is off.</param>
/// <param name="HighCutHz">As <paramref name="LowCutHz"/>, for the highs.</param>
/// <param name="Type">room, hall, plate, chamber or spring.</param>
/// <param name="Colour">-1 darker to 1 brighter.</param>
/// <param name="Early">The level of the early reflections, 0..1.</param>
/// <param name="Late">The level of the late tail, 0..1.</param>
/// <param name="Width">The side signal of the room, 0..2.</param>
/// <param name="ModRateHz">The speed of the movement of the comb times; 0 is still.</param>
/// <param name="ModDepthMs">How far they move.</param>
/// <param name="Freeze">off, on, a percent or a curve.</param>
/// <param name="Model">ample (this room) or nectar (the measured reverb).</param>
/// <param name="Nectar">The knobs of the nectar model.</param>
/// <param name="Freeverb">The knobs of the freeverb model (Jezar's Freeverb).</param>
/// <param name="KCyberCity">The knobs of the kcybercity model (Airwindows kCyberCity).</param>
/// <param name="AlienSpaceship">The knobs of the alien-spaceship model (the Airwindows kAlienSpaceship).</param>
public sealed record ReverbPatch(
    double Seconds = 1.5, double PreDelayMs = 0, double Damping = 0.3, double Diffusion = 0.7, double Dry = 1, double LowCutHz = 160, double HighCutHz = 0,
    string Type = "room", double Colour = 0, double Early = 0, double Late = 1, double Width = 1, double ModRateHz = 0, double ModDepthMs = 0, string Freeze = "off",
    string Model = "ample", NectarKnobs? Nectar = null, FreeverbKnobs? Freeverb = null,
    KCyberCityKnobs? KCyberCity = null, AlienSpaceshipKnobs? AlienSpaceship = null);

/// <summary>The knobs of the measured reverb (<c>room { model nectar }</c>), all 0..1 as in the reference program.</summary>
/// <param name="LowCut">0 is 20 Hz, 1 is 2989 Hz.</param>
/// <param name="HighCut">0 is 450 Hz, 1 is off.</param>
/// <param name="Predelay">1 is 250 ms.</param>
/// <param name="Size">The onset and the lengths of the lines.</param>
/// <param name="Diffusion">The early part and the input diffusers.</param>
/// <param name="Colour">Below 0.5 the lows die sooner and start louder.</param>
/// <param name="Decay">The T60.</param>
/// <param name="Damping">0 dark, 1 no damping.</param>
/// <param name="Dry">The level of the sound itself.</param>
/// <param name="Wet">The level of the room.</param>
/// <param name="ModulationRate">The speed of the movement of the lines in Hz; 0 is still.</param>
/// <param name="ModulationDepth">How far the lines move, in ms; 0 is still.</param>
/// <param name="Shape">lines: eight lines. tank: one loop read at fourteen taps per side, the input summed to mono.</param>
public sealed record NectarKnobs(
    double LowCut = 0, double HighCut = 1, double Predelay = 0, double Size = 0.402, double Diffusion = 1, double Colour = 0.5, double Decay = 0.086,
    double Damping = 0.166, double Dry = 1, double Wet = 0.25, double ModulationRate = 0, double ModulationDepth = 0, string Shape = "lines");

/// <summary>The knobs of Jezar's Freeverb (<c>room { model freeverb }</c>), 0..1 as the original's parameters.</summary>
/// <param name="RoomSize">The comb feedback: 0.7 + 0.28 x the knob.</param>
/// <param name="Damping">The low pass in the combs: 0.4 x the knob.</param>
/// <param name="Width">0 mono, 1 the two sides apart.</param>
/// <param name="Wet">The level of the room: 3 x the knob.</param>
/// <param name="Dry">The level of the sound itself: 2 x the knob (0.5 is unity).</param>
/// <param name="Freeze">off, on, a percent or a curve: from 50 % the room holds (the original's mode).</param>
/// <param name="Flavour">jezar (the original of 2000) or stk (the FreeVerb of the Synthesis ToolKit: one mix knob, the new comb value in the sum).</param>
/// <param name="Mix">The effect mix of the stk flavour (0 dry, 1 wet); jezar reads wet and dry instead.</param>
public sealed record FreeverbKnobs(
    double RoomSize = 0.5, double Damping = 0.5, double Width = 1, double Wet = 0.333, double Dry = 0.5, string Freeze = "off", string Flavour = "jezar",
    double Mix = 0.75)
{
    /// <summary>The room size and damping the STK constructor starts at: the stk flavour's values when the knob is not written.</summary>
    public const double StkRoomSize = 0.75, StkDamping = 0.25;
}

/// <summary>The knobs of the Airwindows kAlienSpaceship (<c>room { model alien-spaceship }</c>), 0..1 as the plugin's parameters.</summary>
/// <param name="Regen">The feedback of the big room.</param>
/// <param name="Derez">The rate the room runs at (1 the full rate).</param>
/// <param name="Filter">The second undersampler.</param>
/// <param name="Early">The level of the early reflections in the tail.</param>
/// <param name="Position">Picks the early reflection lengths.</param>
/// <param name="Wet">0 dry, 1 only the room.</param>
public sealed record AlienSpaceshipKnobs(double Regen = 0.5, double Derez = 0.5, double Filter = 0.5, double Early = 0.5, double Position = 0.5, double Wet = 0.5)
{
    /// <summary>The six knobs in the plugin's order (A to F).</summary>
    /// <returns>The knobs.</returns>
    public double[] ToArray() => [Regen, Derez, Filter, Early, Position, Wet];
}

public static partial class SynthPatchReader
{
    /// <summary>Reads the sections of a reverb.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The settings.</returns>
    public static ReverbPatch ReadReverb(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        Reader room = Single(block, sections, specs, "room"), tone = Single(block, sections, specs, "tone"), reflections = Single(block, sections, specs, "reflections");
        Reader image = Single(block, sections, specs, "image"), modulation = Single(block, sections, specs, "modulation");
        string model = room.Choice("model");
        NectarKnobs? nectar = null;
        if (model == "nectar")
        {
            Reader n = Single(block, sections, specs, "nectar");
            nectar = new NectarKnobs(
                n.Num("low-cut"), n.Num("high-cut"), n.Num("predelay"), n.Num("size"), n.Num("diffusion"), n.Num("colour"), n.Num("decay"), n.Num("damping"),
                n.Num("dry"), n.Num("wet"), n.Num("modulation-rate"), n.Num("modulation-depth"), n.Choice("shape"));
        }

        FreeverbKnobs? freeverb = null;
        if (model == "freeverb")
        {
            Reader f = Single(block, sections, specs, "freeverb");
            // the stk flavour starts where the STK constructor starts (room size 0.75, damping 0.25) when the knob is not written
            string flavour = f.Choice("flavour");
            bool stk = flavour == "stk";
            double roomSize = stk && !f.Written("room-size") ? FreeverbKnobs.StkRoomSize : f.Num("room-size");
            double damping = stk && !f.Written("damping") ? FreeverbKnobs.StkDamping : f.Num("damping");
            freeverb = new FreeverbKnobs(roomSize, damping, f.Num("width"), f.Num("wet"), f.Num("dry"), f.Text("freeze"), flavour, f.Num("mix"));
        }

        KCyberCityKnobs? kcybercity = null;
        if (model == "kcybercity")
        {
            Reader k = Single(block, sections, specs, "kcybercity");
            kcybercity = new KCyberCityKnobs(k.Num("regen"), k.Num("position"), k.Num("dry-wet"));
        }

        AlienSpaceshipKnobs? alien = null;
        if (model == "alien-spaceship")
        {
            Reader a = Single(block, sections, specs, "alien-spaceship");
            alien = new AlienSpaceshipKnobs(a.Num("regen"), a.Num("derez"), a.Num("filter"), a.Num("early"), a.Num("position"), a.Num("wet"));
        }

        return new ReverbPatch(
            room.Num("time"), room.Num("predelay"), ReadPercent(room, "damping"), ReadPercent(room, "diffusion"), ReadPercent(room, "dry"),
            tone.Num("low-cut"), tone.Num("high-cut"), room.Choice("type"), ReadPercent(tone, "colour"), ReadPercent(reflections, "early"),
            ReadPercent(reflections, "late"), ReadPercent(image, "width"), modulation.Num("rate"), modulation.Num("depth"), room.Text("freeze"), model, nectar, freeverb,
            kcybercity, alien);
    }

    /// <summary>Reads the sections of a distortion.</summary>
    /// <param name="block">The block name, for messages.</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The model and its knobs.</returns>
    public static DistortionPatch ReadDistortion(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        string model = Single(block, sections, specs, "saturation").Choice("model");
        if (model is "ample" or "") return new DistortionPatch();
        IReadOnlyList<string> names = Ample.Audio.Engine.AirwindowsSaturation.KnobNames(model);
        if (names.Count == 0) return new DistortionPatch(model, []);   // a model without knobs has no section
        Reader r = Single(block, sections, specs, model);
        return new DistortionPatch(model, [.. names.Select(r.Num)]);
    }

    /// <summary>Reads the sections of a bitcrusher.</summary>
    /// <param name="block">The block name, for messages.</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The model and its knobs.</returns>
    public static BitcrusherPatch ReadBitcrusher(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        string model = Single(block, sections, specs, "crusher").Choice("model");
        if (model is "ample" or "") return new BitcrusherPatch();
        Reader r = Single(block, sections, specs, model);
        IReadOnlyList<string> names = Ample.Audio.Engine.AirwindowsLofi.KnobNames(model);
        return new BitcrusherPatch(model, [.. names.Select(r.Num)]);
    }
}

/// <summary>What the sections of a <c>distortion</c> 2.0 block say: the model and the knobs of the Airwindows saturation model it names.</summary>
/// <param name="Model">ample (the plain distortion, set by the flat options), density3, purestdrive, mackity, tube2 or peaksonly.</param>
/// <param name="Knobs">The knobs of the model in the order of the plugin's own parameters (0..1); empty for ample and for peaksonly.</param>
public sealed record DistortionPatch(string Model = "ample", double[]? Knobs = null);

/// <summary>What the sections of a <c>bitcrusher</c> 2.0 block say: the model and the knobs of the Airwindows lo-fi model it names.</summary>
/// <param name="Model">ample (the plain bitcrusher, set by the flat options), bitglitter and the other lo-fi models.</param>
/// <param name="Knobs">The knobs of the model in the order of the plugin's own parameters (0..1); null for ample.</param>
public sealed record BitcrusherPatch(string Model = "ample", double[]? Knobs = null);

/// <summary>What the <c>image</c> section of a <c>width</c> 2.0 block says besides the width itself.</summary>
/// <param name="Mid">The level of the middle, 0..4.</param>
/// <param name="Side">The level of the side signal on top of the width, 0..4.</param>
/// <param name="MonoBelowHz">The side signal is taken out below this frequency; 0 is off.</param>
public sealed record WidthPatch(double Mid = 1, double Side = 1, double MonoBelowHz = 0);

public static partial class SynthPatchReader
{
    /// <summary>Reads the levels and the mono-below frequency of a width.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The settings.</returns>
    public static WidthPatch ReadWidth(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        Reader image = Single(block, sections, specs, "image");
        return new WidthPatch(ReadPercent(image, "mid"), ReadPercent(image, "side"), image.Num("mono-below"));
    }
}

/// <summary>What the sections of a <c>compressor</c> 2.0 block say (plan instrument-depth M13).</summary>
/// <param name="Type">clean, smooth, vintage or soft.</param>
/// <param name="KneeDb">The width of the knee in dB, or -1 for the width of the type.</param>
/// <param name="RangeDb">The most the level is moved, 0 for no limit.</param>
/// <param name="Mode">peak or rms.</param>
/// <param name="WindowMs">The averaging time of rms.</param>
/// <param name="Link">0..1: how far the channels follow the louder one.</param>
/// <param name="MidSide">Detect and compress the middle and the side instead of left and right.</param>
/// <param name="LookaheadMs">How far ahead the detector looks.</param>
/// <param name="HoldMs">How long the gain stays down before the release.</param>
/// <param name="AutoRelease">Short peaks let go fast, long compression slowly.</param>
/// <param name="KeyLowCutHz">The detector hears only what is above this; 0 is off.</param>
/// <param name="KeyHighCutHz">The detector hears only what is below this; 0 is off.</param>
/// <param name="Listen">The output is the sound the detector hears.</param>
/// <param name="Mix">The level of the compressed sound: a percent or a curve.</param>
/// <param name="AutoGain">Adds the reduction a full-scale peak gets.</param>
public sealed record CompressorPatch(
    string Type = "clean", double KneeDb = -1, double RangeDb = 0, string Mode = "peak", double WindowMs = 10, double Link = 1, bool MidSide = false, double LookaheadMs = 0,
    double HoldMs = 0, bool AutoRelease = false, double KeyLowCutHz = 0, double KeyHighCutHz = 0, bool Listen = false, string Mix = "100", bool AutoGain = false)
{
    /// <summary>The width of the knee in dB.</summary>
    public double EffectiveKneeDb => KneeDb >= 0 ? KneeDb : Type switch { "smooth" => 6, "vintage" => 7, "soft" => 15, _ => 0 };
}

public static partial class SynthPatchReader
{
    /// <summary>Reads the sections of a compressor.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The settings.</returns>
    public static CompressorPatch ReadCompressor(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        Reader curve = Single(block, sections, specs, "curve"), detector = Single(block, sections, specs, "detector"), time = Single(block, sections, specs, "time");
        Reader key = Single(block, sections, specs, "key"), output = Single(block, sections, specs, "output");
        string knee = curve.Text("knee").Trim();
        double kneeDb = -1;
        if (knee.Length > 0 && knee != "type")
        {
            string number = UnitValues.Normalize(knee, "dB").Trim();
            if (number.EndsWith("dB", StringComparison.OrdinalIgnoreCase)) number = number[..^2].Trim();
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out kneeDb) || kneeDb is < 0 or > 24)
            {
                throw curve.Fail($"knee {knee} is type or a width from 0 to 24 dB");
            }
        }

        return new CompressorPatch(
            curve.Choice("type"), kneeDb, curve.Num("range"), detector.Choice("mode"), detector.Num("window"), ReadPercent(detector, "link"),
            detector.Choice("stereo") == "mid-side", detector.Num("lookahead"), time.Num("hold"), time.Choice("auto-release") == "on",
            key.Num("low-cut"), key.Num("high-cut"), key.Choice("listen") == "on", output.Text("mix"), output.Choice("auto-gain") == "on");
    }
}

/// <summary>What the sections of a <c>chorus</c> 2.0 block say (plan instrument-depth M13).</summary>
/// <param name="Count">The number of moving copies, 1..8.</param>
/// <param name="DelayMs">The delay the copies move around.</param>
/// <param name="Dry">The level of the sound itself.</param>
/// <param name="RateHz">The speed of the movement in Hz (a note value is turned into Hz at the tempo), or 0 for the period of the block.</param>
/// <param name="Shape">triangle, sine, saw, square or random.</param>
/// <param name="Spread">How far the copies are spread between left and right, 0..1.</param>
/// <param name="PhaseDeg">How far the right side is ahead of the left in the movement.</param>
/// <param name="Feedback">-0.9..0.9.</param>
/// <param name="LowCutHz">Taken out of the copies; 0 is off.</param>
/// <param name="HighCutHz">As <paramref name="LowCutHz"/>, for the highs.</param>
/// <param name="Model">ample (the moving chorus above) or stereo-ensemble (Airwindows StereoEnsemble, <see cref="Ample.Audio.Engine.StereoEnsembleCore"/>).</param>
/// <param name="EnsembleDepth">The depth of stereo-ensemble, 0..1.</param>
/// <param name="EnsembleLevel">The level of the copies of stereo-ensemble, 0..1.</param>
public sealed record ChorusPatch(
    int Count = 1, double DelayMs = 20, double? Dry = null, double RateHz = 0, string Shape = "triangle", double Spread = 1, double PhaseDeg = 90, double Feedback = 0,
    double LowCutHz = 0, double HighCutHz = 0, string Model = "ample", double EnsembleDepth = 0.5, double EnsembleLevel = 1)
{
    /// <summary>Gets whether the chorus is the Airwindows StereoEnsemble.</summary>
    public bool IsEnsemble => Model == "stereo-ensemble";

    /// <summary>Gets the quarter notes of one cycle when the rate is written as a note value or in bars, else 0.</summary>
    public double CycleQuarters { get; init; }
}

public static partial class SynthPatchReader
{
    /// <summary>The slowest and the fastest movement of a chorus, in Hz.</summary>
    public const double MinChorusHz = 0.01, MaxChorusHz = 20;

    /// <summary>Reads the sections of a chorus.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <param name="bpm">The tempo, for note values.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The settings.</returns>
    public static ChorusPatch ReadChorus(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, double bpm, int beatsPerBar = 4)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        Reader voices = Single(block, sections, specs, "voices"), lfo = Single(block, sections, specs, "lfo"), stereo = Single(block, sections, specs, "stereo");
        Reader feedback = Single(block, sections, specs, "feedback"), tone = Single(block, sections, specs, "tone");
        Reader ensemble = Single(block, sections, specs, "stereo-ensemble");
        double count = voices.Num("count");
        if (count != Math.Floor(count)) throw voices.Fail("count is a whole number");
        string text = lfo.Text("rate").Trim();
        double hz = 0;
        if (text.Length > 0)
        {
            if (IsNoteValue(text))
            {
                try
                {
                    hz = 1 / Modulators.SyncedSeconds(text, bpm, beatsPerBar);
                }
                catch (ArgumentException e)
                {
                    throw lfo.Fail(e.Message);
                }
            }
            else
            {
                string number = UnitValues.Normalize(text, "Hz").Trim();
                if (number.EndsWith("Hz", StringComparison.OrdinalIgnoreCase)) number = number[..^2].Trim();
                if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out hz)) throw lfo.Fail($"rate {text} is not a speed in Hz or a note value");
            }

            if (!(hz >= MinChorusHz && hz <= MaxChorusHz)) throw lfo.Fail($"rate {text} is outside 0.01 to 20 Hz");
        }

        return new ChorusPatch(
            (int)count, voices.Num("delay"), voices.Written("dry") ? ReadPercent(voices, "dry") : null, hz, lfo.Choice("shape"), ReadPercent(stereo, "spread"), stereo.Num("phase"),
            ReadPercent(feedback, "amount"), tone.Num("low-cut"), tone.Num("high-cut"), voices.Choice("model"), ReadPercent(ensemble, "depth"), ReadPercent(ensemble, "level"))
        {
            CycleQuarters = IsNoteValue(text) ? Modulators.SyncedSeconds(text, 60, beatsPerBar) : 0,
        };
    }
}

/// <summary>What the sections of a <c>limiter</c> 2.0 block say (plan instrument-depth M13).</summary>
/// <param name="Gain">The level added before limiting: a number of dB or a curve.</param>
/// <param name="AttackMs">How long the gain takes to come down (at most the look-ahead).</param>
/// <param name="HoldMs">How long the gain stays down before the release.</param>
/// <param name="AutoRelease">Short peaks let go fast, long limiting slowly.</param>
/// <param name="Curve">smooth, linear, fast or slow: how the gain comes back.</param>
/// <param name="KneeDb">The width of the soft approach to the ceiling.</param>
/// <param name="TruePeak">Peaks between the samples count too.</param>
/// <param name="Oversample">2, 4 or 8, for true-peak.</param>
/// <param name="Link">0..1: how far the channels follow the louder one.</param>
/// <param name="ClipAmount">0..1: how much the peaks are rounded off before limiting.</param>
/// <param name="ClipShape">tanh or sine.</param>
/// <param name="KeyLowCutHz">The detector hears only what is above this; 0 is off.</param>
/// <param name="KeyHighCutHz">The detector hears only what is below this; 0 is off.</param>
/// <param name="Listen">The output is the sound the detector hears.</param>
/// <param name="Mix">The level of the limited sound: a percent or a curve.</param>
/// <param name="AutoGain">Takes the gain in off again after limiting.</param>
/// <param name="PeakTaps">The length of the kernel that finds the peaks between the samples (<see cref="TruePeakFilter"/>).</param>
public sealed record LimiterPatch(
    string Gain = "0 dB", double AttackMs = 5, double HoldMs = 0, bool AutoRelease = false, string Curve = "smooth", double KneeDb = 0, bool TruePeak = false, int Oversample = 4,
    double Link = 1, double ClipAmount = 0, string ClipShape = "tanh", double KeyLowCutHz = 0, double KeyHighCutHz = 0, bool Listen = false,
    string Mix = "100", bool AutoGain = false, int PeakTaps = Ample.Audio.Engine.TruePeak.LongTaps);

public static partial class SynthPatchReader
{
    /// <summary>Reads the sections of a limiter.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <param name="legacyPeaks">Whether the block says the short kernel of ample 3 (<see cref="TruePeakFilter"/>).</param>
    /// <returns>The settings.</returns>
    public static LimiterPatch ReadLimiter(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, bool legacyPeaks = false)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        Reader input = Single(block, sections, specs, "input"), time = Single(block, sections, specs, "time"), curve = Single(block, sections, specs, "curve");
        Reader detector = Single(block, sections, specs, "detector"), clip = Single(block, sections, specs, "clip"), key = Single(block, sections, specs, "key");
        Reader output = Single(block, sections, specs, "output");
        return new LimiterPatch(
            input.Text("gain"), time.Num("attack"), time.Num("hold"), time.Choice("auto-release") == "on", time.Choice("curve"), curve.Num("knee"),
            detector.Choice("true-peak") == "on", int.Parse(detector.Choice("oversample"), CultureInfo.InvariantCulture), ReadPercent(detector, "link"),
            ReadPercent(clip, "amount"), clip.Choice("shape"), key.Num("low-cut"), key.Num("high-cut"), key.Choice("listen") == "on", output.Text("mix"),
            output.Choice("auto-gain") == "on", legacyPeaks ? Engine.TruePeak.ShortTaps : Engine.TruePeak.LongTaps);
    }
}

/// <summary>What the sections of a <c>gate</c> 2.0 block say (plan instrument-depth M13).</summary>
/// <param name="Ratio">The expander ratio, 1 to 20.</param>
/// <param name="KneeDb">The width of the soft approach to the threshold.</param>
/// <param name="RangeDb">The most the sound is turned down (80: silence).</param>
/// <param name="HysteresisDb">How far below the threshold the gate closes.</param>
/// <param name="Mode">peak or rms.</param>
/// <param name="WindowMs">The averaging time of rms, or the fall time of a peak.</param>
/// <param name="Link">0..1: how far the channels follow the louder one.</param>
/// <param name="LookaheadMs">How far ahead of the sound the detector looks.</param>
/// <param name="KeyLowCutHz">The detector hears only what is above this; 0 is off.</param>
/// <param name="KeyHighCutHz">The detector hears only what is below this; 0 is off.</param>
/// <param name="Listen">The output is the sound the detector hears.</param>
/// <param name="Mix">The level of the gated sound: a percent or a curve.</param>
public sealed record GatePatch(
    double Ratio = 20, double KneeDb = 0, double RangeDb = 80, double HysteresisDb = 0, string Mode = "peak", double WindowMs = 10, double Link = 1, double LookaheadMs = 0,
    double KeyLowCutHz = 0, double KeyHighCutHz = 0, bool Listen = false, string Mix = "100");

public static partial class SynthPatchReader
{
    /// <summary>Reads the sections of a gate.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The settings.</returns>
    public static GatePatch ReadGate(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        Reader curve = Single(block, sections, specs, "curve"), detector = Single(block, sections, specs, "detector"), key = Single(block, sections, specs, "key");
        Reader output = Single(block, sections, specs, "output");
        return new GatePatch(
            curve.Num("ratio"), curve.Num("knee"), curve.Num("range"), curve.Num("hysteresis"), detector.Choice("mode"), detector.Num("window"), ReadPercent(detector, "link"),
            detector.Num("lookahead"), key.Num("low-cut"), key.Num("high-cut"), key.Choice("listen") == "on", output.Text("mix"));
    }
}
