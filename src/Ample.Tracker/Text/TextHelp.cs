using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>What can be written at a place, and what stands there.</summary>
internal static class TextHelp
{
    private static readonly string[] VolumeNames =
    [
        "", "sets the volume", "sets the pan, 32 is the middle", "volume up on every tick but the first", "volume down on every tick but the first", "volume up on the first tick",
        "volume down on the first tick", "sets the speed of the vibrato", "vibrato with this depth", "pan to the left", "pan to the right", "glides to the note", "pitch up", "pitch down",
        "starts at a cue point of the sample", "a value that the format does not define; it is kept",
    ];

    /// <summary>What a command of the volume column does.</summary>
    internal static string VolumeHelp(VolumeCommand command) => VolumeNames[(int)command];

    private static void Offer(List<TrackerCompletion> found, string name, string insert, string typed, TextSpan span, string help)
    {
        if (name.StartsWith(typed, StringComparison.Ordinal)) found.Add(new TrackerCompletion(name, insert, span, help));
    }

    private static void OfferAll(List<TrackerCompletion> found, string[] names, string typed, TextSpan span, string help)
    {
        foreach (string name in names) Offer(found, name, name, typed, span, help);
    }

    // The choices that come behind a word; empty when a number or a text comes.
    private static string[] ChoicesOf(string place, string word) => word switch
    {
        "format" => TextWords.Formats,
        "profile" => [.. Profiles.Names],
        "tempo-mode" => TextWords.Tempos,
        "mix-levels" => TextWords.Mixes,
        "resampling" => TextWords.Resamplings,
        "pitch-law" => TextWords.Pitches,
        "ramp" => place == "instrument" ? [] : TextWords.Ramps,
        "nna" => TextWords.NewNotes,
        "dct" => TextWords.Checks,
        "dca" => TextWords.Actions,
        "velocity" => TextWords.Velocities,
        "plugin-volume" => TextWords.PluginVolumes,
        "wave" => TextWords.Waves,
        "stored" => TextWords.Storages,
        "at" => TextWords.Places,
        "type" => TextWords.Tunings,
        "global" => place == "macros" ? TextWords.Globals : [],
        "routing" => TextWords.Routings,
        "bits" => ["8", "16"],
        _ => [],
    };

    /// <summary>What can be written at a place, best first.</summary>
    internal static List<TrackerCompletion> Complete(string text, int offset)
    {
        List<TrackerCompletion> found = [];
        offset = Math.Clamp(offset, 0, text.Length);
        List<TextSection> sections = [];
        Lexer.Sections(text, 0, 1, [], sections);
        TextSection? s = null;
        foreach (TextSection one in sections)
        {
            if (offset >= one.Start && (offset <= one.End || (offset <= Lexer.LineEnd(text, one.End) && one.Lines == 1))) s = one;
        }

        if (s is not null && s.Keyword == "pattern" && InRows(s, offset))
        {
            Cell(text, s, offset, TextParser.FormatOf(sections), found);
            return found;
        }

        int from = offset, to = offset;
        while (from > 0 && IsWord(text[from - 1])) from--;
        while (to < text.Length && IsWord(text[to])) to++;
        string typed = text.Substring(from, offset - from);
        TextSpan span = new TextSpan(from, to - from);
        if (s is null || from <= s.Start)
        {
            foreach (TextWord w in TextWords.All)
            {
                if (w.Place.Length == 0) Offer(found, w.Name, w.Name, typed, span, $"{w.Form}. {w.Help}");
            }

            return found;
        }

        List<Word> words = [];
        foreach (Word w in Lexer.Words(text, s.Start, from))
        {
            if (w.Kind != WordKind.Comment) words.Add(w);
        }

        Word before = words[words.Count - 1];
        if (before.Kind is WordKind.Line or WordKind.Bad) return found;
        string place = TextWords.IsSongKey(s.Keyword) ? "" : s.Keyword;
        if (place == "profile" && words.Count > 1)
        {
            string sign = typed.StartsWith('-') ? "-" : "+";
            for (int q = 0; q < Quirk.Count; q++) Offer(found, sign + Quirk.Names[q], sign + Quirk.Names[q], typed, span, QuirkHelp.All[q]);
            return found;
        }

        string[] choices = ChoicesOf(place, before.Value);
        if (choices.Length > 0)
        {
            TextWord? asked = TextWords.Find(place, before.Value) ?? TextWords.Find("", before.Value);
            OfferAll(found, choices, typed, span, asked is null ? "" : asked.Help);
            return found;
        }

        if (place == "flags")
        {
            string no = typed.StartsWith("no-", StringComparison.Ordinal) ? "no-" : "";
            for (int i = 0; i < TextWords.Flags.Length; i++) Offer(found, no + TextWords.Flags[i], no + TextWords.Flags[i], typed, span, TextWords.FlagHelps[i]);
            return found;
        }

        foreach (TextWord w in TextWords.All)
        {
            if (w.Place != place || (place.Length == 0 && !TextWords.IsSongKey(w.Name))) continue;
            Offer(found, w.Name, w.Name, typed, span, $"{w.Form}{(w.Form.Length > 0 ? ". " : "")}{w.Help}");
        }

        return found;
    }

