using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Modules;
using Ample.Engine.Tracker;

namespace Ample.Serendipity;

/// <summary>
/// The tracker tools of the assistant in the Studio, the same ones as in the web (<see cref="TrackerAssist"/>): <c>ample_tracker</c> looks at a part of a tracker,
/// <c>ample_import_tracker</c> makes a tracker block of a module of the project, and the operation <c>tracker</c> of <c>ample_edit</c> changes rows. Everything is written in the copy
/// only; the samples and modules, which the copy does not have, are read from the project.
/// </summary>
public sealed partial class AssistantTools
{
    private static IEnumerable<JsonObject> TrackerTools() =>
    [
        Tool("ample_tracker", TrackerAssist.ReadHelp,
            ("path", "string", "The song, the .ampletracker text or the module, relative to the project.", true),
            ("block", "string", "The tracker block of the song.", false),
            ("what", "string", string.Join(", ", TrackerAssist.Subjects) + ".", false),
            ("pattern", "integer", "The pattern, from 0.", false), ("row", "integer", "The first row, from 0.", false), ("channel", "integer", "The first channel, from 1.", false),
            ("number", "integer", "The instrument or sample, from 1.", false), ("letter", "string", "One effect letter.", false),
            ("page", "integer", "The page of the timeline, from 0.", false), ("target", "string", "mod, s3m, xm, it or mptm, for what=losses.", false)),
        Editing(Tool("ample_import_tracker", TrackerAssist.ImportHelp,
            ("path", "string", "The song that gets the block (.amplet). Not needed for inspect.", false),
            ("source", "string", "The module in the project.", true), ("mode", "string", "original, edit, tracks or inspect.", false),
            ("subsong", "string", "A number from 1, or all.", false), ("lanes", "string", "none, channels or instruments.", false),
            ("take_tempo", "boolean", "The song gets the tempo of the module.", false), ("inline", "boolean", "For edit: the text stands in the song.", false))),
    ];

    private string? CallTrackerTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        return name switch
        {
            "ample_tracker" => ReadTracker(Arg),
            "ample_import_tracker" => ImportTracker(Arg),
            _ => null,
        };
    }

    // the copy first, then the project: a copy has no samples and no modules
    private BuildFiles TrackerFiles() => assetRoot is null ? BuildFiles.Of(root, null) : BuildFiles.Layered(root, assetRoot, null);

    private string ReadTracker(Func<string, string> argument)
    {
        if (string.IsNullOrWhiteSpace(argument("path")) || ProjectPath.IsPrivate(argument("path"))) throw new ArgumentException("Give the path of a song or a tracker file.");
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock(), assetRoot);
        return TrackerAssist.Read(TrackerFiles(), argument, text => modules.ParseExpanded(text, spec), CancellationToken.None).ToJsonString();
    }

    private string ImportTracker(Func<string, string> argument)
    {
        string song = argument("path").Replace('\\', '/');
        if (ProjectPath.IsPrivate(song) || ProjectPath.IsPrivate(argument("source"))) throw new ArgumentException("That is the private folder of the project.");
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock(), assetRoot);
        TrackerImporter importer = new(text => modules.ParseExpanded(text, spec), spec);
        (string? text, IReadOnlyList<(string Path, byte[] Bytes)> files, JsonObject answer) = TrackerAssist.Import(
            TrackerFiles(), argument, importer, FreeForTracker, CancellationToken.None);
        if (text is null) return answer.ToJsonString();   // inspect
        WriteTracker(files, new Dictionary<string, string> { [song] = text });
        answer["path"] = song;
        StringBuilder check = new(Check(song));
        foreach ((string path, _) in files.Where(f => TrackerAssist.IsText(f.Path))) check.Append('\n').Append(Check(path));
        answer["check"] = check.ToString();
        return answer.ToJsonString();
    }

    // a name that neither the copy nor the project has
    private string? FreeForTracker(string wanted)
    {
        List<string> taken = [];
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (TrackerNewFiles.Free(root, wanted, taken) is not { } name) return null;
            if (assetRoot is null || TrackerNewFiles.Free(assetRoot, name) == name) return name;
            taken.Add(name);
        }

        return null;
    }

    // the samples first, then the texts that name them; a text that cannot be written takes the samples away again
    private void WriteTracker(IReadOnlyList<(string Path, byte[] Bytes)> files, IReadOnlyDictionary<string, string> texts)
    {
        Dictionary<string, string> places = texts.ToDictionary(t => InCopy(t.Key), t => t.Value, StringComparer.OrdinalIgnoreCase);   // refused before anything is written
        foreach ((string path, _) in files) InCopy(path);
        if (files.Count > 0 && TrackerNewFiles.Write(root, files) is { } problem) throw new InvalidOperationException(problem);
        try
        {
            foreach ((string place, string text) in places)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                File.WriteAllText(place, text, new UTF8Encoding(false));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TrackerNewFiles.Forget(root, files);
            throw;
        }
    }

    private static string TrackerOperation(TrackerAssistEdit trackers, string text, JsonObject op, List<string> said)
    {
        if (op["commands"] is not JsonArray commands)
            throw new ArgumentException("op tracker needs commands: a list like [{\"op\":\"set-many\",\"cells\":[{\"pattern\":0,\"row\":4,\"channel\":1,\"text\":\"C-5 01\"}]}].");
        using JsonDocument list = JsonDocument.Parse(commands.ToJsonString());
        return trackers.Apply(text, op["block"]?.ToString() ?? string.Empty, op["file"]?.ToString() ?? string.Empty, list.RootElement, said);
    }

    private string CheckTracker(string path)
    {
        IReadOnlyDictionary<string, string> problems = TrackerAssist.Problems(TrackerFiles(), path.Replace('\\', '/'), null, CancellationToken.None);
        if (problems.Count == 0) return $"{path}: no problems.";
        int errors = problems.Keys.Count(k => k.StartsWith("error", StringComparison.Ordinal));
        return $"{path}: {errors} error(s), {problems.Count - errors} other problem(s).\n" + string.Join('\n', problems.Values.Take(200)) + "\n";
    }
}
