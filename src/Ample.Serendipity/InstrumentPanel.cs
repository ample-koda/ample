using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A sound a plain synth can start from: a name and the values it writes.</summary>
/// <param name="Name">The name.</param>
/// <param name="Values">The parameters with their values.</param>
public sealed record InstrumentSound(string Name, IReadOnlyList<(string Name, string Value)> Values);

/// <summary>
/// How the window of an instrument shows its controls (issue 79): the sound first, then the envelope in its own order, the technical choices folded away; and the sounds a plain synth can start from.
/// Pure. The web has the same in <c>web/lib/instrument-panel.mjs</c>; spec-tests/nectar/instrument-panel.json holds both to it.
/// </summary>
public static class InstrumentPanel
{
    private static readonly string[] Order = ["file", "root", "mode", "wave", "cutoff", "detune", "gain", "attack", "decay", "sustain", "release"];

    /// <summary>Gets the groups in the order they stand, with their names.</summary>
    public static IReadOnlyList<(string Group, string Title)> Groups { get; } = [("sound", "Sound"), ("envelope", "Envelope"), ("advanced", "Advanced")];

    /// <summary>Gets the sounds a synth without sections can start from.</summary>
    public static IReadOnlyList<InstrumentSound> SynthSounds { get; } =
    [
        Sound("Warm pad", "saw", 300, 400, 70, 900, 12, 1800, -10.5),
        Sound("Soft strings", "saw", 180, 300, 80, 700, 18, 3200, -11.5),
        Sound("Pluck", "saw", 2, 220, 0, 180, 0, 5200, -7),
        Sound("Bright lead", "square", 5, 120, 75, 160, 8, 9000, -12),
        Sound("Sine bass", "sine", 4, 160, 80, 120, 0, 2000, -11.5),
        Sound("Square bass", "square", 3, 200, 55, 120, 0, 900, -8),
        Sound("Bell", "triangle", 1, 1400, 0, 1200, 4, 12000, -10.5),
        Sound("Organ", "triangle", 8, 50, 100, 80, 6, 6000, -13),
        Sound("Noise hit", "noise", 1, 90, 0, 60, 0, 9000, 4.5),
    ];

    /// <summary>The most characters of the name of a sound.</summary>
    public const int LongestName = 60;

    /// <summary>Gets or sets the sounds the person kept, by name; the window that starts gives those of the settings. They are never in a song.</summary>
    public static Dictionary<string, Dictionary<string, string>> Own { get; set; } = [];

    /// <summary>Raised when a sound was kept.</summary>
    public static event Action? OwnChanged;

    /// <summary>The sounds of the list of a synth: those of AMPLE, then the person's own, each with the values a sound has.</summary>
    /// <returns>The sounds.</returns>
    public static IReadOnlyList<InstrumentSound> AllSounds() =>
        [.. SynthSounds, .. (Own ?? []).Where(o => o.Value is not null && SynthSounds.All(s => s.Name != o.Key))
            .Select(o => new InstrumentSound(o.Key, [.. SynthSounds[0].Values.Where(v => o.Value.ContainsKey(v.Name)).Select(v => (v.Name, o.Value[v.Name]))])).Where(s => s.Values.Count > 0)];

    /// <summary>Keeps the values of a synth as a sound; one of the same name is replaced.</summary>
    /// <param name="name">The name.</param>
    /// <param name="valueOf">Gives the value of a parameter: what the song writes, else the default.</param>
    /// <returns>Why the name cannot be used, or null when it is kept.</returns>
    public static string? Keep(string? name, Func<string, string> valueOf)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        string own = (name ?? string.Empty).Trim();
        if (own.Length == 0) return "Give the sound a name.";
        if (own.Length > LongestName) return $"A name has at most {LongestName} characters.";
        if (SynthSounds.Any(s => string.Equals(s.Name, own, StringComparison.OrdinalIgnoreCase))) return $"{own} is a sound of AMPLE: choose another name.";
        Own = new(Own ?? [], StringComparer.Ordinal) { [own] = SynthSounds[0].Values.ToDictionary(v => v.Name, v => valueOf(v.Name).Trim(), StringComparer.Ordinal) };
        OwnChanged?.Invoke();
        return null;
    }

    /// <summary>The controls of a block in groups, or nothing when its template names no groups.</summary>
    /// <param name="template">The template.</param>
    /// <returns>The groups that have a control.</returns>
    public static IReadOnlyList<(string Group, IReadOnlyList<TemplateParameterSpec> Parameters)> Of(TemplateSpec? template)
    {
        if (template is null || template.ParameterSpecs.Values.All(p => p.Group is null)) return [];
        return [.. Groups.Select(g => (g.Group, (IReadOnlyList<TemplateParameterSpec>)[.. template.ParameterSpecs.Values.Where(p => p.Name != "enabled" && GroupOf(p) == g.Group).OrderBy(PlaceOf)]))
            .Where(g => g.Item2.Count > 0)];
    }

    /// <summary>Which sound the values of a block are, or null when they are none of the list.</summary>
    /// <param name="sounds">The sounds.</param>
    /// <param name="valueOf">Gives the value of a parameter: what the song writes, else the default.</param>
    /// <returns>The name.</returns>
    public static string? SoundOf(IReadOnlyList<InstrumentSound> sounds, Func<string, string?> valueOf) =>
        sounds.FirstOrDefault(s => s.Values.All(v => Plain(valueOf(v.Name)) == Plain(v.Value)))?.Name;

    /// <summary>The sound before (-1) or after (1) one, around the list; without one the first or the last.</summary>
    /// <param name="sounds">The sounds.</param>
    /// <param name="name">The sound now, or null.</param>
    /// <param name="by">-1 or 1.</param>
    /// <returns>The sound, or null for an empty list.</returns>
    public static InstrumentSound? Next(IReadOnlyList<InstrumentSound> sounds, string? name, int by)
    {
        ArgumentNullException.ThrowIfNull(sounds);
        if (sounds.Count == 0) return null;
        int at = sounds.ToList().FindIndex(s => s.Name == name);
        return sounds[at < 0 ? (by > 0 ? 0 : sounds.Count - 1) : (at + by + sounds.Count) % sounds.Count];
    }

    private static string GroupOf(TemplateParameterSpec p) => Groups.Any(g => g.Group == p.Group) ? p.Group! : p.Name == "curve-calls" ? "advanced" : "sound";

    private static int PlaceOf(TemplateParameterSpec p) => Array.IndexOf(Order, p.Name) is >= 0 and var at ? at : Order.Length;

    private static string Plain(string? text) => string.Concat((text ?? string.Empty).Trim().Trim('"').Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

    private static InstrumentSound Sound(string name, string wave, int attack, int decay, int sustain, int release, int detune, int cutoff, double gain) => new(name,
    [
        ("wave", wave), ("attack", Text(attack, " ms")), ("decay", Text(decay, " ms")), ("sustain", Text(sustain, string.Empty)), ("release", Text(release, " ms")),
        ("detune", Text(detune, string.Empty)), ("cutoff", Text(cutoff, " Hz")), ("gain", Text(gain, " dB")),
    ]);

    private static string Text(double value, string unit) => value.ToString(CultureInfo.InvariantCulture) + unit;
}