    private static bool IsWord(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '+' || c == '#' || c == '.';

    private static bool InRows(TextSection s, int offset)
    {
        int brace = PatternParser.Brace(s.Text);
        return brace >= 0 && offset > s.Start + brace && (offset < s.End || !s.Closed);
    }

    // The column that a place of a row is in: 0 is the note; -1 in front of a cell. The words of the cell come with it.
    private static void Cell(string text, TextSection s, int offset, TrackerFormat format, List<TrackerCompletion> found)
    {
        int start = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        RowWords row = RowText.Read(text, Math.Max(start, s.Start), offset);
        if (row.Comment >= 0 || row.Cells.Count == 0) return;
        CellWords cell = row.Cells[row.Cells.Count - 1];
        Word last = row.Words[cell.To - 1];
        bool typing = last.End == offset;
        int column = cell.To - cell.From - (typing ? 2 : 1), from = typing ? last.Start : offset, to = offset;
        while (to < text.Length && !Lexer.IsSpace(text[to]) && text[to] != '|' && text[to] != '\n' && text[to] != '}') to++;
        TextSpan span = new TextSpan(from, to - from);
        string typed = typing ? last.Value : "";
        if (column == 0)
        {
            Offer(found, "===", "===", typed, span, "Releases the key.");
            Offer(found, "^^^", "^^^", typed, span, "Cuts the note.");
            Offer(found, "~~~", "~~~", typed, span, "Fades the note out.");
            Offer(found, "...", "...", typed, span, "No note.");
            string upper = typed.ToUpperInvariant();
            for (int n = 49; n < 85; n++) Offer(found, CellText.NoteName(n), CellText.NoteName(n), upper, span, "A note.");
        }
        else if (column == 1)
        {
            Offer(found, "..", "..", typed, span, "No instrument.");
            foreach (TextSection one in Names(text, "instrument")) Number(found, one, typed, span);
            if (found.Count > 1) return;
            foreach (TextSection one in Names(text, "sample")) Number(found, one, typed, span);
        }
        else if (column == 2)
        {
            Offer(found, "...", "...", typed, span, "Nothing.");
            for (int i = 1; i < (int)VolumeCommand.Raw; i++)
            {
                VolumeCommand command = (VolumeCommand)i;
                if (!EffectLetters.HasVolume(format, command)) continue;
                string letter = EffectLetters.VolumeLetterOf(command) + "";
                Offer(found, letter + "00", letter + "00", typed, span, $"0 to {EffectLetters.VolumeMax(format, command)}: {VolumeNames[i]}.");
            }
        }
        else if (column == 3)
        {
            foreach (TrackerEffectInfo info in EffectHelp.For(format))
            {
                string letters = info.Letter.PadRight(3, '0').Substring(0, 3).Replace("x", "0", StringComparison.Ordinal).Replace("y", "0", StringComparison.Ordinal);
                Offer(found, letters, letters, typed, span, $"{info.Name}. {info.Help}");
            }
        }
    }

    private static void Number(List<TrackerCompletion> found, TextSection s, string typed, TextSpan span)
    {
        if (s.Result!.Number < 1) return;
        string number = Num.Text(s.Result.Number).PadLeft(2, '0');
        Offer(found, number, number, typed, span, s.Result.Text.Length > 0 ? s.Result.Text : $"{s.Keyword} {number}");
    }

    // The statements of a kind, with only their numbers and names read.
    private static List<TextSection> Names(string text, string keyword)
    {
        List<TextSection> all = [], found = [];
        Lexer.Sections(text, 0, 1, [], all);
        foreach (TextSection s in all)
        {
            if (s.Keyword != keyword) continue;
            SectionResult r = new SectionResult(keyword);
            WordCursor c = new WordCursor(s.Text.Substring(0, Lexer.LineEnd(s.Text, 0)), keyword, r.Issues);
            c.Take();
            r.Number = c.IsNumber ? Num.Int(c.Take().Value, -1) : -1;
            r.Text = c.Peek.Kind == WordKind.Text ? c.Peek.Value : "";
            s.Result = r;
            found.Add(s);
        }

        return found;
    }

    private static string NameOf(string text, string keyword, int number)
    {
        foreach (TextSection s in Names(text, keyword))
        {
            if (s.Result!.Number == number) return s.Result.Text.Length > 0 ? s.Result.Text : $"{keyword} {number}";
        }

        return "";
    }

    /// <summary>The help for a place, or null.</summary>
    internal static TrackerHover? Hover(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        List<TextSection> sections = [];
        Lexer.Sections(text, 0, 1, [], sections);
        foreach (TextSection s in sections)
        {
            if (offset < s.Start || offset >= s.End) continue;
            if (s.Keyword == "pattern" && InRows(s, offset)) return CellHover(text, s, offset, TextParser.FormatOf(sections));
            foreach (Word w in Lexer.Words(text, s.Start, s.End))
            {
                if (offset < w.Start || offset >= w.End) continue;
                return w.Kind == WordKind.Word ? WordHover(text, s, w) : null;
            }
        }

        return null;
    }

    private static TrackerHover? WordHover(string text, TextSection s, Word w)
    {
        TextSpan span = new TextSpan(w.Start, w.End - w.Start);
        TextWord? known = w.Start == s.Start ? TextWords.Find("", w.Value) : TextWords.Find(TextWords.IsSongKey(s.Keyword) ? "" : s.Keyword, w.Value);
        if (known is not null) return new TrackerHover(span, $"{known.Name}{(known.Form.Length > 0 ? " " + known.Form : "")}", known.Help);
        if (s.Keyword == "sequence")
        {
            if (w.Value == "+") return new TrackerHover(span, "+", "This order is passed over.");
            if (w.Value == "-") return new TrackerHover(span, "-", "The song ends here.");
            string name = NameOf(text, "pattern", Num.Int(w.Value, -1));
            return name.Length == 0 ? null : new TrackerHover(span, $"pattern {w.Value}", name);
        }

        if (s.Keyword == "flags")
        {
            int flag = Array.IndexOf(TextWords.Flags, w.Value.StartsWith("no-", StringComparison.Ordinal) ? w.Value.Substring(3) : w.Value);
            return flag < 0 ? null : new TrackerHover(span, w.Value, TextWords.FlagHelps[flag]);
        }

        if (s.Keyword != "profile" || w.Value.Length < 2) return null;
        int quirk = Quirk.Of(w.Value.Substring(1));
        return quirk < 0 ? null : new TrackerHover(span, w.Value, QuirkHelp.All[quirk]);
    }

    private static TrackerHover? CellHover(string text, TextSection s, int offset, TrackerFormat format)
    {
        int start = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        RowWords row = RowText.Read(text, Math.Max(start, s.Start), Math.Min(Lexer.LineEnd(text, offset), s.End));
        for (int i = 0; i < row.Words.Count; i++)
        {
            Word w = row.Words[i];
            if (offset < w.Start || offset >= w.End || w.Kind != WordKind.Word) continue;
            TextSpan span = new TextSpan(w.Start, w.End - w.Start);
            if (i == 0) return new TrackerHover(span, $"Row {w.Value}", "");
            foreach (CellWords c in row.Cells)
            {
                if (i < c.From || i >= c.To) continue;
                if (i == c.From) return new TrackerHover(span, $"Channel {w.Value}", NameOf(text, "channel", c.Channel));
                CellRead read = CellText.Read(row.Words, c.From + 1, c.To, format);
                if (read.Code.Length > 0 && i - c.From - 1 == read.Word) return new TrackerHover(span, w.Value, read.Message);
                return ColumnHover(text, read.Cell, i - c.From - 1, w.Value, span, format);
            }
        }

        return null;
    }

    private static TrackerHover? ColumnHover(string text, TrackerCell cell, int column, string word, TextSpan span, TrackerFormat format)
    {
        if (word == "..." || word == "..") return null;
        bool parameter = cell.Note is TrackerNote.Parameter or TrackerNote.ParameterSmooth;
        if (column == 0)
        {
            string what = cell.Note switch
            {
                TrackerNote.Off => "Releases the key.",
                TrackerNote.Cut => "Cuts the note.",
                TrackerNote.Fade => "Fades the note out.",
                TrackerNote.Parameter => "Sets a parameter of a plugin: slot, parameter, value 0 to 999.",
                TrackerNote.ParameterSmooth => "Glides a parameter of a plugin over the row.",
                _ => "A note; C-5 plays a sample at its own rate.",
            };
            return new TrackerHover(span, word, what);
        }

        if (column == 1)
        {
            string name = NameOf(text, parameter ? "plugin" : "instrument", cell.Instrument);
            if (name.Length == 0 && !parameter) name = NameOf(text, "sample", cell.Instrument);
            return new TrackerHover(span, $"{(parameter ? "Plugin" : "Instrument")} {cell.Instrument}", name);
        }

        if (parameter) return new TrackerHover(span, column == 2 ? $"Parameter {cell.Volume}" : $"Value {cell.Param}", column == 2 ? "Counted from 0." : "0 to 999.");
        if (column == 2) return new TrackerHover(span, word, $"The volume column: {VolumeNames[(int)cell.VolumeCommand]}.");
        TrackerEffectInfo? best = null;
        foreach (TrackerEffectInfo info in EffectHelp.For(format))
        {
            if (info.Effect != cell.Effect || (info.SubCommand >= 0 && info.SubCommand != cell.Param >> 4)) continue;
            if (best is null || info.SubCommand >= 0) best = info;
        }

        if (best is null) return new TrackerHover(span, word, "An effect that this format does not define; it is kept.");
        string more = (best.Range.Length > 0 ? " " + best.Range : "") + (best.Memory.Length > 0 ? " " + best.Memory : "");
        return new TrackerHover(span, $"{best.Letter} {best.Name}", best.Help + more);
    }
}
