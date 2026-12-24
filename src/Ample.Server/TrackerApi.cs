using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Tracker;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The tracker routes: what is in a module, its text, its timeline and its samples; taking one in, changing one, writing one out, a short sound of it and a file for a sample that
/// is missing. A tracker is named by <c>path</c> (a module or an .ampletracker file of the project) or by <c>song</c> and <c>block</c>. Everything that decides something is in
/// Ample.Engine.Tracker, which the Studio, the command line and the assistant use too; here are only the request, the version and the writing.
/// </summary>
internal static class TrackerApi
{
    // reading a large module costs memory and time: at most two at once, the others wait
    private static readonly SemaphoreSlim Analyses = new(2, 2);

    /// <summary>What is in a module: its songs, instruments, samples and what is missing. (GET /api/tracker/info)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static Task<IResult> Info(ProjectSession s, HttpContext c) =>
        Read(s, c, (target, version, token) =>
        {
            string? block = target.InSong || Asked(c, "song").Length > 0 ? target.Block.Name : null;
            return Ok(new { target.Path, block, version, info = TrackerReport.Info(target, token) });
        });

    /// <summary>The text of a tracker; for a module the text it would become. (GET /api/tracker/text)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static Task<IResult> Text(ProjectSession s, HttpContext c) => Read(s, c, (target, version, token) =>
    {
        if (target.Document.IsText) return Ok(new { target.Path, version, text = target.Document.Text, made = false, samples = Array.Empty<object>() });
        TrackerExtract made = TrackerImport.ToText(target.Module, TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(target.Path)), token);
        return Ok(new { target.Path, version, text = made.Text, made = true, samples = made.Files.Select(f => new { f.Path, bytes = f.Bytes.Length }) });
    });

    /// <summary>The rows with their frames, in pages. (GET /api/tracker/timeline)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static Task<IResult> Timeline(ProjectSession s, HttpContext c)
    {
        int page = Number(Asked(c, "page"), 0, 0, int.MaxValue, "page"), rate = Number(Asked(c, "rate"), 44_100, 8_000, 192_000, "rate");
        return Read(s, c, (target, version, token) => Ok(new { target.Path, version, timeline = TrackerReport.Timeline(target, rate, page, token) }));
    }

    /// <summary>One sample as a WAV. (GET /api/tracker/sample)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static Task<IResult> Sample(ProjectSession s, HttpContext c)
    {
        int number = Number(Asked(c, "n"), 1, 1, int.MaxValue, "n");
        return Read(s, c, (target, _, token) => Results.File(TrackerAudition.Sample(target.Module, number, token), "audio/wav"));
    }

    /// <summary>The samples outside a module and its plugins, and which of them are here. (GET /api/tracker/dependencies)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static Task<IResult> Dependencies(ProjectSession s, HttpContext c) =>
        Read(s, c, (target, version, _) => Ok(new { target.Path, version, dependencies = TrackerReport.Dependencies(target) }));

    /// <summary>Puts a module into the folder trackers. (POST /api/tracker/upload)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Upload(ProjectSession s, EventBus? events, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        string name = c.Request.Query["name"].ToString().Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        byte[] bytes = await BodyBytes(c, TrackerLimits.Server.MaxFileBytes).ConfigureAwait(false);
        if (bytes.Length == 0) throw new AmpleException("AMP5810", "The file is empty.");
        (_, TrackerFacts facts) = await Alone(() => TrackerFacts.Read(name, null, bytes, token), token).ConfigureAwait(false);

        // the content says what the file is; the name only gets the letters that are safe in a path
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (!TrackerFormats.Extensions.Contains(extension, StringComparer.Ordinal))
            throw new AmpleException("AMP5810", $"{(name.Length == 0 ? "The file" : name)} has no name of a tracker module (AMP7120).");
        string wanted = TrackerImporter.Folder + "/" + TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(name)) + extension;
        string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (Same(s, wanted, sha)) return Ok(new { path = wanted, created = false, sha256 = sha, facts });
        string path = TrackerNewFiles.Free(s.Root, wanted) ?? throw new AmpleException("AMP5243", $"There are too many files with the name {wanted}.");
        await WriteAsync(s, "tracker.upload", [(path, bytes)], token).ConfigureAwait(false);
        events?.Publish("files.changed", new { paths = new[] { path } });
        return Ok(new { path, created = true, sha256 = sha, facts });
    }

    /// <summary>Takes a module of the project into a song. (POST /api/tracker/import)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Import(ProjectSession s, EventBus? events, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        string path = TrackerPaths.Beside(string.Empty, Str(body, "path")) ?? throw new AmpleException("AMP5201", "The path is not in the project.");
        TrackerImportOptions options = TrackerImportOptions.Read(Opt(body, "mode"), Word(body, "subsong"), Opt(body, "lanes"), Flag(body, "takeTempo"), Flag(body, "inline"), out string? wrong)
            ?? throw new AmpleException("AMP5458", wrong!);
        if (options.Mode == TrackerImportMode.Inspect) throw new AmpleException("AMP5458", "To look at a module without taking it in, ask for its info.");
        string? songPath = Opt(body, "song");
        DocSession? song = string.IsNullOrEmpty(songPath) ? null : await s.DocAsync(songPath, token).ConfigureAwait(false);
        string? before = song?.Text;
        if (song is not null) Check(song, body);
        byte[] bytes = ReadProject(s, path);
        TrackerImportResult made = await Alone(
            () =>
            {
                (TrackerImportSource source, _) = TrackerFacts.Read(Path.GetFileName(path), path, bytes, token);
                List<string> taken = [];
                return new TrackerImporter(s.ParseWritten, s.Spec).Import(source, options, before, wanted =>
                {
                    string? free = TrackerNewFiles.Free(s.Root, wanted, taken);
                    if (free is not null) taken.Add(free);
                    return free;
                }, token);
            },
            token).ConfigureAwait(false);
        if (made.Problem is { } problem) throw new AmpleException("AMP5810", problem);
        if (Flag(body, "flac")) made = await Ample.Plugins.TrackerFlac.ShrinkAsync(made, token).ConfigureAwait(false);
        string next = made.Song ?? throw new AmpleException("AMP5810", "The import made no song.");
        List<(string Path, byte[] Bytes)> files = [.. made.Files];
        if (song is null)
        {
            songPath = TrackerNewFiles.Free(s.Root, TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(path)) + ".amplet")
                ?? throw new AmpleException("AMP5243", "There are too many songs with this name.");
            files.Add((songPath, Encoding.UTF8.GetBytes(next)));
        }

        await WriteAsync(s, "tracker.import", files, token).ConfigureAwait(false);
        int? version = null;
        if (song is not null && Flag(body, "keepSong"))
        {
            // a page puts the text in the song itself, so that it is one step of its own Undo; the text was made for the version that was checked above
            version = song.Version;
        }
        else if (song is not null)
        {
            try
            {
                version = ChangeDoc(song, body, versionRequired: true, basis: before, _ => next, events);
            }
            catch
            {
                TrackerNewFiles.Forget(s.Root, files);   // all or none: the song did not take them
                throw;
            }
        }

        if (files.Count > 0) events?.Publish("files.changed", new { paths = files.Select(f => f.Path).ToArray() });
        return Ok(new { song = songPath, version, text = next, blocks = made.Blocks, lost = made.Lost, files = files.Select(f => f.Path) });
    }

    /// <summary>Changes a tracker with commands, all or none, as one step. (POST /api/tracker/edit)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Edit(ProjectSession s, EventBus? events, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        if (!body.TryGetProperty("commands", out JsonElement list)) throw new AmpleException("AMP5458", "Give the commands as a list.");
        IReadOnlyList<TrackerEditCommand> commands = TrackerBatch.Read(list);
        (TrackerTarget target, DocSession? song) = await TargetAsync(s, Opt(body, "path"), Opt(body, "song"), Opt(body, "block"), token).ConfigureAwait(false);
        string before = target.Document.Host;
        if (target.InSong) Check(song!, body);
        else if (target.Document.IsText) CheckFile(target.Path, before, Opt(body, "baseVersion"));
        TrackerBatchResult made = await Alone(() => TrackerBatch.Apply(FilesOf(s), target, commands, text => Parsed(s, song, text), token), token).ConfigureAwait(false);
        return await KeepAsync(s, events, target, song, body, before, made.Text, made.Files, made.Said, token).ConfigureAwait(false);
    }

    /// <summary>What an export would lose. (POST /api/tracker/export/plan)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ExportPlan(ProjectSession s, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        (TrackerTarget target, _) = await TargetAsync(s, Opt(body, "path"), Opt(body, "song"), Opt(body, "block"), token).ConfigureAwait(false);
        return Ok(TrackerReport.Losses(await Alone(() => PlanOf(target, body, token), token).ConfigureAwait(false)));
    }

    /// <summary>Writes a tracker as a module: into the project, or as a download. (POST /api/tracker/export)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Export(ProjectSession s, EventBus? events, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        (TrackerTarget target, _) = await TargetAsync(s, Opt(body, "path"), Opt(body, "song"), Opt(body, "block"), token).ConfigureAwait(false);
        IReadOnlyList<(string Path, byte[] Bytes)> files = await Alone(
            () => TrackerExporter.Write(target.Loaded, PlanOf(target, body, token), Opt(body, "acceptedPlanId"), Subsong(body), token), token).ConfigureAwait(false);
        string into = Opt(body, "into") ?? "project";
        if (into == "download")
        {
            if (files.Count == 1) return Results.File(files[0].Bytes, "application/octet-stream", files[0].Path);
            return Results.File(Zip(files), "application/zip", Path.GetFileNameWithoutExtension(files[0].Path) + ".zip");
        }

        if (into != "project") throw new AmpleException("AMP5458", "The export goes into project or download.");

        // a free name for the file; the samples of a text lie in a folder that the text names, so the two get the same free name
        string stem = Path.GetFileNameWithoutExtension(files[0].Path), extension = Path.GetExtension(files[0].Path);
        string wanted = TrackerImporter.Folder + "/" + stem;
        for (int again = 2; Taken(s, wanted + extension) || (files.Count > 1 && Taken(s, wanted)); again++)
        {
            if (again > 999) throw new AmpleException("AMP5243", $"There are too many files with the name {stem}.");
            wanted = TrackerImporter.Folder + "/" + stem + "-" + again.ToString(CultureInfo.InvariantCulture);
        }

        List<(string Path, byte[] Bytes)> named = [];
        if (files.Count > 1)
        {
            TrackerExtract text = await Alone(() => TrackerImport.ToText(target.Module, wanted[(TrackerImporter.Folder.Length + 1)..], token), token).ConfigureAwait(false);
            named.Add((wanted + extension, Encoding.UTF8.GetBytes(text.Text)));
            named.AddRange(text.Files.Select(f => (TrackerImporter.Folder + "/" + f.Path, f.Bytes)));
        }
        else
        {
            named.Add((wanted + extension, files[0].Bytes));
        }

        await WriteAsync(s, "tracker.export", named, token).ConfigureAwait(false);
        events?.Publish("files.changed", new { paths = named.Select(f => f.Path).ToArray() });
        return Ok(new { path = named[0].Path, bytes = named[0].Bytes.Length, files = named.Select(f => f.Path) });
    }

    /// <summary>A short WAV of one note or one pattern. (POST /api/tracker/audition)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Audition(ProjectSession s, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        (TrackerTarget target, _) = await TargetAsync(s, Opt(body, "path"), Opt(body, "song"), Opt(body, "block"), token).ConfigureAwait(false);
        byte[] wav = await Alone(
            () => body.TryGetProperty("pattern", out JsonElement p) && p.ValueKind == JsonValueKind.Number
                ? TrackerAudition.Pattern(target, p.TryGetInt32(out int pattern) ? pattern : -1, token)
                : TrackerAudition.Note(target, Whole(body, "instrument", 1), Opt(body, "note") ?? "C-5", Real(body, "seconds", 1), token),
            token).ConfigureAwait(false);
        return Results.File(wav, "audio/wav");
    }

    /// <summary>Gives a missing sample its file: a copy goes where the module looks for it. (POST /api/tracker/samples/resolve)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request: <c>file</c> is a WAV of the project (an upload goes there first).</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Resolve(ProjectSession s, EventBus? events, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        (TrackerTarget target, _) = await TargetAsync(s, Opt(body, "path"), Opt(body, "song"), Opt(body, "block"), token).ConfigureAwait(false);
        int number = Whole(body, "sample", 0);
        string? name = Opt(body, "name");
        TrackerMissingSample missing = target.Loaded.Missing.FirstOrDefault(m => number > 0 ? m.Sample == number : m.Name == name)
            ?? throw new AmpleException("AMP5458", "That sample is not missing.");
        string file = TrackerPaths.Beside(string.Empty, Str(body, "file")) ?? throw new AmpleException("AMP5201", "The file is not in the project.");
        byte[] bytes = ReadProject(s, file);
        if (bytes.Length < 12 || !bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8)) throw new AmpleException("AMP5810", $"{file} is not a WAV file.");
        string to = TrackerPaths.Beside(missing.Folder, missing.Name) ?? throw new AmpleException("AMP5201", "The module names a file outside the project.");
        if (Taken(s, to)) throw new AmpleException("AMP5243", $"There is already a file {to}. It is not replaced (AMP7121).");
        await WriteAsync(s, "tracker.sample", [(to, bytes)], token).ConfigureAwait(false);
        events?.Publish("files.changed", new { paths = new[] { to } });
        (TrackerTarget now, _) = await TargetAsync(s, Opt(body, "path"), Opt(body, "song"), Opt(body, "block"), token).ConfigureAwait(false);
        return Ok(new { path = to, missing = now.Loaded.Missing.Select(m => new { m.Sample, m.Name, m.Folder, m.Sentence }) });
    }

    /// <summary>The tracker that a request names.</summary>
    /// <param name="s">The project.</param>
    /// <param name="path">A module or an .ampletracker file, or null.</param>
    /// <param name="song">The song, or null.</param>
    /// <param name="block">Its block; may be left out when there is one tracker.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The tracker and the open song.</returns>
    /// <exception cref="AmpleException">Neither or both are given, or it is not there.</exception>
    internal static async Task<(TrackerTarget Target, DocSession? Song)> TargetAsync(ProjectSession s, string? path, string? song, string? block, CancellationToken token)
    {
        if (string.IsNullOrEmpty(path) == string.IsNullOrEmpty(song)) throw new AmpleException("AMP5458", "Name a tracker with path, or with song and block.");
        BuildFiles files = FilesOf(s);
        if (!string.IsNullOrEmpty(path)) return (await Alone(() => TrackerTarget.OfPath(files, path, null, token), token).ConfigureAwait(false), null);
        DocSession open = await s.DocAsync(song!, token).ConfigureAwait(false);
        string text = open.Text;
        return (await Alone(() => TrackerTarget.OfSong(files, text, song!, block, t => Parsed(s, open, t), token), token).ConfigureAwait(false), open);
    }

    /// <summary>Keeps a changed tracker: new files first, then the song or the text; a song that changed meanwhile takes the files back.</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus, or null.</param>
    /// <param name="target">The tracker as it was.</param>
    /// <param name="song">The open song when the text lies in one.</param>
    /// <param name="body">The request, with the version it was made for.</param>
    /// <param name="before">The text it was made of.</param>
    /// <param name="after">The new text.</param>
    /// <param name="files">The new files.</param>
    /// <param name="said">What the person has to know.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The answer.</returns>
    private static async Task<IResult> KeepAsync(
        ProjectSession s, EventBus? events, TrackerTarget target, DocSession? song, JsonElement body, string before, string after,
        IReadOnlyList<(string Path, byte[] Bytes)> files, IReadOnlyList<string> said, CancellationToken token)
    {
        if (files.Count > 0) await WriteAsync(s, "tracker.edit", files, token).ConfigureAwait(false);
        object version;
        try
        {
            if (target.InSong)
            {
                version = ChangeDoc(song!, body, versionRequired: true, basis: before, _ => after, events);
            }
            else
            {
                await SaveTextAsync(s, target.Path, before, after, token).ConfigureAwait(false);
                version = Sha(after);
            }
        }
        catch
        {
            TrackerNewFiles.Forget(s.Root, files);
            throw;
        }

        string[] changed = target.InSong ? [.. files.Select(f => f.Path)] : [target.Path, .. files.Select(f => f.Path)];
        if (changed.Length > 0) events?.Publish("files.changed", new { paths = changed });
        return Ok(new { target.Path, block = target.InSong ? target.Block.Name : null, version, text = after, files = files.Select(f => f.Path), said });
    }

    /// <summary>Writes a text file of the project when it still is what the writer saw: the check and the write are one step for every route that uses the gate.</summary>
    /// <param name="s">The project.</param>
    /// <param name="path">The file.</param>
    /// <param name="before">The text it had.</param>
    /// <param name="after">The new text.</param>
    /// <param name="token">Stops the wait and the write.</param>
    /// <returns>The task.</returns>
    /// <exception cref="AmpleException">AMP5280: it changed meanwhile.</exception>
    internal static async Task SaveTextAsync(ProjectSession s, string path, string before, string after, CancellationToken token)
    {
        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        using KeyedGates.Held gate = await UploadGates.EnterAsync(full, token).ConfigureAwait(false);
        CheckFile(path, File.Exists(full) ? await File.ReadAllTextAsync(full, token).ConfigureAwait(false) : string.Empty, Sha(before));
        await s.Bus.ExecuteAsync(new WriteFileCommand(path, after), token).ConfigureAwait(false);
    }

    /// <summary>The version of a text file: the hash of its text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>64 hexadecimal digits.</returns>
    internal static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Refuses a change that was made for another text of a file.</summary>
    /// <param name="path">The file, for the message.</param>
    /// <param name="now">Its text now.</param>
    /// <param name="version">The version the change was made for.</param>
    /// <exception cref="AmpleException">AMP5280: it changed.</exception>
    internal static void CheckFile(string path, string now, string? version)
    {
        if (!string.Equals(Sha(now), version, StringComparison.OrdinalIgnoreCase)) throw new AmpleException("AMP5280", $"{path} changed; read it again and do the change once more.");
    }

    private static async Task<IResult> Read(ProjectSession s, HttpContext c, Func<TrackerTarget, object?, CancellationToken, IResult> answer)
    {
        CancellationToken token = c.RequestAborted;
        (TrackerTarget target, DocSession? song) = await TargetAsync(s, Asked(c, "path"), Asked(c, "song"), Asked(c, "block"), token).ConfigureAwait(false);
        object? version = target.InSong ? song!.Version : target.Document.IsText ? Sha(target.Document.Host) : null;
        return await Alone(() => answer(target, version, token), token).ConfigureAwait(false);
    }

    private static async Task<T> Alone<T>(Func<T> work, CancellationToken token)
    {
        await Analyses.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(work, token).ConfigureAwait(false);
        }
        finally
        {
            Analyses.Release();
        }
    }

    private static async Task WriteAsync(ProjectSession s, string kind, IReadOnlyList<(string Path, byte[] Bytes)> files, CancellationToken token)
    {
        if (files.Count == 0) return;
        foreach ((string path, _) in files)
        {
            if (HasProjectLink(s.Fs, s.Root, path)) throw new AmpleException("AMP5243", "Project files inside links cannot be changed.");
        }

        string payload = JsonSerializer.Serialize(new { files = files.Select(f => new { path = f.Path, bytes = f.Bytes.Length }) });
        await s.Bus.RunAsync(
            kind, payload,
            () => TrackerNewFiles.Write(s.Root, files) is { } problem ? throw new AmpleException("AMP5243", problem) : ValueTask.CompletedTask,
            token).ConfigureAwait(false);
    }

    private static async Task<byte[]> BodyBytes(HttpContext c, long most)
    {
        string said = $"The file is larger than {(most >> 20).ToString(CultureInfo.InvariantCulture)} MiB.";
        if (c.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = most + 1;
        if (c.Request.ContentLength > most) throw new AmpleException("AMP5814", said);
        await using MemoryStream buffer = new();
        byte[] chunk = new byte[81_920];
        int read;
        while ((read = await c.Request.Body.ReadAsync(chunk, c.RequestAborted).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > most) throw new AmpleException("AMP5814", said);
            await buffer.WriteAsync(chunk.AsMemory(0, read), c.RequestAborted).ConfigureAwait(false);
        }

        return buffer.ToArray();
    }

    // the bytes of a file of the project, not larger than the server reads
    private static byte[] ReadProject(ProjectSession s, string path)
    {
        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        if (ProjectPath.IsPrivate(path) || !File.Exists(full)) throw new AmpleException("AMP5243", $"There is no file {path} in the project.");
        if (new FileInfo(full).Length > TrackerLimits.Server.MaxFileBytes) throw new AmpleException("AMP5814", $"{path} is too large.");
        return File.ReadAllBytes(full);
    }

    private static bool Same(ProjectSession s, string path, string sha)
    {
        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        return File.Exists(full) && Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(full))) == sha;
    }

    private static bool Taken(ProjectSession s, string path)
    {
        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        return File.Exists(full) || Directory.Exists(full);
    }

    private static byte[] Zip(IReadOnlyList<(string Path, byte[] Bytes)> files)
    {
        using MemoryStream made = new();
        using (System.IO.Compression.ZipArchive zip = new(made, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, byte[] bytes) in files)
            {
                using Stream entry = zip.CreateEntry(path, System.IO.Compression.CompressionLevel.Fastest).Open();
                entry.Write(bytes);
            }
        }

        return made.ToArray();
    }

    private static TrackerExportPlan PlanOf(TrackerTarget target, JsonElement body, CancellationToken token)
    {
        string wanted = Str(body, "target");
        if (!TrackerExporter.Targets.Any(t => t.Id == wanted))
        {
            throw new AmpleException("AMP5458", $"The target is one of {string.Join(", ", TrackerExporter.Targets.Select(t => t.Id))}.");
        }

        return TrackerExporter.Plan(target.Loaded, target.InSong ? target.Block.Name : Path.GetFileName(target.Path), wanted, Subsong(body), token);
    }

    /// <summary>The files of the project, as a build reads them.</summary>
    /// <param name="s">The project.</param>
    /// <returns>The files.</returns>
    internal static BuildFiles FilesOf(ProjectSession s) => BuildFiles.Of(s.Root, s.AmpleRoot);

    // the song as the editor reads it; a changed text is read the same way
    private static AmpleDocument Parsed(ProjectSession s, DocSession? song, string text) =>
        song is not null && ReferenceEquals(text, song.Text) ? s.Parse(song) : s.ParseWritten(text);

    private static int Subsong(JsonElement body) => Math.Max(1, Whole(body, "subsong", 1));

    private static string Asked(HttpContext c, string name) => c.Request.Query[name].ToString();

    private static bool Flag(JsonElement body, string name) => body.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    // a word that may also be written as a number
    private static string? Word(JsonElement body, string name) =>
        body.TryGetProperty(name, out JsonElement v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;

    private static int Whole(JsonElement body, string name, int without)
    {
        if (!body.TryGetProperty(name, out JsonElement v) || v.ValueKind == JsonValueKind.Null) return without;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int number) ? number : throw new AmpleException("AMP5458", $"{name} is a whole number.");
    }

    private static double Real(JsonElement body, string name, double without)
    {
        if (!body.TryGetProperty(name, out JsonElement v) || v.ValueKind == JsonValueKind.Null) return without;
        return v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double number) ? number : throw new AmpleException("AMP5458", $"{name} is a number.");
    }

    private static int Number(string text, int without, int least, int most, string name)
    {
        if (text.Length == 0) return without;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= least && number <= most
            ? number
            : throw new AmpleException("AMP5458", FormattableString.Invariant($"{name} is a whole number from {least} to {most}."));
    }
}
