using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Cli;

/// <summary>The options that decide where a song's files come from and where its state goes (shared by build, play, bake, control).</summary>
internal sealed class BuildInputs
{
    public Option<string?> Project { get; } = new("--project")
    {
        Description = "A project folder that is written to: its takes, history and ample.lock (default: the folder above the "
        + "song that has .ample). For files that must stay untouched use --root."
    };
    public Option<bool> NoProject { get; } = new("--no-project") { Description = "Ignore the project in --root: only its files are read." };
    public Option<string[]> Files { get; } = new("--file")
    {
        Description = "A read-only file for this build: <name>=<path>. The name is a plain relative path; the "
        + "song names it like a file of the project. Repeatable.",
        AllowMultipleArgumentsPerToken = false
    };
    public Option<string[]> Folders { get; } = new("--folder")
    {
        Description = "A read-only folder for this build: <name>=<path>. The song reads it as the folder <name> "
        + "(samples, kits, SFZ). Repeatable.",
        AllowMultipleArgumentsPerToken = false
    };
    public Option<string[]> Packs { get; } = new("--packs")
    {
        Description = "An extra audio-packs folder for this build only, searched before the others and never written. "
        + "Repeatable.",
        AllowMultipleArgumentsPerToken = false
    };
    public Option<string[]> Set { get; } = new("--set")
    {
        Description = "A project setting for this build only: <key>=<value> (a key of project.json "
        + "settings, or key.sub). Repeatable.",
        AllowMultipleArgumentsPerToken = false
    };
    public Option<string?> Settings { get; } = new("--settings") { Description = "A JSON file {\"files\": {name: path}, \"settings\": {key: value}}: the same as --file and --set." };
    public Option<string?> SaveProject { get; } = new("--save-project")
    {
        Description = "After a build that worked: write a new project to this empty or new folder (the song, project.json with "
        + "the --set settings, the files the song used). Never overwrites."
    };
    public Option<string?> Cache { get; } = new("--cache") { Description = "Keep the take cache of this build in this folder, for the next build (default: a temp folder, removed after)." };

    public Option<bool> Keep { get; } = new("--keep")
    {
        Description = "Keep the takes of this build in the project (default: they go to a temp folder, removed after; the project's takes are still used).",
    };

    public IEnumerable<Option> All => [Project, NoProject, Files, Folders, Packs, Set, Settings, SaveProject, Cache, Keep];

    /// <summary>True when an option was given that works on a copy of the files and keeps the project untouched.</summary>
    public bool Isolated(ParseResult p) => p.GetValue(NoProject) || (p.GetValue(Files)?.Length ?? 0) > 0 || (p.GetValue(Folders)?.Length ?? 0) > 0
        || (p.GetValue(Packs)?.Length ?? 0) > 0 || (p.GetValue(Set)?.Length ?? 0) > 0
        || p.GetValue(Settings) is not null || p.GetValue(SaveProject) is not null || p.GetValue(Cache) is not null;
}

/// <summary>What a command asked of <see cref="BuildContext"/>, read from its parse result.</summary>
internal sealed record ContextRequest(string Song, string? Project, string? FilesRoot, bool NoProject, IReadOnlyList<string> Files, IReadOnlyList<string> Set,
    string? SettingsFile, string? SaveProject, string? Cache, bool OutGiven)
{
    public static ContextRequest From(ParseResult p, BuildInputs o, string song, bool outGiven) => new(song, p.GetValue(o.Project), CliSpec.FilesRoot, p.GetValue(o.NoProject),
        p.GetValue(o.Files) ?? [], p.GetValue(o.Set) ?? [], p.GetValue(o.Settings), p.GetValue(o.SaveProject), p.GetValue(o.Cache), outGiven)
    {
        Folders = p.GetValue(o.Folders) ?? [],
        Packs = p.GetValue(o.Packs) ?? [],
        Keep = p.GetValue(o.Keep),
    };

    /// <summary>--keep: the takes of a build in a project are kept in the project (bake and the debug adapter always keep them).</summary>
    public bool Keep { get; init; }

    /// <summary>The --folder values (<c>name=path</c>).</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];

    /// <summary>The --packs values (folders).</summary>
    public IReadOnlyList<string> Packs { get; init; } = [];

    public bool Isolated => NoProject || Files.Count > 0 || Folders.Count > 0 || Packs.Count > 0 || Set.Count > 0 || SettingsFile is not null || SaveProject is not null || Cache is not null;
}

