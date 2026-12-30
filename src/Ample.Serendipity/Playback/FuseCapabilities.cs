using System.Text;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// What every block type can do in Fuse (W3), from the code itself, so the matrix in the plan can never drift from it: a live twin, a live instrument, a live
/// sum, or its take (and why). The values a block uses still decide in the end (an automated value without a twin plays from the take).
/// </summary>
public static class FuseCapabilities
{
    /// <summary>The note of the sequencer block: what plays live and what is made once.</summary>
    public const string SequencerNote =
        "plays every channel live (sample sets, tones, strums, drum and loop samples, gm, Delay Llama), summed as Build sums them, exact; "
        + "the main output and each lane; no live notes; a channel whose notes bend is made once";

    /// <summary>The note of the drums block: which kits play live and which play from their take.</summary>
    public const string DrumsNote =
        "plays its notes live, exact: the built-in kits, the legacy sound and a sample set (round robins, loops, filters, expression); live notes, 32 voices; "
        + "voice sections (source, gain, pan) and kits of drum-voice blocks (synth:) play live in Pulse; "
        + "a lane that takes a synth block, a voice with a choke section or a kit that is not found plays from its take";

    /// <summary>The note of the variants block: it has no renderer in a build (AMP2117, removed with ample 4).</summary>
    public const string VariantsNote = "deprecated: builds nothing";

    /// <summary>The note of the import-amplet block (P8): the imported song plays through its own plan when Pulse can resolve it.</summary>
    public const string ImportAmpletNote =
        "plays the imported song's own live chain at the importing song's tempo (Pulse); a baked block, an import nested too deep, "
        + "another ample version than the importing song, a pair of outputs or a song that cannot be read plays its take";

    /// <summary>The capability of a block type.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="type">The block type.</param>
    /// <returns>The kind and a short note.</returns>
    public static (string Kind, string Note) Of(SpecData spec, string type)
    {
        ArgumentNullException.ThrowIfNull(spec);
        // plan/pulse-live P2: what a knob does to each, while it plays (no build, no new tree)
        if (type == "midi") return ("live instrument", SoundFontNote + "; its parts summed as Build sums them" + SoundFontKnob);
        if (StreamingInstruments.SoundFonts.Contains(type)) return ("live instrument", SoundFontNote + "; live notes, 32 voices (a sequence: none)" + SoundFontKnob);
        if (type is "silence" or "click") return ("live source", "plays its take frame by frame from Build's own function, exact" + FadeKnob);
        if (type == "ambience") return ("live source", "plays its take frame by frame from Build's own function (machine-exact, as Build)" + FadeKnob);
        if (type == "import-audio") return ("live source", "reads its file frame by frame as Build places it, exact; its body and loop region play from its take" + FadeKnob);
        if (type == "import-amplet") return ("live source", ImportAmpletNote);
        if (type == "variants") return ("deprecated", VariantsNote);
        if (type == "speech") return ("live instrument", FuseReasons.SpeechLive);
        if (type == "guitar") return ("live instrument", "strums its sample set live with Build's own hits, exact; live notes, 32 voices" + HitKnob);
        if (type == "drums") return ("live instrument", DrumsNote + HitKnob);
        if (type == "delay-llama") return ("live instrument", "plays its notes from the sequence, exact; no live notes" + FadeKnob);
        if (type == "macro")
        {
            return ("live instrument", "plays its notes from the sequence, exact (Plaits voices, the build's resampler); no live notes; an audio or CV input plays its take" + FadeKnob);
        }
        if (type == "mda-piano") return ("live instrument", MdaPianoNote + MdaPianoKnob);
        if (StreamingInstruments.Mda.Contains(type))
        {
            if (type == "opl") return ("live instrument", "the FM chip of the build plays its notes from the sequence, exact; live notes, 18 voices (9 with four operators)" + FadeKnob);
            string voices = type == "mda-dx10" ? "8" : "32";
            return ("live instrument", $"the engine of the build plays its notes from the sequence, exact; live notes, {voices} voices (the original's)" + FadeKnob);
        }

        if (type is "piano" or "bass")
        {
            return ("live instrument", "plays its notes live, exact, also from a sample set (round robins, loops, filters, expression); live notes, 32 voices" + HitKnob);
        }

        if (type == "synth") return ("live instrument", "plays its notes live, exact; live notes, 32 voices" + SynthKnob);
        if (type == "modal") return ("live instrument", ModalNote + ModalKnob);
        if (type == "sequencer") return ("live instrument", SequencerNote + FadeKnob);
        if (type == "tracker") return ("live instrument", TrackerNote);
        if (StreamingInstruments.ExtendedLabels.TryGetValue(type, out string? extended)) return ("live plugin", extended);
        if (StreamingEffects.ExtendedLabels.TryGetValue(type, out string? extendedEffect)) return ("live plugin", extendedEffect);
        if (StreamingInstruments.Types.Contains(type)) return ("live instrument", "plays its notes live, exact; live notes, 32 voices" + HitKnob);
        if (type is "mixer" or "bus" or "send") return ("live sum", "its inputs are live chains at the same take frames");
        if (type == "join") return ("live sum", "its inputs are live chains, one after the other at the frames Build puts them; the join is longer than the song; off plays from its take");
        // W11, W29, W30: the twins that depend on their values or on an analysis (plan/pulse/fuse-dsp-types.md)
        if (type == "pitch") return ("live twin", "0 semitones exact; a constant shift or a curve as an approximation (APPROX, W11, W34)");
        if (type == "stretch") return ("live twin", "speed 100 exact; another speed or a curve plays from its take in Fuse, as an approximation in Pulse (APPROX)");
        if (type == "normalize") return ("live twin", "exact with one gain measured on its input's take (W30); a live change below it keeps that gain");
        if (type == "denoise") return ("live twin", "exact with the noise floor measured on its input's take (Z63), 2047 frames of look-ahead");
        if (type == "convolution") return ("live twin", "exact with the engine's FFT blocks (W28), a block of look-ahead; a length over 0.74 s plays from its take");
        if (type == "vocoder") return ("live twin", "exact with its voice as a second input and the scales measured on its inputs' takes (W29)");
        if (type == "crossfade") return ("live twin", "exact, its b as a second input at the same take frames (W24)");
        if (type == "cut") return ("live twin", "exact; with a start, a loop or the last seconds its sound is played ahead in pieces");
        if (type is "reverse" or "rewind") return ("live twin", "exact; its sound is played ahead in pieces, so a block before it can be turned while it plays");
        if (type == "chop") return ("live twin", "exact; its sound is played ahead in pieces; slices auto are found in its input's take and stay where they are when that sound changes");
        if (type == "trim") return ("live twin", "exact; what it keeps is found in its input's take and stays when that sound changes, until Listen again");
        if (type == "region-merge") return ("live twin", "its body alone passes on, exact (W24); with a region it plays from its take");
        if (type == "scratch") return ("live twin", "exact, with a look-ahead of the depth (four times it for a spin back, Z63)");
        if (type == "shift") return ("live twin", "later by up to 2 s: exact as a delay line (Z63); earlier by up to 4 s: exact, read ahead; further plays from its take");
        const string Twin = "exact against Build at the song's rate; values over time where the engine has them";
        if (type == "bitcrusher") return ("live twin", Twin + "; the lo-fi models (bitglitter) have a twin of their own with state, knobs retune without cutting the tail");
        if (type == "distortion")
        {
            return ("live twin", Twin + "; the saturation models (density3, purestdrive, mackity, tube2) have a twin of their own with state, "
                + "knobs retune without cutting the tail");
        }

        if (type == "reverb")
        {
            return ("live twin", Twin + "; `room { model freeverb }` too, both flavours (its knobs live, its freeze curve followed), "
                + "`model alien-spaceship` too (its knobs live), `model nectar` plays its take");
        }

        if (StreamingEffects.Types.Contains(type)) return ("live twin", Twin);
        string reason = FuseReasons.Of(spec, new BlockNode { Type = type, Name = type }, AmpleVersions.Current);
        if (reason.Length == 0 && spec.Templates.TryGetValue(type, out TemplateSpec? t) && !t.Outputs.Any(o => o.Type == "audio"))
        {
            return ("notes or data", "no sound of its own: the build makes its data in a moment, a live instrument after it plays from it");
        }

        if (reason.Length == 0 && StreamingEffects.TakeReason(type, _ => string.Empty) is { } dsp) return ("take", dsp);   // W24, W29
        return ("take", reason.Length > 0 ? reason[(type.Length + 1)..] : "no live twin yet: it plays from its take");
    }

