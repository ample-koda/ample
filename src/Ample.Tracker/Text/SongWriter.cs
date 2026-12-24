using System.Text;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Writes the statements about the whole song, the channels, the order lists, the tunings and the plugins.</summary>
internal static class SongWriter
{
    /// <summary>A word and a number, when the number is not the usual one.</summary>
    internal static string Part(string word, int value, int usual) => value == usual ? "" : $" {word} {Num.Text(value)}";

    /// <summary>A number and a name behind the first word of a statement.</summary>
    internal static string Head(string word, int number, string name) => $"{word} {Num.Text(number)}{(name.Length > 0 ? " " + Lexer.Quoted(name) : "")}";

    /// <summary>A tempo.</summary>
    internal static string Tempo(int tempo) => Num.Shortest(tempo / 10000.0);

    /// <summary>The line of the profile, with the behaviours that differ from it.</summary>
    internal static string Profile(TrackerProfile p)
    {
        TrackerProfile usual = Profiles.Of(p.Name) ?? Profiles.Of(Profiles.DefaultName(p.Format))!;
        string line = "profile " + usual.Name;
        for (int q = 0; q < Quirk.Count; q++)
        {
            if (p.Quirks.Has(q) != usual.Quirks.Has(q)) line += (p.Quirks.Has(q) ? " +" : " -") + Quirk.Names[q];
        }

        return line;
    }

    /// <summary>The values of the song: speed and tempo always, the others when they are not those of the profile.</summary>
    internal static List<string> Song(TrackerProfile p, int tempo, int speed)
    {
        TrackerProfile usual = Profiles.Of(p.Name) ?? Profiles.Of(Profiles.DefaultName(p.Format))!;
        List<string> lines = [$"speed {Num.Text(speed)}  tempo {Tempo(tempo)}"];
        string gains = Part("volume", p.GlobalVolume, usual.GlobalVolume) + Part("mix", p.SamplePreAmp, usual.SamplePreAmp) + Part("synth-gain", p.SynthPreAmp, usual.SynthPreAmp)
            + Part("separation", p.PanSeparation, usual.PanSeparation);
        if (gains.Length > 0) lines.Add(gains.Substring(1));
        string rows = Part("rows-per-beat", p.RowsPerBeat, usual.RowsPerBeat) + Part("rows-per-measure", p.RowsPerMeasure, usual.RowsPerMeasure);
        if (p.Tempo != usual.Tempo) rows += " tempo-mode " + TextWords.Tempos[(int)p.Tempo];
        if (p.Swing.Length > 0) rows += " swing " + SectionParser.Joined(p.Swing.AsSpan());
        if (rows.Length > 0) lines.Add(rows.Substring(1));
        string laws = p.Mix != usual.Mix ? " mix-levels " + TextWords.Mixes[(int)p.Mix] : "";
        if (p.Resampling != usual.Resampling) laws += " resampling " + TextWords.Resamplings[(int)p.Resampling];
        if (p.Pitch != usual.Pitch && !HasFlag(p)) laws += " pitch-law " + TextWords.Pitches[(int)p.Pitch];
        if (p.Ramp != usual.Ramp) laws += " ramp " + TextWords.Ramps[(int)p.Ramp];
        laws += Part("pitch-wheel", p.PitchWheelDepth, usual.PitchWheelDepth);
        if (laws.Length > 0) lines.Add(laws.Substring(1));
        string flags = Flags(p, usual);
        if (flags.Length > 0) lines.Add("flags" + flags);
        return lines;
    }

    // Whether the pitch law of a profile is one of the two that the flag linear-slides chooses from.
    private static bool HasFlag(TrackerProfile p) =>
        p.Format == TrackerFormat.Xm ? p.Pitch is PitchLaw.Ft2Linear or PitchLaw.Ft2Amiga : p.Pitch is PitchLaw.ItLinear or PitchLaw.ItPeriods;

    private static string Flag(string name, bool on, bool usual) => on == usual ? "" : (on ? " " : " no-") + name;

    private static string Flags(TrackerProfile p, TrackerProfile usual)
    {
        string flags = Flag("stereo", p.Stereo, usual.Stereo);
        if (p.Pitch != usual.Pitch && HasFlag(p)) flags += p.Pitch is PitchLaw.Ft2Linear or PitchLaw.ItLinear ? " linear-slides" : " no-linear-slides";
        return flags + Flag("amiga-limits", p.AmigaLimits, usual.AmigaLimits) + Flag("fast-volume-slides", p.FastVolumeSlides, usual.FastVolumeSlides)
            + Flag("old-effects", p.OldEffects, usual.OldEffects) + Flag("compatible-gxx", p.CompatibleGxx, usual.CompatibleGxx)
            + Flag("extended-filter", p.ExtendedFilterRange, usual.ExtendedFilterRange) + Flag("vblank", p.VBlank, usual.VBlank)
            + Flag("instruments", p.InstrumentMode, usual.InstrumentMode) + Flag("silent-notes", p.PlayZeroVolume, usual.PlayZeroVolume);
    }

