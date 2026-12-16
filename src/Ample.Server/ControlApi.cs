using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Language;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The control routes (#2544, step 11): seeds, the controls of a block, variants (keep, discard, preview, make), the take selection,
/// regeneration, reproduction checks and decisions. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class ControlApi
{
    /// <summary>A seed with its lock state and history. (GET /api/control/seed)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> GetSeed(ProjectSession s, HttpContext c)
    {
        ControlService k = await ControlFor(s, c);
        string block = c.Request.Query["block"].ToString();
        return Ok(new { seed = k.GetSeed(block, "seed"), history = k.SeedHistory(block, "seed") });
    }

    /// <summary>Unlocks, locks, sets or randomizes a seed (a locked seed refuses changes). (POST /api/control/seed)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SetSeed(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ControlService k = await ControlFor(s, c, Str(b, "path"));
        string block = Str(b, "block");
        string seedName = Opt(b, "name") ?? "seed";
        switch (Str(b, "action"))
        {
            case "unlock": await k.UnlockSeedAsync(block, seedName); break;
            case "lock": await k.LockSeedAsync(block, seedName); break;
            case "set": await k.SetSeedAsync(block, seedName, ParseUlong(Str(b, "value"), System.Globalization.CultureInfo.InvariantCulture), Opt(b, "reason") ?? "changed in the UI"); break;
            case "randomize": await k.RandomizeSeedAsync(block, seedName, Opt(b, "reason") ?? "randomized in the UI"); break;
            default: throw new AmpleException("AMP5285", "Unknown seed action.");
        }

        return Ok(new { seed = k.GetSeed(block, seedName) });
    }

    /// <summary>
    /// Everything the controls need for one block: freeze level, seed with its history, selected take, variants, the explainer and open
    /// regeneration decisions. (GET /api/control/block)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Block(ProjectSession s, HttpContext c)
    {
        string path = c.Request.Query["path"].ToString();
        string name = c.Request.Query["block"].ToString();
        AmpleDocument doc = s.ParseExpanded(await s.DocAsync(path, c.RequestAborted));
        BlockNode block = doc.Blocks.FirstOrDefault(x => !x.Skipped && x.Name == name) ?? throw new AmpleException("AMP5243", $"There is no block named '{name}'.");
        ControlService k = s.NewControl(doc, await s.RenderersAsync(c.RequestAborted));
        Explainer ex = k.Explain(block);
        return Ok(new
        {
            block = name,
            level = ControlService.LevelOf(block),
            variantFields = VariantFieldPlanner.Fields(block, s.Spec.Templates[block.Type]),
            unsupportedVariantFields = VariantFieldPlanner.UnsupportedFields(s.Spec.Templates[block.Type]),
            seeds = SeedNames(s, block).Select(n =>
            {
                SeedState state = k.GetSeed(name, n);
                return new
                {
                    name = n,
                    state = new { state.Name, state.Value, valueText = state.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), state.Locked, state.Origin },
                    history = k.SeedHistory(name, n),
                };
            }),
            selected = k.SelectedTake(name),
            variants = k.Variants(name),
            explain = new { ex.Warnings, ex.Effects },
            warning = ControlService.RegenerationWarning,
            pending = k.PendingRegens().Where(p => p.Block == name).Select(p => new { p.Id, p.OldTake, p.NewTake, p.Differences }),
        });
    }

    /// <summary>Keeps a variant (it stays selectable). (POST /api/control/variants/keep)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> KeepVariant(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ControlService k = await ControlFor(s, c, Opt(b, "path"));
        await k.KeepAsync(Str(b, "block"), Str(b, "take"));
        return Ok(k.Variants(Str(b, "block")));
    }

    /// <summary>Discards a variant (the take stays in the bank until cleanup). (POST /api/control/variants/discard)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> DiscardVariant(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ControlService k = await ControlFor(s, c, Opt(b, "path"));
        await k.DiscardAsync(Str(b, "block"), Str(b, "take"), Opt(b, "reason") ?? "discarded in the UI");
        return Ok(k.Variants(Str(b, "block")));
    }

    /// <summary>
    /// Previews the deterministic field changes for a variant request without rendering. (POST /api/control/variants/preview)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PreviewVariants(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string path = Str(b, "path"), name = Str(b, "block"), kind = Opt(b, "kind") ?? "variant";
        AmpleDocument doc = s.ParseExpanded(await s.DocAsync(path, c.RequestAborted));
        BlockNode block = doc.Blocks.FirstOrDefault(node => !node.Skipped && node.Name == name) ?? throw new AmpleException("AMP5243", $"There is no block named '{name}'.");
        TemplateSpec template = s.Spec.Templates[block.Type];
        ControlService k = s.NewControl(doc, await s.RenderersAsync(c.RequestAborted));
        int count = b.TryGetProperty("count", out JsonElement countValue) ? countValue.GetInt32() : 2;
        return Ok(new { fields = k.PreviewVariants(doc, name, count, kind, VariantFieldNames(b, block, template), template) });
    }

    /// <summary>Makes one or more individually indexable takes of a block. (POST /api/control/variants)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> MakeVariants(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string path = Str(b, "path"), name = Str(b, "block"), kind = Opt(b, "kind") ?? "variant";
        ControlService k = await ControlFor(s, c, path);
        DocSession current = await s.DocAsync(path, c.RequestAborted);
        if (b.TryGetProperty("baseVersion", out JsonElement baseVersion) && baseVersion.GetInt32() != current.Version)
        {
            throw new AmpleException("AMP5261", "The song changed while variants were being made; completed takes are kept, and remaining takes were stopped.");
        }
        AmpleDocument doc = s.ParseExpanded(current);
        BlockNode block = doc.Blocks.FirstOrDefault(node => !node.Skipped && node.Name == name) ?? throw new AmpleException("AMP5243", $"There is no block named '{name}'.");
        TemplateSpec template = s.Spec.Templates[block.Type];
        int count = b.TryGetProperty("count", out JsonElement n) ? n.GetInt32() : 3;
        int startIndex = b.TryGetProperty("startIndex", out JsonElement start) ? start.GetInt32() : 0;
        await k.RequestVariantsAsync(doc, name, count, startIndex, kind, VariantFieldNames(b, block, template), template, c.RequestAborted);
        return Ok(k.Variants(name));
    }

    /// <summary>Selects a take for a block. (POST /api/control/select)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Select(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ControlService k = await ControlFor(s, c, Opt(b, "path"));
        await k.SelectTakeAsync(Str(b, "block"), Str(b, "take"));
        return Ok(k.Variants(Str(b, "block")));
    }

    /// <summary>
    /// Regenerates a block safely: the selected take stays; a different result becomes an open decision (default: restore). (POST
    /// /api/control/regenerate)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Regenerate(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ControlService k = await ControlFor(s, c, Str(b, "path"));
        AmpleDocument doc = s.ParseExpanded(await s.DocAsync(Str(b, "path"), c.RequestAborted));
        ulong? newSeed = b.TryGetProperty("seed", out JsonElement sd) ? ParseUlong(sd.GetString()!, System.Globalization.CultureInfo.InvariantCulture) : null;
        return Ok(new { warning = ControlService.RegenerationWarning, result = await k.RegenerateAsync(doc, Str(b, "block"), newSeed, c.RequestAborted) });
    }

    /// <summary>
    /// Renders with the reference take's seed and current software/settings, compares output bytes and warns on recipe or version changes.
    /// (POST /api/control/verify-reproduction)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> VerifyReproduction(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ControlService k = await ControlFor(s, c, Str(b, "path"));
        AmpleDocument doc = s.ParseExpanded(await s.DocAsync(Str(b, "path"), c.RequestAborted));
        return Ok(await k.VerifyReproductionAsync(doc, Str(b, "block"), c.RequestAborted));
    }

    /// <summary>Answers an open regeneration decision: restore (default) or keep-variant. (POST /api/control/decide)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Decide(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ControlService k = await ControlFor(s, c, Opt(b, "path"));
        await k.DecideAsync(Str(b, "id"), Opt(b, "decision") ?? "restore");
        return Ok(new { pending = k.PendingRegens().Count });
    }
}
