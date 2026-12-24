using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>What reading the columns of a cell gave.</summary>
internal sealed class CellRead
{
    /// <summary>Makes it.</summary>
    internal CellRead(TrackerCell cell, string code, string message, int word)
    {
        Cell = cell;
        Code = code;
        Message = message;
        Word = word;
    }

    /// <summary>The cell, with the columns that could be read.</summary>
    internal TrackerCell Cell { get; }

    /// <summary>What is wrong; empty when nothing is.</summary>
    internal string Code { get; }

    /// <summary>The sentence for a person.</summary>
    internal string Message { get; }

    /// <summary>The column that is wrong, from 0.</summary>
    internal int Word { get; }
}

/// <summary>Reads and writes cells.</summary>
internal static class CellText
{
    private const string Names = "C-C#D-D#E-F-F#G-G#A-A#B-";

    /// <summary>The columns, for a person.</summary>
    internal static readonly string[] Columns = ["note", "instrument", "volume", "effect"];

    /// <summary>Whether a cell says nothing.</summary>
    internal static bool IsEmpty(TrackerCell c) =>
        c.Note == 0 && c.Instrument == 0 && c.VolumeCommand == VolumeCommand.None && c.Effect == TrackerEffect.None && c.Param == 0;

    /// <summary>The name of a note.</summary>
    internal static string NoteName(int note)
    {
        if (note >= 1 && note <= 120) return string.Concat(Names.AsSpan((note - 1) % 12 * 2, 2), Num.Text((note - 1) / 12));
        return note switch
        {
            255 => "===",
            254 => "^^^",
            253 => "PC ",
            252 => "PCs",
            251 => "~~~",
            _ => "...",
        };
    }

    /// <summary>The note of a name, or -1.</summary>
    internal static int NoteOf(string text)
    {
        if (text == "...") return 0;
        if (text == "===") return TrackerNote.Off;
        if (text == "^^^") return TrackerNote.Cut;
        if (text == "~~~") return TrackerNote.Fade;
        if (text == "PC " || text == "PC") return TrackerNote.Parameter;
        if (text == "PCs") return TrackerNote.ParameterSmooth;
        if (text.Length != 3 || text[2] < '0' || text[2] > '9') return -1;
        int at = Names.IndexOf(text.Substring(0, 2).ToUpperInvariant(), StringComparison.Ordinal);
        return at < 0 || at % 2 != 0 ? -1 : (text[2] - '0') * 12 + at / 2 + 1;
    }

    /// <summary>Reads the words of a cell, from the first column on.</summary>
    internal static CellRead Read(List<Word> words, int from, int to, TrackerFormat format)
    {
        int note = 0, instrument = 0, volume = 0, param = 0;
        VolumeCommand command = VolumeCommand.None;
        TrackerEffect effect = TrackerEffect.None;
        string code = "", message = "";
        int bad = -1;
        for (int i = from; i < to && bad < 0; i++)
        {
            string w = words[i].Value;
            int column = i - from;
            if (column > 3)
            {
                code = "AMP7011";
                message = "A cell has four columns: note, instrument, volume, effect.";
                bad = column;
            }
            else if (column == 0)
            {
                note = NoteOf(w);
                if (note >= 0) continue;
                note = 0;
                code = "AMP7011";
                message = $"{w} is no note. Notes are C-0 to B-9 (C#5, never Db5), === is key off, ^^^ cut, ~~~ fade, ... nothing.";
                bad = column;
            }
            else if (note is TrackerNote.Parameter or TrackerNote.ParameterSmooth)
            {
                int v = w == "..." || w == ".." ? 0 : Num.Int(w, -1), most = column == 1 ? ModelLimits.Plugins : 999;
                if (v < 0 || v > most)
                {
                    code = "AMP7011";
                    message = $"{w} is no {(column == 1 ? "plugin slot" : column == 2 ? "parameter number" : "value")} from 0 to {most}. A parameter cell is: PC 02 005 500.";
                    bad = column;
                }
                else if (column == 1) instrument = v;
                else if (column == 2) volume = v;
                else param = v;
            }
            else if (column == 1)
            {
                int v = w == "..." || w == ".." ? 0 : Num.Int(w, -1);
                if (v < 0 || v > 255 || w[0] == '-')
                {
                    code = "AMP7011";
                    message = $"{w} is no instrument number from 1 to 255; .. is none.";
                    bad = column;
                }
                else
                {
                    instrument = v;
                }
            }
            else if (column == 2)
            {
                if (w == "..." || w == "..") continue;
                char letter = w[0] >= 'A' && w[0] <= 'Z' ? w.Substring(0, 1).ToLowerInvariant()[0] : w[0];
                string digits = w.Substring(1);
                if (letter == '?')
                {
                    long hex = Num.Hex(digits);
                    command = VolumeCommand.Raw;
                    volume = (int)Math.Clamp(hex, 0, 255);
                    if (hex >= 0 && hex < 256) continue;
                    code = "AMP7011";
                    message = $"{w} is no kept volume byte: ? and two hex digits.";
                    bad = column;
                    continue;
                }

                command = EffectLetters.VolumeCommandOf(format, letter);
                int v = Num.Int(digits, -1), most = command == VolumeCommand.None ? 999 : EffectLetters.VolumeMax(format, command);
                if (command == VolumeCommand.None)
                {
                    bool known = EffectLetters.VolumeCommandOf(TrackerFormat.Mptm, letter) != VolumeCommand.None || EffectLetters.VolumeCommandOf(TrackerFormat.Xm, letter) != VolumeCommand.None;
                    code = known ? "AMP7012" : "AMP7011";
                    message = known ? $"{FormatRules.Of(format).Name} has no {letter} in the volume column; it has {VolumeLetters(format)}." : $"{w} is no volume. Write v64, or ... for none.";
                    bad = column;
                }
                else if (v < 0 || v > most || digits[0] == '-')
                {
                    code = "AMP7003";
                    message = $"{w}: the number behind {letter} is 0 to {most}.";
                    command = VolumeCommand.None;
                    bad = column;
                }
                else
                {
                    volume = v;
                }
            }
            else
            {
                if (w == "...") continue;
                char letter = w[0] >= 'a' && w[0] <= 'z' ? w.Substring(0, 1).ToUpperInvariant()[0] : w[0];
                long hex = Num.Hex(w.Substring(1));
                if (letter == '?' && w.Length == 5 && hex >= 0)
                {
                    effect = TrackerEffect.Raw;
                    param = (int)hex;
                    continue;
                }

                if (letter == '.' && w.Length == 3 && hex >= 0 && !EffectLetters.IsNumbered(format))
                {
                    param = (int)hex;
                    continue;
                }

                TrackerEffect found = w.Length == 3 && hex >= 0 ? EffectLetters.EffectOf(format, letter, (int)hex) : TrackerEffect.Raw;
                if (found == TrackerEffect.Raw)
                {
                    string better = w.Length == 3 && hex >= 0 ? Better(format, letter, (int)hex) : "";
                    code = better.Length > 0 ? "AMP7012" : "AMP7011";
                    message = better.Length > 0 ? better : $"{w} is no effect of {FormatRules.Of(format).Name}: a letter of {EffectLetters.All(format)} and two hex digits.";
                    bad = column;
                }
                else
                {
                    effect = found;
                    param = (int)hex;
                }
            }
        }

        return new CellRead(new TrackerCell((byte)note, (byte)instrument, command, (ushort)volume, effect, (ushort)param), code, message, bad);
    }