    /// <summary>Lines that start with a bar, in a block.</summary>
    internal static List<string> Bars(string word, string[] text)
    {
        List<string> lines = [word + " {"];
        foreach (string t in text) lines.Add("  |" + t);
        lines.Add("}");
        return lines;
    }

    /// <summary>Where the module came from.</summary>
    internal static string Origin(TrackerProvenance o)
    {
        string line = "origin " + Lexer.Quoted(o.FileName);
        if (o.Sha256.Length == 64) line += " sha256=" + o.Sha256;
        if (o.Length > 0) line += " bytes " + Num.Text(o.Length);
        if (o.Dialect.Length > 0) line += " dialect " + Lexer.Quoted(o.Dialect);
        return line + (o.Edited ? " edited" : "");
    }

    /// <summary>A colour.</summary>
    internal static string Color(int? color) => color is null ? "" : " color #" + Num.ToHex(color.Value, 6);

    /// <summary>A channel.</summary>
    internal static string Channel(int number, TrackerChannel c)
    {
        string line = Head("channel", number, c.Name);
        if (c.Surround && c.Pan == 128) line += " pan surround";
        else line += Part("pan", c.Pan, 128) + (c.Surround ? " surround" : "");
        return line + Part("volume", c.Volume, 64) + (c.Muted ? " muted" : "") + Part("plugin", c.Plugin, 0) + Color(c.Color) + Part("s3m-type", c.S3mType, 255);
    }

    /// <summary>An order.</summary>
    internal static string Order(int order) => order == TrackerSequence.Skip ? "+" : order == TrackerSequence.End ? "-" : Num.Text(order);

    /// <summary>An order list; the speed and tempo of the song are those of the first one.</summary>
    internal static List<string> Sequence(int number, TrackerSequence s, int tempo, int speed)
    {
        List<string> lines = [];
        string head = Head("sequence", number, s.Name) + " {", tail = "}" + Part("restart", s.Restart, 0) + (s.Tempo == tempo ? "" : " tempo " + Tempo(s.Tempo)) + Part("speed", s.Speed, speed);
        bool wide = s.Orders.Length > 32;
        StringBuilder line = new();
        for (int i = 0; i < s.Orders.Length; i++)
        {
            if (wide && i % 16 == 0 && i > 0)
            {
                lines.Add(" " + line.ToString());
                line.Clear();
            }

            line.Append(' ');
            line.Append(Order(s.Orders[i]));
        }

        if (!wide) return [head + line.ToString() + " " + tail];
        lines.Insert(0, head);
        lines.Add(" " + line.ToString());
        lines.Add(tail);
        return lines;
    }

    /// <summary>A scale. The names of notes that have a ratio stand behind it.</summary>
    internal static List<string> Tuning(int number, TrackerTuning t)
    {
        string head = $"{Head("tuning", number, t.Name)} type {TextWords.Tunings[(int)t.Kind]}{Part("first", t.FirstNote, 0)}{Part("group", t.GroupSize, 0)}";
        if (t.GroupRatio != 0) head += " ratio " + Num.Shortest32(t.GroupRatio);
        head += Part("fine", t.FineSteps, 0);
        string[] names = new string[t.Ratios.Length];
        Array.Fill(names, "");
        foreach (TuningName n in t.NoteNames)
        {
            if (n.Index >= 0 && n.Index < names.Length && names[n.Index].Length == 0) names[n.Index] = " " + Lexer.Quoted(n.Name);
            else head += $" name {Num.Text(n.Index)} {Lexer.Quoted(n.Name)}";
        }

        if (t.Ratios.Length == 0) return [head + " { }"];
        List<string> lines = [head + " {"];
        string line = "";
        for (int i = 0; i < t.Ratios.Length; i++)
        {
            line += (i % 8 == 0 ? "  " : " ") + Num.Shortest32(t.Ratios[i]) + names[i];
            if (i % 8 != 7 && i + 1 < t.Ratios.Length) continue;
            lines.Add(line);
            line = "";
        }

        lines.Add("}");
        return lines;
    }

    // Bytes as pairs of hex digits.
    private static string Hex(ReadOnlySpan<byte> data)
    {
        StringBuilder text = new();
        for (int i = 0; i < data.Length; i++)
        {
            text.Append(' ');
            text.Append(Num.ToHex(data[i], 2));
        }

        return text.ToString();
    }

    /// <summary>Bytes as lines of base64 in a block, behind the words in front of it.</summary>
    internal static List<string> Block(string words, ReadOnlySpan<byte> data, string indent)
    {
        string all = Base64Text.Write(data);
        if (all.Length <= 80) return [$"{indent}{words} {{ {all}{(all.Length > 0 ? " " : "")}}}"];
        List<string> lines = [$"{indent}{words} {{"];
        for (int at = 0; at < all.Length; at += 120) lines.Add($"{indent}  {all.Substring(at, Math.Min(120, all.Length - at))}");
        lines.Add(indent + "}");
        return lines;
    }

