using Ample.Speech;
using Ample.Tracker.Foundations;
using Ample.Tracker.Playing;
using Ample.Tracker.Text;

namespace Ample.Tracker.Formats;

/// <summary>Writes a cell of one format as a cell of another. Effects with values are expected to have them written out
/// (<see cref="EffectMemory"/>); a value of 0 then means that nothing was remembered.</summary>
internal sealed class CellConverter
{
    private readonly TrackerFormat from;
    private readonly TrackerFormat to;
    private readonly string name;
    private readonly bool steps;
    private readonly bool timedByScreen;
    private readonly LossList losses;
    private TrackerPlace place = TrackerPlace.None;
    private double rate = 8363;
    private int[] cues = [];

    /// <summary>For the cells of a module that become another format.</summary>
    internal CellConverter(TrackerProfile profile, TrackerFormat to, LossList losses)
    {
        from = profile.Format;
        this.to = to;
        name = FormatRules.Of(to).Name;
        steps = profile.Pitch is not PitchLaw.AmigaPeriods and not PitchLaw.St3Periods and not PitchLaw.Ft2Amiga and not PitchLaw.ItPeriods
            && to is TrackerFormat.Mod or TrackerFormat.S3m;
        timedByScreen = profile.Quirks.Has(Quirk.ModVblank);
        this.losses = losses;
    }

    /// <summary>The cell in the other format.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="at">Its place, for the losses.</param>
    /// <param name="playing">The rate at which the channel plays, for slides whose unit differs.</param>
    /// <param name="points">The cue points of the sample in the channel.</param>
    internal TrackerCell Convert(TrackerCell cell, TrackerPlace at, double playing, int[] points)
    {
        place = at;
        rate = playing;
        cues = points;
        TrackerCell c = cell;
        if (TrackerNote.IsParameter(c.Note))
        {
            losses.Add($"Notes that move a parameter of a plugin (PC, PCs): {name} does not have them.", place, true);
            return new TrackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.None, 0);
        }

        if (c.Effect == TrackerEffect.Raw || c.VolumeCommand == VolumeCommand.Raw)
        {
            losses.Add("Commands that no program defines are left out.", place, false);
            if (c.Effect == TrackerEffect.Raw) c = Without(c);
            if (c.VolumeCommand == VolumeCommand.Raw) c = c with { VolumeCommand = VolumeCommand.None, Volume = 0 };
        }

