using System.Globalization;
using System.Text;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Writes samples, instruments and patterns.</summary>
internal static class SoundWriter
{
    private static string Loop(string word, TrackerLoop? loop)
    {
        if (loop is null) return "";
        TrackerLoop l = loop.Value;
        return $" {word} {Num.Text(l.Start)}..{Num.Text(l.End)}{(l.Kind == LoopKind.PingPong ? " ping-pong" : "")}{(l.OneShotFirst ? " first-whole" : "")}";
    }

    /// <summary>Whether a sample has a sound that stands in a WAV file.</summary>
    internal static bool HasSound(TrackerSample s) => s.Encoding != SampleEncoding.Opl && s.Data.Length > 0;

    /// <summary>A sample. The path is that of its WAV file; hash writes its fingerprint too.</summary>
    internal static string Sample(int number, TrackerSample s, string path, bool hash)
    {
        bool sound = HasSound(s);
        StringBuilder text = new();
        if (sound)
        {
            text.Append(" file " + Lexer.Quoted(path));
            if (hash) text.Append(" sha256=" + (s.Sha256.Length == 64 ? s.Sha256 : Hashing.OfSamples(s.Data.Span)));
        }
        else if (s.Opl is not null)
        {
            text.Append(" opl");
            for (int i = 0; i < s.Opl.Bytes.Length; i++) text.Append(" " + Num.ToHex(s.Opl.Bytes[i], 2));
        }
        else
        {
            if (s.ExternalPath is not null) text.Append(" external " + Lexer.Quoted(s.ExternalPath));
            else if (s.Missing) text.Append(" missing");
            if (s.Encoding == SampleEncoding.Pcm16) text.Append(" bits 16");
            if (s.Channels == 2) text.Append(" stereo");
        }

        if (sound || s.C5Rate != 8363) text.Append(" rate " + Num.Text(Math.Max(1, s.C5Rate)));
        text.Append(SongWriter.Part("transpose", s.RelativeNote, 0));
        text.Append(SongWriter.Part("finetune", s.Finetune, 0));
        if (sound || s.Volume != 64) text.Append(" volume " + Num.Text(s.Volume));
        text.Append(SongWriter.Part("global", s.GlobalVolume, 64));
        if (s.Pan is not null) text.Append(" pan " + Num.Text(s.Pan.Value));
        text.Append(Loop("loop", s.Loop));
        text.Append(Loop("sustain", s.Sustain));
        AutoVibrato v = s.Vibrato;
        if (v.Speed != 0 || v.Depth != 0 || v.Sweep != 0 || v.Wave != VibratoWave.Sine)
        {
            text.Append(CultureInfo.InvariantCulture, $" vibrato speed {Num.Text(v.Speed)} depth {Num.Text(v.Depth)} sweep {Num.Text(v.Sweep)} wave {TextWords.Waves[(int)v.Wave]}");
        }

        if (s.Cues.Length > 0) text.Append(" cues");
        for (int i = 0; i < s.Cues.Length; i++) text.Append(" " + Num.Text(s.Cues[i]));
        if (s.Source.Storage != SampleStorage.Raw || s.Source.Unsigned || s.Source.BigEndian)
        {
            text.Append(" stored " + TextWords.Storages[(int)s.Source.Storage] + (s.Source.Unsigned ? " unsigned" : "") + (s.Source.BigEndian ? " big-endian" : ""));
        }

        if (s.FileName.Length > 0) text.Append(" file-name " + Lexer.Quoted(s.FileName));
        string rest = text.ToString(), head = SongWriter.Head("sample", number, s.Name);
        return rest.Length == 0 ? head + " empty" : head + rest;
    }

