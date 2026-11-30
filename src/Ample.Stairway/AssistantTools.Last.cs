using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using Ample.Audio.IO;
using Ample.Engine.Modules;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Stairway;

/// <summary>
/// The last of the web assistant's tools: the component library, one revision in detail, a search in AMPLE Redux, listening and analysing under their web names, several
/// variants at once, a download after a yes and a copy of a project asset after a yes.
/// </summary>
public sealed partial class AssistantTools
{
    private static readonly string[] DownloadExtensions = [".wav", ".mp3", ".ogg", ".flac", ".aif", ".aiff", ".txt", ".md", ".json", ".csv", ".xml", ".musicxml", ".sfz"];

    /// <summary>Asks the person about a download or a copy (the tests answer themselves).</summary>
    public Func<string, bool> ConfirmFetch { get; set; } = question => MessageBox.Show(
        question,
        "AMPLE: allow the assistant?",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No,
        MessageBoxOptions.DefaultDesktopOnly) == MessageBoxResult.Yes;

    private static IEnumerable<JsonObject> LastTools() =>
    [
        Tool("ample_component_library", "Every component of every .amplec file of your copy, also ones no song imports yet: the import line and the description.",
            ("query", "string", "Words to look for.", false)),
        Tool("ample_revision", "One saved point of the project: the files it changed, or with path the changed lines of that file.",
            ("id", "string", "The start of its id (see ample_revisions).", true), ("path", "string", "A file.", false)),
        Tool("ample_redux_search", "Search AMPLE Redux, the project's record of changes, newest first.",
            ("text", "string", "A file, block or word.", false), ("count", "string", "How many (30).", false)),
        Editing(Tool("ample_listen", "Measure a block of your song (or the master): loudness, peaks, brightness, key, tempo.",
            ("path", "string", "The song.", true), ("block", "string", "A block.", false))),
        Editing(Tool("ample_analyze", "The same measurement, under the web's name.", ("path", "string", "The song.", true), ("block", "string", "A block.", false))),
        Editing(Tool("ample_offer_variants", "Let the person compare 2 to 6 variants: each block gets its own play button.",
            ("path", "string", "The song.", true), ("blocks", "array", "The block of each variant.", true))),
        Editing(Tool("ample_fetch_url", "Download an audio or text file from the web into assets/web of your copy. The person is asked every time.",
            ("url", "string", "The address of the file.", true))),
        Editing(Tool("ample_request_asset", "Ask for a copy of a non-text file of the project (a picture, a recording) next to your copy. The person is asked.",
            ("path", "string", "The file, relative to the project.", true))),
    ];

    private string? CallLastTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        return name switch
        {
            "ample_component_library" => ComponentLibrary(Arg("query")),
            "ample_revision" => Revision(Arg("id"), Arg("path").Replace('\\', '/')),
            "ample_redux_search" => Redux(Arg("text"), int.TryParse(Arg("count"), NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : 30),
            "ample_listen" or "ample_analyze" => Build(Arg("path"), Arg("block")),
            "ample_offer_variants" => Variants(Arg("path"), arguments["blocks"] as JsonArray),
            "ample_fetch_url" => FetchUrl(Arg("url")),
            "ample_request_asset" => RequestAsset(Arg("path")),
            _ => null,
        };
    }

    private string ComponentLibrary(string query)
    {
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock());
        EnumerationOptions walk = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        IEnumerable<string> own = Directory.EnumerateFiles(root, "*" + ModuleService.ComponentExtension, walk)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Where(f => !ProjectPath.IsPrivate(f)).Order(StringComparer.Ordinal).Take(200);
        StringBuilder answer = new();
        foreach (string file in own.Concat(Ample.Language.BuiltInComponents.Files.Select(f => Ample.Language.BuiltInComponents.Prefix + f)))
        {
            (IReadOnlyList<ComponentListing> listed, _) = ComponentCatalog.List(modules, $"import \"{file}\"\n", spec);
            foreach (ComponentListing c in listed.Where(c => $"{c.Path} {c.Title} {c.Description}".Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                answer.AppendLine($"{c.Path} ({c.Kind}) {c.Title}: {c.Description}  [import \"{file}\"]");
            }

            if (answer.Length > MaxAnswer) break;
        }

        return answer.Length == 0 ? "No component matches." : answer.ToString();
    }