    // plan/pulse-live P2: a knob of a live instrument (IRetunableInstrument.TakeOver, else a twin that fades in; InstrumentInput.Retune)
    private const string HitKnob = "; a knob: the next notes take the value, the sounding ones keep theirs";

    private const string SynthKnob = "; a knob: gain and cutoff reach the sounding notes (glided), the other values the next notes (synth 2.0: every value the next notes)";

    // plan/pulse-live P3: Elements stepped a module block at a time; float, so machine-exact as its Build (owner decision 12)
    private const string ModalNote =
        "plays its notes live, machine-exact as Build (the module computes in floats); live notes join its 1 to 8 voices; blow-in, strike-in or fm-in plays its take";

    private const string ModalKnob = "; a knob: the sounding voices take it at the next module block (a new model, voice count, legato or serial: a twin that fades in)";

    // plan/pulse-live P3: the stepper of Build a frame at a time, the same float arithmetic in the same order
    private const string MdaPianoNote = "plays its notes live, exact (the stepper of Build, float in the same order); live notes, 8 to 32 voices";

    private const string MdaPianoKnob = "; a knob: the next notes and releases take it, the sounding voices keep theirs, as in the original";

    /// <summary>What is said of a tracker block.</summary>
    internal const string TrackerNote =
        "The player of the take, exact from any place through saved states; mute, gain, channel levels and pitch glide while it plays; "
        + "a cell edit is heard from the next row on. With a VST2, VST3 or CLAP plugin it is approximate (APPROX): the plugin plays live, and after a jump "
        + "long notes and echoes from before are missing for a moment; a plugin that is missing, not approved or stopped plays the take.";

    private const string FadeKnob = "; a knob: a twin of the new values starts at the place and fades in over 10 ms";

    private const string SoundFontKnob = "; a knob: a twin of the new values starts at the place and fades in over 10 ms, level auto keeps the level measured before";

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
        text.Append("Live says how a block sounds: as in the build. It does not say that the build follows a value: a fade or a control that the build ignores ");
        text.Append("is ignored live too, and the check warns for it (AMP2265, AMP2295; the list is `FadeTargets`).\n\n");
        text.Append("| Block type | In Fuse | Note |\n|---|---|---|\n");
        foreach (string type in spec.Templates.Keys.Order(StringComparer.Ordinal))
        {
            (string kind, string note) = Of(spec, type);
            text.Append("| ").Append(type).Append(" | ").Append(kind).Append(" | ").Append(note.Replace("|", "/", StringComparison.Ordinal)).Append(" |\n");
        }

        return text.ToString();
    }
}
