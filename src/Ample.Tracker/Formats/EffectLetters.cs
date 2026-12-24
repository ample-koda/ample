// After OpenMPT soundlib/mod_specifications.cpp and Load_s3m.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>The one table of effect numbers and letters per format: readers, writers, the text form and the editors ask it.</summary>
internal static class EffectLetters
{
    private const string XmLetters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ\\:#";
    private const string ItLetters = "@ABCDEFGHIJKLMNOPQRSTUVWXYZ#\\:+*";

    // BeRoTracker wrote 37 where OpenMPT writes 36; it has no letter
    private const int SecondSmooth = 37;

    private static readonly TrackerEffect[] XmEffects =
    [
        TrackerEffect.Arpeggio, TrackerEffect.PortamentoUp, TrackerEffect.PortamentoDown, TrackerEffect.TonePortamento, TrackerEffect.Vibrato,
        TrackerEffect.TonePortamentoVolumeSlide, TrackerEffect.VibratoVolumeSlide, TrackerEffect.Tremolo, TrackerEffect.Panning8, TrackerEffect.Offset,
        TrackerEffect.VolumeSlide, TrackerEffect.PositionJump, TrackerEffect.Volume, TrackerEffect.PatternBreak, TrackerEffect.ModExtended,
        TrackerEffect.Speed, TrackerEffect.GlobalVolume, TrackerEffect.GlobalVolumeSlide, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.KeyOff,
        TrackerEffect.EnvelopePosition, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.PanningSlide, TrackerEffect.Raw,
        TrackerEffect.Retrigger, TrackerEffect.Raw, TrackerEffect.Tremor, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.Raw,
        TrackerEffect.ExtraFinePortamento, TrackerEffect.Panbrello, TrackerEffect.Macro, TrackerEffect.MacroSmooth, TrackerEffect.MacroSmooth,
        TrackerEffect.ParameterExtension,
    ];

    private static readonly TrackerEffect[] ItEffects =
    [
        TrackerEffect.None, TrackerEffect.Speed, TrackerEffect.PositionJump, TrackerEffect.PatternBreak, TrackerEffect.VolumeSlide,
        TrackerEffect.PortamentoDown, TrackerEffect.PortamentoUp, TrackerEffect.TonePortamento, TrackerEffect.Vibrato, TrackerEffect.Tremor,
        TrackerEffect.Arpeggio, TrackerEffect.VibratoVolumeSlide, TrackerEffect.TonePortamentoVolumeSlide, TrackerEffect.ChannelVolume,
        TrackerEffect.ChannelVolumeSlide, TrackerEffect.Offset, TrackerEffect.PanningSlide, TrackerEffect.Retrigger, TrackerEffect.Tremolo,
        TrackerEffect.S3mExtended, TrackerEffect.Tempo, TrackerEffect.FineVibrato, TrackerEffect.GlobalVolume, TrackerEffect.GlobalVolumeSlide,
        TrackerEffect.Panning8, TrackerEffect.Panbrello, TrackerEffect.Macro, TrackerEffect.ParameterExtension, TrackerEffect.MacroSmooth,
        TrackerEffect.DelayCut, TrackerEffect.Finetune, TrackerEffect.FinetuneSmooth,
    ];

    private const string VolumeLetters = ".vpcdabuhlrgfeo?";

    /// <summary>Whether a format has the effects of FastTracker (numbers) and not those of ScreamTracker (letters).</summary>
    internal static bool IsNumbered(TrackerFormat format) => format is TrackerFormat.Mod or TrackerFormat.Xm;

    /// <summary>The effect of a command number in a MOD or XM file.</summary>
    internal static TrackerEffect OfXm(int command, int param)
    {
        if (command < 0 || command >= XmEffects.Length) return TrackerEffect.Raw;
        if (command == 0 && param == 0) return TrackerEffect.None;
        if (command == 15 && param >= 32) return TrackerEffect.Tempo;
        return XmEffects[command];
    }

    /// <summary>The effect of a command number in an S3M or IT file; command 0 is no effect.</summary>
    internal static TrackerEffect OfIt(int command) => command < 0 || command >= ItEffects.Length ? TrackerEffect.Raw : ItEffects[command];

    /// <summary>The command number of an effect in a MOD or XM file, -1 when it has none.</summary>
    internal static int XmNumber(TrackerEffect effect)
    {
        if (effect == TrackerEffect.Raw) return -1;
        return effect == TrackerEffect.Tempo ? 15 : Array.IndexOf(XmEffects, effect);
    }

