using System.Text;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Stairway.Playback;

/// <summary>
/// What every block type can do in Fuse (W3), from the code itself, so the matrix in the plan can never drift from it: a live twin, a live instrument, a live
/// sum, or its take (and why). The values a block uses still decide in the end (an automated value without a twin plays from the take).
/// </summary>
public static class FuseCapabilities
{
    /// <summary>The note of the drums block: which kits play live and which play from their take.</summary>
    public const string DrumsNote =
        "plays its notes live, exact: the built-in kits, the legacy sound and a sample set (round robins, loops, filters, expression); live notes, 32 voices; "
        + "a kit with synth: voices, voice sections or a kit that is not found plays from its take";

    /// <summary>The capability of a block type.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="type">The block type.</param>
    /// <returns>The kind and a short note.</returns>
    public static (string Kind, string Note) Of(SpecData spec, string type)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (type == "midi") return ("live instrument", SoundFontNote + "; its parts summed as Build sums them");
        if (StreamingInstruments.SoundFonts.Contains(type)) return ("live instrument", SoundFontNote + "; live notes, 32 voices (a sequence: none)");
        if (type is "silence" or "click") return ("live source", "plays its take frame by frame from Build's own function, exact");
        if (type == "ambience") return ("live source", "plays its take frame by frame from Build's own function (machine-exact, as Build)");
        if (type == "import-audio") return ("live source", "reads its file frame by frame as Build places it, exact; its body and loop region play from its take");
        if (type == "guitar") return ("live instrument", "strums its sample set live with Build's own hits, exact; live notes, 32 voices");
        if (type == "drums") return ("live instrument", DrumsNote);
        if (type == "delay-llama") return ("live instrument", "plays its notes from the sequence, exact; no live notes");
        if (type is "piano" or "bass")
        {
            return ("live instrument", "plays its notes live, exact, also from a sample set (round robins, loops, filters, expression); live notes, 32 voices");
        }

        if (StreamingInstruments.Types.Contains(type)) return ("live instrument", "plays its notes live, exact; live notes, 32 voices");
        if (type is "mixer" or "bus" or "send") return ("live sum", "its inputs are live chains at the same take frames");
        // W11, W29, W30: the twins that depend on their values or on an analysis (plan/pulse/fuse-dsp-types.md)
        if (type == "pitch") return ("live twin", "0 semitones exact; a constant shift or a curve as an approximation (APPROX, W11, W34)");
        if (type == "stretch") return ("live twin", "speed 100 exact; another speed or a curve plays from its take in Fuse, as an approximation in Pulse (APPROX)");
        if (type == "normalize") return ("live twin", "exact with one gain measured on its input's take (W30); a live change below it keeps that gain");
        if (type == "denoise") return ("live twin", "exact with the noise floor measured on its input's take (Z63), 2047 frames of look-ahead");
        if (type == "convolution") return ("live twin", "exact with the engine's FFT blocks (W28), a block of look-ahead; a length over 0.74 s plays from its take");
        if (type == "vocoder") return ("live twin", "exact with its voice as a second input and the scales measured on its inputs' takes (W29)");
        if (type == "crossfade") return ("live twin", "exact, its b as a second input at the same take frames (W24)");
        if (type == "cut") return ("live twin", "exact without a loop, a look-ahead of its start (W24); a loop or the last seconds play from its take");
        if (type == "region-merge") return ("live twin", "its body alone passes on, exact (W24); with a region it plays from its take");
        if (type == "scratch") return ("live twin", "exact, with a look-ahead of the depth (four times it for a spin back, Z63)");
        if (type == "shift") return ("live twin", "later by up to 2 s: exact as a delay line (Z63); earlier or further plays from its take");
        if (StreamingEffects.Types.Contains(type)) return ("live twin", "exact against Build at the song's rate; values over time where the engine has them");
        string reason = FuseReasons.Of(spec, new BlockNode { Type = type, Name = type });
        if (reason.Length == 0 && spec.Templates.TryGetValue(type, out TemplateSpec? t) && !t.Outputs.Any(o => o.Type == "audio"))
        {
            return ("notes or data", "no sound of its own: the build makes its data in a moment, a live instrument after it plays from it");
        }

        if (reason.Length == 0 && StreamingEffects.TakeReason(type, _ => string.Empty) is { } dsp) return ("take", dsp);   // W24, W29
        return ("take", reason.Length > 0 ? reason[(type.Length + 1)..] : "no live twin yet: it plays from its take");
    }

    // W19: the level of level auto is learned once from the take's own voices; an SF3 font (engine float) is machine-exact, as its Build is
    private const string SoundFontNote = "plays its notes live, exact (an SF3 font: machine-exact, as Build); the level of level auto is learned once from the take";

    /// <summary>The matrix of every block type as a markdown table (plan/pulse/capabilities.md).</summary>
    /// <param name="spec">The templates.</param>
    /// <returns>The text.</returns>
    public static string Matrix(SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        StringBuilder text = new();
        text.Append("# What every block does in Fuse (W3)\n\n");
        text.Append("Generated from the code by `FuseCapabilities.Matrix` (the test `The_capability_matrix_is_current` fails when it is old; ");
        text.Append("set AMPLE_WRITE_MATRIX=1 and run it to write it again). The values a block uses still decide: an automated value without a twin plays from its take.\n\n");
        text.Append("| Block type | In Fuse | Note |\n|---|---|---|\n");
        foreach (string type in spec.Templates.Keys.Order(StringComparer.Ordinal))
        {
            (string kind, string note) = Of(spec, type);
            text.Append("| ").Append(type).Append(" | ").Append(kind).Append(" | ").Append(note.Replace("|", "/", StringComparison.Ordinal)).Append(" |\n");
        }

        return text.ToString();
    }
}
