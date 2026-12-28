using System.CommandLine;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Language;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Cli;

/// <summary>The <c>ample tx</c> commands that read an .ampletx package: look into it, check it, and import it. The work is that of the Studios (<see cref="TxImport"/>).</summary>
internal static class TxReadCommands
{
    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.Default };

    internal static IReadOnlyList<Command> Create(TextWriter output) =>
        [Info(output), Check(output), Import(output), Pending(output), Resolve(output, finish: true), Resolve(output, finish: false)];

    private static Argument<string> PackageArgument() => new("package") { Description = "The .ampletx or .ampletx.zip file. It is only read." };

    private static Option<bool> JsonOption() => new("--json") { Description = "Write JSON." };

    private static Option<string?> ProjectOption(string description) => new("--project") { Description = description };

    private static Command Info(TextWriter output)
    {
        Argument<string> package = PackageArgument();
        Option<bool> json = JsonOption();
        Command info = new("info", "Shows what a package holds, without unpacking it into a project.") { package, json };
        info.SetAction((parse, _) => Guard(output, parse.GetValue(json), () =>
        {
            using Opened o = new(parse.GetValue(package)!);
            JsonObject view = TxImport.Inspect(o.Package);
            view["file"] = Path.GetFileName(o.File);   // the name the person gave, also for a zip
            if (parse.GetValue(json)) output.WriteLine(view.ToJsonString(Indented));
            else Show(output, view);
            return Task.FromResult(0);
        }));
        return info;
    }

    private static Command Check(TextWriter output)
    {
        Argument<string> package = PackageArgument();
        Option<string?> project = ProjectOption("Also compare with this project and show what an import into it would do. Nothing is written into it.");
        Option<bool> json = JsonOption();
        Command check = new("check", "Reads every file of a package and compares it with its SHA-256; exit code 1 when one is damaged or the package cannot be imported.")
        {
            package, project, json,
        };
        check.SetAction((parse, token) => Guard(output, parse.GetValue(json), async () =>
        {
            using Opened o = new(parse.GetValue(package)!);
            List<string> damaged = [];
            foreach (TxEntry entry in o.Package.Entries)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    o.Package.CopyTo(entry, Stream.Null);
                }
                catch (AmpleException ex)
                {
                    damaged.Add($"{ex.DiagnosticCode}: {ex.Message}");
                }
            }

            if (o.Package.Entries.All(e => e.Role != AmpleTx.Roles.Song)) damaged.Add("AMP5421: The package has no song.");
            JsonObject? plan = null;
            if (damaged.Count == 0 && parse.GetValue(project) is { } folder)
            {
                string root = Path.GetFullPath(folder);
                using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, root, readOnly: true, token);
                plan = TxImport.Plan(new Target(root), o.Package, Request(o.File, "anyway"));
            }

            bool good = damaged.Count == 0 && plan?["compatible"]?.GetValue<bool>() != false;
            JsonArray warnings = o.Package.Manifest.List("warnings");
            if (parse.GetValue(json))
            {
                output.WriteLine(new JsonObject
                {
                    ["ok"] = good,
                    ["files"] = o.Package.Entries.Count,
                    ["damaged"] = new JsonArray([.. damaged.Select(d => (JsonNode)d)]),
                    ["warnings"] = warnings.DeepClone(),
                    ["plan"] = plan,
                }.ToJsonString(Indented));
                return good ? 0 : 1;
            }

            foreach (string d in damaged) output.WriteLine(Clean(d));
            if (damaged.Count == 0) output.WriteLine($"{Count(o.Package.Entries.Count, "file")} ok: each has the size and the SHA-256 the package gives for it.");
            foreach (JsonNode? w in warnings) output.WriteLine("warning of the export: " + Clean(Said(w)));
            if (plan is not null) ShowPlan(output, plan);
            return good ? 0 : 1;
        }));
        return check;
    }

    private static Command Import(TextWriter output)
    {
        Argument<string> package = PackageArgument();
        Option<string?> project = ProjectOption("The project the song goes into. Close it in the Studio first.");
        Option<string?> fresh = new("--new-project") { Description = "Make a new project of the package in this new or empty folder." };
        Option<string?> name = new("--name") { Description = "With --new-project: the name of the project (default: the name in the package)." };
        Option<string?> song = new("--song") { Description = "The place of the song in the project, for example songs/mine.amplet (default: its place in the package, or a free name)." };
        Option<string?> samples = new("--samples") { Description = "The folder of the project where the sounds of the package go (default: their places in the package). A sound the project has already is used where it is." };
        Option<bool> convert = new("--convert") { Description = "Change the song where a file it names gets another place. Without it such an import is refused, and the changes are listed." };
        Option<bool> embedded = new("--prefer-embedded") { Description = "Use the files in the package, also when an installed pack has the same content." };
        Option<bool> dry = new("--dry-run") { Description = "Show what the import would do and write nothing; exit code 1 when it would be refused." };
        Option<bool> json = JsonOption();
        Command import = new("import", "Imports a package into a project (--project) or as a new one (--new-project), whole or not at all. Nothing that exists is overwritten.")
        {
            package, project, fresh, name, song, samples, convert, embedded, dry, json,
        };
        import.SetAction((parse, token) => Guard(output, parse.GetValue(json), async () =>
        {
            string? into = parse.GetValue(project), folder = parse.GetValue(fresh);
            if (into is null == folder is null) throw new AmpleException("AMP5285", "Say where the package goes: --project <folder> or --new-project <folder>, one of the two.");
            if (folder is null && parse.GetValue(name) is not null) throw new AmpleException("AMP5285", "--name is the name of a new project: use it with --new-project.");
            bool asJson = parse.GetValue(json), test = parse.GetValue(dry);
            using Opened o = new(parse.GetValue(package)!);
            string root = into is null ? o.Temp : Path.GetFullPath(into);
            // a project that is open in a Studio is refused (AMP5204); a dry run writes nothing, so it does not need the lock
            using OpenProject? open = into is null ? null : await ProjectStore.OpenAsync(Fs, Clock, root, readOnly: test, token);
            Target target = new(root);
            TxImportRequest request = Request(o.File, folder is not null ? "new-project" : parse.GetValue(convert) ? "convert" : "anyway") with
            {
                NewFolder = folder is null ? null : Path.GetFullPath(folder),
                ProjectName = parse.GetValue(name),
                SongName = SongPlace(parse.GetValue(song)),
                PreferEmbedded = parse.GetValue(embedded),
                SamplesFolder = parse.GetValue(samples),
            };
            JsonObject plan = TxImport.Plan(target, o.Package, request);
            string? refused = Refused(request, plan);
            if (test || refused is not null)
            {
                if (asJson) output.WriteLine(new JsonObject { ["ok"] = refused is null, ["written"] = false, ["refused"] = refused, ["plan"] = plan }.ToJsonString(Indented));
                else ShowPlan(output, plan);
                if (!asJson) output.WriteLine(refused is null ? "Dry run: nothing was written." : Clean(refused));
                return refused is null ? 0 : 1;
            }

            JsonObject result = await TxImport.ApplyAsync(target, o.Package, request, token);
            if (asJson) output.WriteLine(result.ToJsonString(Indented));
            else ShowResult(output, result);
            return 0;
        }));
        return import;
    }

    private static Command Pending(TextWriter output)
    {
        Option<string?> project = ProjectOption("The project folder (default: the current folder).");
        Option<bool> json = JsonOption();
        Command pending = new("pending", "Lists the imports of a project that stopped halfway: finish them or take them back.") { project, json };
        pending.SetAction((parse, token) => Guard(output, parse.GetValue(json), async () =>
        {
            string root = Folder(parse.GetValue(project));
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, root, readOnly: true, token);
            JsonArray list = TxImportJournal.Pending(root);
            if (parse.GetValue(json))
            {
                output.WriteLine(list.ToJsonString(Indented));
                return 0;
            }

            foreach (JsonNode? p in list)
            {
                bool can = p!["canFinish"]!.GetValue<bool>();
                output.WriteLine($"{p["id"]}  {Clean(p.Text("song"))}  from {Clean(p.Text("package"))}, {Count(p["files"]!.GetValue<int>(), "file")}: "
                    + (can ? "finish or take-back" : "only take-back (a file of it is gone or changed)"));
            }

            if (list.Count == 0) output.WriteLine("No import stopped halfway.");
            return 0;
        }));
        return pending;
    }

    private static Command Resolve(TextWriter output, bool finish)
    {
        Argument<string> id = new("id") { Description = "The import, as 'ample tx pending' names it." };
        Option<string?> project = ProjectOption("The project folder (default: the current folder).");
        Command resolve = finish
            ? new("finish", "Finishes an import that stopped halfway.") { id, project }
            : new("take-back", "Takes an import back that stopped halfway: its files go, and a file that was changed since stays.") { id, project };
        resolve.SetAction((parse, token) => Guard(output, false, async () =>
        {
            string root = Folder(parse.GetValue(project));
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, root, readOnly: false, token);
            JsonObject done = finish ? TxImportJournal.Finish(root, parse.GetValue(id)!) : TxImportJournal.TakeBack(root, parse.GetValue(id)!);
            output.WriteLine(finish ? $"{Clean(done.Text("song"))} is imported." : $"The import of {Clean(done.Text("song"))} was taken back.");
            foreach (JsonNode? kept in done.List("kept")) output.WriteLine($"{Clean(kept!.GetValue<string>())} stays: it is not, or no longer, the file of the import.");
            return 0;
        }));
        return resolve;
    }

    // with --json there is one object on the output, also when it goes wrong
    private static async Task<int> Guard(TextWriter output, bool json, Func<Task<int>> body)
    {
        (string Code, string Message) error;
        try
        {
            return await body();
        }
        catch (AmpleException ex)
        {
            error = (ex.DiagnosticCode, ex.Message);
        }
        catch (OperationCanceledException)
        {
            error = ("stopped", "Stopped. An import that was not ready is taken back.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ("error", ex.Message);
        }

        output.WriteLine(json
            ? new JsonObject { ["ok"] = false, ["error"] = new JsonObject { ["code"] = error.Code, ["message"] = error.Message } }.ToJsonString(Indented)
            : $"{error.Code}: {Clean(error.Message)}");
        return 1;
    }

    private static string Folder(string? project) => Path.GetFullPath(project ?? Directory.GetCurrentDirectory());

    private static TxImportRequest Request(string file, string mode) => new(file, mode, null, null, null, null, false, null);

    // the song is a song: another ending would hide it from the project
    private static string? SongPlace(string? song) =>
        song is null || song.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) ? song : song + ".amplet";

    // why the import would not go on, in the words of the command line; what ApplyAsync looks at itself is looked at there again
    private static string? Refused(TxImportRequest request, JsonObject plan)
    {
        if (!plan["compatible"]!.GetValue<bool>()) return "AMP5444: The package cannot be imported into this environment: see the errors above.";
        if (request.Mode == "anyway" && plan.List("conversions").Count > 0)
        {
            return "AMP5445: The song has to change, as files of it get another place. Nothing was written; add --convert to allow the changes above.";
        }

        string? folder = request.NewFolder;
        return folder is not null && (File.Exists(folder) || (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()))
            ? $"AMP5445: {folder} is not empty. Choose a new folder for the new project; nothing was written."
            : null;
    }

    private static void Show(TextWriter output, JsonObject view)
    {
        JsonArray entries = view.List("entries");
        output.WriteLine($"{Clean(view.Text("file"))}: {Clean(view.Text("kind"))} package, format {view["format"]}, {Size(view.Number("packageSize"))}");
        output.WriteLine($"  song      {Clean(view.Text("song") ?? "none")}");
        output.WriteLine($"  made by   AMPLE {Clean(view["application"].Text("version") ?? "?")}, {Clean(view.Text("created") ?? "?")}");
        output.WriteLine($"  master    {(view["masterAvailable"]!.GetValue<bool>() ? "yes" : "no")}");
        output.WriteLine($"  SHA-256   {Clean(view.Text("packageSha256"))}");
        output.WriteLine($"{Count(entries.Count, "file")}:");
        foreach (JsonNode? e in entries) output.WriteLine($"  {Size(e.Number("size")),10}  {Clean(e.Text("role")),-14}  {Clean(e.Text("path"))}");
        foreach (JsonNode? w in view.List("warnings")) output.WriteLine("warning of the export: " + Clean(Said(w)));
    }

    private static void ShowPlan(TextWriter output, JsonObject plan)
    {
        output.WriteLine($"song {Clean(plan["song"].Text("from"))} -> {Clean(plan["song"].Text("to"))}");
        foreach (JsonNode? a in plan.List("assets"))
        {
            string note = a.Text("note") is { Length: > 0 } said ? $"  ({Clean(said)})" : string.Empty;
            output.WriteLine($"  {Clean(a.Text("action")),-14}  {Clean(a.Text("destination") is { Length: > 0 } to ? to : a.Text("path"))}{note}");
        }

        foreach (JsonNode? file in plan.List("changes"))   // line by line, so the list of paths ("conversions") adds nothing
        {
            JsonArray lines = file.List("lines");
            output.WriteLine($"in {Clean(file.Text("to"))}:");
            foreach (JsonNode? l in lines)
            {
                output.WriteLine($"  {l.Number("line"),5} - {Clean(l.Text("before"))}");
                output.WriteLine($"        + {Clean(l.Text("after"))}");
            }

            if (file.Number("count") is { } all && all > lines.Count) output.WriteLine($"  and {all - lines.Count} more lines");
        }

        ShowDifferences(output, plan);
    }

    private static void ShowDifferences(TextWriter output, JsonObject of)
    {
        foreach (JsonNode? d in of.List("differences")) output.WriteLine($"{Clean(d.Text("severity"))}: {Clean(d.Text("message"))} {Clean(d.Text("impact"))}");
    }

    private static void ShowResult(TextWriter output, JsonObject result)
    {
        foreach (JsonNode? c in result.List("referenceChanges")) output.WriteLine($"changed: {Clean(c.Text("from"))} -> {Clean(c.Text("to"))}");
        foreach (JsonNode? k in result.List("kept")) output.WriteLine($"kept: {Clean(Said(k))} of the project; the one of the package is not used");
        foreach (JsonNode? f in result.List("flacDifferingFromOriginal")) output.WriteLine("warning: the FLAC audio differs from the original: " + Clean(Said(f)));
        ShowDifferences(output, result);
        output.WriteLine($"Imported {Clean(result.Text("song"))} into {result.Text("project")}: {Count((int)result.Number("writtenCount")!, "file")} written. Record: {result.Text("record")}");
    }

    private static string Said(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? text) ? text : node?.ToJsonString() ?? string.Empty;

    // the names and texts come out of a package anyone can make: no character of them steers the terminal or turns the reading direction round
    private static string Clean(string? text) => new([.. (text ?? string.Empty).Select(c =>
        char.IsControl(c) || c is '\u200E' or '\u200F' or '\u061C' or '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') ? '?' : c)]);

    private static string Count(int n, string what) => $"{n.ToString(CultureInfo.InvariantCulture)} {what}{(n == 1 ? string.Empty : "s")}";

    private static string Size(long? bytes) => bytes switch
    {
        null => "?",
        < 1024 => FormattableString.Invariant($"{bytes} B"),
        < 1 << 20 => FormattableString.Invariant($"{bytes / 1024.0:0.0} KB"),
        _ => FormattableString.Invariant($"{bytes / 1048576.0:0.0} MB"),
    };

    // where an import goes: a project folder, or an empty folder when there is no project yet
    private sealed class Target(string root) : ITxTarget
    {
        public string Root => root;

        public string AmpleRoot { get; } = SpecRoot.Find().Path;

        public SpecData Spec { get; } = SpecRoot.Find().LoadSpecData();

        public PhysicalFileSystem Fs => TxReadCommands.Fs;

        public SystemClock Clock => TxReadCommands.Clock;
    }

    // a package and a temp folder of its own: a zip is unpacked there and not in a project
    private sealed class Opened : IDisposable
    {
        public Opened(string path)
        {
            File = Path.GetFullPath(path);
            if (!System.IO.File.Exists(File)) throw new AmpleException("AMP5441", $"There is no package at {path}.");
            Temp = Directory.CreateTempSubdirectory("ample-tx-").FullName;
            try
            {
                Package = TxPackage.OpenAny(File, Temp);
            }
            catch
            {
                Directory.Delete(Temp, recursive: true);   // security-ok: the folder made four lines above
                throw;
            }
        }

        public string File { get; }

        public string Temp { get; }

        public TxPackage Package { get; }

        public void Dispose()
        {
            Package.Dispose();
            try
            {
                Directory.Delete(Temp, recursive: true);   // security-ok: a temp folder of this command
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // another program looks at it: the temp folder of the system is cleaned by the system
            }
        }
    }
}
