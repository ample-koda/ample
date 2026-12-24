using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The template a block is shown with. The parser's effective spec holds one template per component name (the default version), so two instances pinned to
/// different versions of one component would both show the default version's ports and properties; this picks the version the block asked for.
/// </summary>
public static class ComponentTemplates
{
    /// <summary>Gets the template of a block: the requested version of its component when the song has one, else the one of the spec.</summary>
    /// <param name="doc">The parsed song (its components, own and imported).</param>
    /// <param name="block">The block.</param>
    /// <param name="spec">The effective spec of the song.</param>
    /// <returns>The template, or null when the type is unknown; a version that does not exist gives null too, never another version's template.</returns>
    public static TemplateSpec? For(AmpleDocument? doc, BlockNode block, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(spec);
        // a plugin instrument has the parameters of its plugin; a block of no song is a new one
        int version = doc is null ? AmpleVersions.Current : AmpleVersions.Of(doc);
        return BlockTemplates.Of(doc, block, StudioPlugins.SpecFor(spec, block, version));
    }
}