        if (timedByScreen && c.Effect == TrackerEffect.Tempo) c = c with { Effect = TrackerEffect.Speed };
        bool numbers = EffectLetters.IsNumbered(from), wanted = EffectLetters.IsNumbered(to);
        if (steps) c = Steps(c);
        if (numbers && !wanted) c = Letters(c);
        else if (!numbers && wanted) c = Numbers(c);
        else if (numbers) c = OtherNumbers(c);
        else c = OtherLetters(c);
        if (!EffectLetters.Has(to, c.Effect)) c = Lose(c);
        return Notes(Column(c));
    }

    private static TrackerCell Without(TrackerCell c) => c with { Effect = TrackerEffect.None, Param = 0 };

    private static TrackerCell With(TrackerCell c, TrackerEffect effect, int param) => c with { Effect = effect, Param = (ushort)param };

    private static bool IsFree(TrackerCell c) => c.Effect == TrackerEffect.None;

    private string Letter(TrackerCell c)
    {
        string letter = $"{EffectLetters.LetterOf(from, c.Effect)}";
        bool split = c.Effect is TrackerEffect.ModExtended or TrackerEffect.S3mExtended or TrackerEffect.ExtraFinePortamento;
        return split ? $"{letter}{Num.ToHex(c.Param >> 4 & 15, 1)}x" : $"{letter}xx";
    }

    // The effect as it was in the source, for the sentence: a converter method calls this before it changes the cell.
    private TrackerCell Lose(TrackerCell c)
    {
        losses.Add($"Effect {Letter(c)}: {name} has nothing like it, so it is left out.", place, true);
        return Without(c);
    }

    private void Near(TrackerCell c, string how) => losses.Add($"Effect {Letter(c)}: {how}", place, true);

    // Slides in steps of a sixteenth of a half tone, as periods for the pitch that the channel has here.
    private TrackerCell Steps(TrackerCell c)
    {
        int p = c.Param;
        bool letters = !EffectLetters.IsNumbered(from);
        bool up = c.Effect == TrackerEffect.PortamentoUp;
        if (!up && c.Effect is not TrackerEffect.PortamentoDown and not TrackerEffect.TonePortamento and not TrackerEffect.ModExtended and not TrackerEffect.ExtraFinePortamento) return c;
        if (p == 0 || p > 255) return c;
        bool slide = c.Effect != TrackerEffect.TonePortamento;
        int mark = 0, amount = p, most = 255;
        double unit = 1;
        if (c.Effect == TrackerEffect.ModExtended || c.Effect == TrackerEffect.ExtraFinePortamento)
        {
            int kind = p >> 4;
            if (kind != 1 && kind != 2) return c;
            up = kind == 1;
            mark = p & 0xF0;
            amount = p & 15;
            most = 15;
            if (c.Effect == TrackerEffect.ExtraFinePortamento) unit = 0.25;
        }
        else if (letters && slide && p >= 0xE0)
        {
            mark = p & 0xF0;
            amount = p & 15;
            most = 15;
            if (p < 0xF0) unit = 0.25;
        }
        else if (letters && slide)
        {
            most = 0xDF;
        }

        double period = 428 * 8363 / Math.Max(rate, 1), moved = DeterministicMath.Exp2(amount * unit / 192);
        double size = up ? period * (1 - 1 / moved) : period * (moved - 1);
        int value = Math.Clamp((int)Math.Floor(size / unit + 0.5), 1, most);
        Near(c, $"{name} counts this slide in periods and not in parts of a half tone: the nearest size for the note at that place is written.");
        return c with { Param = (ushort)(mark | value) };
    }

    // MOD and XM to S3M, IT and MPTM.
    private TrackerCell Letters(TrackerCell c)
    {
        int p = c.Param;
        bool toIt = to != TrackerFormat.S3m;
        switch (c.Effect)
        {
            case TrackerEffect.PortamentoUp:
            case TrackerEffect.PortamentoDown:
                if (p == 0) return Without(c);
                if (p > 0xDF) Near(c, "a slide over DF is written as DF.");
                return With(c, c.Effect, Math.Min(p, 0xDF));
            case TrackerEffect.VolumeSlide:
            case TrackerEffect.TonePortamentoVolumeSlide:
            case TrackerEffect.VibratoVolumeSlide:
                if (p == 0 && c.Effect == TrackerEffect.VolumeSlide) return Without(c);
                if (p == 0) return With(c, c.Effect == TrackerEffect.VibratoVolumeSlide ? TrackerEffect.Vibrato : TrackerEffect.TonePortamento, 0);
                return With(c, c.Effect, p >= 16 ? p & 0xF0 : p);
            case TrackerEffect.Panning8:
                return With(c, c.Effect, toIt ? p : (p + 1) / 2);
            case TrackerEffect.PatternBreak:
                return toIt ? With(c, c.Effect, (p >> 4) * 10 + (p & 15)) : c;
            case TrackerEffect.Speed:
                if (p != 0) return c;
                if (from == TrackerFormat.Mod) Near(c, "speed 0 ends the song in ProTracker; it is left out.");
                return Without(c);
            case TrackerEffect.Volume:
                return VolumeEffect(c, Math.Min(p, 64));
            case TrackerEffect.GlobalVolume:
                return With(c, c.Effect, Math.Min(p, 64) * (toIt ? 2 : 1));
            case TrackerEffect.GlobalVolumeSlide:
                return GlobalSlide(c, toIt);
            case TrackerEffect.KeyOff:
                return KeyOff(c, p);
            case TrackerEffect.ExtraFinePortamento:
                return ExtraFine(c, p);
            case TrackerEffect.PanningSlide:
                return p == 0 ? Without(c) : p >= 16 ? With(c, c.Effect, p >> 4) : With(c, c.Effect, (p & 15) << 4);
            case TrackerEffect.EnvelopePosition:
                return Lose(c);
            case TrackerEffect.ModExtended:
                return Extended(c, p >> 4, p & 15);
            default:
                return c;
        }
    }

    // Cxx has no place among the effects of S3M and IT: the volume column takes it, and what stood there takes the effect column.
    private TrackerCell VolumeEffect(TrackerCell c, int volume)
    {
        TrackerCell old = c;
        TrackerCell made = Without(c) with { VolumeCommand = VolumeCommand.Volume, Volume = (ushort)volume };
        if (old.VolumeCommand is VolumeCommand.None or VolumeCommand.Volume) return made;
        TrackerCell moved = Moved(Without(old));
        return moved.VolumeCommand == VolumeCommand.None ? made with { Effect = moved.Effect, Param = moved.Param } : LoseColumn(old, made);
    }

    private TrackerCell LoseColumn(TrackerCell c, TrackerCell made)
    {
        losses.Add($"The volume column has {EffectLetters.VolumeLetterOf(c.VolumeCommand)}, which {name} has no place for in that cell.", place, true);
        return made;
    }

    private TrackerCell GlobalSlide(TrackerCell c, bool toIt)
    {
        int p = c.Param;
        if (p == 0) return Without(c);
        int one = p >= 16 ? p >> 4 : p & 15;
        if (toIt && one > 7) Near(c, $"{name} counts the global volume in halves; the slide is written as large as it can be.");
        if (toIt) one = Math.Min(15, one * 2);
        return With(c, c.Effect, p >= 16 ? one << 4 : one);
    }

    private TrackerCell KeyOff(TrackerCell c, int tick)
    {
        if (c.Note == TrackerNote.None && tick < 16)
        {
            TrackerCell off = Without(c) with { Note = TrackerNote.Off };
            return tick == 0 ? off : With(off, TrackerEffect.S3mExtended, 0xD0 | tick);
        }

        return Lose(c);
    }

    private static TrackerCell ExtraFine(TrackerCell c, int p)
    {
        int kind = p >> 4, low = p & 15;
        if (kind is 1 or 2) return low == 0 ? Without(c) : With(c, kind == 1 ? TrackerEffect.PortamentoUp : TrackerEffect.PortamentoDown, 0xE0 | low);
        return kind is 5 or 6 or 7 or 9 or 10 ? With(c, TrackerEffect.S3mExtended, p) : Without(c);
    }

    private TrackerCell Extended(TrackerCell c, int kind, int low)
    {
        switch (kind)
        {
            case 1:
            case 2:
                return low == 0 ? Without(c) : With(c, kind == 1 ? TrackerEffect.PortamentoUp : TrackerEffect.PortamentoDown, 0xF0 | low);
            case 3:
                return With(c, TrackerEffect.S3mExtended, 0x10 | low);
            case 4:
                return With(c, TrackerEffect.S3mExtended, 0x30 | low);
            case 5:
                return With(c, TrackerEffect.S3mExtended, 0x20 | (from == TrackerFormat.Mod ? low ^ 8 : low));
            case 6:
                return With(c, TrackerEffect.S3mExtended, 0xB0 | low);
            case 7:
                return With(c, TrackerEffect.S3mExtended, 0x40 | low);
            case 9:
                return low == 0 ? Without(c) : With(c, TrackerEffect.Retrigger, low);
            case 10:
                return low == 0 ? Without(c) : With(c, TrackerEffect.VolumeSlide, (low << 4) | 15);
            case 11:
                if (low == 0) return Without(c);
                if (low == 15) Near(c, "a fine slide of 15 down is written as 14.");
                return With(c, TrackerEffect.VolumeSlide, 0xF0 | Math.Min(low, 14));
            case 12:
                return low == 0 ? CutAtOnce(c) : With(c, TrackerEffect.S3mExtended, 0xC0 | low);
            case 13:
                return low == 0 ? Without(c) : With(c, TrackerEffect.S3mExtended, 0xD0 | low);
            case 15:
                if (from == TrackerFormat.Mod) return low == 0 ? Without(c) : Lose(c);
                return With(c, TrackerEffect.S3mExtended, 0xF0 | low);
            default:
                return With(c, TrackerEffect.S3mExtended, (kind << 4) | low);
        }
    }

    // EC0 silences the note on its first tick, which SC0 does not do.
    private TrackerCell CutAtOnce(TrackerCell c)
    {
        if (c.VolumeCommand is VolumeCommand.None or VolumeCommand.Volume) return Without(c) with { VolumeCommand = VolumeCommand.Volume, Volume = 0 };
        Near(c, "the cut comes one tick later.");
        return With(c, TrackerEffect.S3mExtended, 0xC1);
    }

    // S3M, IT and MPTM to MOD and XM.
    private TrackerCell Numbers(TrackerCell c)
    {
        int p = c.Param;
        bool s3m = from == TrackerFormat.S3m, xm = to == TrackerFormat.Xm;
        switch (c.Effect)
        {
            case TrackerEffect.Speed:
                if (p == 0) return Without(c);
                if (p > 31) Near(c, "a speed over 1F is written as 1F.");
                return With(c, c.Effect, Math.Min(p, 31));
            case TrackerEffect.Tempo:
                if (p >= 32) return c;
                return s3m ? Without(c) : Lose(c);
            case TrackerEffect.PortamentoUp:
            case TrackerEffect.PortamentoDown:
                return FinePitch(c, p, xm);
            case TrackerEffect.VolumeSlide:
                return FineVolume(c, p, s3m);
            case TrackerEffect.TonePortamentoVolumeSlide:
            case TrackerEffect.VibratoVolumeSlide:
                if (p == 0) return With(c, c.Effect == TrackerEffect.VibratoVolumeSlide ? TrackerEffect.Vibrato : TrackerEffect.TonePortamento, 0);
                return With(c, c.Effect, (p & 15) == 0 ? p : p & 15);
            case TrackerEffect.PatternBreak:
                return s3m ? c : With(c, c.Effect, (Math.Min(p, 99) / 10 << 4) | (Math.Min(p, 99) % 10));
            case TrackerEffect.Panning8:
                if (s3m && p == 0xA4) return xm ? With(c, TrackerEffect.ExtraFinePortamento, 0x91) : Lose(c);
                return With(c, c.Effect, Math.Min(255, s3m ? p * 2 : p));
            case TrackerEffect.GlobalVolume:
                if (!s3m && (p & 1) != 0) Near(c, $"{name} counts the global volume in 64 steps; the nearest is written.");
                return With(c, c.Effect, Math.Min(64, s3m ? p : (p + 1) / 2));
            case TrackerEffect.GlobalVolumeSlide:
                return SlowerSlide(c, p, s3m);
            case TrackerEffect.FineVibrato:
                Near(c, "it is written as a vibrato with a quarter of the depth, at least 1.");
                return With(c, TrackerEffect.Vibrato, (p & 0xF0) | ((p & 15) == 0 ? 0 : Math.Max(1, ((p & 15) + 2) / 4)));
            case TrackerEffect.Retrigger:
                return Again(c, p, xm);
            case TrackerEffect.Arpeggio:
                return p == 0 ? Without(c) : c;
            case TrackerEffect.PanningSlide:
                return SlidePan(c, p);
            case TrackerEffect.S3mExtended:
                return Numbered(c, p >> 4, p & 15, xm);
            default:
                return c;
        }
    }

    private TrackerCell FinePitch(TrackerCell c, int p, bool xm)
    {
        if (p == 0) return Without(c);
        if (p < 0xE0) return c;
        int low = p & 15, kind = c.Effect == TrackerEffect.PortamentoUp ? 1 : 2;
        if (low == 0) return Without(c);
        if (p >= 0xF0) return With(c, TrackerEffect.ModExtended, (kind << 4) | low);
        if (xm) return With(c, TrackerEffect.ExtraFinePortamento, (kind << 4) | low);
        Near(c, "an extra fine slide is written as the nearest fine slide, at least 1.");
        return With(c, TrackerEffect.ModExtended, (kind << 4) | Math.Max(1, (low + 2) / 4));
    }

    private static TrackerCell FineVolume(TrackerCell c, int p, bool s3m)
    {
        int up = p >> 4, down = p & 15;
        if (p == 0) return Without(c);
        if (down == 15 && up != 0) return With(c, TrackerEffect.ModExtended, 0xA0 | up);
        if (up == 15 && down != 0) return With(c, TrackerEffect.ModExtended, 0xB0 | down);
        if (up != 0 && down != 0) return s3m ? With(c, c.Effect, down) : Without(c);
        return c;
    }

    private TrackerCell SlowerSlide(TrackerCell c, int p, bool s3m)
    {
        int up = p >> 4, down = p & 15;
        if (p == 0) return Without(c);
        if (up != 0 && down != 0) Near(c, $"{name} has no fine slide of the global volume; it is written as a slide of 1.");
        else if (!s3m && ((up + down) & 1) != 0) Near(c, $"{name} counts the global volume in 64 steps; the nearest slide is written.");
        if (up != 0 && down != 0) return With(c, c.Effect, down == 15 ? 0x10 : 0x01);
        int one = up + down;
        if (!s3m) one = (one + 1) / 2;
        return With(c, c.Effect, up != 0 ? one << 4 : one);
    }

    private TrackerCell Again(TrackerCell c, int p, bool xm)
    {
        if (xm) return c;
        if ((p & 15) == 0) return Without(c);
        if ((p >> 4) is not 0 and not 8) Near(c, $"{name} repeats a note without a change of its volume.");
        return With(c, TrackerEffect.ModExtended, 0x90 | (p & 15));
    }

    private TrackerCell SlidePan(TrackerCell c, int p)
    {
        if (p == 0) return Without(c);
        if (to == TrackerFormat.Mod) return Lose(c);
        int left = p >> 4, right = p & 15;
        if (left == 0) return With(c, c.Effect, right << 4);
        if (right == 0) return With(c, c.Effect, left);
        Near(c, $"{name} has no fine slide of the pan; it is written as a slide of 1.");
        return With(c, c.Effect, right == 15 ? 0x01 : 0x10);
    }

    private TrackerCell Numbered(TrackerCell c, int kind, int low, bool xm)
    {
        switch (kind)
        {
            case 0:
                return With(c, TrackerEffect.ModExtended, low);
            case 1:
                return With(c, TrackerEffect.ModExtended, 0x30 | low);
            case 2:
                return With(c, TrackerEffect.ModExtended, 0x50 | (xm ? low : low ^ 8));
            case 3:
                return With(c, TrackerEffect.ModExtended, 0x40 | low);
            case 4:
                return With(c, TrackerEffect.ModExtended, 0x70 | low);
            case 8:
                return With(c, TrackerEffect.ModExtended, 0x80 | low);
            case 11:
                return With(c, TrackerEffect.ModExtended, 0x60 | low);
            case 12:
                return low == 0 && from == TrackerFormat.S3m ? Without(c) : With(c, TrackerEffect.ModExtended, 0xC0 | Math.Max(1, low));
            case 13:
                return With(c, TrackerEffect.ModExtended, 0xD0 | Math.Max(1, low));
            case 14:
                return With(c, TrackerEffect.ModExtended, 0xE0 | low);
            case 15:
                return xm ? With(c, TrackerEffect.ModExtended, 0xF0 | low) : Lose(c);
            default:
                return xm ? With(c, TrackerEffect.ExtraFinePortamento, (kind << 4) | low) : Lose(c);
        }
    }

    // Between MOD and XM.
    private TrackerCell OtherNumbers(TrackerCell c)
    {
        int p = c.Param, kind = p >> 4, low = p & 15;
        if (to == TrackerFormat.Xm)
        {
            // MOD does nothing with a 0 here, FT2 repeats the last value
            bool still = p == 0 && c.Effect is TrackerEffect.PortamentoUp or TrackerEffect.PortamentoDown or TrackerEffect.VolumeSlide;
            if (p == 0 && still) return Without(c);
            if (p == 0 && c.Effect == TrackerEffect.TonePortamentoVolumeSlide) return With(c, TrackerEffect.TonePortamento, 0);
            if (p == 0 && c.Effect == TrackerEffect.VibratoVolumeSlide) return With(c, TrackerEffect.Vibrato, 0);
            if (p == 0 && c.Effect == TrackerEffect.Speed) return Lose(c);
            if (c.Effect != TrackerEffect.ModExtended) return c;
            if (low == 0 && kind is 1 or 2 or 9 or 10 or 11 or 13) return Without(c);
            if (kind == 5) return With(c, c.Effect, 0x50 | (low ^ 8));
            return kind == 15 ? low == 0 ? Without(c) : Lose(c) : c;
        }

        switch (c.Effect)
        {
            case TrackerEffect.Retrigger:
                return Again(c, p, false);
            case TrackerEffect.ExtraFinePortamento:
                if (kind is not 1 and not 2) return Lose(c);
                if (low == 0) return Without(c);
                Near(c, "an extra fine slide is written as the nearest fine slide, at least 1.");
                return With(c, TrackerEffect.ModExtended, (kind << 4) | Math.Max(1, (low + 2) / 4));
            case TrackerEffect.KeyOff:
                if (c.Note != TrackerNote.None || p > 15) return Lose(c);
                Near(c, $"{name} has no note-off; the note is cut there.");
                return p == 0 ? With(c, TrackerEffect.Volume, 0) : With(c, TrackerEffect.ModExtended, 0xC0 | p);
            case TrackerEffect.ModExtended:
                if (kind == 5) return With(c, c.Effect, 0x50 | (low ^ 8));
                return kind == 15 ? Lose(c) : c;
            default:
                return c;
        }
    }

    // Between S3M, IT and MPTM.
    private TrackerCell OtherLetters(TrackerCell c)
    {
        int p = c.Param;
        if (from == TrackerFormat.S3m)
        {
            switch (c.Effect)
            {
                case TrackerEffect.PatternBreak:
                    return With(c, c.Effect, (p >> 4) * 10 + (p & 15));
                case TrackerEffect.Panning8:
                    return p == 0xA4 ? With(c, TrackerEffect.S3mExtended, 0x91) : With(c, c.Effect, Math.Min(255, p * 2));
                case TrackerEffect.GlobalVolume:
                    return With(c, c.Effect, Math.Min(p, 64) * 2);
                case TrackerEffect.GlobalVolumeSlide:
                    return (p & 15) == 0 || p < 16 ? GlobalSlide(c, true) : c;
                case TrackerEffect.Tempo:
                    return p < 33 ? Without(c) : c;
                case TrackerEffect.VolumeSlide:
                    return (p >> 4) is not 0 and not 15 && (p & 15) is not 0 and not 15 ? With(c, c.Effect, p & 15) : c;
                case TrackerEffect.S3mExtended:
                    return p == 0xC0 ? Without(c) : c;
                default:
                    return c;
            }
        }

        if (to != TrackerFormat.S3m) return c;
        switch (c.Effect)
        {
            case TrackerEffect.PatternBreak:
                return With(c, c.Effect, (Math.Min(p, 99) / 10 << 4) | (Math.Min(p, 99) % 10));
            case TrackerEffect.Panning8:
                return With(c, c.Effect, (Math.Min(p, 255) + 1) / 2);
            case TrackerEffect.GlobalVolume:
                if ((p & 1) != 0) Near(c, $"{name} counts the global volume in 64 steps; the nearest is written.");
                return With(c, c.Effect, Math.Min(64, (p + 1) / 2));
            case TrackerEffect.GlobalVolumeSlide:
                return (p & 15) == 0 || p < 16 ? SlowerSlide(c, p, false) : c;
            case TrackerEffect.Tempo:
                return p < 33 ? Lose(c) : c;
            case TrackerEffect.VolumeSlide:
                return (p >> 4) is not 0 and not 15 && (p & 15) is not 0 and not 15 ? Without(c) : c;
            case TrackerEffect.S3mExtended:
                return p == 0xC0 ? With(c, c.Effect, 0xC1) : p == 0xD0 ? With(c, c.Effect, 0xD1) : c;
            default:
                return c;
        }
    }

    // The volume column as an effect of the target, when the effect column is free.
    private TrackerCell Moved(TrackerCell c)
    {
        if (!IsFree(c)) return c;
        int v = c.Volume;
        TrackerCell bare = c with { VolumeCommand = VolumeCommand.None, Volume = 0 };
        bool numbers = EffectLetters.IsNumbered(to), mod = to == TrackerFormat.Mod;
        TrackerEffect fine = numbers ? TrackerEffect.ModExtended : TrackerEffect.VolumeSlide;
        switch (c.VolumeCommand)
        {
            case VolumeCommand.Volume:
                return numbers ? With(bare, TrackerEffect.Volume, v) : c;
            case VolumeCommand.Panning:
                return With(bare, TrackerEffect.Panning8, to == TrackerFormat.S3m ? v * 2 : Math.Min(v * 4, 255));
            case VolumeCommand.SlideUp:
                return v == 0 ? bare : With(bare, TrackerEffect.VolumeSlide, Math.Min(v, 15) << 4);
            case VolumeCommand.SlideDown:
                return v == 0 ? bare : With(bare, TrackerEffect.VolumeSlide, Math.Min(v, 15));
            case VolumeCommand.FineUp:
                return v == 0 ? bare : With(bare, fine, numbers ? 0xA0 | v : (v << 4) | 15);
            case VolumeCommand.FineDown:
                return v == 0 ? bare : With(bare, fine, numbers ? 0xB0 | v : 0xF0 | Math.Min(v, 14));
            case VolumeCommand.PortamentoUp:
                return v == 0 ? bare : steps ? Steps(With(bare, TrackerEffect.PortamentoUp, v * 4)) : With(bare, TrackerEffect.PortamentoUp, v * 4);
            case VolumeCommand.PortamentoDown:
                return v == 0 ? bare : steps ? Steps(With(bare, TrackerEffect.PortamentoDown, v * 4)) : With(bare, TrackerEffect.PortamentoDown, v * 4);
            case VolumeCommand.TonePortamento:
                TrackerCell glide = With(bare, TrackerEffect.TonePortamento, from == TrackerFormat.Xm ? Math.Min(v * 16, 255) : Tables.ItVolumePorta[Math.Min(v, 9)]);
                return steps ? Steps(glide) : glide;
            case VolumeCommand.VibratoDepth:
                return With(bare, TrackerEffect.Vibrato, v & 15);
            case VolumeCommand.PanLeft:
                return mod ? c : v == 0 ? bare : With(bare, TrackerEffect.PanningSlide, numbers ? v : v << 4);
            case VolumeCommand.PanRight:
                return mod ? c : v == 0 ? bare : With(bare, TrackerEffect.PanningSlide, numbers ? v << 4 : v);
            case VolumeCommand.Cue:
                return CueOffset(c, bare);
            default:
                return c;
        }
    }

    // o0 repeats the last offset; every other number is a place in frames, and an offset counts in 256.
    private TrackerCell CueOffset(TrackerCell c, TrackerCell bare)
    {
        int n = c.Volume, frame = n == 0 ? 0 : n <= cues.Length ? cues[n - 1] : cues.Length == 0 ? n * 2048 : 0, offset = (frame + 128) / 256;
        if (frame == 0) return n == 0 ? With(bare, TrackerEffect.Offset, 0) : bare;
        if (offset > 255 || offset * 256 != frame)
        {
            losses.Add("A cue point lies between the places that an offset effect can reach; the nearest is written.", place, true);
        }

        return With(bare, TrackerEffect.Offset, Math.Min(offset, 255));
    }

    // The volume column of the target.
    private TrackerCell Column(TrackerCell c)
    {
        VolumeCommand command = c.VolumeCommand;
        if (command == VolumeCommand.None) return c;
        bool has = EffectLetters.HasVolume(to, command);
        int most = has ? EffectLetters.VolumeMax(to, command) : 0, value = c.Volume;
        bool glides = command == VolumeCommand.TonePortamento && to != TrackerFormat.Mod && to != TrackerFormat.S3m
            && (from == TrackerFormat.Xm) != (to == TrackerFormat.Xm);
        if (has && glides)
        {
            int size = from == TrackerFormat.Xm ? value * 16 : Tables.ItVolumePorta[Math.Min(value, 9)], best = 0;
            for (int i = 1; i <= most; i++)
            {
                if (Math.Abs(GlideOf(i) - size) < Math.Abs(GlideOf(best) - size)) best = i;
            }

            if (GlideOf(best) == size) return c with { Volume = (ushort)best };
            if (IsFree(c)) return Moved(c);
            losses.Add("The volume column glides (g) at a speed that the other format does not have; the nearest is written.", place, true);
            return c with { Volume = (ushort)best };
        }

        if (has && value <= most) return c;
        if (!has || IsFree(c))
        {
            TrackerCell moved = Moved(c);
            if (moved.VolumeCommand == VolumeCommand.None) return moved;
        }

        if (!has) return LoseColumn(c, c with { VolumeCommand = VolumeCommand.None, Volume = 0 });
        losses.Add($"The volume column has numbers over {most}, which {name} does not have; {most} is written.", place, true);
        return c with { Volume = (ushort)most };
    }

    private int GlideOf(int n) => to == TrackerFormat.Xm ? n * 16 : Tables.ItVolumePorta[n];

    // Notes that are no notes, and notes that the format has no number for.
    private TrackerCell Notes(TrackerCell c)
    {
        if (c.Note == TrackerNote.None) return c;
        FormatRules rules = FormatRules.Of(to);
        if (TrackerNote.IsNote(c.Note))
        {
            if (c.Note >= rules.LowNote && c.Note <= rules.HighNote) return c;
            losses.Add($"Notes outside {CellText.NoteName(rules.LowNote)} to {CellText.NoteName(rules.HighNote)}: {name} cannot write them, so they are left out.", place, true);
            return c with { Note = TrackerNote.None, Instrument = 0 };
        }

        if (to is TrackerFormat.It or TrackerFormat.Mptm) return c;
        if (to == TrackerFormat.Xm && c.Note == TrackerNote.Off) return c;
        if (to == TrackerFormat.S3m)
        {
            if (c.Note != TrackerNote.Cut) losses.Add("A note-off or a fade is written as a cut: S3M has nothing else.", place, true);
            return c with { Note = TrackerNote.Cut };
        }

        if (to == TrackerFormat.Xm && c.Note == TrackerNote.Fade)
        {
            losses.Add("A fade is written as a note-off: XM has nothing else.", place, true);
            return c with { Note = TrackerNote.Off };
        }

        if (to == TrackerFormat.Mod && c.Note != TrackerNote.Cut) losses.Add("A note-off or a fade is written as a cut: MOD has nothing else.", place, true);
        TrackerCell bare = c with { Note = TrackerNote.None };
        if (IsFree(c)) return With(bare, TrackerEffect.ModExtended, 0xC0);
        if (to == TrackerFormat.Xm && c.VolumeCommand == VolumeCommand.None) return bare with { VolumeCommand = VolumeCommand.Volume, Volume = 0 };
        losses.Add($"A cut beside another effect: {name} has no place for both, so it is left out.", place, true);
        return bare;
    }
}
