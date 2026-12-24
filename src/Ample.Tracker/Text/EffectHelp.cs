using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>The words about an effect that hold for a family of formats.</summary>
internal sealed class EffectWords
{
    /// <summary>Makes it.</summary>
    internal EffectWords(TrackerEffect effect, string form, string name, string help, string range, string memory)
    {
        Effect = effect;
        Form = form;
        Name = name;
        Help = help;
        Range = range;
        Memory = memory;
    }

    /// <summary>The effect.</summary>
    internal TrackerEffect Effect { get; }

    /// <summary>What stands behind the letter: xx, xy, or a digit and x.</summary>
    internal string Form { get; }

    /// <summary>Its name.</summary>
    internal string Name { get; }

    /// <summary>What it does.</summary>
    internal string Help { get; }

    /// <summary>What the parameter can be.</summary>
    internal string Range { get; }

    /// <summary>What 00 repeats.</summary>
    internal string Memory { get; }
}

/// <summary>The help texts of the effects of every format.</summary>
internal static class EffectHelp
{
    private const string Own = "00 repeats its own last parameter.";
    private const string Each = "A digit 0 repeats the last one of that place.";
    private const string None = "00 does nothing.";
    private const string Slot = "00 repeats the last parameter of any effect in this channel.";

    // MOD and XM.
    private static readonly EffectWords[] Numbered =
    [
        new(TrackerEffect.Arpeggio, "xy", "Arpeggio", "Plays the note, x and y semitones above it in turn, one per tick.", "x and y 0 to F.", None),
        new(TrackerEffect.PortamentoUp, "xx", "Portamento up", "The pitch rises on every tick but the first.", "", Own),
        new(TrackerEffect.PortamentoDown, "xx", "Portamento down", "The pitch falls on every tick but the first.", "", Own),
        new(TrackerEffect.TonePortamento, "xx", "Tone portamento", "The pitch glides to the note of this cell, which is not struck.", "", Own),
        new(TrackerEffect.Vibrato, "xy", "Vibrato", "The pitch swings with speed x and depth y.", "", Each),
        new(TrackerEffect.TonePortamentoVolumeSlide, "xy", "Tone portamento and volume slide",
            "Goes on with the glide of 3 and slides the volume as A does.", "x up, y down.", "00 goes on without a slide in MOD, and repeats the last slide in XM."),
        new(TrackerEffect.VibratoVolumeSlide, "xy", "Vibrato and volume slide", "Goes on with the vibrato of 4 and slides the volume as A does.",
            "x up, y down.", "00 goes on without a slide in MOD, and repeats the last slide in XM."),
        new(TrackerEffect.Tremolo, "xy", "Tremolo", "The volume swings with speed x and depth y.", "", Each),
        new(TrackerEffect.Panning8, "xx", "Pan", "Sets the pan.", "00 left, 80 the middle, FF right.", ""),
        new(TrackerEffect.Offset, "xx", "Sample offset", "The note starts xx times 256 frames further in the sample.", "", Own),
        new(TrackerEffect.VolumeSlide, "xy", "Volume slide", "The volume goes up by x or down by y on every tick but the first.", "x up, y down.",
            "00 does nothing in MOD, and repeats the last slide in XM."),
        new(TrackerEffect.PositionJump, "xx", "Jump to order", "After this row the song goes on at order xx.", "", ""),
        new(TrackerEffect.Volume, "xx", "Volume", "Sets the volume.", "00 to 40.", ""),
        new(TrackerEffect.PatternBreak, "xx", "Pattern break", "After this row the song goes on at row xx of the next order.", "The row in decimal digits, 00 to 63.", ""),
        new(TrackerEffect.ModExtended, "xy", "Extended effects", "The first digit chooses the effect.", "", ""),
        new(TrackerEffect.Speed, "xx", "Speed", "Sets the ticks per row.", "01 to 1F.", ""),
        new(TrackerEffect.Tempo, "xx", "Tempo", "Sets the tempo.", "20 to FF: 32 to 255 beats per minute.", ""),
        new(TrackerEffect.GlobalVolume, "xx", "Global volume", "Sets the volume of the whole song.", "00 to 40.", ""),
        new(TrackerEffect.GlobalVolumeSlide, "xy", "Global volume slide", "The volume of the whole song goes up by x or down by y.", "x up, y down.", Own),
        new(TrackerEffect.KeyOff, "xx", "Key off", "Releases the key at tick xx.", "", ""),
        new(TrackerEffect.EnvelopePosition, "xx", "Envelope position", "The volume envelope goes on at tick xx.", "", ""),
        new(TrackerEffect.PanningSlide, "xy", "Pan slide", "The pan goes to the right by x or to the left by y on every tick but the first.", "x right, y left.", Own),
        new(TrackerEffect.Retrigger, "xy", "Retrigger", "Strikes the note again every y ticks; x changes the volume each time.",
            "x: 1 to 5 softer by 1, 2, 4, 8, 16; 6 two thirds; 7 half; 9 to D louder; E one and a half; F double.", Each),
        new(TrackerEffect.Tremor, "xy", "Tremor", "The sound is on for x + 1 ticks and off for y + 1 ticks.", "", Own),
        new(TrackerEffect.ExtraFinePortamento, "xy", "Extra fine portamento", "X1y raises and X2y lowers the pitch by a quarter of a fine step, once.",
            "x is 1 or 2.", "y 0 repeats the last one of that direction."),
        new(TrackerEffect.Panbrello, "xy", "Panbrello", "The pan swings with speed x and depth y.", "OpenMPT only.", Each),
        new(TrackerEffect.Macro, "xx", "MIDI macro", "Plays a macro: 00 to 7F the chosen one with xx as its value (cutoff at first), 80 to FF one of its own.", "OpenMPT only.", ""),
        new(TrackerEffect.MacroSmooth, "xx", "Smooth MIDI macro", "The same as Z, but the value glides over the row.", "OpenMPT only.", ""),
        new(TrackerEffect.ParameterExtension, "xx", "Parameter extension", "Gives the effect in the row above two more digits.", "OpenMPT only.", ""),
        new(TrackerEffect.ModExtended, "0x", "Amiga filter", "E00 switches the filter of the Amiga on, E01 off.", "0 or 1.", ""),
        new(TrackerEffect.ModExtended, "1x", "Fine portamento up", "The pitch rises once.", "", "In XM 0 repeats the last one."),
        new(TrackerEffect.ModExtended, "2x", "Fine portamento down", "The pitch falls once.", "", "In XM 0 repeats the last one."),
        new(TrackerEffect.ModExtended, "3x", "Glissando", "With 1 a tone portamento goes in semitones.", "0 or 1.", ""),
        new(TrackerEffect.ModExtended, "4x", "Vibrato wave", "0 sine, 1 ramp down, 2 square; 4 more keeps the wave going over a new note.", "0 to 7.", ""),
        new(TrackerEffect.ModExtended, "5x", "Fine tune", "Sets the fine tune of the note.", "In MOD 0 to 7 up, 8 to F are -8 to -1; in XM 8 is the middle.", ""),
        new(TrackerEffect.ModExtended, "6x", "Pattern loop", "E60 sets the start; E6x plays from there x more times.", "", ""),
        new(TrackerEffect.ModExtended, "7x", "Tremolo wave", "0 sine, 1 ramp down, 2 square; 4 more keeps the wave going over a new note.", "0 to 7.", ""),
        new(TrackerEffect.ModExtended, "8x", "Coarse pan", "Sets the pan in 16 steps.", "0 left, F right.", ""),
        new(TrackerEffect.ModExtended, "9x", "Retrigger", "Strikes the note again every x ticks.", "", ""),
        new(TrackerEffect.ModExtended, "Ax", "Fine volume up", "The volume goes up by x once.", "", "In XM 0 repeats the last one."),
        new(TrackerEffect.ModExtended, "Bx", "Fine volume down", "The volume goes down by x once.", "", "In XM 0 repeats the last one."),
        new(TrackerEffect.ModExtended, "Cx", "Note cut", "The volume becomes 0 at tick x.", "", ""),
        new(TrackerEffect.ModExtended, "Dx", "Note delay", "The note starts at tick x.", "", ""),
        new(TrackerEffect.ModExtended, "Ex", "Pattern delay", "This row lasts x rows longer.", "", ""),
        new(TrackerEffect.ModExtended, "Fx", "Invert loop", "In MOD the loop of the sample is turned over bit by bit; in XM it chooses the macro of Z.", "", ""),
    ];

