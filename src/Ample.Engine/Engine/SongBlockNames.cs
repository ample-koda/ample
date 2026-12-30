using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>
/// The block names whose takes belong to a song, for Build > Clear the takes of this song (the desktop and the web Studio): its blocks as written and as
/// expanded (a component instance and its parts), and on request those of every song its import-amplet blocks import.
/// </summary>
public static class SongBlockNames
{
    /// <summary>Gets the names.</summary>
    /// <param name="written">The blocks of the song as written.</param>
    /// <param name="expanded">The blocks of the song as expanded.</param>
    /// <param name="imported">The imported songs whose blocks count too (<see cref="ImportAmpletRecipes.ImportedSongs"/>), or none.</param>
    /// <param name="parse">How the host reads the text of an imported song.</param>
    /// <returns>The block names.</returns>
    public static IReadOnlySet<string> Of(
        IEnumerable<BlockNode> written, IEnumerable<BlockNode> expanded, IEnumerable<(string Path, string Text)> imported, Func<string, IEnumerable<BlockNode>> parse)
    {
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(expanded);
        ArgumentNullException.ThrowIfNull(imported);
        ArgumentNullException.ThrowIfNull(parse);
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (BlockNode node in written) names.Add(node.Name);
        foreach (BlockNode node in expanded) names.Add(node.Name);
        foreach ((_, string song) in imported)
        {
            foreach (BlockNode node in parse(song)) names.Add(node.Name);   // the imported text is expanded already
        }

        return names;
    }
}
