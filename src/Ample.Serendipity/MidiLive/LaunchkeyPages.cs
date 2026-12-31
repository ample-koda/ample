using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// Which parameters of a block the encoders of a device turn, and in which order (M25, LK8). The twin of web/lib/launchkey-pages.mjs; both are held to
/// spec-tests/twins/launchkey-pages.json.
/// </summary>
public static class LaunchkeyPages
{
    // what the first encoders are, by the type of the block: the first eight are one page
    private static readonly Dictionary<string, string[]> Order = new(StringComparer.Ordinal)
    {
        ["synth"] = ["cutoff", "resonance", "attack", "decay", "sustain", "release", "detune", "gain"],
        ["gm"] = ["gain"],
        ["piano"] = ["gain", "humanize"],
        ["bass"] = ["gain", "humanize"],
        ["guitar"] = ["gain", "stagger", "humanize"],
        ["sampler"] = ["release", "gain"],
        ["drums"] = ["swing", "humanize", "nudge"],
        ["drum-voice"] = ["swing", "humanize", "nudge"],
        ["opl"] = ["gain"],
        ["miauw"] = ["meow", "resonance", "bend", "vibrato", "attack", "decay", "glide", "gain"],
        ["delay-llama"] = ["vibrato", "vibrato_rate", "glide", "breath", "attack", "release", "echo", "gain"],
        ["macro"] = ["harmonics", "timbre", "morph", "decay", "colour", "velocity", "tune", "gain"],
        ["modal"] = ["geometry", "brightness", "damping", "position", "strike", "blow", "space", "gain"],
        ["physical"] = ["sustain", "release", "pickup", "stiffness", "softness", "body", "detune", "gain"],
        ["mda-dx10"] = ["mod-init", "mod-decay", "attack", "decay", "release", "vibrato", "lfo-rate", "gain"],
        ["mda-epiano"] = ["hardness", "treble", "modulation", "lfo-rate", "decay", "release", "overdrive", "gain"],
        ["mda-piano"] = ["hardness", "muffle", "decay", "release", "width", "detune", "stretch", "gain"],
        ["tracker"] = ["speed", "pitch", "separation", "tail", "gain"],
        ["speech"] = ["rate", "pitch_hz", "pitch_range", "brightness", "pause_scale", "gain"],
        ["ringmod"] = ["frequency", "ratio", "mix", "wobble_rate", "wobble_depth"],
        ["autotune"] = ["amount", "speed", "humanize"],
        ["filter"] = ["cutoff", "resonance", "drive", "lfo_depth", "gain"],
        ["delay"] = ["time", "feedback", "mix"],
        ["reverb"] = ["size", "decay", "mix"],
        ["chorus"] = ["depth", "period", "mix"],
        ["flanger"] = ["depth", "period", "feedback", "mix"],
        ["distortion"] = ["drive", "tone", "level", "mix"],
        ["compressor"] = ["threshold", "ratio", "attack", "release", "makeup", "knee"],
        ["eq"] = ["low", "mid", "high", "low_hz", "high_hz"],
        ["tremolo"] = ["rate", "depth", "phase", "width"],
        ["gate"] = ["threshold", "attack", "hold", "release"],
        ["vocoder"] = ["mix", "shift", "attack", "release", "width", "sibilance", "bands", "gain"],
    };

    // words of a name that choose another instrument, a routing, a file, a length or a version
    private static readonly HashSet<string> Chooses = new(StringComparer.Ordinal)
    {
        "bank", "program", "channel", "channels", "file", "kit", "preset", "instrument", "version", "engine", "model",
        "bars", "steps", "inputs", "count", "repeat", "repeats", "host", "plugins", "ir", "solver",
    };

    // whole names (also type.name) that do the same, or that make a block silent
    private static readonly HashSet<string> ChoosesAsAWhole = new(StringComparer.Ordinal)
    {
        "enabled", "math", "voice", "swap", "linked", "link", "missing", "placements", "play", "end", "fingerprint", "file-start", "tail-bars", "ring-out",
        "auto_detect", "macro.output",
    };

    /// <summary>
    /// Whether an encoder never turns a parameter by itself: a small turn would give another instrument, another place for the notes or no sound. MIDI Learn can still
    /// map it.
    /// </summary>
    /// <param name="type">The type of the block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>True for a choice of an instrument, a routing, a file, a length or a version.</returns>
    public static bool NeverOnAnEncoder(string type, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return SoundWords.IsLine(type, name) || ChoosesAsAWhole.Contains(name) || ChoosesAsAWhole.Contains(type + "." + name) || name.Split('-', '_').Any(Chooses.Contains);
    }

    /// <summary>The parameters of a block as the encoders turn them, eight to a page: those of the table first, the rest in the order they have.</summary>
    /// <param name="type">The type of the block.</param>
    /// <param name="parameters">What <see cref="LaunchkeyParameters.OfBlock"/> gives.</param>
    /// <returns>The parameters without the ones that are never on an encoder.</returns>
    public static IReadOnlyList<LaunchkeyParameter> PageOf(string type, IReadOnlyList<LaunchkeyParameter> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        string[] names = [.. parameters.Select(NameOf)];
        string[] first = names.Any(n => n.Contains('.', StringComparison.Ordinal)) ? [.. LaunchkeySections.First(type, names)] : Order.GetValueOrDefault(type) ?? [];
        int Place(LaunchkeyParameter p) => Array.IndexOf(first, NameOf(p)) is var at and >= 0 ? at : first.Length;
        return [.. parameters.Where(p => !NeverOnAnEncoder(type, NameOf(p))).OrderBy(Place)];
    }

    /// <summary>The name in the song at the end of the key of a parameter.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The name.</returns>
    internal static string NameOf(LaunchkeyParameter parameter) => parameter.Knob.Key[(parameter.Knob.Key.LastIndexOf('\n') + 1)..];
}
