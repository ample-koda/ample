using System.Globalization;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The family of a component instance: every version the song can see, and the one the instance uses.</summary>
/// <param name="Versions">The versions, oldest first.</param>
/// <param name="Current">The one the instance uses.</param>
public sealed record ComponentFamilyOf(IReadOnlyList<ComponentDefinition> Versions, ComponentDefinition Current)
{
    /// <summary>Gets whether the version the instance uses is written in the song itself (an embedded component): then it can use the template, be extracted or detached (B8).</summary>
    public bool Embedded { get; init; }

    /// <summary>Gets whether that version carries a seal (it can then be detached for editing).</summary>
    public bool Sealed => Current.Seal is not null;
}

/// <summary>A migration preview: the plan of the language and the notes of the instance before and after.</summary>
/// <param name="Plan">The plan.</param>
/// <param name="NotesBefore">The notes the instance gives now.</param>
/// <param name="NotesAfter">The notes it would give after the migration.</param>
public sealed record MigrationPreview(MigrationPlan Plan, int NotesBefore, int NotesAfter);

/// <summary>
/// The component menus of a block on the board, as the web has them (web/app/components.js): "Show internal graph…" for an Audio or Mixed instance and "Migrate to version"
/// with the impact shown first. The reading is done by the language and the module service (the same calls the server makes); this class only finds and words it.
/// </summary>
public static class ComponentMenus
{
    /// <summary>The family of an instance, or null when the block is not a component instance.</summary>
    /// <param name="service">The modules of the project.</param>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The block.</param>
    /// <returns>The family.</returns>
    public static ComponentFamilyOf? FamilyOf(ModuleService service, string text, SpecData spec, string block)
    {
        ArgumentNullException.ThrowIfNull(service);
        (IReadOnlyList<ComponentDefinition> imported, _) = service.ComponentsForEditors(text, spec);
        AmpleDocument doc = Parser.Parse(text, spec, new ParseOptions { Components = imported, RequireProjectLine = false });
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return null;
        List<ComponentDefinition> family = [.. imported.Concat(doc.Components).Where(d => d.Name == node.Type).DistinctBy(d => d.Version.ToString()).OrderBy(d => d.Version)];
        if (family.Count == 0) return null;
        ComponentDefinition? current = VersionRequest.TryParse(node.Version, out VersionRequest request) ? ComponentVersions.Pick(family, request) : ComponentVersions.Default(family);
        if (current is null) return null;
        bool embedded = doc.Components.Any(d => d.DeclaredName == current.DeclaredName && d.Version.SameAs(current.Version));
        return new ComponentFamilyOf(family, current) { Embedded = embedded };
    }

    /// <summary>What migrating an instance to a version would do, without changing anything.</summary>
    /// <param name="service">The modules of the project.</param>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The instance.</param>
    /// <param name="target">The version (4.0.0, or id@version).</param>
    /// <returns>The preview.</returns>
    public static MigrationPreview Preview(ModuleService service, string text, SpecData spec, string block, string target)
    {
        ArgumentNullException.ThrowIfNull(service);
        (IReadOnlyList<ComponentDefinition> imported, _) = service.ComponentsForEditors(text, spec);
        MigrationPlan plan = ComponentMigrations.Plan(text, imported, block, target, spec);
        int Count(string song)
        {
            AmpleDocument expanded = service.ParseExpanded(song, spec);
            string notes = expanded.Blocks.FirstOrDefault(b => b.Name == block)?.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value ?? string.Empty;
            return notes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        }

        return new MigrationPreview(plan, Count(text), plan.Ok ? Count(plan.Text) : 0);
    }

    /// <summary>The label of a version in the menu: "2.0.0 (current)", "1.0.0 — deprecated".</summary>
    /// <param name="version">The version.</param>
    /// <returns>The label.</returns>
    public static string VersionLabel(ComponentDefinition version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Version + (version.Current ? " (current)" : string.Empty) + (version.Deprecation is not null ? " — deprecated" : string.Empty);
    }

    /// <summary>The lines of a migration preview, as the web shows them before it asks.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> PreviewLines(MigrationPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        MigrationPlan plan = preview.Plan;
        if (!plan.Ok) return [plan.Problem];
        return
        [
            $"Impact: {plan.Impact}{(plan.NeedsAcknowledgement ? " (you must acknowledge it)" : string.Empty)}",
            "Steps: " + string.Join(", ", plan.Steps.Select(s => $"{s.From} → {s.To}")),
            .. plan.Changes.Select(c => $"{c.Kind} {c.Target}" + (c.Before is not null || c.After is not null ? $": {c.Before ?? "-"} → {c.After ?? "-"}" : string.Empty)),
            $"Notes: {preview.NotesBefore} before, {preview.NotesAfter} after",
            .. plan.Messages.Select(m => "Note: " + m),
            .. plan.Warnings.Select(w => "Warning: " + w),
        ];
    }

    /// <summary>The lines of the internal graph of an Audio instance, as the web shows them: each processor with its parameters and links, the outputs, the latency and the issues.</summary>
    /// <param name="graph">The graph.</param>
    /// <param name="block">The instance.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> GraphLines(AudioGraph graph, string block)
    {
        ArgumentNullException.ThrowIfNull(graph);
        List<string> lines = [];
        foreach (AudioNode node in graph.Nodes)
        {
            string parameters = node.Parameters.Count == 0 ? "defaults" : string.Join(", ", node.Parameters.Select(p => $"{p.Name} {p.Value}"));
            lines.Add($"{node.Id}  ({node.Template}@{node.Version}, block {block}__{node.Id})");
            lines.Add("    " + parameters);
            if (node.Inputs.Count > 0) lines.Add("    " + string.Join("; ", node.Inputs.Select(i => $"{i.Port} <- {i.Source}")));
        }

        lines.AddRange(graph.Outputs.Select(o => $"output {o.Key} <- {o.Value}"));
        string preview = graph.ClientPreview ? "yes" : $"no ({string.Join(", ", graph.NoPreview)})";
        lines.Add($"latency {graph.LatencyMs.ToString("0.##", CultureInfo.InvariantCulture)} ms (not compensated); browser preview: {preview}");
        lines.AddRange(graph.Issues.Select(i => $"{i.Severity.ToString().ToLowerInvariant()} {i.Code} line {i.Line + 1}: {i.Message}"));
        return lines;
    }
}
