namespace Ample.Language;

/// <summary>
/// The template a block is shown and edited with. The parser's effective spec holds one template per component name (the default version), so two instances pinned to
/// different versions of one component would both get the default version's ports and settings; this picks the version the block asked for.
/// </summary>
public static class BlockTemplates
{
    /// <summary>Gets the template of a block: the requested version of its component when the song has one, else the one of the spec.</summary>
    /// <param name="doc">The parsed song (its components, own and imported).</param>
    /// <param name="block">The block.</param>
    /// <param name="spec">The effective spec of the song.</param>
    /// <returns>The template, or null when the type is unknown; a version that does not exist gives null too, never another version's template.</returns>
    public static TemplateSpec? Of(AmpleDocument? doc, BlockNode block, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(spec);
        if (doc is not null && block.Class == "pinned" && block.Version.Length > 0)
        {
            List<ComponentDefinition> family = [.. doc.Components.Concat(doc.ImportedComponents).Where(c => c.Name == block.Type)];
            if (family.Count > 1)
            {
                if (!VersionRequest.TryParse(block.Version, out VersionRequest request)) return null;
                ComponentDefinition? picked = ComponentVersions.Pick(family, request);
                return picked is null ? null : ComponentChecker.TemplateOf(picked);
            }
        }

        return Wider(spec.Templates.GetValueOrDefault(block.Type), block);
    }

    /// <summary>The template of the spec for a block of this type: the one with room for the inputs of a mixer or bus that has more than the template lists.</summary>
    /// <param name="template">The template of the spec, or null.</param>
    /// <param name="block">The block.</param>
    /// <returns>The template.</returns>
    public static TemplateSpec? Wider(TemplateSpec? template, BlockNode block) => Wider(template, block, 0);

    /// <summary>The template of the spec for a block, with room for at least some inputs more than the block has now (an input that is going to be connected).</summary>
    /// <param name="template">The template of the spec, or null.</param>
    /// <param name="block">The block.</param>
    /// <param name="atLeast">The inputs it needs at least, 1 for audio1.</param>
    /// <returns>The template.</returns>
    public static TemplateSpec? Wider(TemplateSpec? template, BlockNode block, int atLeast)
    {
        ArgumentNullException.ThrowIfNull(block);
        return template is { Id: "mixer" or "bus" } && !template.Component ? template.Wide(Math.Max(atLeast, MixChannels.Reach(block))) : template;
    }
}