    /// <summary>The map of the keys: runs of keys that play the same sample at the same distance, or at the same note.</summary>
    internal static List<string> Map(ReadOnlySpan<NoteMapEntry> map)
    {
        List<string> lines = [];
        if (map.Length == 0) return lines;
        for (int from = 0; from < map.Length;)
        {
            int sample = map[from].Sample, note = map[from].Note == 0 ? from + 1 : map[from].Note, up = note - from - 1, far = from + 1, still = from + 1;
            while (far < map.Length && map[far].Sample == sample && (map[far].Note == 0 ? far + 1 : map[far].Note) == far + 1 + up) far++;
            while (still < map.Length && map[still].Sample == sample && map[still].Note == note) still++;
            bool fixedNote = up != 0 && (still > far || (still == far && still == from + 1));
            int to = fixedNote ? still : far;
            if (sample != 0 || up != 0)
            {
                string keys = CellText.NoteName(from + 1) + (to > from + 1 ? ".." + CellText.NoteName(to) : "");
                lines.Add($"  map {keys} = {Num.Text(sample)}{(fixedNote ? " note " + CellText.NoteName(note) : up != 0 ? " transpose " + Num.Text(up) : "")}");
            }

            from = to;
        }

        if (lines.Count == 0) lines.Add("  map C-0..B-9 = 0");
        return lines;
    }

    private static string Range(string word, EnvelopeRange? range) => range is null ? "" : $" {word} {Num.Text(range.Value.Start)}..{Num.Text(range.Value.End)}";

