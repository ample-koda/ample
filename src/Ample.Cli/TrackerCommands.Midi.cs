using System.CommandLine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Midi;
using Ample.Engine.Tracker;

namespace Ample.Cli;

/// <summary><c>ample midi import</c>: a MIDI file into a song, a block for every track that plays, with the tempo and the meter of the file (WF-123).</summary>
internal static partial class TrackerCommands
{
    /// <summary>The command; it stands under <c>ample midi</c>.</summary>
    /// <param name="output">Where it writes.</param>
    /// <returns>The command.</returns>
    internal static Command MidiImport(TextWriter output)
    {
        Argument<string> file = new("file") { Description = "The MIDI file (.mid or .midi)." };
        Option<string?> into = new("--into") { Description = "The song that gets it (default: a new song with the name of the file in this folder)." };
        Option<bool> take = new("--take-tempo") { Description = "Give the song the first tempo and meter of the file (a new song always gets them)." };
        Option<bool> keep = new("--keep-tempo") { Description = "Also take over every later change of tempo and meter, at its own bar and beat." };
        Option<string?> root = Root();
        Command command = new("import", "Takes a MIDI file into a song: a midi block for every track that plays. Nothing is written over.") { file, into, take, keep, root };
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            string full = Path.GetFullPath(parse.GetValue(file)!);
            if (!File.Exists(full)) throw new AmpleException("AMP5458", $"File not found: {parse.GetValue(file)}");
            if (new FileInfo(full).Length > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5458", "The MIDI file is too large.");
            byte[] bytes = File.ReadAllBytes(full);
            string stem = TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(full));
            string wanted = parse.GetValue(into) ?? stem + ".amplet";
            if (!IsSong(wanted)) throw new AmpleException("AMP5458", "--into is a song (.amplet).");
            Place song = At(wanted);
            string? before = File.Exists(song.Full) ? ReadText(song.Full) : null;
            if (before is not null && parse.GetValue(into) is null) throw new AmpleException("AMP5243", $"There is already a song {wanted}. Name it with --into to add the file to it.");
            string inside = Path.GetRelativePath(song.Root, full).Replace('\\', '/');
            bool within = !inside.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(inside) && !ProjectPath.IsPrivate(inside);
            string path = within ? inside : Free(song.Root)($"assets/midi/{stem}.mid") ?? throw new AmpleException("AMP5458", "There are too many files with this name.");
            MidiSongImport made;
            try
            {
                MidiSongTempo tempo = parse.GetValue(keep) ? MidiSongTempo.Changes : before is null || parse.GetValue(take) ? MidiSongTempo.First : MidiSongTempo.Song;
                made = MidiSongImport.Of(SmfReader.Parse(bytes, SmfLimits.Standard), stem, path, before, tempo, song.Read, SpecNow());
            }
            catch (SmfFormatException ex)
            {
                throw new AmpleException("AMP5501", ex.Message);
            }

            token.ThrowIfCancellationRequested();
            string text = made.Song ?? throw new AmpleException("AMP5501", made.Problem ?? "The import made no song.");
            SaveAll(song.Root, within ? [] : [(path, bytes)], song.Full, before, text);
            output.WriteLine($"{wanted}: {(before is null ? "new song with " : "added ")}{string.Join(", ", made.Blocks)}");
            if (!within) output.WriteLine($"wrote {path}");
            foreach (string lost in made.Lost) output.WriteLine($"lost: {lost}");
            return 0;
        })));
        return command;
    }
}
