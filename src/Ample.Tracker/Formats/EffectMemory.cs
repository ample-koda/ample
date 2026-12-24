namespace Ample.Tracker.Formats;

/// <summary>The values that effects remember per channel. An effect without a value repeats the last one, and which effects share
/// that memory differs per format; a cell that goes to another format therefore gets the value written out.</summary>
internal sealed class EffectMemory
{
    private const int Slots = 24;
    private const int Shared = 0;

    private readonly TrackerFormat format;
    private readonly bool glideApart;
    private readonly int[] values;

    /// <summary>An empty memory for the channels of a module.</summary>
    internal EffectMemory(TrackerProfile profile, int channels)
    {
        format = profile.Format;
        glideApart = profile.CompatibleGxx;
        values = new int[channels * Slots];
    }

    private int SlotOf(TrackerEffect effect)
    {
        bool s3m = format == TrackerFormat.S3m, letters = !EffectLetters.IsNumbered(format);
        if (format == TrackerFormat.Mod && effect is not TrackerEffect.TonePortamento and not TrackerEffect.Vibrato and not TrackerEffect.Tremolo and not TrackerEffect.Offset) return -1;
        return effect switch
        {
            TrackerEffect.PortamentoUp => s3m ? Shared : 1,
            TrackerEffect.PortamentoDown => s3m ? Shared : letters ? 1 : 2,
            TrackerEffect.TonePortamento => letters && !s3m && !glideApart ? 1 : 3,
            TrackerEffect.Vibrato or TrackerEffect.FineVibrato => 4,
            TrackerEffect.Tremolo => s3m ? Shared : 5,
            TrackerEffect.Offset => 6,
            TrackerEffect.VolumeSlide or TrackerEffect.TonePortamentoVolumeSlide or TrackerEffect.VibratoVolumeSlide => s3m ? Shared : 7,
            TrackerEffect.GlobalVolumeSlide => 8,
            TrackerEffect.PanningSlide => 9,
            TrackerEffect.Retrigger => s3m ? Shared : 10,
            TrackerEffect.Tremor => s3m ? Shared : 11,
            TrackerEffect.Arpeggio => s3m ? Shared : letters ? 12 : -1,
            TrackerEffect.ChannelVolumeSlide => 13,
            TrackerEffect.S3mExtended => s3m ? Shared : 14,
            TrackerEffect.Panbrello => 15,
            _ => -1,
        };
    }

    // The effects whose two digits are remembered apart.
    private bool Halves(TrackerEffect effect) => effect is TrackerEffect.Vibrato or TrackerEffect.FineVibrato or TrackerEffect.Panbrello
        || (format != TrackerFormat.S3m && effect == TrackerEffect.Tremolo) || (EffectLetters.IsNumbered(format) && effect == TrackerEffect.Retrigger);

    /// <summary>The value that an effect works with, and remembers it. 0 when nothing was remembered.</summary>
    internal int Fill(int channel, TrackerEffect effect, int param)
    {
        if (format == TrackerFormat.Xm && effect is TrackerEffect.ModExtended or TrackerEffect.ExtraFinePortamento) return FillFine(channel, effect, param);
        int slot = SlotOf(effect);
        if (slot < 0 || param > 255) return param;
        int at = channel * Slots + slot, old = values[at], now = param;
        if (Halves(effect))
        {
            if ((now & 15) == 0) now |= old & 15;
            if ((now & 0xF0) == 0) now |= old & 0xF0;
        }
        else if (now == 0)
        {
            now = old;
        }

        values[at] = now;
        return now;
    }

    // FT2 remembers E1x, E2x, EAx, EBx, X1x and X2x each by itself.
    private int FillFine(int channel, TrackerEffect effect, int param)
    {
        int kind = param >> 4, slot = effect == TrackerEffect.ExtraFinePortamento ? kind == 1 ? 16 : kind == 2 ? 17 : -1
            : kind == 1 ? 18 : kind == 2 ? 19 : kind == 10 ? 20 : kind == 11 ? 21 : -1;
        if (slot < 0) return param;
        int at = channel * Slots + slot;
        if ((param & 15) == 0) return (param & 0xF0) | values[at];
        values[at] = param & 15;
        return param;
    }
}