    /// <summary>The letters of the volume column of a format, with commas.</summary>
    internal static string VolumeLetters(TrackerFormat format)
    {
        string all = "";
        for (int i = 1; i < (int)VolumeCommand.Raw; i++)
        {
            if (!EffectLetters.HasVolume(format, (VolumeCommand)i)) continue;
            all += (all.Length > 0 ? ", " : "") + EffectLetters.VolumeLetterOf((VolumeCommand)i);
        }

        return all.Length == 0 ? "none" : all;
    }

    // An effect of another family, said in the letters of this one.
    private static string Better(TrackerFormat format, char letter, int param)
    {
        TrackerFormat other = EffectLetters.IsNumbered(format) ? TrackerFormat.Mptm : TrackerFormat.Xm;
        TrackerEffect meant = EffectLetters.EffectOf(other, letter, param);
        if (meant is TrackerEffect.Raw or TrackerEffect.None)
        {
            meant = EffectLetters.EffectOf(EffectLetters.IsNumbered(format) ? TrackerFormat.Xm : TrackerFormat.Mptm, letter, param);
            return meant is TrackerEffect.Raw or TrackerEffect.None ? "" : $"{FormatRules.Of(format).Name} has no effect {letter}.";
        }

        if (!EffectLetters.Has(format, meant)) return $"{letter} is an effect of {FormatRules.Of(other).Name}, and {FormatRules.Of(format).Name} has nothing like it.";
        return $"{letter} is a letter of {FormatRules.Of(other).Name}; in {FormatRules.Of(format).Name} it is {EffectLetters.LetterOf(format, meant)}.";
    }

    private static string Two(int n) => Num.Text(n).PadLeft(2, '0');

    /// <summary>The columns of a cell; the ones after the last one in use are left out.</summary>
    internal static string Write(TrackerCell c, TrackerFormat format)
    {
        if (IsEmpty(c)) return "";
        string note = NoteName(c.Note);
        if (c.Note is TrackerNote.Parameter or TrackerNote.ParameterSmooth) return $"{note} {Two(c.Instrument)} {Num.Text(c.Volume).PadLeft(3, '0')} {Num.Text(c.Param).PadLeft(3, '0')}";
        string volume = "...", effect = "...";
        if (c.VolumeCommand == VolumeCommand.Raw) volume = "?" + Num.ToHex(c.Volume, 2);
        else if (c.VolumeCommand != VolumeCommand.None) volume = EffectLetters.VolumeLetterOf(c.VolumeCommand) + Two(c.Volume);
        if (c.Effect == TrackerEffect.Raw) effect = "?" + Num.ToHex(c.Param, 4);
        else if (c.Effect != TrackerEffect.None) effect = EffectLetters.LetterOf(format, c.Effect) + Num.ToHex(c.Param, 2);
        else if (c.Param != 0) effect = "." + Num.ToHex(c.Param, 2);
        string text = note;
        if (effect != "...") return $"{note} {(c.Instrument == 0 ? ".." : Two(c.Instrument))} {volume} {effect}";
        if (volume != "...") return $"{note} {(c.Instrument == 0 ? ".." : Two(c.Instrument))} {volume}";
        if (c.Instrument != 0) text += " " + Two(c.Instrument);
        return text;
    }
}
