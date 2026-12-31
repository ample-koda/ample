using System.CommandLine;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Language;

namespace Ample.Cli;

/// <summary><c>ample drum-voice extract|embed</c> (plan note-tools NT9): moves the voices of a drum-voice block between the song and a <c>.ampledrum</c> file.</summary>
internal static class DrumVoiceCommands
{
    internal static IEnumerable<Command> Create(TextWriter output)
    {
        Command group = new("drum-voice", "Moves the voices of a drum-voice block between the song and a .ampledrum file.");
        group.Subcommands.Add(Make(output, extract: true));
        group.Subcommands.Add(Make(output, extract: false));
        return [group];
    }

    private static Command Make(TextWriter output, bool extract)
    {
        Argument<string> song = new("song") { Description = "The .amplet file." };
        Argument<string> block = new("block") { Description = "The drum-voice block." };
        Option<string?> to = new("--to") { Description = "The project path of the new file (default drums/<block>.ampledrum; a taken name gets -2, -3 ...)." };
        Option<string?> root = new("--root") { Description = "Old name of --app (works for one more release, with a warning)." };
        Command command = extract
            ? new("extract", "Writes the voices of the block to a NEW .ampledrum file of the project (never over an existing one) and lets the block read it.") { song, block, to, root }
            : new("embed", "Copies the voices of the block's .ampledrum file into the song in place of its file line (the file itself stays).") { song, block, root };
        command.SetAction(parse =>
        {
            string path = Path.GetFullPath(parse.GetValue(song)!);
            string project = Path.GetDirectoryName(path)!;
            project = Ample.Storage.Projects.ProjectLayout.ProjectAbove(project) ?? project;

            SpecData spec = (parse.GetValue(root) is { } r ? SpecRoot.At(r) : SpecRoot.Find()).LoadSpecData();
            string text = File.ReadAllText(path);
            AmpleDocument doc;
            using (SyntaxGate.Use(SyntaxGate.Enabled | SyntaxFeatures.Sections)) doc = Parser.Parse(text, spec);
            string name = parse.GetValue(block)!;
            if (doc.Blocks.FirstOrDefault(b => b.Name == name && b.Type == "drum-voice") is not { } node)
            {
                output.WriteLine($"There is no drum-voice block named {name}.");
                return 1;
            }

            // a block on one line is written over several lines first: the edits below work with whole lines
            SpreadText? spread = node.CloseLine == node.Line ? SpreadText.Of(text, spec) : null;
            if (spread is not null)
            {
                text = spread.Text;
                using (SyntaxGate.Use(SyntaxGate.Enabled | SyntaxFeatures.Sections)) node = Parser.Parse(text, spec).Blocks.First(b => b.Name == name);
            }

            string? next, error;
            if (extract)
            {
                (string? song, string? file, string? why) = DrumVoiceFile.Extract(text, node, DrumVoiceFile.DefaultPath(name));
                if (song is null || file is null) { output.WriteLine(why); return 1; }
                string? written = Ample.Audio.IO.NewProjectFile.Write(project, parse.GetValue(to) ?? DrumVoiceFile.DefaultPath(name), file, DrumVoiceFile.IsPath, out error);
                if (written is null) { output.WriteLine("Nothing was extracted: " + error); return 1; }
                (next, _, error) = DrumVoiceFile.Extract(text, node, written);
                output.WriteLine($"{name}: the voices are in {written} now and the block reads that file.");
            }
            else
            {
                string relative = node.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
                if (!DrumVoiceFile.IsPath(relative)) { output.WriteLine($"{name} reads no .ampledrum file."); return 1; }
                string full;
                try
                {
                    full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), project, relative);
                }
                catch (AmpleException ex)
                {
                    output.WriteLine(ex.Message);
                    return 1;
                }

                if (!File.Exists(full) || new FileInfo(full).Length > DrumVoiceFile.MaxBytes) { output.WriteLine($"{relative} is not there or too large."); return 1; }
                (next, error) = DrumVoiceFile.Embed(text, node, File.ReadAllText(full));
                if (next is not null) output.WriteLine($"{name}: the voices of {relative} are in the song now ({relative} is still there).");
            }

            if (next is null) { output.WriteLine(error); return 1; }
            Ample.Audio.IO.ProjectText.Write(path, spread?.Back(next) ?? next);
            return 0;
        });
        return command;
    }
}