    private string Revision(string id, string path)
    {
        if (assetRoot is null) throw new ArgumentException("The project is not known here.");
        if (id.Length < 4) throw new ArgumentException("Give at least the first 4 characters of the id.");
        NoLinks(Path.Combine(assetRoot, ProjectLayout.AmpleFolder, "history.db"));
        (PeekedRevision Point, string? Before, string? After)? found = HistoryPeek.One(assetRoot, id, path);
        if (found is not { } one) return "There is no saved point (or more than one) with that id.";
        if (path.Length == 0) return $"{one.Point.At}  {one.Point.Kind}: {one.Point.Message}\n" + string.Join("\n", one.Point.Changed);
        Takebank bank = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), assetRoot);
        string Read(string? dataId)
        {
            if (dataId is null) return string.Empty;
            using Stream data = bank.OpenData(dataId);
            using StreamReader reader = new(data, Encoding.UTF8);
            char[] buffer = new char[MaxSongBytes];
            return new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
        }

        string[] lines = [.. LineDiff.Compute(Read(one.Before), Read(one.After)).Where(l => l.Kind != DiffKind.Same).Take(400)
            .Select(l => (l.Kind == DiffKind.New ? "+ " : "- ") + l.Text)];
        return lines.Length == 0 ? $"'{path}' did not change in that point." : string.Join("\n", lines);
    }

    private static void NoLinks(string file)
    {
        foreach (string? path in (string?[])[Path.GetDirectoryName(file), file])
        {
            if (path is not null && (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new ArgumentException("There is a link on the way to that record.");
            }
        }
    }

    private string Redux(string text, int count)
    {
        if (assetRoot is null) throw new ArgumentException("The project is not known here.");
        NoLinks(Path.Combine(assetRoot, ProjectLayout.AmpleFolder, "blackbox"));
        IReadOnlyList<JournalRecord> records = Task.Run(async () =>
            await JournalPeek.NewestAsync(new PhysicalFileSystem(), assetRoot, text, Math.Clamp(count, 1, 200)).ConfigureAwait(false)).GetAwaiter().GetResult();
        return records.Count == 0
            ? "Nothing found (an encrypted project is not read)."
            : string.Join("\n", records.Select(r =>
                $"{r.CompactArId} {r.At:yyyy-MM-dd HH:mm} {r.Actor} {r.Kind} {r.Phase}: {(r.PayloadJson.Length > 200 ? r.PayloadJson[..200] + "…" : r.PayloadJson)}"));
    }

    private string Variants(string path, JsonArray? blocks)
    {
        if (blocks is null || blocks.Count is < 2 or > 6) throw new ArgumentException("Give 2 to 6 blocks.");
        return string.Join("\n\n", blocks.Select(b => b?.ToString() ?? string.Empty).Select(block => block + ": " + Present(path, block, block)));
    }

    private string FetchUrl(string url)
    {
        Uri address = WebAddress(url) ?? throw new ArgumentException("Give a plain http or https address of at most 500 characters.");
        string extension = Path.GetExtension(address.AbsolutePath).ToLowerInvariant();
        if (!DownloadExtensions.Contains(extension)) throw new ArgumentException("Only audio and text files can be fetched: " + string.Join(", ", DownloadExtensions) + ".");
        if (!ConfirmFetch("The assistant wants to download this file into its copy of your project:\n\n" + address.AbsoluteUri + "\n\nAllow it?"))
        {
            return "The person said no: nothing was fetched.";
        }

        string name = SampleLicence.FileName(Path.GetFileNameWithoutExtension(address.AbsolutePath), extension);
        string target = InCopy(AssistantWorkspace.FetchedFolder + name);
        if (File.Exists(target)) throw new ArgumentException($"'{name}' exists already.");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Task.Run(() => DownloadAsync(address, target, AssistantWorkspace.MaxFetchedBytes)).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or ArgumentException)
        {
            if (File.Exists(target)) File.Delete(target);   // the half file this call made
            throw new ArgumentException("The file could not be fetched: " + exception.Message);
        }

        return "Fetched to " + AssistantWorkspace.FetchedFolder + name + ". Say where it came from and what its licence is.";
    }

    private string RequestAsset(string path)
    {
        if (assetRoot is null || string.IsNullOrWhiteSpace(path) || ProjectPath.IsPrivate(path)) throw new ArgumentException("Give a file of the project.");
        string from = ProjectPath.Resolve(new PhysicalFileSystem(), assetRoot, path);
        if (!File.Exists(from)) throw new ArgumentException($"There is no file '{path}'.");
        if (new FileInfo(from).Length > AssistantWorkspace.MaxFetchedBytes) throw new ArgumentException("That file is larger than 25 MB.");
        if (!ConfirmFetch("The assistant asks for a copy of this file of your project:\n\n" + path + "\n\nWhat it reads is sent to its provider. Allow it?"))
        {
            return "The person said no.";
        }

        string folder = Path.Combine(Path.GetDirectoryName(root)!, "attachments");
        Directory.CreateDirectory(folder);
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("The attachments folder is a link.");
        string name = SampleLicence.FileName(Path.GetFileNameWithoutExtension(from), Path.GetExtension(from).ToLowerInvariant());
        string to = Path.Combine(folder, name);
        if (!File.Exists(to)) File.Copy(from, to);
        return "A copy is at attachments/" + name + " next to your project folder.";
    }
}
