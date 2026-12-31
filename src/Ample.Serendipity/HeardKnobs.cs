using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A knob whose value is heard and not in the text: it still moves, it was let go and its text is on its way, or it is on a parameter with a curve and is not written.</summary>
/// <param name="Song">The file of the song.</param>
/// <param name="Block">The block.</param>
/// <param name="Parameter">The parameter, or the path of an option in a section.</param>
/// <param name="Written">What the song has there; empty for nothing.</param>
/// <param name="Value">What is heard, as it would be written.</param>
public sealed record TurnedKnob(string Song, string Block, string Parameter, string Written, string Value)
{
    /// <summary>Gets a value indicating whether the parameter follows a curve: the song keeps it.</summary>
    public bool OnCurve => CurveTurns.IsCurve(Written);
}

/// <summary>The knobs that are heard and not in the text at one moment (<see cref="CurveTurns.Now"/>). It never changes, so any thread can read it.</summary>
/// <param name="turned">The knobs.</param>
public sealed class HeardKnobs(IReadOnlyList<TurnedKnob> turned)
{
    /// <summary>Gets the one without a knob.</summary>
    public static HeardKnobs None { get; } = new([]);

    /// <summary>Gets a value indicating whether a knob is turned.</summary>
    public bool Any => turned.Count > 0;

    /// <summary>Whether a knob of a song is turned.</summary>
    /// <param name="song">The file of the song.</param>
    /// <returns>True when one is.</returns>
    public bool IsOf(string song) => turned.Any(t => t.Song == song);

    /// <summary>The values of some blocks as one text: another text is another sound.</summary>
    /// <param name="song">The file of the song.</param>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The text; empty when no knob of it is turned.</returns>
    public string TextOf(string song, params string[] blocks) =>
        string.Join('\n', turned.Where(t => t.Song == song && blocks.Contains(t.Block)).Select(t => t.Block + "." + t.Parameter + " " + t.Value));

    /// <summary>A block with the values that are heard in the place of the written ones, by the rule of a knob that is dragged (<see cref="FuseChainHost.Drafted"/>).</summary>
    /// <param name="heard">The song as it is heard: its version says how a value is read.</param>
    /// <param name="song">The file of the song.</param>
    /// <param name="written">The block as the song writes it: a number somebody typed in the place of a curve stays.</param>
    /// <param name="played">The block the values are laid over: the same one, or its copy at one place of the song.</param>
    /// <param name="spec">The templates.</param>
    /// <returns>A copy, or <paramref name="played"/> itself when nothing of it is turned.</returns>
    public BlockNode Over(AmpleDocument heard, string song, BlockNode written, BlockNode played, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(heard);
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(played);
        ArgumentNullException.ThrowIfNull(spec);
        List<(string Name, string Value)> values =
            [.. turned.Where(t => t.Block == written.Name && t.Song == song && (!t.OnCurve || CurveTurns.IsCurve(CurveTargets.Written(written, t.Parameter)))).Select(t => (t.Parameter, t.Value))];
        if (values.Count == 0 || !spec.Templates.TryGetValue(written.Type, out TemplateSpec? template)) return played;
        return FuseChainHost.Drafted(heard, played, template, values, plugin: written.Type == "plugin-instrument") ?? played;
    }
}