/// <summary>
/// Where a command reads the song's files (<see cref="ReadRoot"/>) and keeps its state (<see cref="StateRoot"/>: takes, history, journal). With --project or a project found above the
/// song both are the project (as before). With --root, or any of --file, --set, --settings, --save-project, --cache, --no-project, the files are read from a stage in a temp folder
/// (top-level files copied, folders linked: nothing is written into the folder that was given) and the state goes to a temp or --cache folder.
/// </summary>
internal sealed class BuildContext : IDisposable
{
    private static readonly PhysicalFileSystem Fs = new();
    private readonly List<string> temps = [];
    private readonly List<FileStream> claims = [];
    private string? stage;

    /// <summary>The song file, full path.</summary>
    public string Song { get; private set; } = string.Empty;

    /// <summary>The folder a block reads its files from.</summary>
    public string ReadRoot { get; private set; } = string.Empty;

    /// <summary>The folder that holds .ample (takes, history): the project itself, or a temp or cache folder.</summary>
    public string StateRoot { get; private set; } = string.Empty;

    /// <summary>The folder the files came from (null when ReadRoot is the project itself).</summary>
    public string? SourceFolder { get; private set; }

    /// <summary>The claim of the temp store of this build (null with a project or --cache): it carries the bytes the build reserved.</summary>
    public FileStream? StoreClaim { get; private set; }
    /// <summary>True when the takes go to a temp store that is deleted after the build (no --cache): they are written plain and never packed.</summary>
    public bool ThrowAway { get; private set; }

    /// <summary>
    /// The project whose takes are read but not written (a build in a project without --keep, owner 2026-12-19: a CLI build is mostly a quick mp3):
    /// its takebank is the read-only cache, its id names the plans, and the new takes go to the temp store.
    /// </summary>
    public string? TakesFrom { get; private set; }

    /// <summary>True when nothing may be written into the folder the files came from.</summary>
    public bool Isolated => stage is not null;

    /// <summary>The settings of this build (project.json settings with --set on top), as the project file would hold them.</summary>
    public ProjectManifest? Effective { get; private set; }

    private string? saveTo;
    private Dictionary<string, (long Length, long Ticks)>? untouched;
    private readonly List<(string Folder, Dictionary<string, (long Length, long Ticks)> Before)> guarded = [];

