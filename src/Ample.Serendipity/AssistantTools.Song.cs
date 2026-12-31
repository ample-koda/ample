using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The song tools of the assistant (todo R1, the web's arrangement, analyse and structured edit): <c>ample_arrangement</c> shows the timing, the blocks with their
/// parts and the connections of a song of the copy; <c>ample_analyse</c> sums it up (length, parts, what nothing reads, what has no placement, the problems);
/// <c>ample_edit</c> changes a song of the copy with a list of structured operations, all or nothing, through the same <see cref="Edits"/> the board uses, and
/// answers with the check of the result. Only songs (.amplet) of the copy; paths through <see cref="ProjectPath"/>; at most <see cref="MaxOperations"/> per call.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The most operations one edit takes.</summary>
    public const int MaxOperations = 50;

    /// <summary>The largest song the song tools read.</summary>
    public const int MaxSongBytes = 2 * 1024 * 1024;

    private static IEnumerable<JsonObject> SongTools() =>
    [
        Tool("ample_arrangement", "Show the arrangement of a song: tempo and meter, every block with its type, its parts (bar, length, name) and what feeds it.",
            ("path", "string", "The song, relative to the project, for example song.amplet.", true)),
        Tool("ample_analyse", "Sum up a song: its length in bars and seconds, the parts per block, blocks nothing reads, blocks without a placement, and the problems.",
            ("path", "string", "The song, relative to the project.", true)),
        Editing(Tool(
            "ample_edit",
            "Change a song with structured operations, all or nothing. ops is a JSON list of objects: {op:set_parameter,block,name,value,form?}, {op:add_block,type,name},"
                + " {op:remove_block,block}, {op:connect,from,output,to,input}, {op:disconnect,to,input}, {op:set_parts,block,parts:[{at,length,name,moved}]}"
                + " (moved:true on a clip you moved: it takes its notes along),"
                + " {op:set_form,block,name,form},"
                + " {op:set_tempo,tempo,at?}, {op:set_meter,top,bottom,at?} (the one in force in bar at, from 1; left out: the start of the song)."
                + " Notes and drum patterns have two forms: one line (notes 1:0:1:45:100 ..., pattern kick:x...) or expanded"
                + " (notes { note A2  at 1:0  len 1  vel 100 }, pattern { kick x... }, ample 2). An edit keeps the form the block has; give form expanded or"
                + " compact only when the user asks for the other form. "
                + Ample.Engine.Tracker.TrackerAssist.EditHelp
                + " Answers with the check of the changed song.",
            ("path", "string", "The song, or a .ampletracker file for op tracker, relative to the project.", true),
            ("ops", "array", "The operations, applied in order.", true))),
    ];

    // an editing tool is not read-only: Codex treats it as a change of its copy
    private static JsonObject Editing(JsonObject tool)
    {
        tool["annotations"] = new JsonObject { ["readOnlyHint"] = false, ["destructiveHint"] = false, ["openWorldHint"] = false };
        if (tool["inputSchema"]?["properties"]?["ops"] is JsonObject ops) ops["items"] = new JsonObject { ["type"] = "object" };
        return tool;
    }

    private string? CallSongTool(string name, JsonObject arguments) => name switch
    {
        "ample_arrangement" => Arrangement(arguments["path"]?.GetValue<string>() ?? string.Empty),
        "ample_analyse" => Analyse(arguments["path"]?.GetValue<string>() ?? string.Empty),
        "ample_edit" => Edit(arguments["path"]?.GetValue<string>() ?? string.Empty, arguments["ops"]),
        _ => null,
    };

    // a song of the copy: refused when it is private, outside, not a song, missing or too big
    private (string Full, string Text) Song(string path, bool orTracker = false)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Give the path of a song, for example song.amplet.");
        if (ProjectPath.IsPrivate(path)) throw new ArgumentException("That is the private folder of the project.");
        string full = ProjectPath.Resolve(new PhysicalFileSystem(), root, path);
        bool tracker = orTracker && Ample.Engine.Tracker.TrackerAssist.IsText(full);
        if (!tracker && !string.Equals(Path.GetExtension(full), ".amplet", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The song tools take a song (.amplet).");
        if (!File.Exists(full)) throw new ArgumentException($"There is no song '{path}' in the project.");
        if (new FileInfo(full).Length > (tracker ? AssistantWorkspace.MaxTrackerBytes : MaxSongBytes)) throw new ArgumentException("That song is too big for this tool (over 2 MB).");
        return (full, File.ReadAllText(full));
    }

    private AmpleDocument Parse(string text) => Parser.Parse(text, spec);

    // the notes of a pipeline are worked out with the files, the capabilities and the limit of the project
    private ParseOptions NoteOptions()
    {
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(root, new SystemClock(), assetRoot);
        return modules.NoteOptions();
    }

    private string Arrangement(string path)
    {
        (_, string text) = Song(path);
        AmpleDocument doc = Parse(text);
        StringBuilder answer = new();
        answer.AppendLine(Timing(doc));
        foreach (BlockNode block in doc.Blocks.Take(1000))
        {
            string parts = block.Parts.Count == 0 ? "no parts (plays through the song)" : string.Join(", ", block.Parts.Select(PartText));
            string feeds = block.Froms.Count == 0 ? string.Empty : "; from " + string.Join(", ", block.Froms.Select(f => $"{f.Block}.{f.Output} -> {f.Input}"));
            answer.AppendLine($"{block.Name} ({block.Type}{(block.Flags.Contains("disabled") ? ", disabled" : string.Empty)}): {parts}{feeds}");
        }

        return answer.ToString();
    }

    private string Analyse(string path)
    {
        (_, string text) = Song(path);
        AmpleDocument doc = Parse(text);
        int lastBar = doc.Blocks.SelectMany(b => b.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(0).Max();
        HashSet<string> read = [.. doc.Blocks.SelectMany(b => b.Froms).Select(f => f.Block)];
        string[] unread = [.. doc.Blocks.Where(b => !read.Contains(b.Name) && b.Type != "master").Select(b => b.Name)];
        string[] unplaced = [.. doc.Blocks.Where(b => b.Parts.Count == 0 && b.Type != "master").Select(b => b.Name)];
        double seconds = doc.Project is { Tempo: > 0 } p ? SongPlaces.SecondsAt(p, lastBar + 1) : 0;
        StringBuilder answer = new();
        answer.AppendLine(Timing(doc));
        answer.AppendLine($"{doc.Blocks.Count} blocks; " + string.Join(", ", doc.Blocks.GroupBy(b => b.Type).OrderByDescending(g => g.Count()).Take(20).Select(g => $"{g.Count()} {g.Key}")));
        answer.AppendLine(lastBar == 0 ? "No block has parts, so the length is what the blocks give." : $"Length: {lastBar} bars, about {seconds.ToString("0", CultureInfo.InvariantCulture)} s.");
        answer.AppendLine("Read by nothing (not the master): " + (unread.Length == 0 ? "none" : string.Join(", ", unread.Take(50))));
        answer.AppendLine("Without parts: " + (unplaced.Length == 0 ? "none" : string.Join(", ", unplaced.Take(50))));
        int errors = doc.Diagnostics.Count(d => d.Severity == Severity.Error);
        answer.AppendLine($"Problems: {errors} error(s), {doc.Diagnostics.Count - errors} other (ample_check lists them).");
        return answer.ToString();
    }

    private string Edit(string path, JsonNode? ops)
    {
        (string full, string text) = Song(path, orTracker: true);
        if (ops is not JsonArray list || list.Count == 0) throw new ArgumentException("Give ops: a list of operations.");
        if (list.Count > MaxOperations) throw new ArgumentException($"At most {MaxOperations} operations in one call.");
        string now = text;
        int index = 0;
        bool trackerFile = Ample.Engine.Tracker.TrackerAssist.IsText(full);
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(root, new SystemClock(), assetRoot);
        Ample.Engine.Tracker.TrackerAssistEdit trackers = new(TrackerFiles(), path.Replace('\\', '/'), song => modules.ParseExpanded(song, spec), CancellationToken.None);
        List<string> said = [];
        foreach (JsonNode? node in list)
        {
            index++;
            if (node is not JsonObject op) throw new ArgumentException($"Operation {index} is not an object; nothing was changed.");
            if (op["op"]?.ToString() == "tracker")
            {
                try
                {
                    now = TrackerOperation(trackers, now, op, said);
                }
                catch (Exception refused) when (refused is Ample.Core.Abstractions.AmpleException or ArgumentException or System.Text.Json.JsonException)
                {
                    throw new ArgumentException($"Operation {index} (tracker) was refused: {refused.Message} Nothing was changed.", refused);
                }

                continue;
            }

            if (trackerFile) throw new ArgumentException($"Operation {index}: a .ampletracker file only takes op tracker. Nothing was changed.");
            // clips that are moved or taken away: those that stay keep their sound, and the answer says what could not
            if (op["op"]?.ToString() == "set_parts" && op["block"] is JsonValue named && named.TryGetValue(out string? placed)
                && ClipRepeats.Rearrange(now, new SongEditContext(spec, Parse, NoteOptions), placed, Parts(op["parts"]), Taken(op["parts"])) is { } arranged)
            {
                if (!arranged.Ok) throw new ArgumentException($"Operation {index} (set_parts) was refused: {arranged.Error} Nothing was changed.");
                now = arranged.Text!;
                if (arranged.Summary is { } note) said.Add(note);
                continue;
            }

            EditResult result = Operation(Parse(now), op);
            if (!result.Ok) throw new ArgumentException($"Operation {index} ({op["op"]}) was refused: {result.Error}. Nothing was changed.");
            now = Edits.Apply(now, result.Edits);
            if (op["op"]?.GetValue<string>() == "set_parameter" && op["form"]?.GetValue<string>() is { } form)
            {
                // notes or a pattern in the form asked for; without "form" the block keeps the form it has
                EditResult shaped = BlockForms.To(Parse(now), op["block"]!.GetValue<string>(), op["name"]!.GetValue<string>(), form);
                if (!shaped.Ok) throw new ArgumentException($"Operation {index} (set_parameter) was refused: {shaped.Error}. Nothing was changed.");
                now = Edits.Apply(now, shaped.Edits);
            }
        }

        // written again through the resolve right before the write (the place cannot have turned into a link in between)
        string target = ProjectPath.Resolve(new PhysicalFileSystem(), root, path);
        if (!string.Equals(target, full, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The song moved while it was edited; nothing was changed.");
        // the samples and the tracker files that a block plays first, the text that the call names last
        WriteTracker(trackers.Sounds, trackers.Texts);
        Ample.Audio.IO.ProjectText.Write(target, now);
        string done = $"Applied {list.Count} operation(s) to {path}.\n" + (said.Count > 0 ? string.Join('\n', said) + "\n" : string.Empty) + Check(path);
        return trackers.Texts.Keys.Aggregate(done, (answer, changed) => answer + "\n" + Check(changed));
    }

    private EditResult Operation(AmpleDocument doc, JsonObject op)
    {
        string Arg(string name) => op[name]?.GetValue<string>() ?? throw new ArgumentException($"The operation {op["op"]} needs '{name}'.");
        return (op["op"]?.GetValue<string>() ?? string.Empty) switch
        {
            "set_parameter" => Edits.SetParameter(doc, Arg("block"), Arg("name"), Arg("value")),
            "set_form" => BlockForms.To(doc, Arg("block"), Arg("name"), Arg("form")),
            "add_block" => Edits.AddBlock(doc, spec, Arg("type"), Arg("name"), starter: true),
            "remove_block" => Edits.RemoveBlock(doc, Arg("block")),
            "connect" => Edits.Connect(doc, spec, Arg("from"), Arg("output"), Arg("to"), Arg("input")),
            "disconnect" => Edits.Disconnect(doc, Arg("to"), Arg("input")),
            "set_parts" => Edits.SetParts(doc, Arg("block"), Parts(op["parts"])),
            "set_tempo" => Ample.Language.TimelineEdits.TempoAt(doc, spec, FromBar(op), Number(op, "tempo")),
            "set_meter" => Ample.Language.TimelineEdits.MeterAt(doc, spec, FromBar(op), Whole(op, "top"), Whole(op, "bottom")),
            string other => throw new ArgumentException($"There is no operation '{other}'."),
        };
    }

    private static double FromBar(JsonObject op) => op["at"] is null ? 1
        : Number(op, "at") is >= 1 and <= TimelineEdits.MaxBar and var bar ? bar
        : throw new ArgumentException($"'at' is a bar from 1 to {TimelineEdits.MaxBar}.");

    private static double Number(JsonObject op, string name) => op[name] is JsonValue value && value.TryGetValue(out double number) && double.IsFinite(number)
        ? number : throw new ArgumentException($"The operation {op["op"]} needs '{name}' as a number.");

    private static int Whole(JsonObject op, string name) => Number(op, name) is >= 1 and <= 1000 and var number && number == Math.Floor(number)
        ? (int)number : throw new ArgumentException($"The operation {op["op"]} needs '{name}' as a whole number.");

    // parts from the JSON of an operation: whole bars from 1, a length of at least 1, a name of plain text; numbers are read with TryGetValue, never parsed from text
    // the parts that say that they were moved
    private static HashSet<int> Taken(JsonNode? node) =>
        [.. ((JsonArray)node!).Index().Where(p => p.Item is JsonObject part && part["moved"] is JsonValue moved && moved.TryGetValue(out bool yes) && yes).Select(p => p.Index)];

    private static List<Part> Parts(JsonNode? node)
    {
        if (node is not JsonArray list || list.Count == 0 || list.Count > 64) throw new ArgumentException("parts must be a list of 1 to 64 objects {at, length, name}.");
        List<Part> parts = [];
        foreach (JsonNode? item in list)
        {
            if (item is not JsonObject part || part["at"] is not JsonValue at || !at.TryGetValue(out int start) || part["length"] is not JsonValue size
                || !size.TryGetValue(out int length) || start < 1 || length < 1 || start > TimelineEdits.MaxBar || length > TimelineEdits.MaxBar)
            {
                throw new ArgumentException($"A part needs a whole 'at' and 'length' from 1 to {TimelineEdits.MaxBar}.");
            }

            string name = part["name"]?.GetValue<string>() ?? string.Empty;
            if (name.Length > 40 || name.Any(c => char.IsControl(c) || c == '"')) throw new ArgumentException("A part name is plain text of at most 40 characters.");
            parts.Add(new Part(start, length, name));
        }

        return parts;
    }

    private static string Timing(AmpleDocument doc) => doc.Project is { } p
        ? $"Tempo {p.Tempo.ToString("0.##", CultureInfo.InvariantCulture)} BPM, meter {p.MeterNumerator}/{p.MeterDenominator}."
            + (SongPlaces.Changes(p) ? " Later: " + string.Join("; ", p.Timeline!.Entries) + "." : string.Empty)
        : "The song has no composition line.";

    private static string PartText(Part p) => $"bar {p.At} for {p.Length}" + (p.Name.Length > 0 ? $" as {p.Name}" : string.Empty);
}
