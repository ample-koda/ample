using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Cli;

/// <summary>The tracker commands that write files.</summary>
internal static partial class TrackerCommands
{
    private const int SongRate = 44_100;

    private static Command Import(TextWriter output)
    {
        Argument<string> file = new("module") { Description = "The module (.mod, .nst, .m15, .stk, .wow, .s3m, .xm, .it, .mptm)." };
        Option<string?> into = new("--into") { Description = "The song that gets it (default: a new song with the name of the module in this folder)." };
        Option<string?> mode = new("--mode") { Description = "original (plays the file as it is), edit (as text you can change) or tracks (as clips and samplers)." };
        Option<string?> subsong = new("--subsong") { Description = "The order list, from 1, or all: a block for each (default: the first)." };
        Option<string?> lanes = new("--lanes") { Description = "Outputs of the block: none, channels or instruments (at most 8)." };
        Option<bool> tempo = new("--take-tempo") { Description = "Give the song the tempo and the meter of the module (a new song always gets them)." };
        Option<bool> inline = new("--inline") { Description = "With --mode edit: put the text in the song instead of in a file." };
        Option<bool> flac = new("--flac") { Description = "With --mode edit: write the samples as FLAC (needs ffmpeg)." };
        Option<string?> root = Root();
        Command command = new("import", "Takes a module into a song. New files only: nothing is written over.") { file, into, mode, subsong, lanes, tempo, inline, flac, root };
        command.SetAction((parse, token) => SayAsync(output, async () =>
        {
            string full = Path.GetFullPath(parse.GetValue(file)!);
            if (!File.Exists(full)) throw new AmpleException("AMP5458", $"File not found: {parse.GetValue(file)}");
            if (IsText(full) || IsSong(full)) throw new AmpleException("AMP5458", "Only a module is taken in. Name an .ampletracker file in a tracker block: file <path>.");
            TrackerImportOptions options = TrackerImportOptions.Read(
                parse.GetValue(mode), parse.GetValue(subsong), parse.GetValue(lanes), parse.GetValue(tempo), parse.GetValue(inline), out string? wrong)
                ?? throw new AmpleException("AMP5458", wrong!);
            if (options.Mode == TrackerImportMode.Inspect) throw new AmpleException("AMP5458", "To look at a module without taking it in: ample tracker info.");
            string wanted = parse.GetValue(into) ?? TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(full)) + ".amplet";
            if (!IsSong(wanted)) throw new AmpleException("AMP5458", "--into is a song (.amplet).");
            Place song = At(wanted);
            string? before = File.Exists(song.Full) ? ReadText(song.Full) : null;
            if (before is not null && parse.GetValue(into) is null) throw new AmpleException("AMP5243", $"There is already a song {wanted}. Name it with --into to add the module to it.");
            string inside = Path.GetRelativePath(song.Root, full).Replace('\\', '/');
            bool within = !inside.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(inside) && !ProjectPath.IsPrivate(inside);
            (TrackerImportSource source, _) = TrackerFacts.Read(Path.GetFileName(full), within ? inside : null, ReadModule(full), token);
            TrackerImportResult made = new TrackerImporter(song.Read, SpecNow()).Import(source, options, before, Free(song.Root), token);
            if (made.Problem is { } problem) throw new AmpleException("AMP5810", problem);
            if (parse.GetValue(flac)) made = await Ample.Plugins.TrackerFlac.ShrinkAsync(made, token);
            string text = made.Song ?? throw new AmpleException("AMP5810", "The import made no song.");
            SaveAll(song.Root, made.Files, song.Full, before, text);
            output.WriteLine($"{wanted}: {(before is null ? "new song with " : "added ")}{string.Join(", ", made.Blocks)}");
            foreach ((string path, _) in made.Files) output.WriteLine($"wrote {path}");
            foreach (string lost in made.Lost) output.WriteLine($"lost: {lost}");
            return 0;
        }));
        return command;
    }

    private static byte[] ReadModule(string full)
    {
        if (new FileInfo(full).Length > TrackerLimits.Default.MaxFileBytes) throw new AmpleException("AMP5814", $"{Path.GetFileName(full)} is too large.");
        return File.ReadAllBytes(full);
    }

    private static Command Export(TextWriter output)
    {
        Argument<string> file = Music("file");
        Option<string?> block = Block(), root = Root();
        Option<string?> to = new("--to") { Description = "mod, s3m, xm, it, mptm, original (the module file itself) or ampletracker (text and samples)." };
        Option<string?> outFile = new("--out") { Description = "The file to write." };
        Option<bool> accept = new("--accept-losses") { Description = "Write the file although the format cannot hold everything; look with --plan first." };
        Option<bool> plan = new("--plan") { Description = "Only list what the format cannot hold; nothing is written." };
        Option<bool> json = AsJson(), force = Force();
        Option<int?> subsong = Subsong();
        Command command = new("export", "Writes a module for other programs. Exit code 2 when something would be lost and --accept-losses is not given.")
        {
            file, block, to, outFile, accept, plan, json, force, subsong, root,
        };
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            string target = parse.GetValue(to) ?? throw new AmpleException("AMP5458", $"Name the format with --to: {string.Join(", ", TrackerExporter.Targets.Select(t => t.Id))}.");
            string? name = parse.GetValue(outFile);
            bool only = parse.GetValue(plan);
            if (name is null && !only) throw new AmpleException("AMP5458", "Name the file with --out, or look at the losses with --plan.");
            (Place place, TrackerTarget music) = Open(parse.GetValue(file)!, parse.GetValue(block), token);
            int number = parse.GetValue(subsong) ?? 1;
            if (number < 1 || number > Math.Max(1, music.Module.Sequences.Length)) throw new AmpleException("AMP5458", $"There is no subsong {N(number)}.");
            TrackerExportPlan made = TrackerExporter.Plan(music.Loaded, name ?? music.Path, target, number, token);
            if (parse.GetValue(json)) output.WriteLine(JsonSerializer.Serialize(TrackerReport.Losses(made), Json));
            else
            {
                foreach (string refusal in made.Refusals) output.WriteLine($"refused: {TrackerReport.Clean(refusal)}");
                foreach (TrackerLoss loss in made.Losses) output.WriteLine($"lost: {TrackerExporter.Line(loss)}");
                if (only && made.Losses.Count == 0 && made.Refusals.Count == 0) output.WriteLine("Nothing is lost.");
            }

            if (made.Refusals.Count > 0) return 1;
            if (only) return 0;
            if (made.Losses.Count > 0 && !parse.GetValue(accept))
            {
                if (!parse.GetValue(json)) output.WriteLine($"This export loses {TrackerExporter.Count(made)}. Give --accept-losses to write it (AMP7122).");
                return LossesNotAccepted;
            }

            IReadOnlyList<(string Path, byte[] Bytes)> files = TrackerExporter.Write(music.Loaded, made, made.PlanId, number, token);
            string folder = Path.GetDirectoryName(Path.GetFullPath(name!))!;
            List<(string Full, byte[] Bytes)> all = [];
            for (int i = 0; i < files.Count; i++)
            {
                // the first is the file that was asked for; the samples of a text lie in the folder that the text names
                string at = i == 0 ? name! : TrackerSampleAt(folder, files[i].Path);
                all.Add((NewFile(place, music, at, parse.GetValue(force)), files[i].Bytes));
            }

            foreach ((string full, byte[] bytes) in all.Skip(1).Append(all[0])) Save(full, bytes);
            string more = all.Count > 1 ? $", and {N(all.Count - 1)} samples" : string.Empty;
            if (!parse.GetValue(json)) output.WriteLine($"{name}: {all[0].Bytes.Length.ToString(CultureInfo.InvariantCulture)} bytes{more}");
            return 0;
        })));
        return command;
    }

    // a path that the exporter made from the names of a module: it stays in the folder of the text
    private static string TrackerSampleAt(string folder, string path)
    {
        string safe = TrackerPaths.Beside(string.Empty, path) ?? throw new AmpleException("AMP5201", $"\"{path}\" is not a path in this folder.");
        // security-ok: Beside refuses an absolute path, a drive and every way out of the folder
        return Path.Combine([folder, .. safe.Split('/')]);
    }

    private static Command Render(TextWriter output)
    {
        Argument<string> file = Music("module");
        Option<string?> block = Block(), root = Root();
        Option<string?> outFile = new("--out") { Description = "The sound file: .wav, .mp3 or .flac. The last two need ffmpeg, and an mp3 has at most 48000 frames per second." };
        Option<int?> subsong = Subsong();
        Option<int?> repeats = new("--repeats") { Description = "How many times more it plays after the first time, 0 to 99." };
        Option<string?> profile = new("--profile") { Description = "The program it is played as (default: what the file says)." };
        Option<string?> interpolation = new("--interpolation") { Description = "song, none, linear, cubic, sinc8, amiga500 or amiga1200." };
        Option<string?> ticks = new("--ticks") { Description = "exact, or openmpt: as long as in OpenMPT, which cuts every tick to whole frames (default: what the block says, else exact)." };
        Option<bool> exact = new("--exact")
        {
            Description = "The render is as long as the module, to the frame, instead of whole bars. A .wav keeps that length and every sample. An .mp3 can add padding at its start and end, "
                + "and a .flac has at most 24 bits, so a float render is rounded.",
        };
        Option<string?> stems = new("--stems") { Description = "Write a .wav file per channel into this folder." };
        Option<string> by = new("--stems-by") { Description = "What the stems are: channels or instruments.", DefaultValueFactory = _ => "channels" };
        Option<int> rate = new("--rate") { Description = "Frames per second. Another rate than 44100 is rendered by the core directly.", DefaultValueFactory = _ => SongRate };
        Option<string> bits = new("--bits") { Description = "16 or float.", DefaultValueFactory = _ => "float" };
        Command command = new("render", "Writes the sound of a module, as a song with only that module plays it.")
        {
            file, block, outFile, subsong, repeats, profile, interpolation, ticks, exact, stems, by, rate, bits, root,
        };
        command.SetAction((parse, token) => SayAsync(output, async () =>
        {
            int hertz = RateOf(parse.GetValue(rate));
            bool floats = parse.GetValue(bits) switch { "float" => true, "16" => false, _ => throw new AmpleException("AMP5458", "--bits is 16 or float.") };
            TrackerStems parts = parse.GetValue(stems) is null ? TrackerStems.None : parse.GetValue(by) switch
            {
                "channels" => TrackerStems.Channels,
                "instruments" => TrackerStems.Instruments,
                _ => throw new AmpleException("AMP5458", "--stems-by is channels or instruments."),
            };
            string? to = parse.GetValue(outFile);
            if (to is null && parts == TrackerStems.None) throw new AmpleException("AMP5458", "Name the file with --out, or a folder with --stems.");
            (Place place, TrackerTarget opened) = Open(parse.GetValue(file)!, parse.GetValue(block), token);
            TrackerTarget target = WithSubsong(opened, parse.GetValue(subsong));
            List<(string Name, string Value)> said = [];
            if (parse.GetValue(repeats) is { } more) said.Add(("repeats", more is >= 0 and <= 99 ? N(more) : throw new AmpleException("AMP5458", "--repeats is a number from 0 to 99.")));
            if (parse.GetValue(profile) is { } heard) said.Add(("profile", AWord(heard, "--profile")));
            if (parse.GetValue(interpolation) is { } how) said.Add(("interpolation", AWord(how, "--interpolation")));
            if (parse.GetValue(ticks) is { } tick) said.Add(("ticks", tick is "exact" or "openmpt" ? tick : throw new AmpleException("AMP5458", "--ticks is exact or openmpt.")));
            target = target with { Block = With(target.Block, said) };
            _ = TrackerReport.PlanOf(target, hertz, token);   // a wrong setting is said here, before anything is written
            foreach (TrackerMissingSample missing in target.Loaded.Missing) output.WriteLine($"missing: {TrackerReport.Clean(missing.Sentence)}");
            string? wav = to is null ? null : NewFile(place, target, to, force: true);
            if (wav is not null)
            {
                if (!AudioFile.IsEncoded(wav) && !wav.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) throw new AmpleException("AMP5458", "The sound is a .wav, .mp3 or .flac file.");
                AudioFile.CheckEncoder(wav, hertz);   // said before the work, not after it
            }

            bool core = IsSong(place.Path) || parse.GetValue(exact) || hertz != SongRate || parts != TrackerStems.None;
            if (parts != TrackerStems.None) WriteStems(output, place, target, hertz, parts, parse.GetValue(stems)!, parse.GetValue(exact), floats, token);
            if (wav is null) return 0;
            if (!core) return await RenderSongAsync(output, place, target, floats, wav, token);
            BlockClock clock = ClockFor(target, hertz, token);
            TrackerAudioResult made = WriteOne(place, target, clock, new TrackerAudioOptions(TrackerStems.None, !parse.GetValue(exact), floats), wav, token);
            output.WriteLine($"rendered by the core: {made.Frames.ToString(CultureInfo.InvariantCulture)} frames at {N(made.Rate)} Hz; written to {to}");
            foreach (string warning in made.Warnings) output.WriteLine("warning: " + TrackerReport.Clean(warning));
            return 0;
        }));
        return command;
    }

    private static void WriteStems(
        TextWriter output, Place place, TrackerTarget target, int rate, TrackerStems parts, string folder, bool exact, bool floats, CancellationToken token)
    {
        string full = Path.GetFullPath(folder);
        Directory.CreateDirectory(full);
        TrackerAudioOptions options = new(parts, !exact, floats);
        // the names are made of letters, digits, spaces and lines only (TrackerNewFiles.SafeStem)
        TrackerAudioResult made = WriteSound(place, target, ClockFor(target, rate, token), options, name => Path.Combine(full, name), token);
        foreach (string name in made.Names) output.WriteLine($"wrote {Path.Combine(folder, name)}");
        output.WriteLine($"rendered by the core: {N(made.Names.Count)} stems of {made.Frames.ToString(CultureInfo.InvariantCulture)} frames at {N(made.Rate)} Hz");
        foreach (string warning in made.Warnings) output.WriteLine("warning: " + TrackerReport.Clean(warning));
    }

    // the mix: a wav as it is made, an mp3 or a flac from a wav in a folder of its own that never stays
    private static TrackerAudioResult WriteOne(Place place, TrackerTarget target, BlockClock clock, TrackerAudioOptions options, string file, CancellationToken token)
    {
        if (!AudioFile.IsEncoded(file)) return WriteSound(place, target, clock, options, _ => file, token);
        DirectoryInfo stage = Directory.CreateTempSubdirectory("ample-tracker-encode-");
        try
        {
            string wav = Path.Combine(stage.FullName, "sound.wav");
            TrackerAudioResult made = WriteSound(place, target, clock, options, _ => wav, token);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AudioFile.EncodeTo(wav, file, token);
            return made;
        }
        finally
        {
            stage.Delete(recursive: true);
        }
    }

    // every file is written under another name first, so a render that stops leaves nothing that looks finished
    private static TrackerAudioResult WriteSound(
        Place place, TrackerTarget target, BlockClock clock, TrackerAudioOptions options, Func<string, string> fileOf, CancellationToken token)
    {
        List<(string Temp, string Full)> files = [];
        try
        {
            TrackerAudioResult made = TrackerAudio.Write(place.Files, target.Block, clock, options, name =>
            {
                string full = fileOf(name);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                FileStream stream = AtomicFile.CreateTemp(full, out string temp);
                files.Add((temp, full));
                return stream;
            }, null, token);
            foreach ((string temp, string full) in files) AtomicFile.MoveOrDelete(temp, full, overwrite: true);
            return made;
        }
        catch
        {
            foreach ((string temp, _) in files) AtomicFile.TryDelete(temp);
            throw;
        }
    }

    // a module by itself counts its bars at its own tempo, as the song does that an import makes
    private static BlockClock ClockFor(TrackerTarget target, int rate, CancellationToken token)
    {
        BlockClock song = TrackerAudio.ClockOf(target.Block, rate);
        if (target.InSong || target.Block.NoteContext is not null) return song;
        if (TrackerSongTimeline.Of(target.Module, SubsongOf(target), SpecNow().MinTempo, SpecNow().MaxTempo, token) is not { } own) return song;
        SongClock clock = SongClock.Of(own.Line(null), rate);
        return song with
        {
            BeatsPerBar = 4.0 * own.Meter.Top / own.Meter.Bottom,
            TempoMilli = (long)Math.Round(own.Tempo * 1000),
            SamplesPerBar = clock.BarFrames(1),
            Song = clock.IsConstant ? null : clock,
        };
    }

    private static int SubsongOf(TrackerTarget target) => TrackerReport.PlanOf(target, SongRate, CancellationToken.None).Options.Sequence + 1;

    // a song with one block in a folder of its own, built as every song is
    private static async Task<int> RenderSongAsync(TextWriter output, Place place, TrackerTarget target, bool floats, string wav, CancellationToken token)
    {
        string head = TrackerImporter.NewSong(target.Module.Title).Split('\n')[0];
        List<string> lost = [];
        (string timed, string? problem) = new TrackerImporter(place.Read, SpecNow()).WithTempo(head, target.Module, SubsongOf(target), lost, token);
        if (problem is not null) throw new AmpleException("AMP5810", problem);
        foreach (string one in lost) output.WriteLine("warning: " + TrackerReport.Clean(one));
        // the composition line, and below it the later tempos when there are many
        string[] lines = timed.Split('\n');
        if (!floats && CompositionLine.Read(lines[0].Trim()) is { } parts) lines[0] = CompositionLine.Format(parts with { Takes = "16" });
        string line = string.Join('\n', lines);
        string settings = string.Concat(target.Block.Parameters.Select(p => $"  {p.Name} {p.Value}\n"));
        string name = Edits.Quote(target.Block.Name);
        string song = $"{line}\n\ntracker {name} {{\n{settings}}}\n\nmaster out {{\n  from {name}.audio -> audio\n}}\n";
        DirectoryInfo stage = Directory.CreateTempSubdirectory("ample-tracker-render-");
        try
        {
            foreach (TrackerFile file in target.Loaded.Files)
            {
                string at = TrackerSampleAt(stage.FullName, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                File.Copy(file.Full, at, overwrite: true);
            }

            // a text that was read as a document is not in the list of the files it read
            if (TrackerFiles.Value(target.Block, "file") is { Length: > 0 } main && !target.Loaded.Files.Any(f => f.Path == main))
            {
                string at = TrackerSampleAt(stage.FullName, main);
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                File.Copy(EngineFiles.Resolve(place.Root, main), at, overwrite: true);
            }

            string path = Path.Combine(stage.FullName, "render.amplet");
            await File.WriteAllTextAsync(path, song, token);
            return await BuildCommands.RenderAsync(output, path, stage.FullName, wav, token);
        }
        finally
        {
            stage.Delete(recursive: true);
        }
    }

    private static BlockNode With(BlockNode block, List<(string Name, string Value)> values) => values.Count == 0 ? block : AmpleVersions.WithParameters(
        block, [.. block.Parameters.Where(p => values.All(v => v.Name != p.Name)), .. values.Select(v => new Parameter(v.Name, v.Value, block.Line))]);

    private static string AWord(string value, string option) => value.Length is > 0 and <= 60 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
        ? value
        : throw new AmpleException("AMP5458", $"{option} is one word.");

    private static Command Extract(TextWriter output)
    {
        Option<string?> to = new("--to") { Description = "The new file (default: trackers/<block>.ampletracker in the project)." };
        return Move(output, "extract", "Moves the music that a block keeps in the song to a file of its own.", to, (moves, song, block, _) => moves.Extract(song, block));
    }

    private static Command Embed(TextWriter output) =>
        Move(output, "embed", "Takes the music that a block plays from a file into the song. The file stays.", null, (moves, song, block, token) => moves.Embed(song, block, token));

    private static Command Move(
        TextWriter output, string name, string description, Option<string?>? to, Func<TrackerMusicMoves, string, string, CancellationToken, TrackerSongAction> work)
    {
        Argument<string> file = new("song") { Description = "The .amplet song file." };
        Argument<string> block = new("block") { Description = "The tracker block." };
        Option<string?> root = Root();
        Command command = new(name, description) { file, block, root };
        if (to is not null) command.Options.Add(to);
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            Place place = At(parse.GetValue(file)!);
            if (!IsSong(place.Path)) throw new AmpleException("AMP5458", "Name a song (.amplet).");
            string before = ReadText(place.Full);
            Func<string, string?> free = Free(place.Root);
            if (to is not null && parse.GetValue(to) is { } wanted)
            {
                if (!IsText(wanted)) throw new AmpleException("AMP5458", "--to is an .ampletracker file.");
                Place there = At(wanted, place.Root);   // AMP5201 when it is not in the project of the song
                if (File.Exists(there.Full)) throw new AmpleException("AMP5243", $"There is already a file {wanted} (AMP7121).");
                free = _ => there.Path;
            }

            TrackerSongAction made = work(new TrackerMusicMoves(place.Files, place.Read, SpecNow(), free), before, parse.GetValue(block)!, token);
            if (made.Song is not { } after) throw new AmpleException("AMP5458", made.Problem ?? "Nothing is changed.");
            SaveAll(place.Root, made.Files, place.Full, before, after);
            output.WriteLine($"{place.Path}: {parse.GetValue(block)} {(to is null ? "keeps its music in the song now" : "plays its own file now")}");
            foreach ((string path, _) in made.Files) output.WriteLine($"wrote {path}");
            foreach (string lost in made.Lost) output.WriteLine($"lost: {lost}");
            return 0;
        })));
        return command;
    }

    private static Command Set(TextWriter output)
    {
        Argument<string> file = Music("file");
        Option<string?> block = Block(), root = Root();
        Option<string[]> cell = new("--cell")
        {
            Description = "A place and what stands there: pattern:row:channel \"C-5 07 v40 G04\". Repeatable.",
            AllowMultipleArgumentsPerToken = true,
        };
        Option<string[]> edit = new("--command")
        {
            Description = "Any edit as JSON: {\"op\": \"order-insert\", \"order\": 1, \"pattern\": 0}. Repeatable; all are done or none.",
            AllowMultipleArgumentsPerToken = false,
        };
        Command command = new("set", "Changes the text of a tracker: cells, or any edit of the editors. Everything else in the file stays as it is.") { file, block, cell, edit, root };
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            List<TrackerEditCommand> commands = [];
            if (parse.GetValue(cell) is { Length: > 0 } cells) commands.Add(CellsOf(cells));
            if (parse.GetValue(edit) is { Length: > 0 } edits)
            {
                try
                {
                    using JsonDocument all = JsonDocument.Parse("[" + string.Join(',', edits) + "]");
                    commands.AddRange(TrackerBatch.Read(all.RootElement));
                }
                catch (JsonException ex)
                {
                    throw new AmpleException("AMP5458", "--command is not JSON: " + ex.Message);
                }
            }

            if (commands.Count == 0) throw new AmpleException("AMP5458", "Give at least one --cell or --command.");
            (Place place, TrackerTarget target) = Open(parse.GetValue(file)!, parse.GetValue(block), token);
            if (!target.Document.IsText) throw new AmpleException("AMP5458", $"{target.Path} is a module, not a text. Make it a text first: ample tracker import --mode edit (AMP7123).");
            string before = target.Document.Host;
            TrackerBatchResult made = TrackerBatch.Apply(place.Files, target, commands, place.Read, token);
            // a block that plays a text file changes that file, not the song
            string full = target.InSong ? place.Full : ProjectPath.Resolve(new PhysicalFileSystem(), place.Root, target.Path);
            if (string.Equals(before, made.Text, StringComparison.Ordinal)) output.WriteLine($"{target.Path}: nothing changed");
            else
            {
                SaveAll(place.Root, made.Files, full, before, made.Text);
                output.WriteLine($"{target.Path}: changed");
            }

            foreach ((string path, _) in made.Files) output.WriteLine($"wrote {path}");
            foreach (string said in made.Said) output.WriteLine(TrackerReport.Clean(said));
            return 0;
        })));
        return command;
    }

    // pairs of a place and a cell, as they stand on the command line
    private static TrackerEditCommand.SetMany CellsOf(string[] words)
    {
        if (words.Length % 2 != 0) throw new AmpleException("AMP5458", "--cell takes two words: pattern:row:channel and the cell in quotes.");
        List<TrackerCellText> cells = [];
        for (int i = 0; i < words.Length; i += 2)
        {
            string[] at = words[i].Split(':');
            int[] numbers = [.. at.Select(a => int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1)];
            if (numbers.Length != 3 || numbers.Any(n => n < 0)) throw new AmpleException("AMP5458", $"\"{words[i]}\" is not pattern:row:channel, for example 3:12:2.");
            cells.Add(new TrackerCellText(numbers[0], numbers[1], numbers[2], words[i + 1]));
        }

        return new TrackerEditCommand.SetMany([.. cells]);
    }
}
