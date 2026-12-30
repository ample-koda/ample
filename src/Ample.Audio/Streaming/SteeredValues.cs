using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Streaming;

/// <summary>
/// The parameters of a live block that a control steers, worked out as the build does from the content of the controls (<see cref="ControlBinding.Resolve"/>):
/// the twin or the sum reads <c>ctl:name</c> for each of them and follows its points.
/// </summary>
/// <param name="Points">The points, by their <c>ctl:</c> name.</param>
/// <param name="Bound">
/// Per parameter the name the reader gets, and the text the points were made from; no text for a connected control, which goes before whatever is written.
/// </param>
public sealed record SteeredValues(
    IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> Points,
    IReadOnlyDictionary<string, (string Bound, string? From)> Bound)
{
    /// <summary>Whether a block still says what the points were made from: another expression has no points yet.</summary>
    /// <param name="written">Gives a parameter of the block as it is now.</param>
    /// <returns>True when the points hold.</returns>
    public bool Holds(Func<string, string?> written)
    {
        ArgumentNullException.ThrowIfNull(written);
        return Bound.All(b => Same(written(b.Key), b.Value.From));
    }

    /// <summary>A reader that gives the points for what is steered. A value that is no longer the expression of the points (a knob that is turned) is read as it is.</summary>
    /// <param name="written">Gives a parameter of the block as it is now.</param>
    /// <returns>The reader.</returns>
    public Func<string, string?> Read(Func<string, string?> written)
    {
        ArgumentNullException.ThrowIfNull(written);
        return name => Bound.TryGetValue(name, out (string Bound, string? From) b) && Same(written(name), b.From) ? b.Bound : written(name);
    }

    /// <summary>The block as the renderer of the build gets it: what is steered is the name of its points, and the block has no controls of its own any more.</summary>
    /// <param name="block">The block as the song has it.</param>
    /// <returns>The copy.</returns>
    public BlockNode Apply(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Directives.AddRange(block.Directives);
        copy.Froms.AddRange(block.Froms.Where(f => !Bound.ContainsKey(f.Input)));
        copy.Parameters.AddRange(block.Parameters.Select(p => Bound.TryGetValue(p.Name, out (string Bound, string? From) b) ? p with { Value = b.Bound } : p));
        copy.Parameters.AddRange(Bound.Where(b => copy.Parameters.All(p => p.Name != b.Key)).Select(b => new Parameter(b.Key, b.Value.Bound, block.Line)).ToList());
        return copy;
    }

    /// <summary>Lets what is made in this flow read the points (dispose to end it); a reader copies them when it is made.</summary>
    /// <returns>The scope.</returns>
    public IDisposable Use() => ControlBinding.Use(Points);

    private static bool Same(string? now, string? from) => from is null || Plain(now) == Plain(from);

    private static string Plain(string? text) => (text ?? string.Empty).Trim().Trim('"').Trim();
}
