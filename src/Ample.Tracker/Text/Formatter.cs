using System.Text;

namespace Ample.Tracker.Text;

/// <summary>Writes a module as text, always in the same way.</summary>
internal static class Formatter
{
    // Data of this many bytes and less stays in the text.
    private const int Inline = 4096;

    /// <summary>The text of a module.</summary>
    internal static string Format(TrackerModule m, TrackerTextOptions options)
    {
        List<string> lines = ["tracker 1"];
        TrackerProfile p = m.Profile;
        if (m.Title.Length > 0) lines.Add("title " + Lexer.Quoted(m.Title));
        if (m.Artist.Length > 0) lines.Add("artist " + Lexer.Quoted(m.Artist));
        if (m.MadeWith.Length > 0 || m.SavedWith.Length > 0)
        {
            lines.Add("made-with " + Lexer.Quoted(m.MadeWith) + (m.SavedWith.Length > 0 ? " saved-with " + Lexer.Quoted(m.SavedWith) : ""));
        }

        if (m.Provenance is not null && !options.WithHashes) lines.Add(SongWriter.Origin(m.Provenance));
        lines.Add("format " + TextWords.Formats[(int)p.Format]);
        lines.Add(SongWriter.Profile(p));
        int tempo = m.Sequences.Length > 0 ? m.Sequences[0].Tempo : 1250000, speed = m.Sequences.Length > 0 ? m.Sequences[0].Speed : 6;
        lines.AddRange(SongWriter.Song(p, tempo, speed));
        if (m.Message.Length > 0) Group(lines, SongWriter.Bars("message", m.Message.Split('\n')));
        lines.Add("");
        for (int i = 0; i < m.Channels.Length; i++) lines.Add(SongWriter.Channel(i + 1, m.Channels[i]));
        Samples(lines, m, options);
        string nothing = SoundWriter.Instrument(1, TrackerInstrument.Empty)[0];
        for (int i = 0; i < m.Instruments.Length; i++)
        {
            List<string> one = SoundWriter.Instrument(1, m.Instruments[i]);
            if (one.Count > 1 || one[0] != nothing || i + 1 == m.Instruments.Length) Group(lines, SoundWriter.Instrument(i + 1, m.Instruments[i]));
        }

        for (int i = 0; i < m.Patterns.Length; i++)
        {
            if (i + 1 == m.Patterns.Length || !SoundWriter.IsNothing(m.Patterns[i])) Group(lines, SoundWriter.Pattern(i, m.Patterns[i], p.Format));
        }

        lines.Add("");
        if (m.Sequences.Length == 0) lines.Add("sequence 1 { }");
        for (int i = 0; i < m.Sequences.Length; i++) lines.AddRange(SongWriter.Sequence(i + 1, m.Sequences[i], tempo, speed));
        string scale = SongWriter.Tuning(1, new TrackerTuning("", TuningKind.General, 0, [], 0, 0, 0, []))[0];
        for (int i = 0; i < m.Tunings.Length; i++)
        {
            if (i + 1 == m.Tunings.Length || SongWriter.Tuning(1, m.Tunings[i])[0] != scale) Group(lines, SongWriter.Tuning(i + 1, m.Tunings[i]));
        }

        foreach (TrackerPlugin plugin in m.Plugins) Group(lines, SongWriter.Plugin(plugin, Away(options, $"plugin-{plugin.Slot}", plugin.Data)));
        List<string> macros = SongWriter.Macros(m.Macros);
        if (macros.Count > 0) Group(lines, macros);
        if (m.MidiMappings.Length > 0) Group(lines, SongWriter.Block("midi-map", m.MidiMappings.Span, ""));
        if (m.EditHistory.Length > 0) Group(lines, SongWriter.Bars("history", [.. m.EditHistory]));
        for (int i = 0; i < m.Extras.Length; i++) Group(lines, SongWriter.Chunk(m.Extras[i], Away(options, $"part-{i + 1}", m.Extras[i].Data)));
        Periods(lines, m);
        StringBuilder text = new();
        foreach (string line in lines)
        {
            text.Append(line);
            text.Append('\n');
        }

        return text.ToString();
    }

    // A group of lines with an empty line in front of it.
    private static void Group(List<string> lines, List<string> more)
    {
        lines.Add("");
        lines.AddRange(more);
    }

    // The path of data that is too long for the text; empty when it stays in it.
    private static string Away(TrackerTextOptions options, string name, ReadOnlyMemory<byte> data) =>
        options.FileForChunks is not null && data.Length > Inline ? options.FileForChunks(name + ".bin", data) : "";

    /// <summary>The path that a sample has in the text.</summary>
    internal static string PathOf(TrackerModule m, int number, TrackerTextOptions options)
    {
        if (options.SamplePath is not null) return options.SamplePath(number);
        TrackerSample s = m.Samples[number - 1];
        return s.TextPath.Length > 0 ? s.TextPath : SamplePaths.Of("samples", number, m.Samples.Length, s.Name);
    }

    private static void Samples(List<string> lines, TrackerModule m, TrackerTextOptions options)
    {
        if (m.Samples.Length > 0) lines.Add("");
        for (int i = 1; i <= m.Samples.Length; i++)
        {
            TrackerSample s = m.Samples[i - 1];
            string line = SoundWriter.Sample(i, s, SoundWriter.HasSound(s) ? PathOf(m, i, options) : "", options.WithHashes);
            if (i == m.Samples.Length || line != $"sample {i} empty") lines.Add(line);
        }
    }

    private static void Periods(List<string> lines, TrackerModule m)
    {
        List<RawPeriod> some = [];
        for (int i = 0; i < m.RawPeriods.Length; i++)
        {
            some.Add(m.RawPeriods[i]);
            if (i + 1 < m.RawPeriods.Length && m.RawPeriods[i + 1].Pattern == m.RawPeriods[i].Pattern) continue;
            Group(lines, SongWriter.Periods(m.RawPeriods[i].Pattern, some));
            some = [];
        }
    }
}
