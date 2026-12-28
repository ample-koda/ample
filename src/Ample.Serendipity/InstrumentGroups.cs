using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The sounds a song can get, in the groups of the menu Add instrument.</summary>
internal static class InstrumentGroups
{
    private static readonly (string Name, string[] Types)[] Known =
    [
        ("Drums", ["drums", "drum-voice", "sequencer"]),
        ("Synths", ["synth", "bass", "opl", "mda-dx10", "physical"]),
        ("Sampled", ["sampler", "tracker", "gm", "piano", "mda-piano", "mda-epiano", "guitar"]),
        ("Voices", ["speech", "choir", "miauw", "delay-llama", "voice-clone"]),
        ("Audio", ["import-audio", "import-amplet", "ambience", "click", "silence"]),
    ];

    /// <summary>The groups with a type in them; a type that no group names stands under Other.</summary>
    /// <param name="spec">The templates.</param>
    /// <returns>For each group its types, with their title and what they are.</returns>
    public static IReadOnlyList<(string Name, IReadOnlyList<(string Type, string Title, string About)> Types)> Of(SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        List<string> left = [.. PlaylistChoices.SourceTypes(spec)];
        List<(string, IReadOnlyList<(string, string, string)>)> made = [];
        foreach ((string name, string[] types) in Known)
        {
            string[] here = [.. types.Where(left.Remove)];
            if (here.Length > 0) made.Add((name, [.. here.Select(One)]));
        }

        if (left.Count > 0) made.Add(("Other", [.. left.Select(One)]));
        return made;

        (string, string, string) One(string type)
        {
            TemplateSpec t = spec.Templates[type];
            return (type, string.IsNullOrWhiteSpace(t.Title) ? type : t.Title, t.Description ?? string.Empty);
        }
    }
}
