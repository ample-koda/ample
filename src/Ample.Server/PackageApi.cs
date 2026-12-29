using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The package routes (#2544, step 22): .ampletx export, FLAC listening test, inspect, master preview, import plan and apply, and the Derived export
/// mark. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class PackageApi
{
    /// <summary>The route /api/tx/export/preview. (GET /api/tx/export/preview)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ExportPreview(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        TxExportRequest request = TxRequest(
            q["path"].ToString(), q["mode"].ToString(), q["master"].ToString() != "false", q["compress"].ToString() == "true",
            null, null, q["whole"].ToString() == "true");
        TxPrepared prepared = await TxExport.PrepareAsync(s, request, c.RequestAborted);
        try { return Ok(TxExport.Impact(s, prepared)); }
        finally { TxExport.DropTemp(prepared); }
    }

    /// <summary>The route /api/tx/export. (POST /api/tx/export)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Export(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        bool includeMaster = !b.TryGetProperty("includeMaster", out JsonElement im) || im.ValueKind != JsonValueKind.False;
        bool compress = b.TryGetProperty("compress", out JsonElement cm) && cm.ValueKind == JsonValueKind.True;
        bool wholeSets = b.TryGetProperty("wholeSets", out JsonElement ws) && ws.ValueKind == JsonValueKind.True;
        bool flac = b.TryGetProperty("flac", out JsonElement fl) && fl.ValueKind == JsonValueKind.True;
        TxExportRequest request = TxRequest(
            Str(b, "path"), Opt(b, "mode") ?? "full", includeMaster, compress, Opt(b, "folder"), Opt(b, "name"),
            wholeSets, flac, Opt(b, "flacApproval"));
        TxPrepared prepared = await TxExport.PrepareAsync(s, request, c.RequestAborted);
        JsonObject written = await TxExport.WriteAsync(s, prepared, c.RequestAborted);
        written["impact"] = TxExport.Impact(s, prepared);
        return Ok(written);
    }

    /// <summary>The route /api/tx/flac/preview. (POST /api/tx/flac/preview)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> FlacPreview(ProjectSession s, HttpContext c)
    {
        long asked = TxFlac.Ask();   // before anything that takes time
        JsonElement b = await Body(c);
        await TxFlac.EnsureAvailableAsync(c.RequestAborted);
        bool wholeSets = b.TryGetProperty("wholeSets", out JsonElement w2) && w2.ValueKind == JsonValueKind.True;
        TxPrepared prepared = await TxExport.PrepareAsync(s, TxRequest(Str(b, "path"), "derived", true, false, null, null, wholeSets), c.RequestAborted);
        FlacPreview test;
        try { test = await TxFlac.PreviewAsync(s, prepared, asked, c.RequestAborted); }
        finally { TxExport.DropTemp(prepared); }

        return Ok(new { test.Id, test.MastersIdentical, stems = test.Stems.Select(x => new { x.File, x.Supported, x.IdenticalFile, x.IdenticalSamples, x.WavSize, x.FlacSize }) });
    }

    /// <summary>The route /api/tx/flac/audio. (GET /api/tx/flac/audio)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult FlacAudio(ProjectSession s, HttpContext c)
    {
        FlacPreview test = TxFlac.Get(s, c.Request.Query["id"].ToString());
        return Results.File(c.Request.Query["which"].ToString() == "after" ? test.After : test.Before, "audio/wav", enableRangeProcessing: true);
    }

    /// <summary>The route /api/tx/flac/approve. (POST /api/tx/flac/approve)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> FlacApprove(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(new { id = TxFlac.Approve(s, Str(b, "id")).Id, approved = true });
    }

    /// <summary>The route /api/tx/inspect. (GET /api/tx/inspect)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Inspect(ProjectSession s, HttpContext c)
    {
        using Ample.Storage.Package.TxPackage package = TxImport.Open(s, c.Request.Query["path"].ToString());
        return Ok(TxImport.Inspect(package));
    }

    /// <summary>The route /api/tx/master. (GET /api/tx/master)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Master(ProjectSession s, HttpContext c)
    {
        using Ample.Storage.Package.TxPackage package = TxImport.Open(s, c.Request.Query["path"].ToString());
        return Results.File(TxImport.MasterFile(s, package), "audio/wav", enableRangeProcessing: true);
    }

    /// <summary>The route /api/tx/import/plan. (POST /api/tx/import/plan)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ImportPlan(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        TxImportRequest request = TxImportRequestOf(b);   // its folders are checked before the package is opened
        using Ample.Storage.Package.TxPackage package = TxImport.Open(s, request.Package);
        return Ok(TxImport.Plan(s, package, request));
    }

    /// <summary>The route /api/tx/import/apply. (POST /api/tx/import/apply)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ImportApply(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        TxImportRequest request = TxImportRequestOf(b);   // its folders are checked before the package is opened
        using Ample.Storage.Package.TxPackage package = TxImport.Open(s, request.Package);
        return Ok(await TxImport.ApplyAsync(s, package, request, c.RequestAborted));
    }

    /// <summary>The route /api/tx/import/pending. (GET /api/tx/import/pending)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The imports that stopped halfway.</returns>
    internal static IResult ImportPending(ProjectSession s) => Ok(new JsonObject { ["pending"] = TxImportJournal.Pending(s.Root) });

    /// <summary>The route /api/tx/import/resolve. (POST /api/tx/import/resolve)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ImportResolve(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Str(b, "choice") switch
        {
            "finish" => Ok(TxImportJournal.Finish(s.Root, Str(b, "id"))),
            "take-back" => Ok(TxImportJournal.TakeBack(s.Root, Str(b, "id"))),
            _ => throw new AmpleException("AMP5285", "The choice must be finish or take-back."),
        };
    }

    /// <summary>The route /api/tx/mark. (POST /api/tx/mark)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Mark(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        string kind = Str(b, "kind");
        if (kind is not ("bake" or "as-is" or "none")) throw new AmpleException("AMP5285", "The kind must be bake, as-is or none.");
        string block = Str(b, "block");
        // the mark is put into the text that is there under the lock, for the version the caller saw (#2533)
        ChangeDoc(d, b, versionRequired: true, basis: null, text => TxMarks.With(text, block, kind), events);
        return Ok(DocView(d, s.Parse(d), s));
    }

    private static TxExportRequest TxRequest(
        string path, string mode, bool includeMaster, bool compress, string? folder, string? name,
        bool whole = false, bool flac = false, string? approval = null) =>
        new(path, mode.Length == 0 ? "full" : mode, includeMaster, compress, folder, name, whole, flac, approval);

    private static TxImportRequest TxImportRequestOf(JsonElement b)
    {
        bool preferEmbedded = b.TryGetProperty("preferEmbedded", out JsonElement pe) && pe.ValueKind == JsonValueKind.True;
        Dictionary<string, string>? overrides = b.TryGetProperty("overrides", out JsonElement ov) && ov.ValueKind == JsonValueKind.Object
            ? ov.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!, StringComparer.Ordinal)
            : null;
        return new(
            Str(b, "path"), Opt(b, "mode") ?? "anyway", ServerPaths.OptionalFolder(b, "targetFolder", "project folder"),
            ServerPaths.OptionalFolder(b, "newFolder", "folder of the new project"),
            Opt(b, "projectName"), Opt(b, "songName"), preferEmbedded, overrides)
        { SamplesFolder = Opt(b, "samplesFolder"), Shown = Opt(b, "shown") };
    }
}
