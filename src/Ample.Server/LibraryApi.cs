using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.Takes;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The library routes (#2544, step 6): linked folders (mount, scan, relocate, access), asset description, audio and import, bundles (save,
/// place), the catalog uses and the lock update. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those)
/// and calls these handlers.
/// </summary>
internal static class LibraryApi
{
    /// <summary>Links a folder and scans it. (POST /api/library/mounts)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Mount(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        bool project = (Opt(b, "scope") ?? "global") == "project";
        string path = ServerPaths.Folder(Str(b, "path"), "library folder");
        Ample.Storage.Library.Mount m = s.Library.LinkMount(
            Opt(b, "name") ?? Path.GetFileName(path.TrimEnd('/', '\\')),
            path,
            project ? "project" : "global",
            project ? s.Manifest.Id.ToString("D") : null,
            !(b.TryGetProperty("readOnly", out JsonElement ro) && ro.ValueKind == JsonValueKind.False));
        if (project)
        {
            await AddProjectMount(s, m.Id, c.RequestAborted);
        }

        Ample.Storage.Library.ScanReport report = s.Library.Scan(m.Id, c.RequestAborted);
        events!.Publish("library.changed", new { kind = "link" });
        return Ok(new { mount = m, report, library = LibraryView(s) });
    }

    /// <summary>Scans a linked folder incrementally. (POST /api/library/scan)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Scan(ProjectSession s, EventBus? events, HttpContext c)
    {
        Ample.Storage.Library.ScanReport report = s.Library.Scan(Str(await Body(c), "mount"), c.RequestAborted);
        events!.Publish("library.changed", new { kind = "scan" });
        return Ok(new { report, library = LibraryView(s) });
    }

    /// <summary>Points a linked folder at its new place. (POST /api/library/relocate)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Relocate(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        string folder = ServerPaths.Folder(Str(b, "path"), "library folder");
        bool force = b.TryGetProperty("force", out JsonElement f) && f.ValueKind == JsonValueKind.True;
        Ample.Storage.Library.Mount m = s.Library.Relocate(Str(b, "mount"), folder, force);
        Ample.Storage.Library.ScanReport report = s.Library.Scan(m.Id, c.RequestAborted);
        events!.Publish("library.changed", new { kind = "relocate" });
        return Ok(new { mount = m, report, library = LibraryView(s) });
    }

    /// <summary>Makes a linked folder read-only or read-write. (POST /api/library/access)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Access(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        s.Library.SetReadOnly(Str(b, "mount"), !(b.TryGetProperty("readOnly", out JsonElement ro) && ro.ValueKind == JsonValueKind.False));
        events!.Publish("library.changed", new { kind = "access" });
        return Ok(LibraryView(s));
    }

    /// <summary>Sets tags, license and credit of an asset. (POST /api/library/describe)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Describe(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        s.Library.Describe(Str(b, "asset"), Opt(b, "tags"), Opt(b, "license"), Opt(b, "credit"));
        events!.Publish("library.changed", new { kind = "describe" });
        return Ok(LibraryView(s));
    }

    /// <summary>Streams the audio file of a library asset. (GET /api/library/audio)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Audio(ProjectSession s, HttpContext c)
    {
        Ample.Storage.Library.AssetRecord asset = s.Library.Asset(c.Request.Query["asset"].ToString()) ?? throw new AmpleException("AMP5291", "There is no such asset.");
        Ample.Storage.Library.Mount mount = s.Library.GetMount(asset.MountId);
        string extension = Path.GetExtension(asset.RelPath).ToLowerInvariant();
        string contentType = extension switch
        {
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            ".ogg" => "audio/ogg",
            ".m4a" => "audio/mp4",
            ".flac" => "audio/flac",
            ".aif" or ".aiff" => "audio/aiff",
            _ => string.Empty,
        };
        // where the file really is: a link in the linked folder that leads out of it gives no file (#2681)
        string? full = mount.State == "online" ? Ample.Storage.Library.Library.FileInMount(mount, asset.RelPath) : null;
        if (full is null || contentType.Length == 0)
        {
            throw new AmpleException("AMP5243", "This asset has no audio that can be played.");
        }

        return Results.File(File.OpenRead(full), contentType, enableRangeProcessing: true);
    }

    /// <summary>Copies an asset into the project with a provenance file. (POST /api/library/import)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Import(ProjectSession s, EventBus? events, HttpContext c)
    {
        string relative = await s.Library.ImportAsync(Str(await Body(c), "asset"), s.Root, s.Bus, c.RequestAborted);
        events!.Publish("library.changed", new { kind = "import" });
        return Ok(new { path = relative });
    }

    /// <summary>Saves blocks of the open song as a library bundle. (POST /api/bundles/save)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveBundle(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        AmpleDocument parsed = s.ParseExpanded(d);
        List<string> names = [.. b.GetProperty("blocks").EnumerateArray().Select(x => x.GetString() ?? string.Empty)];
        if (b.TryGetProperty("includeInputs", out JsonElement closure) && closure.ValueKind == JsonValueKind.True)
        {
            for (int i = 0; i < names.Count; i++) foreach (FromLine from in parsed.Blocks.FirstOrDefault(x => x.Name == names[i])?.Froms ?? []) if (!names.Contains(from.Block)) names.Add(from.Block);
        }

        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(c.RequestAborted);
        ControlService control = s.NewControl(parsed, renderers);
        BuildReport status = await s.Engine.BuildAsync(parsed, new BuildOptions("bake", null, null, 0, renderers, null, control, null, null) { PlanOnly = true }, c.RequestAborted);
        ulong master = (ulong)(parsed.Project?.MasterSeed ?? 0);
        Ample.Engine.Library.BundleInfo info = Ample.Engine.Library.Bundles.Save(
            s.Library.Home,
            s.Root,
            s.AmpleRoot,
            parsed,
            s.Spec,
            names,
            Str(b, "name"),
            Opt(b, "description") ?? string.Empty,
            block => control.SeedFor(block) ?? Ample.Audio.Random.SeedDeriver.Derive(master, "block", block, "seed", "seed"),
            block =>
        {
            string? takeId = status.Blocks.FirstOrDefault(r => r.Block == block && r.Status is "cached" or "frozen" or "adopted")?.TakeId;
            if (takeId is null) return null;
            TakeRecord take = s.Bank.GetTake(takeId);
            List<(string Role, byte[] Data)> outputs = [];
            foreach (TakeDataRef data in take.Data)
            {
                using Stream stream = s.Bank.OpenData(data.DataId);
                using MemoryStream copy = new();
                stream.CopyTo(copy);
                outputs.Add((data.Role, copy.ToArray()));
            }

            return outputs;
        }, s.Clock.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        events!.Publish("library.changed", new { kind = "bundle" });
        return Ok(new { bundle = info, withAudio = info.Takes.Select(t => t.Block).Distinct().Count(), without = info.Blocks.Count - info.Takes.Select(t => t.Block).Distinct().Count() });
    }

    /// <summary>Adds a library bundle to the open song under new names. (POST /api/bundles/place)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PlaceBundle(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        AmpleDocument parsed = s.Parse(d);
        Dictionary<string, string> Map(string name) => b.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.Object
            ? e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty)
            : [];
        string id = Str(b, "id");
        Ample.Engine.Library.BundlePlacement placement = Ample.Engine.Library.Bundles.Place(
            s.Library.Home,
            id,
            s.Root,
            s.Spec,
            [.. parsed.Blocks.Select(x => x.Name)],
            Opt(b, "prefix") ?? string.Empty,
            Map("names"),
            Map("slots"),
            b.TryGetProperty("useExisting", out JsonElement keep) && keep.ValueKind == JsonValueKind.True);
        EditResult result = Edits.InsertBlocks(parsed, placement.Text);
        if (!result.Ok) throw new AmpleException("AMP5286", result.Error!);
        foreach (Ample.Engine.Library.BundleFileWrite file in placement.Files) await s.Bus.ExecuteAsync(new ImportFileCommand(file.Path, file.Data), c.RequestAborted).ConfigureAwait(false);
        if (placement.Files.Count > 0) events!.Publish("files.changed", new { paths = placement.Files.Select(f => f.Path).ToArray() });
        // the edits were made for the parsed text: refused when the song changed meanwhile (#2533)
        ChangeDoc(d, b, versionRequired: false, basis: parsed.Text, text => Edits.Apply(text, result.Edits), events);
        // the saved audio becomes the take of each block that still is what was saved
        List<string> adopted = [];
        AmpleDocument after = s.ParseExpanded(d);
        if (placement.Seeds.Count > 0)
        {
            // the seeds the blocks had when they were saved, so the new names sound the same
            IReadOnlyList<IBlockRenderer> seedRenderers = await s.RenderersAsync(c.RequestAborted);
            ControlService seedControl = s.NewControl(after, seedRenderers);
            foreach ((string block, ulong value) in placement.Seeds)
            {
                seedControl.GetSeed(block, "seed");   // makes the row; a new seed starts locked
                await seedControl.UnlockSeedAsync(block, "seed");
                await seedControl.SetSeedAsync(block, "seed", value, "placed from the bundle " + id);
                await seedControl.LockSeedAsync(block, "seed");
            }
        }

        if (placement.Adoptable.Count > 0 && !after.Diagnostics.Any(x => x.Severity == Severity.Error))
        {
            IReadOnlyDictionary<string, IReadOnlyList<RenderOutput>> saved = Ample.Engine.Library.Bundles.LoadTakes(s.Library.Home, id, placement.Names);
            IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(c.RequestAborted);
            ControlService control = s.NewControl(after, renderers);
            foreach (string name in after.Blocks.Select(x => x.Name).Where(placement.Adoptable.Contains))
            {
                BuildOptions options = new("bake", null, name, 0, renderers, null, control, null, null) { Adopt = block => saved.GetValueOrDefault(block) };
                BuildReport report = await s.Engine.BuildAsync(after, options, c.RequestAborted);
                if (report.Blocks.Any(r => r.Block == name && r.Status is "adopted" or "cached")) adopted.Add(name);
            }

        }

        return Ok(new
        {
            names = placement.Names,
            filesAdded = placement.Files.Select(f => f.Path),
            conflicts = placement.Conflicts,
            adopted,
            openInputs = placement.OpenInputs,
            doc = DocView(d, s.Parse(d), s),
        });
    }

    /// <summary>Where the open song uses catalog assets. (GET /api/library/uses)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Uses(ProjectSession s, HttpContext c)
    {
        AmpleDocument doc = s.Parse(await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted));
        return Ok(s.Library.Uses(doc).Select(u => new { u.AssetUuid, u.Block, u.Parameter, u.Line, asset = s.Library.Asset(u.AssetUuid) }));
    }

    /// <summary>Works out what the songs use and writes ample.lock. (POST /api/lock/update)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> UpdateLock(ProjectSession s, EventBus? events, HttpContext c)
    {
        List<AmpleDocument> songs = [];
        List<Ample.Language.ModuleUsage> modules = [];
        Ample.Engine.Modules.ModuleService service = s.Modules();
        foreach (string f in Ample.Audio.IO.LinkWalk.Files(s.Root, "*.amplet")
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + ".ample" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            Ample.Language.ExpandedSong expanded = service.Expand((await s.DocAsync(Path.GetRelativePath(s.Root, f).Replace('\\', '/'), c.RequestAborted)).Text, s.Spec);
            songs.Add(Ample.Language.Parser.Parse(expanded.Text, s.Spec));
            modules.AddRange(expanded.LockUsages);
        }

        string text = await Ample.Engine.Library.LockFile.UpdateAsync(s.Root, s.Library, songs, Path.Combine(s.Root, "plugins"), s.Bus, modules, c.RequestAborted);
        events!.Publish("library.changed", new { kind = "lock" });
        return Ok(new { entries = Ample.Engine.Library.LockFile.Parse(text) });
    }

    /// <summary>The route /api/library. (GET /api/library)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetLibrary(ProjectSession s)
    {
        return Ok(LibraryView(s));
    }

    /// <summary>The route /api/bundles. (GET /api/bundles)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult ListBundles(ProjectSession s)
    {
        return Ok(new { bundles = Ample.Engine.Library.Bundles.List(s.Library.Home) });
    }

    /// <summary>The route /api/bundles/{id}. (DELETE /api/bundles/{id})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static IResult DeleteBundle(ProjectSession s, string id, EventBus events)
    {
        Ample.Engine.Library.Bundles.Delete(s.Library.Home, id);
        events.Publish("library.changed", new { kind = "bundle" });
        return Ok(new { id, deleted = true });
    }

    /// <summary>The route /api/lock. (GET /api/lock)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetLock(ProjectSession s)
    {
        string file = Path.Combine(s.Root, Ample.Engine.Library.LockFile.FileName);
        return Ok(new { exists = File.Exists(file), checks = File.Exists(file) ? Ample.Engine.Library.LockFile.Verify(s.Root, s.Library, Path.Combine(s.Root, "plugins")) : [] });
    }
}
