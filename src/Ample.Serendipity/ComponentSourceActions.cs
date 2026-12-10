using System.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The source actions of a component instance on the board (B8, web/app/components.js componentMenuItems and the server's ComponentsApi.SourceAsync): embed the component
/// (with what it needs) in the song, use the template source again, extract an embedded component to a .amplec file, detach a sealed one for editing. The language does the
/// editing (<see cref="ComponentEmbedding"/>); this class finds the component the way the server does and words the preview.
/// </summary>
public static class ComponentSourceActions
{
    /// <summary>What embedding the component of a block would do, without changing anything.</summary>
    /// <param name="service">The modules of the project.</param>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The instance.</param>
    /// <param name="whole">True to embed the whole source module (every component of the file it comes from).</param>
    /// <returns>The preview.</returns>
    public static EmbeddingPreview PreviewEmbed(ModuleService service, string text, SpecData spec, string block, bool whole)
    {
        (_, IReadOnlyList<ComponentDefinition> closure) = Plan(service, text, spec, block, whole);
        return ComponentEmbedding.Preview(text, closure, spec);
    }

    /// <summary>Embeds the component of a block in the song.</summary>
    /// <param name="service">The modules of the project.</param>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The instance.</param>
    /// <param name="whole">True to embed the whole source module.</param>
    /// <returns>The edit.</returns>
    public static ComponentEditResult Embed(ModuleService service, string text, SpecData spec, string block, bool whole)
    {
        (ComponentDefinition root, IReadOnlyList<ComponentDefinition> closure) = Plan(service, text, spec, block, whole);
        string module = Path.GetFileNameWithoutExtension(root.Origin) is { Length: > 0 } stem ? stem : "embedded";
        return ComponentEmbedding.Embed(text, closure, module, null, null, spec);
    }

    /// <summary>Uses the template source again for an embedded component (only when the template has exactly the same code).</summary>
    /// <param name="service">The modules of the project.</param>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="family">The component of the instance.</param>
    /// <returns>The edit.</returns>
    public static ComponentEditResult UseTemplate(ModuleService service, string text, SpecData spec, ComponentFamilyOf family)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(family);
        (IReadOnlyList<ComponentDefinition> imported, _) = service.ComponentsForEditors(text, spec);
        ComponentDefinition? template = imported.FirstOrDefault(d => d.DeclaredName == family.Current.DeclaredName && d.Version.SameAs(family.Current.Version));
        return template is null
            ? new ComponentEditResult(false, text, $"No imported file has the component \"{family.Current.DeclaredName}\" {family.Current.Version}: add an import of the template first.")
            : ComponentEmbedding.UseTemplate(text, template, spec);
    }

    /// <summary>The project path an extract proposes: components/ and the last part of the component name.</summary>
    /// <param name="family">The component of the instance.</param>
    /// <returns>The path.</returns>
    public static string SuggestedFile(ComponentFamilyOf family)
    {
        ArgumentNullException.ThrowIfNull(family);
        string id = family.Current.DeclaredName;
        string last = id[(id.LastIndexOf('.') + 1)..];
        string clean = new([.. last.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')]);
        return $"components/{(clean.Length == 0 ? "component" : clean)}{ModuleService.ComponentExtension}";
    }

    /// <summary>
    /// Checks the project path an extract writes to: a .amplec file of the project, not in the private folder, that does not exist yet (nothing is overwritten). Gives the full
    /// path through <see cref="Ample.Audio.IO.ProjectPath"/>, or the reason.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="file">The path that was typed.</param>
    /// <returns>The full path, or null and the reason.</returns>
    public static (string? Full, string? Error) ExtractTarget(string projectRoot, string? file)
    {
        string typed = (file ?? string.Empty).Trim();
        if (!typed.EndsWith(ModuleService.ComponentExtension, StringComparison.OrdinalIgnoreCase)) return (null, "The file must be a .amplec file of the project.");
        if (Ample.Audio.IO.ProjectPath.IsPrivate(typed)) return (null, "That folder is private to AMPLE.");
        string full;
        try
        {
            // the three-argument form also refuses a link (junction, symlink) inside the project that leads out of it (security finding 101)
            full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, typed);
        }
        catch (AmpleException ex)
        {
            return (null, ex.Message);
        }

        return File.Exists(full) ? (null, $"The file {typed} exists already: choose another name, nothing is overwritten.") : (full, null);
    }

    /// <summary>The lines of an embed preview, as the web shows them before it asks.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> PreviewLines(EmbeddingPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        List<string> lines = [preview.Components.Count > 0 ? $"Will be written: {string.Join(", ", preview.Components)}." : "Nothing new will be written."];
        if (preview.AlreadyThere.Count > 0) lines.Add($"Embedded already (same code): {string.Join(", ", preview.AlreadyThere)}.");
        if (preview.Differs.Count > 0) lines.Add($"In the song with other code (stops the embed): {string.Join(", ", preview.Differs)}.");
        return lines;
    }

    // the component the block is an instance of, and what must be embedded with it (as the server's embed)
    private static (ComponentDefinition Root, IReadOnlyList<ComponentDefinition> Closure) Plan(ModuleService service, string text, SpecData spec, string block, bool whole)
    {
        ArgumentNullException.ThrowIfNull(service);
        (IReadOnlyList<ComponentDefinition> imported, _) = service.ComponentsForEditors(text, spec);
        AmpleDocument doc = Parser.Parse(text, spec, new ParseOptions { Components = imported, RequireProjectLine = false });
        BlockNode node = doc.Blocks.FirstOrDefault(b => b.Name == block) ?? throw new AmpleException("AMP5722", $"There is no block \"{block}\".");
        List<ComponentDefinition> family = [.. imported.Where(d => d.Name == node.Type)];
        ComponentDefinition? root = family.Count == 0 ? null : VersionRequest.TryParse(node.Version, out VersionRequest request) ? ComponentVersions.Pick(family, request) : ComponentVersions.Default(family);
        if (root is null) throw new AmpleException("AMP5727", $"The block \"{block}\" is not an instance of an imported component.");
        IReadOnlyList<ComponentDefinition> closure = whole ? [.. imported.Where(d => d.Origin == root.Origin)] : ComponentEmbedding.Closure(imported, [root]);
        return (root, closure);
    }
}
