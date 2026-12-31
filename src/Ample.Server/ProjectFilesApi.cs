using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The project file routes (#2544, step 7): files, tree, audio, peaks, preview, usage, copy, folders, conversion, export, a new project
/// and song, and plain text files. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls
/// these handlers.
/// </summary>
internal static class ProjectFilesApi
{
    /// <summary>Remembers the song that was open last. (POST /api/project/last-song)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> LastSong(ProjectSession s, HttpContext c)
    {
        string path = Str(await Body(c), "path").Replace('\\', '/');
        if (!path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)) throw new AmpleException("AMP5243", "Choose a song in this project.");
        await s.DocAsync(path, c.RequestAborted).ConfigureAwait(false);
        RecentProjects.RememberSong(s.Library.Home, s.Root, s.Manifest.Name, s.Manifest.Id.ToString("D"), path, s.Clock);
        return Ok(new { path });
    }

    /// <summary>The files of the project. (GET /api/project/files)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Files(ProjectSession s, HttpContext c)
    {
        bool hashes = c.Request.Query["hashes"].ToString() == "1";
        return Ok(Ample.Audio.IO.LinkWalk.Files(s.Root)
            .Where(f => !ProjectPath.IsPrivate(Path.GetRelativePath(s.Root, f)))
            .Select(f => new
            {
                path = Path.GetRelativePath(s.Root, f).Replace('\\', '/'),
                size = new FileInfo(f).Length,
                modified = File.GetLastWriteTimeUtc(f),
                sha256 = hashes ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))) : null,
            })
            .OrderBy(f => f.path, StringComparer.Ordinal));
    }

    /// <summary>The project as a download. (GET /api/project/export)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Export(ProjectSession s, HttpContext c)
    {
        string file = ProjectExports.Source(s.Root, c.Request.Query["path"].ToString());
        if (!File.Exists(file)) throw new AmpleException("AMP5243", "Select a file; folders export as ZIP.");
        return Results.File(file, "application/octet-stream", Path.GetFileName(file), enableRangeProcessing: true);
    }

    /// <summary>Exports the project. (POST /api/project/export)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ExportTo(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        int depth = body.TryGetProperty("bitDepth", out JsonElement d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 24;
        bool limiter = !body.TryGetProperty("limiter", out JsonElement l) || l.ValueKind != JsonValueKind.False;
        bool dither = !body.TryGetProperty("dither", out JsonElement dt) || dt.ValueKind != JsonValueKind.False;
        return Ok(ProjectExports.Start(s.Root, Str(body, "path"), Str(body, "format"), new ProjectExports.ExportChoice(depth, limiter, dither)));
    }

    /// <summary>Streams an audio file of the project, or a file that a browser twin plays from: a module, an FM instrument or a scale.
    /// <c>as=wav</c> gives a FLAC file as WAV. (GET /api/project/audio)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Audio(ProjectSession s, HttpContext c)
    {
        string relative = c.Request.Query["path"].ToString().Replace('\\', '/').Trim('/');
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        string extension = Path.GetExtension(relative).ToLowerInvariant();
        string contentType = extension switch
        {
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            ".ogg" => "audio/ogg",
            ".m4a" => "audio/mp4",
            ".flac" => "audio/flac",
            ".aif" or ".aiff" => "audio/aiff",
            ".sfz" or ".ampletracker" or ".scl" => "text/plain",

            // what the browser twins of the tracker and the opl block read: modules and FM instruments
            ".mod" or ".nst" or ".m15" or ".stk" or ".wow" or ".s3m" or ".xm" or ".it" or ".mptm" or ".sbi" or ".s3i" => "application/octet-stream",
            _ => string.Empty
        };
        if (ProjectPath.IsPrivate(relative, anyDepth: true) || contentType.Length == 0 || !s.Fs.FileExists(full) ||
            HasProjectLink(s.Fs, s.Root, relative))
        {
            throw new AmpleException("AMP5243", "The project audio file does not exist or cannot be played.");
        }

        // the browser core reads WAV only: a FLAC sample of a tracker comes decoded, the way a build reads it (as=wav)
        if (extension == ".flac" && c.Request.Query["as"].ToString() == "wav")
        {
            if (new FileInfo(full).Length > Ample.Tracker.TrackerLimits.Server.MaxFileBytes) throw new AmpleException("AMP5243", "The file is too large for a sample of a tracker.");
            return Results.File(Ample.Audio.Tracker.TrackerFiles.SoundOf(full, c.RequestAborted), "audio/wav");
        }

        return Results.File(s.Fs.OpenRead(full), contentType, enableRangeProcessing: true);
    }

    /// <summary>A file of a sample set. (GET /api/sampleset/file)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult SampleSetFile(ProjectSession s, HttpContext c)
    {
        string path = Ample.Audio.Engine.SampleFolderFiles.FileOf(s.Root, s.AmpleRoot, c.Request.Query["folder"].ToString(), c.Request.Query["name"].ToString());
        return Results.File(File.OpenRead(path), "audio/wav");
    }

    /// <summary>The folder tree of the project. (GET /api/project/tree)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Tree(ProjectSession s, HttpContext c)
    {
        string relative = c.Request.Query["path"].ToString();
        int depth = int.TryParse(c.Request.Query["depth"], out int requested) ? Math.Clamp(requested, 0, 8) : 0;
        string full;
        try
        {
            full = relative.Length == 0 ? s.Root : ProjectPath.Resolve(s.Fs, s.Root, relative);
        }
        catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5203" && HasProjectLink(s.Fs, s.Root, relative))
        {
            // a link to somewhere outside the project (a junction to a sample library): builds read it, the panel does not list what is behind it
            return Ok(new { path = relative.Replace('\\', '/'), link = true, children = Array.Empty<ProjectTreeItem>() });
        }

        if (!Directory.Exists(full) || ProjectPath.IsPrivate(Path.GetRelativePath(s.Root, full), anyDepth: true)) throw new AmpleException("AMP5243", "The project folder does not exist.");
        return Ok(new { path = relative.Replace('\\', '/'), link = false, children = ProjectTree(s, full, depth, c.Request.Query["hidden"].ToString() == "1") });
    }

    /// <summary>The hash of a project file. (GET /api/project/hash)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Hash(ProjectSession s, HttpContext c)
    {
        string relative = c.Request.Query["path"].ToString().Replace('\\', '/').Trim('/');
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        if (ProjectPath.IsPrivate(relative, anyDepth: true) || !s.Fs.FileExists(full) || HasProjectLink(s.Fs, s.Root, relative))
        {
            throw new AmpleException("AMP5243", "The project file does not exist or cannot be read.");
        }
        await using Stream stream = s.Fs.OpenRead(full);
        byte[] digest = await System.Security.Cryptography.SHA256.HashDataAsync(stream, c.RequestAborted).ConfigureAwait(false);
        return Ok(new { path = relative, sha256 = Convert.ToHexStringLower(digest) });
    }

    /// <summary>The waveform peaks of an audio file. (GET /api/project/peaks)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> WavePeaks(ProjectSession s, HttpContext c)
    {
        string relative = c.Request.Query["path"].ToString().Replace('\\', '/').Trim('/');
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        FileInfo info = new(full);
        if (ProjectPath.IsPrivate(relative, anyDepth: true) || !s.Fs.FileExists(full) || HasProjectLink(s.Fs, s.Root, relative) ||
            Path.GetExtension(relative).ToLowerInvariant() is not (".wav" or ".mp3" or ".flac" or ".ogg" or ".aif" or ".aiff"))
        {
            throw new AmpleException("AMP5285", "The file cannot be previewed.");
        }
        string extension = Path.GetExtension(relative).ToLowerInvariant();
        if (info.Length > (extension == ".wav" ? 128L : 64L) * 1024 * 1024) throw new AmpleException("AMP5285", "This audio file is too large for a preview.");
        // the latest known summary of this file is kept on disk (one per file: a changed file replaces it); a compressed file is decoded once with ffmpeg
        return Ok(await ProjectPreviewStore.For(s.Root).GetAsync(relative, full, "peaks", async () =>
        {
            if (extension == ".wav") return Peaks(s.Fs.OpenRead(full), 160);
            byte[] decoded = await DecodeToWavAsync(await File.ReadAllBytesAsync(full, c.RequestAborted).ConfigureAwait(false), extension, c.RequestAborted).ConfigureAwait(false);
            return Peaks(new MemoryStream(decoded), 160);
        }).ConfigureAwait(false));
    }

    /// <summary>A preview of a project file. (GET /api/project/preview)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Preview(ProjectSession s, HttpContext c)
    {
        string relative = c.Request.Query["path"].ToString().Replace('\\', '/').Trim('/');
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        FileInfo info = new(full);
        string extension = Path.GetExtension(relative).ToLowerInvariant();
        if (ProjectPath.IsPrivate(relative, anyDepth: true) || !s.Fs.FileExists(full) || HasProjectLink(s.Fs, s.Root, relative))
        {
            throw new AmpleException("AMP5285", "The file cannot be previewed.");
        }
        if (info.Length > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5285", "This file is too large for a project preview.");
        JsonNode preview = ProjectPreviewStore.For(s.Root).Get(relative, full, "preview", () =>
        {
            if (extension is ".mid" or ".midi") return MidiProjectPreview(ReadProjectPreviewBytes(s.Fs.OpenRead(full), SmfLimits.Standard.MaxFileBytes));
            if (extension == ".amplet")
            {
                string text = System.Text.Encoding.UTF8.GetString(ReadProjectPreviewBytes(s.Fs.OpenRead(full), 1024 * 1024));
                AmpleDocument song = Parser.Parse(text, s.Spec);
                return new { kind = "song", tempo = song.Project?.Tempo ?? 0, blocks = song.Blocks.Count(block => !block.Skipped) };
            }
            if (extension == ".module") return new { kind = "module" };
            if (extension == ".amplec") return new { kind = "component" };
            if (extension is ".lyr" or ".lrc" or ".srt" or ".txt")
            {
                string text = System.Text.Encoding.UTF8.GetString(ReadProjectPreviewBytes(s.Fs.OpenRead(full), 256 * 1024));
                string[] lines = text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n').Take(5).Select(line => line.Length > 96 ? line[..96] : line).ToArray();
                return new { kind = "lyrics", lines };
            }
            return new { kind = "file", extension };
        });
        return Ok(preview);
    }

    /// <summary>Where a project file is used. (GET /api/project/usage)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Usage(ProjectSession s, HttpContext c)
    {
        string requested = c.Request.Query["path"].ToString().Replace('\\', '/').Trim('/');
        string full = ProjectPath.Resolve(s.Fs, s.Root, requested);
        if (ProjectPath.IsPrivate(requested, anyDepth: true) || (!s.Fs.FileExists(full) && !s.Fs.DirectoryExists(full)))
        {
            throw new AmpleException("AMP5243", "The project file or folder does not exist.");
        }
        bool isDirectory = s.Fs.DirectoryExists(full);
        string prefix = isDirectory ? requested + "/" : requested;
        List<object> users = [];
        foreach (string source in ProjectSourceFiles(s, s.Root))
        {
            string extension = Path.GetExtension(source);
            if (!extension.Equals(".amplet", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".module", StringComparison.OrdinalIgnoreCase)) continue;
            string relative = Path.GetRelativePath(s.Root, source).Replace('\\', '/');
            AmpleDocument document;
            if (extension.Equals(".module", StringComparison.OrdinalIgnoreCase)) document = s.ParseModule((await s.ModuleDocAsync(relative, c.RequestAborted).ConfigureAwait(false)).Document);
            else document = s.Parse(await s.DocAsync(relative, c.RequestAborted).ConfigureAwait(false));
            foreach (BlockNode block in document.Blocks.Where(block => !block.Skipped))
                foreach (Parameter parameter in block.Parameters)
                {
                    string value = parameter.Value.Replace('\\', '/').Trim();
                    bool matches = isDirectory ? value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) : string.Equals(value, requested, StringComparison.OrdinalIgnoreCase);
                    if (matches) users.Add(new { path = relative, block = block.Name, type = block.Type, block.Line, parameter = parameter.Name });
                }
        }

        return Ok(new { path = requested, users });
    }

    /// <summary>Removes a project file. (DELETE /api/project/file)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> DeleteFile(ProjectSession s, EventBus? events, HttpContext c)
    {
        string relative = c.Request.Query["path"].ToString().Replace('\\', '/').Trim('/');
        if (ProjectPath.IsPrivate(relative, anyDepth: true)) throw new AmpleException("AMP5285", "Files cannot be deleted from the private project folder.");
        if (Ample.Storage.Projects.DemoSongRules.IsDemo(relative) && Ample.Storage.Projects.DemoSongRules.IsProtected(s.Root))
        {
            throw new AmpleException("AMP5285", Ample.Storage.Projects.DemoSongRules.Refusal);
        }
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        if (!s.Fs.FileExists(full) || HasProjectLink(s.Fs, s.Root, relative)) throw new AmpleException("AMP5243", "The project file does not exist or cannot be changed.");
        await s.Bus.ExecuteAsync(new DeleteFileCommand(relative), c.RequestAborted).ConfigureAwait(false);
        events!.Publish("files.changed", new { paths = new[] { relative } });
        return Ok(new { path = relative, deleted = true });
    }

    /// <summary>Removes a project folder. (DELETE /api/project/folder)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> DeleteFolder(ProjectSession s, EventBus? events, HttpContext c)
    {
        string relative = c.Request.Query["path"].ToString().Replace('\\', '/').Trim('/');
        if (ProjectPath.IsPrivate(relative, anyDepth: true)) throw new AmpleException("AMP5285", "Private project folders cannot be deleted.");
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        if (!s.Fs.DirectoryExists(full) || HasProjectLink(s.Fs, s.Root, relative) || s.Fs.GetFiles(full).Count != 0 || s.Fs.GetDirectories(full).Count != 0)
        {
            throw new AmpleException("AMP5243", "Only an empty project folder can be deleted.");
        }
        await s.Bus.ExecuteAsync(new DeleteFolderCommand(relative), c.RequestAborted).ConfigureAwait(false);
        events!.Publish("files.changed", new { paths = new[] { relative } });
        return Ok(new { path = relative, deleted = true });
    }

    /// <summary>Makes a project folder. (POST /api/project/folder)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> NewFolder(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement body = await Body(c);
        string relative = Str(body, "path").Replace('\\', '/').Trim('/');
        if (ProjectPath.IsPrivate(relative, anyDepth: true) || Path.GetFileName(relative).Length is 0 or > 128) throw new AmpleException("AMP5285", "The folder path is invalid or private.");
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        string parent = Path.GetDirectoryName(full)!;
        if (!s.Fs.DirectoryExists(parent) || HasProjectLink(s.Fs, s.Root, relative) || s.Fs.DirectoryExists(full) || s.Fs.FileExists(full))
        {
            throw new AmpleException("AMP5243", "The parent folder must exist and the destination must be unused.");
        }
        await s.Bus.ExecuteAsync(new CreateFolderCommand(relative), c.RequestAborted).ConfigureAwait(false);
        events!.Publish("files.changed", new { paths = new[] { relative } });
        return Ok(new { path = relative, created = true });
    }

    /// <summary>Converts an audio file of the project. (POST /api/project/convert-audio)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ConvertAudio(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement body = await Body(c);
        string relative = Str(body, "path").Replace('\\', '/').Trim('/');
        string extension = Path.GetExtension(relative).ToLowerInvariant();
        if (!CompressedAudioExtensions.Contains(extension, StringComparer.Ordinal) || ProjectPath.IsPrivate(relative, anyDepth: true))
        {
            throw new AmpleException("AMP5285", "Only an MP3, Ogg or FLAC file of the project can be converted.");
        }
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        if (!s.Fs.FileExists(full) || HasProjectLink(s.Fs, s.Root, relative)) throw new AmpleException("AMP5243", "The audio file does not exist or cannot be used.");
        string wavRelative = relative[..^extension.Length] + ".wav";
        if (s.Fs.FileExists(ProjectPath.Resolve(s.Fs, s.Root, wavRelative))) return Ok(new { path = wavRelative, created = false });
        byte[] wav = await DecodeToWavAsync(await File.ReadAllBytesAsync(full, c.RequestAborted).ConfigureAwait(false), extension, c.RequestAborted).ConfigureAwait(false);
        await s.Bus.ExecuteAsync(new ImportFileCommand(wavRelative, wav), c.RequestAborted).ConfigureAwait(false);
        events!.Publish("files.changed", new { paths = new[] { wavRelative } });
        return Ok(new { path = wavRelative, created = true });
    }

    /// <summary>Copies a project file or folder. (POST /api/project/copy)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Copy(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement body = await Body(c);
        string source = Str(body, "source").Replace('\\', '/').Trim('/');
        string destination = Str(body, "destination").Replace('\\', '/').Trim('/');
        bool Private(string path) => ProjectPath.IsPrivate(path, anyDepth: true);
        if (source.Length == 0 || destination.Length == 0 || Private(source) || Private(destination) || Path.GetFileName(destination).Length is 0 or > 128)
        {
            throw new AmpleException("AMP5285", "The source or the destination of the copy is not valid.");
        }
        string from = ProjectPath.Resolve(s.Fs, s.Root, source), to = ProjectPath.Resolve(s.Fs, s.Root, destination);
        bool isFile = s.Fs.FileExists(from), isFolder = s.Fs.DirectoryExists(from);
        if ((!isFile && !isFolder) || HasProjectLink(s.Fs, s.Root, source) || HasProjectLink(s.Fs, s.Root, destination))
        {
            throw new AmpleException("AMP5243", "The source does not exist or cannot be copied.");
        }
        if (s.Fs.FileExists(to) || s.Fs.DirectoryExists(to)) throw new AmpleException("AMP5243", $"There is already something called {destination}.");
        if (isFolder && (destination + "/").StartsWith(source + "/", StringComparison.Ordinal)) throw new AmpleException("AMP5285", "A folder cannot be copied into itself.");
        if (!s.Fs.DirectoryExists(Path.GetDirectoryName(to)!)) throw new AmpleException("AMP5243", "The folder of the destination does not exist.");
        async Task CopyAsync(string fromPath, string toRelative)
        {
            if (s.Fs.DirectoryExists(fromPath))
            {
                await s.Bus.ExecuteAsync(new CreateFolderCommand(toRelative), c.RequestAborted).ConfigureAwait(false);
                foreach (string entry in s.Fs.GetDirectories(fromPath).Concat(s.Fs.GetFiles(fromPath)))
                {
                    string name = Path.GetFileName(entry);
                    if (name.Equals(".ample", StringComparison.OrdinalIgnoreCase) || s.Fs.GetLinkTarget(entry) is not null) continue;
                    await CopyAsync(entry, toRelative + "/" + name).ConfigureAwait(false);
                }

                return;
            }

            await s.Bus.ExecuteAsync(new ImportFileCommand(toRelative, await File.ReadAllBytesAsync(fromPath, c.RequestAborted).ConfigureAwait(false)), c.RequestAborted).ConfigureAwait(false);
        }

        await CopyAsync(from, destination).ConfigureAwait(false);
        events!.Publish("files.changed", new { paths = new[] { destination } });
        return Ok(new { path = destination });
    }

    /// <summary>Makes a new project. (POST /api/project/new)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> NewProject(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement body = await Body(c);
        string kindId = Str(body, "kind");
        string name = Str(body, "name");
        string? folder = Opt(body, "folder");
        if (kindId == "song" && string.IsNullOrWhiteSpace(folder))
        {
            // the same answer as for the other kinds, so the page opens the song it made
            (string songPath, int settings) = await CreateSongAsync(s, name.Trim().Replace(' ', '-'), Opt(body, "template"), c.RequestAborted).ConfigureAwait(false);
            return Ok(new { path = songPath, kind = kindId, isFolder = false, open = NewFileKinds.Find(kindId)!.Open, settings });
        }

        NewFile item = NewFileKinds.Build(kindId, name, folder, 100, s.Manifest.MasterSeed);
        if (ProjectPath.IsPrivate(item.Path, anyDepth: true) || HasProjectLink(s.Fs, s.Root, item.Path))
        {
            throw new AmpleException("AMP5285", "Nothing can be created in the private project folder or inside a link.");
        }
        string full = ProjectPath.Resolve(s.Fs, s.Root, item.Path);
        if (s.Fs.FileExists(full) || s.Fs.DirectoryExists(full)) throw new AmpleException("AMP5243", $"There is already something called {item.Path}.");
        // the default folders (lyrics, assets/midi...) are made when they are not there yet
        string[] parts = item.Path.Split('/');
        string built = string.Empty;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            built = built.Length == 0 ? parts[i] : built + "/" + parts[i];
            if (!s.Fs.DirectoryExists(ProjectPath.Resolve(s.Fs, s.Root, built))) await s.Bus.ExecuteAsync(new CreateFolderCommand(built), c.RequestAborted).ConfigureAwait(false);
        }

        if (item.IsFolder) await s.Bus.ExecuteAsync(new CreateFolderCommand(item.Path), c.RequestAborted).ConfigureAwait(false);
        else await s.Bus.ExecuteAsync(new ImportFileCommand(item.Path, item.Bytes!), c.RequestAborted).ConfigureAwait(false);
        events!.Publish("files.changed", new { paths = new[] { item.Path } });
        return Ok(new { path = item.Path, kind = kindId, isFolder = item.IsFolder, open = NewFileKinds.Find(kindId)!.Open });
    }

    /// <summary>Reads a text file of the project. (GET /api/file)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetFile(ProjectSession s, HttpContext c)
    {
        string rel = c.Request.Query["path"].ToString();
        string full = ProjectPath.Resolve(s.Fs, s.Root, rel);
        bool allowed = TextFile(rel) || Path.GetFileName(rel) == "ample.lock";
        if (allowed && !File.Exists(full) && c.Request.Query["optional"] == "1")
        {
            return Ok(new { path = rel, text = (string?)null });   // a sidecar the page may or may not have (notes, navigation): absent is an answer, not an error in the browser console
        }

        if (!allowed || !File.Exists(full))
        {
            throw new AmpleException("AMP5243", $"There is no editable text file '{rel}' in the project.");
        }

        string text = File.ReadAllText(full);
        return Ok(new { path = rel, text, version = TrackerApi.Sha(text) });
    }

    /// <summary>Writes a text file of the project. (PUT /api/file)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PutFile(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string rel = Str(b, "path");
        if (!TextFile(rel))
        {
            throw new AmpleException("AMP5285", "Only text files of the project (lyrics, chords, notes, data) can be written this way; songs go through the document API.");
        }

        string text = Str(b, "text");
        if (Opt(b, "baseVersion") is { Length: > 0 } version)
        {
            // an editor of a text says which text it changed: another one is not written over (409)
            string full = ProjectPath.Resolve(s.Fs, s.Root, rel);
            string now = File.Exists(full) ? await File.ReadAllTextAsync(full, c.RequestAborted) : string.Empty;
            TrackerApi.CheckFile(rel, now, version);
            await TrackerApi.SaveTextAsync(s, rel, now, text, c.RequestAborted);
        }
        else
        {
            await s.Bus.ExecuteAsync(new WriteFileCommand(rel, text), c.RequestAborted);
        }

        return Ok(new { path = rel, saved = true, version = TrackerApi.Sha(text) });
    }

    /// <summary>
    /// Makes a text file of the project that is not there, empty. A file that is there is not touched, also an empty one, and neither is a path that has
    /// unsaved text: both mean that somebody else has it (AMP5280). The check and the write are one step under the gate of the path. (POST /api/file/new)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The path and the word that shows who made it.</returns>
    internal static async Task<IResult> NewFile(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string rel = Str(b, "path");
        if (!TextFile(rel))
        {
            throw new AmpleException("AMP5285", "Only text files of the project (lyrics, chords, notes, data) can be made this way; songs go through the document API.");
        }

        string full = ProjectPath.Resolve(s.Fs, s.Root, rel);
        using KeyedGates.Held gate = await UploadGates.EnterAsync(full, c.RequestAborted).ConfigureAwait(false);
        if (File.Exists(full) || s.Texts.Read(rel) is not null)
        {
            throw new AmpleException("AMP5280", $"{rel} is there already; nothing was written. Read the files again.");
        }

        NewFileCommand make = new(rel);   // it refuses once more, in one step with the making: a writer that does not wait for this gate is not written over
        await s.Bus.ExecuteAsync(make, c.RequestAborted).ConfigureAwait(false);
        return Ok(new { path = rel, created = make.Created, version = TrackerApi.Sha(string.Empty) });
    }

    /// <summary>
    /// Takes a file away that POST /api/file/new made, for the caller that made it and only while it is as it was made: the word fits, the file is empty, it has
    /// no unsaved text and nobody wrote it through the server since. Anything else leaves the file, and the answer says why. (POST /api/file/remove-new)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>Whether the file went, and why not.</returns>
    internal static async Task<IResult> RemoveNewFile(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string rel = Str(b, "path"), created = Str(b, "created");
        if (!TextFile(rel))
        {
            throw new AmpleException("AMP5285", "Only text files of the project (lyrics, chords, notes, data) can be taken away this way.");
        }

        string full = ProjectPath.Resolve(s.Fs, s.Root, rel);
        using KeyedGates.Held gate = await UploadGates.EnterAsync(full, c.RequestAborted).ConfigureAwait(false);
        if (s.Texts.Read(rel) is not null) return Ok(new { path = rel, removed = false, why = "it has unsaved text" });
        try
        {
            // the word, the empty file and the removal are one step under the lock that every command that writes a file takes (NewFiles)
            await s.Bus.ExecuteAsync(new RemoveNewFileCommand(rel, created), c.RequestAborted).ConfigureAwait(false);
        }
        catch (AmpleException refused) when (refused.DiagnosticCode == "AMP5280")
        {
            return Ok(new { path = rel, removed = false, why = refused.Message });
        }

        return Ok(new { path = rel, removed = true });
    }

    /// <summary>Makes a new song. (POST /api/songs)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> NewSong(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        (string path, int settings) = await CreateSongAsync(s, Str(b, "name"), Opt(b, "template"), c.RequestAborted);
        return Ok(new { path, settings });
    }

    /// <summary>The starting points of a new song. (GET /api/songs/templates)</summary>
    /// <returns>The answer.</returns>
    internal static IResult SongTemplateList() => Ok(new { templates = SongTemplates.All, first = SongTemplates.DefaultId });

    /// <summary>The route /api/project. (GET /api/project)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetProject(ProjectSession s)
    {
        string? lastSong = RecentProjects.List(s.Library.Home)
            .FirstOrDefault(project => string.Equals(project.Path, Path.GetFullPath(s.Root), StringComparison.OrdinalIgnoreCase))?.LastSong;
        return Ok(new
        {
            s.Manifest.Id,
            s.Manifest.Name,
            s.Opening,
            folder = s.Root,
            masterSeed = s.Manifest.MasterSeed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            format = s.Manifest.FormatVersion,
            readOnly = false,
            firstRunPending = ReadManifestSync(s).Settings.FirstRun.Pending,
            lastSong,
        });
    }

    /// <summary>The route /api/packs/files. (GET /api/packs/files)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult PackFiles(ProjectSession s)
    {
        SortedSet<string> found = new(StringComparer.Ordinal);
        foreach (string folder in Ample.Audio.IO.AmpleHome.PackFolders(Ample.Audio.IO.AmpleHome.DefaultPath(), s.AmpleRoot, s.Root))
        {
            foreach (string tier in (string[])["free", "licensed"])
            {
                string tierFolder = Path.Combine(folder, tier);
                if (!Directory.Exists(tierFolder)) continue;
                foreach (string file in Directory.EnumerateFiles(tierFolder, "*.wav", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }))
                {
                    string relative = Path.GetRelativePath(tierFolder, file).Replace(Path.DirectorySeparatorChar, '/');
                    if (relative.Contains('/', StringComparison.Ordinal) && found.Count < 500) found.Add("pack:" + relative[..^4]);
                }
            }
        }

        return Ok(new { files = found.ToArray() });
    }

    /// <summary>The route /api/project/export/status. (GET /api/project/export/status)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ExportStatus(ProjectSession s, HttpContext c)
    {
        return Ok(ProjectExports.Status(s.Root, c.Request.Query["id"].ToString()));
    }

    /// <summary>The route /api/project/export/cancel. (POST /api/project/export/cancel)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ExportCancel(ProjectSession s, HttpContext c)
    {
        return Ok(ProjectExports.Cancel(s.Root, Str(await Body(c), "id")));
    }

    /// <summary>The route /api/project/export/download. (GET /api/project/export/download)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ExportDownload(ProjectSession s, HttpContext c)
    {
        return ProjectExports.Download(s.Root, c.Request.Query["id"].ToString());
    }

    /// <summary>The route /api/sampleset/list. (GET /api/sampleset/list)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult SampleSetList(ProjectSession s, HttpContext c)
    {
        Ample.Audio.Engine.SampleFolderFiles.Listing listing = Ample.Audio.Engine.SampleFolderFiles.List(s.Root, s.AmpleRoot, c.Request.Query["folder"].ToString());
        string? tip = Ample.Audio.Engine.PackCatalog.TipOf(listing.Folder);
        return Ok(new { folder = listing.Folder, settings = listing.Settings, names = listing.Names, stamps = listing.Stamps, tip });
    }

    /// <summary>The route /api/sampleset/voices. (GET /api/sampleset/voices)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult SampleSetVoices(ProjectSession s, HttpContext c)
    {
        return Ok(new { path = c.Request.Query["path"].ToString(), text = Ample.Audio.Engine.SampleFolderFiles.VoiceFile(s.Root, c.Request.Query["path"].ToString()) });
    }

    /// <summary>The route /api/project/upload. (POST /api/project/upload)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <param name="maxBytes">The byte limit of one upload.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Upload(ProjectSession s, HttpContext c, EventBus events, long maxBytes)
    {
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        string maxSize = maxBytes % (1024 * 1024) == 0
            ? (maxBytes / (1024 * 1024)).ToString(invariant) + " MiB"
            : maxBytes.ToString(invariant) + " bytes";
        bool multipart = c.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) == true;
        IHttpMaxRequestBodySizeFeature? requestLimit = c.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (requestLimit is { IsReadOnly: false }) requestLimit.MaxRequestBodySize = maxBytes + (multipart ? 64 * 1024 : 0);
        string name = c.Request.Query["name"].ToString();
        string directory = c.Request.Query["dir"].ToString().Replace('\\', '/').Trim('/');
        string conflict = c.Request.Query["onConflict"].ToString();
        byte[] bytes;
        if (multipart)
        {
            if (c.Request.ContentLength > maxBytes + 64 * 1024) throw new AmpleException("AMP5285", "The uploaded file exceeds the " + maxSize + " limit.");
            FormOptions formOptions = new() { MultipartBodyLengthLimit = maxBytes + 64 * 1024, ValueCountLimit = 4, KeyLengthLimit = 128, ValueLengthLimit = 256 };
            c.Features.Set<IFormFeature>(new FormFeature(c.Request, formOptions));
            IFormCollection form = await c.Request.ReadFormAsync(c.RequestAborted).ConfigureAwait(false);
            if (form.Files.Count != 1) throw new AmpleException("AMP5285", "Upload exactly one project file at a time.");
            IFormFile file = form.Files[0];
            if (name.Length == 0) name = form["name"].ToString();
            if (name.Length == 0) name = file.FileName.Replace('\\', '/').Split('/').Last();
            if (directory.Length == 0) directory = form["dir"].ToString().Replace('\\', '/').Trim('/');
            if (conflict.Length == 0) conflict = form["onConflict"].ToString();
            if (file.Length > maxBytes) throw new AmpleException("AMP5285", "The uploaded file exceeds the " + maxSize + " limit.");
            await using MemoryStream buffer = new();
            await file.CopyToAsync(buffer, c.RequestAborted).ConfigureAwait(false);
            bytes = buffer.ToArray();
        }
        else
        {
            if (c.Request.ContentLength > maxBytes) throw new AmpleException("AMP5285", "The uploaded file exceeds the " + maxSize + " limit.");
            await using MemoryStream buffer = new();
            byte[] readBuffer = new byte[64 * 1024];
            int read;
            while ((read = await c.Request.Body.ReadAsync(readBuffer, c.RequestAborted).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > maxBytes) throw new AmpleException("AMP5285", "The uploaded file exceeds the " + maxSize + " limit.");
                await buffer.WriteAsync(readBuffer.AsMemory(0, read), c.RequestAborted).ConfigureAwait(false);
            }

            bytes = buffer.ToArray();
        }

        if (conflict.Length == 0) conflict = "refuse";
        bool nameOk = name.Length is not (0 or > 128) && name == Path.GetFileName(name) && name is not ("." or "..");
        if (conflict is not ("refuse" or "overwrite" or "rename" or "overwrite-record") || !nameOk)
            throw new AmpleException("AMP5285", "The upload name or conflict mode is invalid.");
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (!UploadExtensions.Contains(extension, StringComparer.Ordinal)) throw new AmpleException("AMP5285", "This file extension is not supported by project upload.");
        if (Ample.Tracker.TrackerFormats.Extensions.Contains(extension, StringComparer.Ordinal) && Ample.Tracker.TrackerFormats.Sniff(bytes) is null)
        {
            throw new AmpleException("AMP5810", $"{name} is not a tracker module: AMPLE reads MOD, S3M, XM, IT and MPTM (AMP7120).");
        }

        string relative = (directory.Length == 0 ? name : directory + "/" + name);
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        if (ProjectPath.IsPrivate(relative, anyDepth: true)) throw new AmpleException("AMP5285", "Files cannot be uploaded into the private project folder.");
        if (HasProjectLink(s.Fs, s.Root, relative)) throw new AmpleException("AMP5243", "Project files inside links cannot be changed.");
        string parent = Path.GetDirectoryName(full)!;
        KeyedGates.Held gate = await UploadGates.EnterAsync(full, c.RequestAborted).ConfigureAwait(false);
        try
        {
            string? existing = s.Fs.DirectoryExists(parent) ? s.Fs.GetFiles(parent).FirstOrDefault(path => string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase)) : null;
            // ifMatch: only write when the file is still the one the client saw (its SHA-256), or "none" when the client saw no such file; else 409 with what is there now
            string ifMatch = c.Request.Query["ifMatch"].ToString();
            if (ifMatch.Length > 0)
            {
                string? current = existing is null ? null : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(existing)));
                bool same = ifMatch == "none" ? existing is null : string.Equals(ifMatch, current, StringComparison.OrdinalIgnoreCase);
                if (!same) return Results.Conflict(new { error = "The file changed since you read it.", sha256 = current, ifMatch });
            }

            if (existing is not null && conflict == "refuse") return Results.Conflict(new { sizeBytes = new FileInfo(existing).Length, modified = File.GetLastWriteTimeUtc(existing) });
            if (existing is not null && conflict == "rename")
            {
                string stem = Path.GetFileNameWithoutExtension(name) + "-" + s.Clock.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                string suffix = Path.GetExtension(name);
                string candidate = stem + suffix;
                for (int number = 2; s.Fs.FileExists(Path.Combine(parent, candidate)); number++) candidate = stem + "-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix;
                relative = (directory.Length == 0 ? candidate : directory + "/" + candidate);
                full = ProjectPath.Resolve(s.Fs, s.Root, relative);
            }
            else if (existing is not null) { relative = Path.GetRelativePath(s.Root, existing).Replace('\\', '/'); full = existing; }
            if (existing is not null && conflict == "overwrite-record") await s.History.CheckpointAsync("replaced " + relative, c.RequestAborted).ConfigureAwait(false);
            await s.Bus.ExecuteAsync(new ImportFileCommand(relative, bytes), c.RequestAborted).ConfigureAwait(false);
            string? converted = null, convertError = null;
            if (CompressedAudioExtensions.Contains(extension, StringComparer.Ordinal) && c.Request.Query["toWav"].ToString() != "0")
            {
                // Blocks play WAV files, so a compressed file also gets a WAV next to it (the original stays).
                try
                {
                    byte[] wav = await DecodeToWavAsync(bytes, extension, c.RequestAborted).ConfigureAwait(false);
                    string folder = Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? "";
                    string stem = Path.GetFileNameWithoutExtension(relative);
                    string wavRelative = (folder.Length == 0 ? "" : folder + "/") + stem + ".wav";
                    for (int number = 2; s.Fs.FileExists(ProjectPath.Resolve(s.Fs, s.Root, wavRelative)); number++)
                        wavRelative = (folder.Length == 0 ? "" : folder + "/") + stem + "-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".wav";
                    await s.Bus.ExecuteAsync(new ImportFileCommand(wavRelative, wav), c.RequestAborted).ConfigureAwait(false);
                    converted = wavRelative;
                }
                catch (AmpleException ex) { convertError = ex.Message; }
            }

            events.Publish("files.changed", new { paths = converted is null ? new[] { relative } : new[] { relative, converted } });
            return Ok(new { path = relative, sizeBytes = bytes.Length, sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), converted, convertError });
        }
        finally { gate.Dispose(); }
    }

    /// <summary>The route /api/project/kinds. (GET /api/project/kinds)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Kinds(ProjectSession s)
    {
        return Ok(NewFileKinds.All.Select(k => new { k.Id, k.Label, k.Folder, k.Extension, k.IsFolder, k.Open }));
    }

    /// <summary>The route /api/samples. (GET /api/samples)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Samples(ProjectSession s)
    {
        List<object> sets = [];
        foreach (string dir in Ample.Audio.IO.LinkWalk.Folders(s.Root).Order(StringComparer.Ordinal))
        {
            string rel = Path.GetRelativePath(s.Root, dir).Replace('\\', '/');
            // security-ok: a relative path that comes from listing a folder or a package, already canonical (no text from a caller)
            if (rel.StartsWith(".ample", StringComparison.Ordinal) || rel.Split('/').Length > 3 || rel.Split('/').Any(p => p.StartsWith('.')))
            {
                continue;
            }

            var voices = Directory.EnumerateFiles(dir, "*.wav")
                .Select(f => Ample.Audio.Engine.SampleName.Parse(Path.GetFileNameWithoutExtension(f)))
                .GroupBy(x => x.Base, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new { name = g.Key, layers = g.Select(x => x.Layer).Distinct().Count(), roundRobins = g.GroupBy(x => x.Layer).Max(l => l.Count()) })
                .ToArray();
            if (voices.Length > 0)
            {
                string[] files = [.. voices.Select(v => v.name)];
                int notes = files.Select(f => Ample.Audio.Engine.SampleSet.NoteOf(f)).Where(n => n is not null).Count();
                sets.Add(new { folder = rel, files, notes, layers = voices.Max(v => v.layers), roundRobins = voices.Max(v => v.roundRobins), offered = SetMeta(dir), voices });
            }
        }

        return Ok(new { sets });
    }
}
