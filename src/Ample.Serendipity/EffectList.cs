using Ample.Language;

namespace Ample.Serendipity;

/// <summary>An effect in the list behind the + of a mixer strip.</summary>
/// <param name="Id">The block type.</param>
/// <param name="Title">Its name.</param>
/// <param name="Description">What it does.</param>
/// <param name="Starred">Whether it is a favourite.</param>
public sealed record EffectChoice(string Id, string Title, string Description, bool Starred);

/// <summary>
/// The effects the + of a mixer strip offers (issues 34, 76): every block that takes a sound and gives one, in groups, without those that need more than that. Pure; the web has the same list in
/// <c>web/lib/effect-list.mjs</c> and spec-tests/nectar/effects.json holds both to it. A new effect that is in no group stands under Other.
/// </summary>
public static class EffectList
{
    /// <summary>Gets the quick choices, and the first favourites.</summary>
    public static IReadOnlyList<(string Type, string Label)> Quick { get; } = [("peq", "EQ"), ("compressor", "Compressor"), ("reverb", "Reverb"), ("delay", "Delay")];

    /// <summary>Gets the groups with their block types.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<string> Types)> Groups { get; } =
    [
        ("Tone", ["eq", "peq", "filter", "pitch", "basskit", "mda-subsynth", "orbitkick"]),
        ("Dynamics", ["compressor", "limiter", "gate", "duck", "deesser", "normalize", "mda-loudness"]),
        ("Space and time", ["reverb", "convolution", "galactic", "delay", "width", "pan", "shift", "stretch"]),
        ("Movement", ["chorus", "flanger", "phaser", "tremolo", "ringmod", "mda-leslie", "scratch"]),
        ("Colour", ["distortion", "bitcrusher", "tape", "autotune", "granular", "denoise"]),
        ("Cut and shape", ["chop", "cut", "trim", "fade", "reverse", "rewind", "meter"]),
    ];

    /// <summary>Gets the effects that cannot stand on a strip by themselves, and why.</summary>
    public static IReadOnlyDictionary<string, string> LeftOut { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["talkbox"] = "needs a second sound",
        ["vocoder"] = "needs a second sound",
        ["plugin-effect"] = "needs a plugin to be chosen first: add it from the library",
    };

    /// <summary>Whether a block can stand on a strip with one sound.</summary>
    /// <param name="template">The template.</param>
    /// <returns>True when it can.</returns>
    public static bool Fits(TemplateSpec? template) =>
        template is { Component: false, Category: "Effects" } && !LeftOut.ContainsKey(template.Id) && EffectBlocks.IsEffect(template) && template.Inputs.Count(p => p.Required) <= 1;

    /// <summary>The favourites, then the groups; with a search only what has every word in its name or type.</summary>
    /// <param name="spec">The blocks.</param>
    /// <param name="query">The search text.</param>
    /// <param name="favourites">The favourite types, or null before the first star.</param>
    /// <returns>The groups that have something.</returns>
    public static IReadOnlyList<(string Group, IReadOnlyList<EffectChoice> Effects)> Of(SpecData spec, string? query = null, IReadOnlyList<string>? favourites = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        IReadOnlyList<string> stars = favourites ?? [.. Quick.Select(q => q.Type)];
        string[] words = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        List<TemplateSpec> all = [.. spec.Templates.Values.Where(Fits)];
        HashSet<string> known = [.. Groups.SelectMany(g => g.Types)];
        List<(string, IReadOnlyList<EffectChoice>)> made = [];
        void Put(string name, IEnumerable<TemplateSpec> list)
        {
            List<EffectChoice> shown = [.. list.Where(t => words.All(w => $"{t.Title} {t.Id}".Contains(w, StringComparison.OrdinalIgnoreCase))).Select(t =>
                new EffectChoice(t.Id, t.Title, t.Description, stars.Contains(t.Id)))];
            if (shown.Count > 0) made.Add((name, shown));
        }

        Put("Favourites", stars.Select(id => all.FirstOrDefault(t => t.Id == id)).OfType<TemplateSpec>());
        foreach ((string name, IReadOnlyList<string> types) in Groups) Put(name, all.Where(t => types.Contains(t.Id)).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase));
        Put("Other", all.Where(t => !known.Contains(t.Id)).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase));
        return made;
    }
}
