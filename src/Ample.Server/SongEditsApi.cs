using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Language;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The edits of <see cref="SongEdits"/> for the web Studio (docs/song-edits.md): on the working copy of a song, on the working copy of a module, and on a text the page holds
/// itself (a sequence that is edited before it is applied). Each takes a list of edits, all of them or none, and answers with the selection after them.
/// </summary>
internal static class SongEditsApi
{
    /// <summary>Makes a list of edits on the working copy of a song: one version step. (POST /api/doc/song-edits)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Song(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        Check(d, b);
        string text = d.Text;
        SongEditResult result = Run(s, d.Path, text, b, c.RequestAborted);
        // an edit that changes nothing is no new version (the other tabs have nothing to read again), but it still belongs to the version it was made for
        int version = b.GetProperty("baseVersion").GetInt32();
        if (string.Equals(result.Text, text, StringComparison.Ordinal)) Check(d, b);
        else version = ChangeDoc(d, b, versionRequired: true, basis: text, _ => result.Text!, events);
        AfterEdit?.Invoke(d);
        DocSession made = Made(d, result.Text!, version);
        return Ok(new { doc = DocView(made, s.Parse(made), s), selection = Selection(result), summary = result.Summary });
    }

    /// <summary>Makes a list of edits on the working copy of a module: one version step. (POST /api/module/doc/song-edits)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Module(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        ModuleDocState state = await s.ModuleDocAsync(Str(b, "path"), c.RequestAborted);
        Check(state.Document, b);
        string text = state.Document.Text;
        SongEditResult result = Run(s, state.Document.Path, text, b, c.RequestAborted);
        bool changed = !string.Equals(result.Text, text, StringComparison.Ordinal);
        ModuleDocState made;
        lock (state)
        {
            Check(state.Document, b);
            if (!string.Equals(state.Document.Text, text, StringComparison.Ordinal))
            {
                throw new AmpleException("AMP5280", "The module changed while the edit was prepared; try again.");
            }

            if (changed) ProjectSession.UpdateModuleDoc(state, result.Text!);
            made = new ModuleDocState(Made(state.Document, state.Document.Text, state.Document.Version), state.Source);
        }

        if (changed) events!.Publish("doc.changed", new { made.Document.Path, made.Document.Version });
        AfterEdit?.Invoke(state.Document);
        return Ok(new { doc = ModuleDocView(made, s), selection = Selection(result), summary = result.Summary });
    }

    /// <summary>Makes a list of edits on a text the page holds itself; nothing of the project changes. (POST /api/text/song-edits)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Text(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        SongEditResult result = Run(s, "text", Str(b, "text"), b, c.RequestAborted);
        return Ok(new { text = result.Text, selection = Selection(result), summary = result.Summary });
    }

    /// <summary>What keeping a take would do for each of its parts, for a text the page holds; nothing changes. (POST /api/text/take-plan)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TakePlans(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        if (!b.TryGetProperty("takes", out JsonElement takes) || takes.ValueKind != JsonValueKind.Array || takes.GetArrayLength() is 0 or > 2)
        {
            throw new AmpleException("AMP5285", "The field 'takes' is required: one or two parts of a take.");
        }

        string text = Str(b, "text");
        SongEditContext context = new(s.Spec, t => s.Parse(new DocSession("text", t)), s.NoteOptions) { Cancellation = c.RequestAborted };
        List<object> plans = [];
        foreach (JsonElement take in takes.EnumerateArray())
        {
            (TakePlan? plan, string? error) = TakeHome.PlanOf(text, take, context);
            if (plan is null) throw new AmpleException("AMP5286", error!);
            plans.Add(new { way = plan.Way, words = plan.Words, differs = plan.Differs });
        }

        return Ok(new { plans });
    }

    /// <summary>Gets or sets a hook of the tests: called when an edit is written and before its answer is made, where another tab can write.</summary>
    internal static Action<DocSession>? AfterEdit { get; set; }

    // the document as this edit left it: another tab may write before the answer is made, and its text does not belong with the selection and the version of this edit
    private static DocSession Made(DocSession d, string text, int version) => new(d.Path, text) { Version = version, Saved = d.Saved };

    private static SongEditResult Run(ProjectSession s, string path, string text, JsonElement b, CancellationToken cancellationToken)
    {
        if (!b.TryGetProperty("ops", out JsonElement ops) || ops.ValueKind != JsonValueKind.Array)
        {
            throw new AmpleException("AMP5285", "The field 'ops' is required: a list of edits.");
        }

        SongEditContext context = new(s.Spec, t => s.Parse(new DocSession(path, t)), s.NoteOptions) { Cancellation = cancellationToken };
        SongEditResult result = SongEdits.RunAll(text, [.. ops.EnumerateArray()], context);
        return result.Ok ? result : throw new AmpleException("AMP5286", result.Error!);
    }

    private static object? Selection(SongEditResult result) =>
        result.Selection is { } chosen ? new { kind = chosen.Kind, names = chosen.Names, index = chosen.Index } : null;
}