    // S3M, IT and MPTM.
    private static readonly EffectWords[] Lettered =
    [
        new(TrackerEffect.Speed, "xx", "Speed", "Sets the ticks per row.", "01 to FF.", ""),
        new(TrackerEffect.PositionJump, "xx", "Jump to order", "After this row the song goes on at order xx.", "", ""),
        new(TrackerEffect.PatternBreak, "xx", "Pattern break", "After this row the song goes on at row xx of the next order.",
            "In S3M the row in decimal digits, 00 to 63; in IT and MPTM in hex.", ""),
        new(TrackerEffect.VolumeSlide, "xy", "Volume slide", "Dx0 raises and D0y lowers the volume on every tick but the first; DxF and DFy do it once.", "x up, y down; F makes it fine.", Own),
        new(TrackerEffect.PortamentoDown, "xx", "Portamento down", "The pitch falls on every tick but the first; EFx once, EEx once and a quarter as far.", "00 to DF; Ex and Fx are fine.", Own),
        new(TrackerEffect.PortamentoUp, "xx", "Portamento up", "The pitch rises on every tick but the first; FFx once, FEx once and a quarter as far.", "00 to DF; Ex and Fx are fine.", Own),
        new(TrackerEffect.TonePortamento, "xx", "Tone portamento", "The pitch glides to the note of this cell, which is not struck.", "", Own),
        new(TrackerEffect.Vibrato, "xy", "Vibrato", "The pitch swings with speed x and depth y.", "", Each),
        new(TrackerEffect.Tremor, "xy", "Tremor", "The sound is on for x ticks and off for y ticks.", "", Own),
        new(TrackerEffect.Arpeggio, "xy", "Arpeggio", "Plays the note, x and y semitones above it in turn, one per tick.", "x and y 0 to F.", Own),
        new(TrackerEffect.VibratoVolumeSlide, "xy", "Vibrato and volume slide", "Goes on with the vibrato of H and slides the volume as D does.",
            "x up, y down.", "00 repeats the last slide of D, K or L."),
        new(TrackerEffect.TonePortamentoVolumeSlide, "xy", "Tone portamento and volume slide",
            "Goes on with the glide of G and slides the volume as D does.", "x up, y down.", "00 repeats the last slide of D, K or L."),
        new(TrackerEffect.ChannelVolume, "xx", "Channel volume", "Sets the volume of the channel, on top of that of its notes.", "00 to 40.", ""),
        new(TrackerEffect.ChannelVolumeSlide, "xy", "Channel volume slide", "Slides the volume of the channel as D does with that of the note.", "x up, y down; F makes it fine.", Own),
        new(TrackerEffect.Offset, "xx", "Sample offset", "The note starts xx times 256 frames further in the sample.", "", Own),
        new(TrackerEffect.PanningSlide, "xy", "Pan slide", "Px0 moves the pan to the left, P0y to the right, on every tick but the first; with F once.", "x left, y right; F makes it fine.", Own),
        new(TrackerEffect.Retrigger, "xy", "Retrigger", "Strikes the note again every y ticks; x changes the volume each time.",
            "x: 1 to 5 softer by 1, 2, 4, 8, 16; 6 two thirds; 7 half; 9 to D louder; E one and a half; F double.", Own),
        new(TrackerEffect.Tremolo, "xy", "Tremolo", "The volume swings with speed x and depth y.", "", Each),
        new(TrackerEffect.S3mExtended, "xy", "Extended effects", "The first digit chooses the effect.", "", "S00 repeats the last S effect."),
        new(TrackerEffect.Tempo, "xx", "Tempo", "Sets the tempo; in IT and MPTM T0x slides it down and T1x up.",
            "20 to FF: 32 to 255 beats per minute.", "In IT and MPTM 00 repeats the last slide."),
        new(TrackerEffect.FineVibrato, "xy", "Fine vibrato", "A vibrato of a quarter of the depth of H.", "", "It shares its memory with H."),
        new(TrackerEffect.GlobalVolume, "xx", "Global volume", "Sets the volume of the whole song.", "00 to 40 in S3M, 00 to 80 in IT and MPTM.", ""),
        new(TrackerEffect.GlobalVolumeSlide, "xy", "Global volume slide", "Slides the volume of the whole song as D does with that of the note.", "x up, y down; F makes it fine.", Own),
        new(TrackerEffect.Panning8, "xx", "Pan", "Sets the pan.", "00 left, 80 the middle, FF right; in S3M 80 is right and A4 surround.", ""),
        new(TrackerEffect.Panbrello, "xy", "Panbrello", "The pan swings with speed x and depth y.", "", Each),
        new(TrackerEffect.Macro, "xx", "MIDI macro", "Plays a macro: 00 to 7F the chosen one with xx as its value (cutoff at first), 80 to FF one of its own.", "", ""),
        new(TrackerEffect.ParameterExtension, "xx", "Parameter extension", "Gives the effect in the row above two more digits.", "", ""),
        new(TrackerEffect.MacroSmooth, "xx", "Smooth MIDI macro", "The same as Z, but the value glides over the row.", "", ""),
        new(TrackerEffect.DelayCut, "xy", "Delay and cut", "The note starts at tick x and is cut y ticks later.", "", ""),
        new(TrackerEffect.Finetune, "xx", "Fine tune", "Sets the fine tune of the channel; a parameter extension below it makes it finer.", "80 is the middle.", ""),
        new(TrackerEffect.FinetuneSmooth, "xx", "Smooth fine tune", "The same as +, but it glides over the row.", "80 is the middle.", ""),
        new(TrackerEffect.S3mExtended, "0x", "Amiga filter", "Has no sound here; it is kept.", "0 or 1.", ""),
        new(TrackerEffect.S3mExtended, "1x", "Glissando", "With 1 a tone portamento goes in semitones.", "0 or 1.", ""),
        new(TrackerEffect.S3mExtended, "2x", "Fine tune", "Sets the fine tune of the note.", "0 to F; 8 is the middle.", ""),
        new(TrackerEffect.S3mExtended, "3x", "Vibrato wave", "0 sine, 1 ramp down, 2 square, 3 random; 4 more keeps the wave going over a new note.", "0 to 7.", ""),
        new(TrackerEffect.S3mExtended, "4x", "Tremolo wave", "0 sine, 1 ramp down, 2 square, 3 random; 4 more keeps the wave going over a new note.", "0 to 7.", ""),
        new(TrackerEffect.S3mExtended, "5x", "Panbrello wave", "0 sine, 1 ramp down, 2 square, 3 random; 4 more keeps the wave going over a new note.", "0 to 7.", ""),
        new(TrackerEffect.S3mExtended, "6x", "Fine pattern delay", "This row lasts x ticks longer.", "", ""),
        new(TrackerEffect.S3mExtended, "7x", "Notes and envelopes",
            "0 to 2 cut, release or fade the older notes; 3 to 6 choose what the next note does to this one; 7 to C switch the envelopes off and on.", "0 to E.", ""),
        new(TrackerEffect.S3mExtended, "8x", "Coarse pan", "Sets the pan in 16 steps.", "0 left, F right.", ""),
        new(TrackerEffect.S3mExtended, "9x", "Sound control", "S91 surround, S90 off; S9E plays the sample forward, S9F backward.", "0, 1, E, F.", ""),
        new(TrackerEffect.S3mExtended, "Ax", "High offset", "Adds x times 65536 frames to the next O.", "", ""),
        new(TrackerEffect.S3mExtended, "Bx", "Pattern loop", "SB0 sets the start; SBx plays from there x more times.", "", ""),
        new(TrackerEffect.S3mExtended, "Cx", "Note cut", "Cuts the note at tick x.", "", ""),
        new(TrackerEffect.S3mExtended, "Dx", "Note delay", "The note starts at tick x.", "", ""),
        new(TrackerEffect.S3mExtended, "Ex", "Pattern delay", "This row is played x more times.", "", ""),
        new(TrackerEffect.S3mExtended, "Fx", "Choose macro", "Chooses the macro that Z00 to Z7F play.", "", ""),
    ];