    /// <summary>An envelope; empty when it is none.</summary>
    internal static string Envelope(string word, TrackerEnvelope e)
    {
        if (ModuleDifference.SameEnvelope(e, TrackerEnvelope.None)) return "";
        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"  {word}{(e.On ? " on" : "")}{(e.Carry ? " carry" : "")}{Range("loop", e.Loop)}{Range("sustain", e.Sustain)}");
        if (e.ReleaseNode is not null) text.Append(" release " + Num.Text(e.ReleaseNode.Value));
        text.Append(" {");
        for (int i = 0; i < e.Points.Length; i++) text.Append(CultureInfo.InvariantCulture, $" {Num.Text(e.Points[i].Tick)}:{Num.Text(e.Points[i].Value)}");
        text.Append(" }");
        return text.ToString();
    }

    /// <summary>The lines between the braces of an instrument.</summary>
    internal static List<string> InstrumentLines(TrackerInstrument i)
    {
        List<string> lines = [];
        if (i.FileName.Length > 0) lines.Add("  file-name " + Lexer.Quoted(i.FileName));
        lines.AddRange(Map(i.Map.AsSpan()));
        string third = i.PitchEnvelope.IsFilter ? "filter-envelope" : "pitch-envelope";
        string[] envelopes = [Envelope("volume-envelope", i.VolumeEnvelope), Envelope("pan-envelope", i.PanEnvelope), Envelope(third, i.PitchEnvelope)];
        foreach (string e in envelopes)
        {
            if (e.Length > 0) lines.Add(e);
        }

        string notes = (i.Nna == 0 ? "" : " nna " + TextWords.NewNotes[(int)i.Nna]) + (i.Dct == 0 ? "" : " dct " + TextWords.Checks[(int)i.Dct])
            + (i.Dca == 0 ? "" : " dca " + TextWords.Actions[(int)i.Dca]) + SongWriter.Part("fadeout", i.Fadeout, 0);
        if (notes.Length > 0) lines.Add(" " + notes);
        string place = SongWriter.Part("volume", i.GlobalVolume, 128) + (i.Pan is null ? "" : " pan " + Num.Text(i.Pan.Value));
        if (i.PitchPanSeparation != 0 || i.PitchPanCenter != TrackerNote.Middle)
        {
            place += " pitch-pan " + Num.Text(i.PitchPanSeparation) + (i.PitchPanCenter == TrackerNote.Middle ? "" : " center " + CellText.NoteName(Math.Clamp(i.PitchPanCenter, 1, 120)));
        }

        if (place.Length > 0) lines.Add(" " + place);
        string filter = (i.Cutoff is null ? "" : " cutoff " + Num.Text(i.Cutoff.Value)) + (i.Resonance is null ? "" : " resonance " + Num.Text(i.Resonance.Value))
            + (i.Filter == FilterMode.LowPass ? " low-pass" : i.Filter == FilterMode.HighPass ? " high-pass" : "");
        if (filter.Length > 0) lines.Add("  filter" + filter);
        string random = SongWriter.Part("volume", i.RandomVolume, 0) + SongWriter.Part("pan", i.RandomPan, 0) + SongWriter.Part("cutoff", i.RandomCutoff, 0)
            + SongWriter.Part("resonance", i.RandomResonance, 0);
        if (random.Length > 0) lines.Add("  random" + random);
        string plugin = SongWriter.Part("plugin", i.Plugin, 0) + (i.VelocityStyle == 0 ? "" : " velocity " + TextWords.Velocities[(int)i.VelocityStyle])
            + (i.VolumeStyle == 0 ? "" : " plugin-volume " + TextWords.PluginVolumes[(int)i.VolumeStyle]);
        if (plugin.Length > 0) lines.Add(" " + plugin);
        string midi = SongWriter.Part("channel", i.MidiChannel, 0) + SongWriter.Part("program", i.MidiProgram, 0) + SongWriter.Part("bank", i.MidiBank, 0)
            + SongWriter.Part("bend", i.PitchWheelDepth, 2);
        if (midi.Length > 0) lines.Add("  midi" + midi);
        string other = SongWriter.Part("ramp", i.VolumeRamp, 0) + (i.Resampling == ResamplingChoice.Default ? "" : " resampling " + TextWords.Resamplings[(int)i.Resampling])
            + (i.Tuning is null ? "" : " tuning " + Num.Text(i.Tuning.Value)) + (i.LockTempo == 0 ? "" : " lock-tempo " + SongWriter.Tempo(i.LockTempo))
            + SongWriter.Part("xm-type", i.XmTypeByte, 0);
        if (other.Length > 0) lines.Add(" " + other);
        return lines;
    }

    /// <summary>An instrument.</summary>
    internal static List<string> Instrument(int number, TrackerInstrument i)
    {
        List<string> lines = InstrumentLines(i);
        string head = SongWriter.Head("instrument", number, i.Name);
        if (lines.Count == 0) return [head + " { }"];
        lines.Insert(0, head + " {");
        lines.Add("}");
        return lines;
    }

    /// <summary>The first line of a pattern, up to its brace.</summary>
    internal static string PatternHead(int number, TrackerPattern p)
    {
        string swing = p.Swing.Length > 0 ? " swing " + SectionParser.Joined(p.Swing.AsSpan()) : "";
        string beats = SongWriter.Part("rows-per-beat", p.RowsPerBeat, 0) + SongWriter.Part("rows-per-measure", p.RowsPerMeasure, 0);
        string absent = p.Exists ? "" : " absent";
        return $"{SongWriter.Head("pattern", number, p.Name)} rows {Num.Text(p.Rows)}{SongWriter.Color(p.Color)}{beats}{swing}{absent} {{";
    }

    /// <summary>A pattern.</summary>
    internal static List<string> Pattern(int number, TrackerPattern p, TrackerFormat format)
    {
        List<string> lines = [PatternHead(number, p)];
        int rowWidth = RowText.RowWidth(p.Rows), channelWidth = RowText.ChannelWidth(p);
        for (int row = 0; row < p.Rows; row++)
        {
            string line = RowText.Write(p, row, rowWidth, channelWidth, format);
            if (line.Length > 0) lines.Add(line);
        }

        if (lines.Count == 1) return [lines[0] + " }"];
        lines.Add("}");
        return lines;
    }

    /// <summary>Whether a pattern is what a number without a pattern stands for.</summary>
    internal static bool IsNothing(TrackerPattern p)
    {
        if (p.Exists || p.Rows != 64 || p.Name.Length > 0 || p.Color is not null || p.RowsPerBeat != 0 || p.RowsPerMeasure != 0 || p.Swing.Length > 0) return false;
        for (int i = 0; i < p.Cells.Length; i++)
        {
            if (!CellText.IsEmpty(p.Cells[i])) return false;
        }

        return true;
    }
}