    // The parameters of a built-in effect as numbers; empty when its data is not that.
    private static string Values(TrackerPlugin p)
    {
        ReadOnlySpan<byte> d = p.Data.Span;
        if (p.Magic != TrackerPlugin.Dmo || d.Length < 8 || d.Length % 4 != 0 || d[0] != 0 || d[1] != 0 || d[2] != 0 || d[3] != 0) return "";
        StringBuilder text = new();
        for (int i = 4; i < d.Length; i += 4)
        {
            int bits = d[i] | (d[i + 1] << 8) | (d[i + 2] << 16) | (d[i + 3] << 24);
            double v = BitConverter.Int32BitsToSingle(bits);
            if (!(v >= -1000000 && v <= 1000000)) return "";
            string number = Num.Shortest32(v);
            if (BitConverter.SingleToInt32Bits((float)Num.Parse(number)) != bits) return "";
            text.Append(' ');
            text.Append(number);
        }

        return text.ToString();
    }

    /// <summary>A plugin slot. A path means that its data stands in a file.</summary>
    internal static List<string> Plugin(TrackerPlugin p, string path)
    {
        List<string> lines = [Head("plugin", p.Slot, p.Name) + " {", $"  id {Num.ToHex(p.Magic, 8)} {Num.ToHex(p.Id, 8)}"];
        if (p.Library.Length > 0) lines.Add("  library " + Lexer.Quoted(p.Library));
        string way = (p.Output == 0 ? "" : " to " + Num.Text(p.Output)) + Part("mix", p.MixMode, 0) + Part("gain", p.Gain, 10);
        if (p.Routing != 0)
        {
            way += " routing";
            for (int i = 0; i < TextWords.Routings.Length; i++)
            {
                if ((p.Routing & (1 << i)) != 0) way += " " + TextWords.Routings[i];
            }

            int rest = p.Routing & 0xE0;
            if (rest != 0) way += " " + Num.Text(rest);
        }

        if (p.DryWet != 0 && Math.Abs(p.DryWet) <= 1000000) way += " dry " + Num.Shortest32(p.DryWet);
        way += Part("program", Math.Max(0, p.Program), 0);
        if (way.Length > 0) lines.Add(" " + way);
        if (p.Reserved.Length > 0) lines.Add("  reserved" + Hex(p.Reserved.Span));
        string values = Values(p);
        if (values.Length > 0) lines.Add("  values" + values);
        else if (path.Length > 0) lines.Add("  data file " + Lexer.Quoted(path));
        else if (p.Data.Length > 0) lines.AddRange(Block("data", p.Data.Span, "  "));
        lines.Add("}");
        return lines;
    }

    /// <summary>The macros that differ from the usual ones; no lines when none do.</summary>
    internal static List<string> Macros(TrackerMidiMacros m)
    {
        TrackerMidiMacros usual = ModuleFacts.Macros;
        List<string> lines = [];
        for (int i = 0; i < m.Global.Length; i++)
        {
            if (m.Global[i] != usual.Global[i]) lines.Add($"  global {TextWords.Globals[i]} {Lexer.Quoted(m.Global[i])}");
        }

        for (int i = 0; i < m.Parametered.Length; i++)
        {
            if (m.Parametered[i] != usual.Parametered[i]) lines.Add($"  sfx {Num.ToHex(i, 1)} {Lexer.Quoted(m.Parametered[i])}");
        }

        for (int i = 0; i < m.Fixed.Length; i++)
        {
            if (m.Fixed[i] != usual.Fixed[i]) lines.Add($"  zxx {Num.ToHex(i + 128, 2)} {Lexer.Quoted(m.Fixed[i])}");
        }

        if (lines.Count == 0) return lines;
        lines.Insert(0, "macros {");
        lines.Add("}");
        return lines;
    }

    /// <summary>A part of a file that is kept. A path means that it stands in a file.</summary>
    internal static List<string> Chunk(TrackerExtra e, string path)
    {
        string words = $"chunk {Lexer.Quoted(e.Id)} at {TextWords.Places[(int)e.Place]}{Part("order", e.Order, 0)}";
        return path.Length > 0 ? [$"{words} file {Lexer.Quoted(path)}"] : Block(words, e.Data.Span, "");
    }

    /// <summary>The raw periods of a pattern.</summary>
    internal static List<string> Periods(int pattern, List<RawPeriod> periods)
    {
        List<string> lines = [$"raw-periods {Num.Text(pattern)} {{"];
        string line = " ";
        for (int i = 0; i < periods.Count; i++)
        {
            RawPeriod p = periods[i];
            line += $" {Num.Text(p.Row)}:{Num.Text(p.Channel)}={Num.Text(p.Value)}";
            if (i % 8 != 7 && i + 1 < periods.Count) continue;
            lines.Add(line);
            line = " ";
        }

        lines.Add("}");
        return lines;
    }
}