    // The effects of S3M that share one memory.
    private static bool InSlot(TrackerEffect e) => e is TrackerEffect.VolumeSlide or TrackerEffect.PortamentoDown or TrackerEffect.PortamentoUp or TrackerEffect.Tremor or TrackerEffect.Arpeggio
        or TrackerEffect.VibratoVolumeSlide or TrackerEffect.TonePortamentoVolumeSlide or TrackerEffect.Retrigger or TrackerEffect.Tremolo;

    /// <summary>Every effect of a format in the order of its letters, the sub-commands behind them.</summary>
    internal static List<TrackerEffectInfo> For(TrackerFormat format)
    {
        List<TrackerEffectInfo> found = [];
        foreach (EffectWords w in EffectLetters.IsNumbered(format) ? Numbered : Lettered)
        {
            if (!EffectLetters.Has(format, w.Effect)) continue;
            int sub = w.Form[0] == 'x' ? -1 : (int)Num.Hex(w.Form.Substring(0, 1));
            string memory = format == TrackerFormat.S3m && InSlot(w.Effect) ? Slot : w.Memory;
            if (format == TrackerFormat.Mod && (w.Effect is TrackerEffect.PortamentoUp or TrackerEffect.PortamentoDown)) memory = None;
            found.Add(new TrackerEffectInfo(EffectLetters.LetterOf(format, w.Effect) + w.Form, w.Name, w.Help, w.Range, memory, w.Effect, sub));
        }

        return found;
    }
}
