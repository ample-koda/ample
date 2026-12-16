using System.Globalization;
using System.IO;
using System.Text;
using Ample.Audio.IO;
using Ample.Audio.Midi;

namespace Ample.Serendipity;

/// <summary>A song made from a MIDI file: the texts of the song and of its sequence, and what it holds.</summary>
/// <param name="Song">The .amplet text.</param>
/// <param name="Score">The notes as a sequence, with what was found.</param>
/// <param name="Meter">The meter, for example 3/4.</param>
public sealed record MidiSong(string Song, ScoreImportResult Score, string Meter);

/// <summary>
/// Convert to amplet: a MIDI file becomes a song that sounds like it when built. The notes, programs, drums, controllers, pitch bends and tempo changes go into a
/// sequence of General MIDI channels (<see cref="ScoreImport"/>), and the song plays it through a mixer into a master.
/// </summary>
public static class MidiConvert
{
    /// <summary>Makes the texts.</summary>
    /// <param name="bytes">The MIDI file.</param>
    /// <param name="title">The title of the song.</param>
    /// <param name="sequencePath">The project path the sequence will have.</param>
    /// <returns>The song.</returns>
    public static MidiSong Make(byte[] bytes, string title, string sequencePath)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ScoreImportResult score = ScoreImport.FromMidi(bytes, title, 4);
        if (score.Notes == 0) throw new SmfFormatException("The MIDI file plays no notes.");
        // an imported sequence leaves headroom (-6 dB per channel), and its centred channels are 3 dB down on each side (the pan law): +3 gives the level of the file
        score = score with { SequenceText = score.SequenceText.Replace(" vol=-6 pan=0", " vol=3 pan=0", StringComparison.Ordinal) };
        SmfTimeSignature? first = SmfReader.Parse(bytes, SmfLimits.Standard).TimeSignatures.OrderBy(t => t.Tick).FirstOrDefault();
        string meter = first is { Numerator: > 0 and <= 32, DenominatorPower: >= 0 and <= 5 }
            ? string.Create(CultureInfo.InvariantCulture, $"{first.Numerator}/{1 << first.DenominatorPower}")
            : "4/4";
        string name = new([.. title.Where(c => !char.IsControl(c) && c is not ('"' or '\\'))]);
        string tempo = score.Tempo.ToString("0.###", CultureInfo.InvariantCulture);
        string song = $"composition \"{name}\" {{ {Ample.Language.AmpleVersions.Stated}  tempo {tempo}  meter {meter}  master-seed 1 }}\n\n"
            + "sequencer band {\n  file " + FileKinds.FormatValue(sequencePath) + "\n}\n\n"
            + "mixer mix {\n  from band.audio -> audio1\n}\n\n"
            + "master out {\n  from mix.audio -> audio\n}\n";
        return new MidiSong(song, score, meter);
    }

    /// <summary>A file name for a song from a text: letters, digits, spaces, dashes and underscores.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The name.</returns>
    public static string SafeName(string text)
    {
        string name = new string([.. (text ?? string.Empty).Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '-')]).Trim(' ', '-');
        name = name.Length > 60 ? name[..60].TrimEnd(' ', '-') : name;
        return name.Length == 0 ? "midi song" : name;
    }

    /// <summary>Writes the song and its sequence into a folder of the project, never over a file.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="folder">The folder from the project folder ("" for the project folder itself).</param>
    /// <param name="name">The wanted name without extension.</param>
    /// <param name="bytes">The MIDI file.</param>
    /// <returns>The project path of the song and what was made.</returns>
    public static (string Path, MidiSong Made) Write(string projectRoot, string folder, string name, byte[] bytes)
    {
        string safe = SafeName(name);
        PhysicalFileSystem fs = new();
        string prefix = string.IsNullOrEmpty(folder) ? string.Empty : folder.Replace('\\', '/').TrimEnd('/') + "/";
        for (int i = 1; i < 1000; i++)
        {
            string stem = prefix + (i == 1 ? safe : safe.Replace(' ', '-') + "-" + i.ToString(CultureInfo.InvariantCulture));
            string songPath = stem + ".amplet", sequencePath = stem.Replace(' ', '-') + ".ampleseq";
            if (ProjectPath.IsPrivate(songPath)) throw new IOException("A song cannot be made in a private folder.");
            string song = ProjectPath.Resolve(fs, projectRoot, songPath), sequence = ProjectPath.Resolve(fs, projectRoot, sequencePath);
            if (File.Exists(song) || File.Exists(sequence)) continue;
            MidiSong made = Make(bytes, name, sequencePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(song)!);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(sequence)!);
            Save(sequence, made.Score.SequenceText);
            Save(song, made.Song);
            return (songPath, made);
        }

        throw new IOException("There are too many songs with that name already.");

        static void Save(string path, string text)
        {
            using FileStream stream = new(path, FileMode.CreateNew);
            stream.Write(new UTF8Encoding(false).GetBytes(text));
        }
    }
}
