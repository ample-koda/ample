using System.Globalization;

namespace Ample.Language;

/// <summary>Clips of a block that touch become one clip. What is heard stays the same: a clip that begins again at every placement is refused.</summary>
public static class ClipJoin
{
    /// <summary>Joins placements of a block.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="starts">The first bar of each of the placements.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Join(string text, SongEditContext context, string block, IReadOnlyCollection<int> starts)
    {
        ArgumentNullException.ThrowIfNull(starts);
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return SongEditResult.Refuse($"There is no block {block}.");
        Part[] them = [.. node.Parts.Where(p => starts.Contains(p.At)).OrderBy(p => p.At)];
        if (them.Length < 2) return SongEditResult.Refuse("Choose two or more clips to join.");
        if (ClipPlaces.Restarts(node)) return SongEditResult.Refuse($"{block} begins again at every clip, so one clip would play something else.");
        for (int i = 1; i < them.Length; i++)
        {
            int end = them[i - 1].At + them[i - 1].Length;
            if (them[i].At != end) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"The clips do not touch at bar {end}."));
        }

        string[] names = [.. them.Select(p => p.Name).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)];
        if (names.Length > 1) return SongEditResult.Refuse($"The clips have names of their own: {string.Join(" and ", names)}.");
        Part one = them[0] with { Length = them.Sum(p => p.Length), Name = names.FirstOrDefault() ?? string.Empty, Auto = false };
        steps.Do(d => Edits.SetParts(d, block, ClipEdits.Sorted([.. node.Parts.Except(them), one])));
        return steps.Result();
    }
}