    /// <summary>The project folder above a song (the first folder with .ample/project.json), or AMP5210.</summary>
    public static string FindProject(string start)
    {
        for (DirectoryInfo? dir = new(start); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile))) return dir.FullName;
        }

        throw new AmpleException("AMP5210", $"No AMPLE project found at or above '{start}'.");
    }

    public static async Task<BuildContext> OpenAsync(ContextRequest r, CancellationToken token)
    {
        BuildContext c = new() { Song = Path.GetFullPath(r.Song) };
        try
        {
            await c.StartAsync(r, token);
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }

    private async Task StartAsync(ContextRequest r, CancellationToken token)
    {
        string? found = null;
        if (r.Project is null && r.FilesRoot is null)
        {
            try { found = FindProject(Path.GetDirectoryName(Song)!); }
            catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5210" && (r.OutGiven || r.Isolated)) { found = null; }
        }

        if (r.Project is not null)
        {
            if (r.Isolated)
            {
                throw new AmpleException("AMP5492", "--project is a project that is written to; --no-project, --file, --folder, --packs, --set, --settings, "
                    + "--save-project and --cache work with --root.");
            }

            await InProjectAsync(Path.GetFullPath(r.Project), r.Keep, token);
            return;
        }

        if (found is not null && !r.Isolated)
        {
            await InProjectAsync(found, r.Keep, token);
            return;
        }

        string source = r.FilesRoot ?? found ?? Path.GetDirectoryName(Song)!;
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException($"The folder '{source}' does not exist.");
        SourceFolder = Path.GetFullPath(source);
        Dictionary<string, string> files = [];
        Dictionary<string, string> folders = [];
        List<string> packs = [];
        JsonObject overrides = [];
        ReadSettings(r, files, overrides);
        ReadFolders(r, files, folders, packs);
        string cache = r.Cache is not null ? Path.GetFullPath(r.Cache) : NewTemp("ample-cache-");
        if (r.Cache is null) StoreClaim = claims[^1];
        else if (Path.GetRelativePath(SourceFolder, cache) == ".") throw new AmpleException("AMP5496", "--cache is the folder of the files itself. Give it a folder of its own.");
        ThrowAway = r.Cache is null;
        if (!File.Exists(Path.Combine(cache, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile)))
        {
            Directory.CreateDirectory(cache);
            using OpenProject created = await ProjectStore.CreateAsync(Fs, new SystemClock(), new GuidV7Generator(), cache, "build", null, token);
        }

        StateRoot = cache;
        stage = NewTemp("ample-stage-");
        Stage(SourceFolder, stage);
        string projectJson = !r.NoProject && File.Exists(Path.Combine(SourceFolder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile))
            ? Path.Combine(SourceFolder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile)
            : Path.Combine(cache, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        string json = Apply(Ample.Audio.IO.AtomicFile.ReadShared(projectJson), overrides);
        Directory.CreateDirectory(Path.Combine(stage, ProjectLayout.AmpleFolder));
        // security-ok: project.json of the build stage, JSON that AMPLE writes
        File.WriteAllText(Path.Combine(stage, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), json, new UTF8Encoding(false));
        Effective = ProjectFile.Parse(json);
        string plugin = Path.Combine(SourceFolder, ProjectLayout.AmpleFolder, "plugin-settings.json");
        if (!r.NoProject && File.Exists(plugin)) File.Copy(plugin, Path.Combine(stage, ProjectLayout.AmpleFolder, "plugin-settings.json"), true);
        ReadRoot = stage;
        untouched = Fingerprint(SourceFolder);
        EngineFiles.AllowLinks(stage, SourceFolder);
        if (files.Count > 0) EngineFiles.RegisterVirtual(stage, files);
        if (folders.Count > 0) EngineFiles.RegisterVirtualFolders(stage, folders);
        if (packs.Count > 0) AmpleHome.RegisterBuildPacks(stage, packs);
        foreach (string guard in folders.Values) guarded.Add((guard, Fingerprint(guard)));
        if (r.SaveProject is not null)
        {
            saveTo = Path.GetFullPath(r.SaveProject);
            CheckSaveTarget(saveTo);
            EngineFiles.StartRecording(stage);
        }
    }

    // a build in a project: the project is read; its takes are written only with --keep, else into a temp store that goes after the build
    private async Task InProjectAsync(string project, bool keep, CancellationToken token)
    {
        ReadRoot = StateRoot = project;
        if (keep) return;
        string cache = NewTemp("ample-cache-");
        StoreClaim = claims[^1];
        ThrowAway = true;
        using OpenProject created = await ProjectStore.CreateAsync(Fs, new SystemClock(), new GuidV7Generator(), cache, "build", null, token);
        StateRoot = cache;
        TakesFrom = project;
    }

    private string NewTemp(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        // the claim first: the sweep of another build never takes a folder that is being made (TempStores.Sweep)
        claims.Add(TempStores.Claim(path));
        Directory.CreateDirectory(path);
        temps.Add(path);
        return path;
    }

    // ---- the files of a build: names, settings ----

    /// <summary>Checks the name of a virtual file: a plain relative path, one rule (<see cref="ProjectPath"/>), nothing encoded, nothing private.</summary>
    public static string CheckVirtualName(string name)
    {
        string problem = $"The file name '{name}' is not allowed: use a plain relative path such as samples/kick.wav.";
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\\') || name.Contains('%') || name.Contains(':') || name.Any(char.IsControl)
            || name.StartsWith('/') || name.StartsWith("./", StringComparison.Ordinal))
        {
            throw new AmpleException("AMP5493", problem);
        }

        if (ProjectPath.IsPrivate(name)) throw new AmpleException("AMP5493", problem);
        try
        {
            string probe = Path.Combine(Path.GetTempPath(), "ample-name-probe");
            // security-ok: a throw-away probe folder name that is never created; only the shape of the name is checked, nothing is read or written
            string full = ProjectPath.Resolve(probe, name);
            if (!string.Equals(Path.GetRelativePath(probe, full).Replace('\\', '/'), name, StringComparison.Ordinal)) throw new AmpleException("AMP5493", problem);
        }
        catch (AmpleException ex) when (ex.DiagnosticCode != "AMP5493")
        {
            throw new AmpleException("AMP5493", problem);
        }

        return name;
    }

    private static void ReadFolders(ContextRequest r, Dictionary<string, string> files, Dictionary<string, string> folders, List<string> packs)
    {
        foreach (string item in r.Folders)
        {
            int eq = item.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) throw new AmpleException("AMP5493", $"--folder '{item}': use <name>=<path>.");
            string name = CheckVirtualName(item[..eq]);
            string path = item[(eq + 1)..];
            string full = Path.GetFullPath(path);
            if (!Directory.Exists(full)) throw new AmpleException("AMP5493", $"The folder for '{name}' does not exist: {path}.");
            if (folders.ContainsKey(name) || files.ContainsKey(name)) throw new AmpleException("AMP5493", $"The name '{name}' is given twice.");
            folders[name] = full;
        }

        foreach (string path in r.Packs)
        {
            string full = Path.GetFullPath(path);
            if (!Directory.Exists(full)) throw new AmpleException("AMP5493", $"The packs folder does not exist: {path}.");
            packs.Add(full);
        }
    }

    private static void ReadSettings(ContextRequest r, Dictionary<string, string> files, JsonObject overrides)
    {
        void AddFile(string name, string path)
        {
            CheckVirtualName(name);
            if (files.ContainsKey(name)) throw new AmpleException("AMP5493", $"The file name '{name}' is given twice.");
            string full = Path.GetFullPath(path);
            if (!File.Exists(full)) throw new AmpleException("AMP5493", $"The file for '{name}' does not exist: {path}.");
            files[name] = full;
        }

        void AddSetting(string key, JsonNode? value)
        {
            string[] parts = key.Split('.');
            if (parts.Length == 0 || parts.Any(p => p.Length == 0 || p.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))) || !ProjectFile.IsKnownSetting(parts[0]))
            {
                throw new AmpleException("AMP5494", $"'{key}' is not a project setting.");
            }

            JsonObject at = overrides;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (at[parts[i]] is not JsonObject next) at[parts[i]] = next = [];
                at = next;
            }

            at[parts[^1]] = value;
        }

        foreach (string item in r.Files)
        {
            int eq = item.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) throw new AmpleException("AMP5493", $"--file '{item}': use <name>=<path>.");
            AddFile(item[..eq], item[(eq + 1)..]);
        }

        foreach (string item in r.Set)
        {
            int eq = item.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) throw new AmpleException("AMP5494", $"--set '{item}': use <key>=<value>.");
            AddSetting(item[..eq], ValueOf(item[(eq + 1)..]));
        }

        if (r.SettingsFile is not null)
        {
            try
            {
                JsonNode? root = StrictJson.Parse(File.ReadAllText(r.SettingsFile));
                if (root is not JsonObject o || o.Any(p => p.Key is not ("files" or "settings"))) throw new AmpleException("AMP5494", "A settings file holds only \"files\" and \"settings\".");
                if (o["files"] is JsonObject f) foreach (KeyValuePair<string, JsonNode?> p in f) AddFile(p.Key, p.Value?.GetValue<string>() ?? string.Empty);
                if (o["settings"] is JsonObject s) foreach (KeyValuePair<string, JsonNode?> p in s) AddSetting(p.Key, p.Value?.DeepClone());
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
            {
                throw new AmpleException("AMP5494", $"The settings file cannot be read: {ex.Message}");
            }
        }
    }

    private static JsonNode? ValueOf(string text)
    {
        try { return JsonNode.Parse(text) ?? JsonValue.Create(text); }
        catch (JsonException) { return JsonValue.Create(text); }
    }

    /// <summary>The project file text with the overrides put in its settings; refused when this AMPLE cannot read the result.</summary>
    public static string Apply(string projectJson, JsonObject overrides)
    {
        JsonObject root;
        try { root = StrictJson.Parse(projectJson) as JsonObject ?? throw new AmpleException("AMP5494", "project.json is not an object."); }
        catch (JsonException ex) { throw new AmpleException("AMP5494", $"project.json cannot be read: {ex.Message}"); }
        if (overrides.Count > 0)
        {
            JsonObject settings = root["settings"] as JsonObject ?? [];
            root["settings"] = settings;
            Merge(settings, overrides);
        }

        string text = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        try { _ = ProjectFile.Parse(text); }
        catch (Exception ex) when (ex is JsonException or AmpleException or InvalidOperationException or FormatException)
        {
            throw new AmpleException("AMP5494", $"The settings do not fit the project file: {ex.Message}");
        }
        return text;
    }

    private static void Merge(JsonObject into, JsonObject from)
    {
        foreach (KeyValuePair<string, JsonNode?> p in from.ToArray())
        {
            if (p.Value is JsonObject child && into[p.Key] is JsonObject existing) Merge(existing, child);
            else into[p.Key] = p.Value?.DeepClone();
        }
    }

    // ---- the stage ----

    // the takes of --cache are written by the build itself: a cache in a folder of its own inside the folder of the files is left out, and nothing else of that folder
    private Dictionary<string, (long Length, long Ticks)> Fingerprint(string folder)
    {
        string own = ThrowAway ? string.Empty : Path.GetRelativePath(folder, Path.Combine(StateRoot, ProjectLayout.AmpleFolder)) + Path.DirectorySeparatorChar;
        StringComparison letters = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Dictionary<string, (long, long)> all = new(StringComparer.Ordinal);
        foreach (string file in LinkWalk.Files(folder))
        {
            string name = Path.GetRelativePath(folder, file);
            if (own.Length > 0 && name.StartsWith(own, letters)) continue;
            FileInfo info = new(file);
            all[name] = (info.Length, info.LastWriteTimeUtc.Ticks);
        }

        return all;
    }

    /// <summary>
    /// The folders of the stage are links into the folder the files came from, so a write through one would land there. Nothing in a build writes below the stage
    /// except .ample, but this proves it: when anything in the source folder is new, gone or changed, it says what (AMP5496).
    /// </summary>
    public void VerifyUntouched()
    {
        foreach ((string folder, Dictionary<string, (long Length, long Ticks)> before) in guarded) Compare(before, Fingerprint(folder), folder);
        if (stage is not null && AmpleHome.PackChange(stage) is { } packChanged)
        {
            throw new AmpleException("AMP5496", $"A build changed what it read from a --packs folder ('{packChanged}' or a file beside it). Nothing may be written there.");
        }

        if (untouched is null || SourceFolder is null) return;
        Compare(untouched, Fingerprint(SourceFolder), SourceFolder);
    }

    private static void Compare(Dictionary<string, (long Length, long Ticks)> untouched, Dictionary<string, (long Length, long Ticks)> now, string folder)
    {
        string? changed = untouched.Keys.Concat(now.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .FirstOrDefault(k => !untouched.TryGetValue(k, out (long, long) a) || !now.TryGetValue(k, out (long, long) b) || a != b);
        if (changed is not null) throw new AmpleException("AMP5496", $"A build changed the folder of its files ('{changed}' in '{folder}'). Nothing may be written there.");
    }

    private static void Stage(string source, string target)
    {
        long budget = 500L * 1024 * 1024;
        foreach (string entry in Directory.EnumerateFileSystemEntries(source))
        {
            string name = Path.GetFileName(entry);
            if (name is ProjectLayout.AmpleFolder or "out" or "exports" or ".git" || ProjectStage.LeadsOut(source, entry, name)) continue;
            string dest = Path.Combine(target, name);
            if (Directory.Exists(entry))
            {
                if (Junction.TryCreate(dest, entry)) continue;
                try
                {
                    Directory.CreateSymbolicLink(dest, entry);
                    if (Directory.Exists(dest)) continue;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
                {
                    // the next way: a copy
                }

                long size = LinkWalk.Files(entry).Sum(x => new FileInfo(x).Length);
                if (size > budget) throw new AmpleException("AMP5493", $"The folder '{name}' cannot be linked and is too big to copy ({size / 1_000_000} MB).");
                budget -= size;
                Directory.CreateDirectory(dest);
                foreach (string dir in LinkWalk.Folders(entry)) Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(entry, dir)));
                foreach (string file in LinkWalk.Files(entry)) File.Copy(file, Path.Combine(dest, Path.GetRelativePath(entry, file)), true);
            }
            else
            {
                long length = new FileInfo(entry).Length;
                if (length > budget) throw new AmpleException("AMP5493", $"The file '{name}' is too big to copy.");
                budget -= length;
                File.Copy(entry, dest, true);
            }
        }
    }

    // ---- --save-project ----

    private static void CheckSaveTarget(string folder)
    {
        if (File.Exists(folder) || (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()))
        {
            throw new AmpleException("AMP5495", $"'{folder}' is not an empty folder; --save-project never overwrites.");
        }
    }

    /// <summary>After a build that worked: the new project (the song, project.json with the settings, the files the song used).</summary>
    public async Task SaveAsync(CancellationToken token)
    {
        if (saveTo is null || stage is null) return;
        CheckSaveTarget(saveTo);
        IReadOnlyDictionary<string, string> used = EngineFiles.StopRecording(stage);
        Directory.CreateDirectory(saveTo);
        using (OpenProject created = await ProjectStore.CreateAsync(Fs, new SystemClock(), new GuidV7Generator(), saveTo, Path.GetFileName(saveTo.TrimEnd('/', '\\')), null, token)) { }
        string projectFile = Path.Combine(saveTo, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        string settingsJson = Ample.Audio.IO.AtomicFile.ReadShared(Path.Combine(stage, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
        JsonObject made = (JsonObject)StrictJson.Parse(Ample.Audio.IO.AtomicFile.ReadShared(projectFile))!;
        made["settings"] = (StrictJson.Parse(settingsJson) as JsonObject)?["settings"]?.DeepClone();
        // security-ok: project.json in the private folder, JSON that AMPLE writes
        File.WriteAllText(projectFile, made.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        string songTarget = Path.Combine(saveTo, Path.GetFileName(Song));
        File.Copy(Song, songTarget, false);
        foreach ((string relative, string full) in used)
        {
            if (!File.Exists(full) && !Directory.Exists(full)) continue;
            // security-ok: saveTo is a new folder made just above, and relative comes from the build's own list of used files
            string target = ProjectPath.Resolve(saveTo, relative.Replace('\\', '/'));
            if (ProjectPath.IsPrivate(relative)) continue;
            if (File.Exists(full))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (!File.Exists(target)) File.Copy(full, target, false);
            }
            else
            {
                foreach (string file in LinkWalk.Files(full))
                {
                    string to = Path.Combine(target, Path.GetRelativePath(full, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    if (!File.Exists(to)) File.Copy(file, to, false);
                }
            }
        }
    }

    public void Dispose()
    {
        if (stage is not null)
        {
            EngineFiles.UnregisterVirtual(stage);
            AmpleHome.UnregisterBuildPacks(stage);
            EngineFiles.ForgetLinks(stage);
            try
            {
                foreach (string d in LinkWalk.FolderLinks(stage)) if (Directory.Exists(d)) Directory.Delete(d, false);
            }
            catch (IOException) { }
        }

        foreach (string t in temps)
        {
            try { if (Directory.Exists(t)) Directory.Delete(t, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        foreach (FileStream claim in claims) claim.Dispose();
    }
}