    /// <summary>The command number of an effect in an S3M or IT file, -1 when it has none; 0 is no effect.</summary>
    internal static int ItNumber(TrackerEffect effect) => effect == TrackerEffect.Raw ? -1 : Array.IndexOf(ItEffects, effect);

    /// <summary>Whether a format has an effect.</summary>
    internal static bool Has(TrackerFormat format, TrackerEffect effect)
    {
        if (effect is TrackerEffect.None or TrackerEffect.Raw) return true;
        if (IsNumbered(format))
        {
            int n = XmNumber(effect);
            return n >= 0 && (format == TrackerFormat.Xm || n < 16);
        }

        int i = ItNumber(effect);
        if (i < 0) return false;
        return format == TrackerFormat.Mptm || (format == TrackerFormat.It ? i < 30 : i < 27);
    }

    /// <summary>The letter of an effect in the notation of a format; a full stop when it has none.</summary>
    internal static char LetterOf(TrackerFormat format, TrackerEffect effect)
    {
        if (effect is TrackerEffect.None or TrackerEffect.Raw) return '.';
        if (effect == TrackerEffect.S3mExtended && format == TrackerFormat.Mod) return 'S';
        int n = IsNumbered(format) ? XmNumber(effect) : ItNumber(effect);
        return n < 0 ? '.' : IsNumbered(format) ? XmLetters[n] : ItLetters[n];
    }

    /// <summary>The effect that a letter has in a format; Raw when the format does not have the letter.</summary>
    internal static TrackerEffect EffectOf(TrackerFormat format, char letter, int param)
    {
        // a MOD with a pan of 7 bits has surround (8A4 in the file); MOD has no letter for it, so it is written as in an S3M: S91
        if (format == TrackerFormat.Mod && letter == 'S' && param == 0x91) return TrackerEffect.S3mExtended;
        TrackerEffect effect = TrackerEffect.Raw;
        if (IsNumbered(format))
        {
            int n = XmLetters.IndexOf(letter, StringComparison.Ordinal);
            if (n >= 0 && n != SecondSmooth) effect = n == 0 ? TrackerEffect.Arpeggio : OfXm(n, param);
        }
        else
        {
            int n = ItLetters.IndexOf(letter, StringComparison.Ordinal);
            if (n > 0) effect = OfIt(n);
        }

        return effect != TrackerEffect.Raw && Has(format, effect) ? effect : TrackerEffect.Raw;
    }

    /// <summary>Every letter that a format has.</summary>
    internal static string All(TrackerFormat format)
    {
        string all = IsNumbered(format) ? XmLetters : ItLetters, own = "";
        for (int i = 0; i < all.Length; i++)
        {
            if (EffectOf(format, all[i], 1) != TrackerEffect.Raw) own += all[i];
        }

        return own;
    }

    /// <summary>The letter of a command of the volume column.</summary>
    internal static char VolumeLetterOf(VolumeCommand command) => VolumeLetters[(int)command];

    /// <summary>The command of a letter in the volume column; None when the format does not have it.</summary>
    internal static VolumeCommand VolumeCommandOf(TrackerFormat format, char letter)
    {
        int n = VolumeLetters.IndexOf(letter, StringComparison.Ordinal);
        if (n < 1 || n == (int)VolumeCommand.Raw) return VolumeCommand.None;
        VolumeCommand command = (VolumeCommand)n;
        return HasVolume(format, command) ? command : VolumeCommand.None;
    }

    /// <summary>Whether a format has a command in the volume column.</summary>
    internal static bool HasVolume(TrackerFormat format, VolumeCommand command)
    {
        if (command is VolumeCommand.None or VolumeCommand.Raw) return true;
        if (format == TrackerFormat.Mod) return false;
        if (command is VolumeCommand.Volume or VolumeCommand.Panning) return true;
        if (format == TrackerFormat.S3m) return false;
        bool xmOnly = command is VolumeCommand.VibratoSpeed or VolumeCommand.PanLeft or VolumeCommand.PanRight;
        bool itOnly = command is VolumeCommand.PortamentoUp or VolumeCommand.PortamentoDown;
        if (format == TrackerFormat.Xm) return !itOnly && command != VolumeCommand.Cue;
        return !xmOnly && (command != VolumeCommand.Cue || format == TrackerFormat.Mptm);
    }

    /// <summary>The highest number that a command of the volume column takes in a format.</summary>
    internal static int VolumeMax(TrackerFormat format, VolumeCommand command)
    {
        if (command is VolumeCommand.Volume or VolumeCommand.Panning) return 64;
        if (command == VolumeCommand.Raw) return 255;
        return format == TrackerFormat.Xm ? 15 : 9;
    }
}
