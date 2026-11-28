namespace Ample.Language;

/// <summary>
/// The unit of every parameter that has one, per block type (blocks of plugins left out). The identity of a take reads "-3 dB" as "-3" with it, so both name the
/// same take. A test compares the table with the templates.
/// </summary>
public static class BlockUnits
{
    /// <summary>The units by block type and parameter name.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> All =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["ambience"] = Of(
                ("start", "s"),
                ("end", "s"),
                ("segment", "s"),
                ("crossfade", "s"),
                ("variation", "%")),
            ["autotune"] = Of(
                ("speed", "ms"),
                ("amount", "%"),
                ("humanize", "%")),
            ["bass"] = Of(
                ("gain", "dB"),
                ("humanize", "%")),
            ["bus"] = Of(
                ("gains", "dB"),
                ("gain", "dB")),
            ["chop"] = Of(
                ("sensitivity", "%"),
                ("gap", "ms"),
                ("gate", "%"),
                ("fit", "%")),
            ["chorus"] = Of(
                ("depth", "ms"),
                ("period", "ms")),
            ["compressor"] = Of(
                ("threshold", "dB"),
                ("attack", "ms"),
                ("release", "ms"),
                ("makeup", "dB"),
                ("keyFilter", "Hz")),
            ["convolution"] = Of(
                ("mix", "%"),
                ("predelay", "ms"),
                ("length", "s"),
                ("level", "dB")),
            ["cut"] = Of(
                ("start", "s"),
                ("end", "s"),
                ("first", "s"),
                ("last", "s")),
            ["deesser"] = Of(
                ("frequency", "Hz"),
                ("threshold", "dB")),
            ["delay-llama"] = Of(
                ("glide", "ms"),
                ("vibrato", "%"),
                ("vibrato_rate", "Hz"),
                ("breath", "%"),
                ("detune", "cents"),
                ("spread", "%"),
                ("attack", "ms"),
                ("decay", "ms"),
                ("sustain", "%"),
                ("release", "ms"),
                ("echo", "%"),
                ("leveler", "%"),
                ("gain", "dB")),
            ["delay"] = Of(
                ("time", "ms"),
                ("feedback", "%"),
                ("mix", "%")),
            ["denoise"] = Of(
                ("reduction", "dB"),
                ("sensitivity", "%"),
                ("learn", "s"),
                ("learn_from", "s")),
            ["distortion"] = Of(
                ("drive", "dB"),
                ("tone", "Hz"),
                ("level", "dB"),
                ("mix", "%")),
            ["duck"] = Of(
                ("depth", "dB"),
                ("release", "ms")),
            ["eq"] = Of(
                ("low", "dB"),
                ("mid", "dB"),
                ("high", "dB"),
                ("low_hz", "Hz"),
                ("high_hz", "Hz")),
            ["filter"] = Of(
                ("cutoff", "Hz"),
                ("resonance", "%"),
                ("lfo_depth", "oct")),
            ["fire"] = Of(
                ("length", "ms"),
                ("gap", "ms")),
            ["flanger"] = Of(
                ("depth", "ms"),
                ("period", "ms")),
            ["follow"] = Of(
                ("baseline_window", "s"),
                ("attack", "ms"),
                ("release", "ms"),
                ("threshold", "%"),
                ("hold", "ms")),
            ["gate"] = Of(
                ("threshold", "dB"),
                ("attack", "ms"),
                ("hold", "ms"),
                ("release", "ms")),
            ["gm"] = Of(
                ("bank", "bank"),
                ("program", "GM program"),
                ("channel", "MIDI channel"),
                ("gain", "dB")),
            ["granular"] = Of(
                ("grain", "ms"),
                ("density", "/s"),
                ("scatter", "%"),
                ("pitch", "st")),
            ["guitar"] = Of(
                ("gain", "dB"),
                ("humanize", "%")),
            ["import-audio"] = Of(
                ("start", "s"),
                ("end", "s"),
                ("offset", "s"),
                ("loop_start", "s"),
                ("loop_end", "s"),
                ("crossfade", "s")),
            ["join"] = Of(
                ("seconds", "s")),
            ["limiter"] = Of(
                ("ceiling", "dB"),
                ("release", "ms"),
                ("lookahead", "ms")),
            ["map"] = Of(
                ("smooth", "ms")),
            ["master"] = Of(
                ("limiter", "dB")),
            ["midi-render"] = Of(
                ("gain", "dB")),
            ["midi"] = Of(
                ("bars", "bars")),
            ["mixer"] = Of(
                ("gains", "dB")),
            ["normalize"] = Of(
                ("peak", "dBFS"),
                ("loudness", "LUFS"),
                ("max_gain", "dB")),
            ["peq"] = Of(
                ("band1_hz", "Hz"),
                ("band1_gain", "dB"),
                ("band2_hz", "Hz"),
                ("band2_gain", "dB"),
                ("band3_hz", "Hz"),
                ("band3_gain", "dB"),
                ("band4_hz", "Hz"),
                ("band4_gain", "dB"),
                ("band5_hz", "Hz"),
                ("band5_gain", "dB"),
                ("band6_hz", "Hz"),
                ("band6_gain", "dB")),
            ["phaser"] = Of(
                ("period", "ms")),
            ["piano"] = Of(
                ("gain", "dB"),
                ("humanize", "%")),
            ["reverb"] = Of(
                ("size", "%"),
                ("decay", "%"),
                ("mix", "%")),
            ["rewind"] = Of(
                ("fade", "ms"),
                ("hardness", "%"),
                ("blend", "ms"),
                ("smear", "ms"),
                ("brake", "ms")),
            ["sampler"] = Of(
                ("release", "ms"),
                ("gain", "dB")),
            ["scratch"] = Of(
                ("depth", "ms"),
                ("mix", "%")),
            ["send"] = Of(
                ("levels", "dB")),
            ["sequencer"] = Of(
                ("gain", "dB")),
            ["shift"] = Of(
                ("seconds", "s")),
            ["speech"] = Of(
                ("pitch_hz", "Hz"),
                ("pitch_range", "Hz"),
                ("brightness", "dB"),
                ("gain", "dB"),
                ("reference_hz", "Hz")),
            ["synth"] = Of(
                ("attack", "ms"),
                ("decay", "ms"),
                ("release", "ms"),
                ("cutoff", "Hz"),
                ("gain", "dB")),
            ["tremolo"] = Of(
                ("rate", "Hz"),
                ("depth", "%"),
                ("phase", "deg")),
            ["trim"] = Of(
                ("threshold", "dB"),
                ("gap", "ms"),
                ("padding", "ms")),
            ["vocoder"] = Of(
                ("low", "Hz"),
                ("high", "Hz"),
                ("attack", "ms"),
                ("release", "ms"),
                ("width", "%"),
                ("sibilance", "%"),
                ("shift", "st"),
                ("mix", "%"),
                ("gain", "dB")),
            ["volume"] = Of(
                ("gain", "dB"),
                ("left_gain", "dB"),
                ("right_gain", "dB")),
        };

    private static Dictionary<string, string> Of(params (string Name, string Unit)[] items) =>
        items.ToDictionary(i => i.Name, i => i.Unit, StringComparer.Ordinal);
}
