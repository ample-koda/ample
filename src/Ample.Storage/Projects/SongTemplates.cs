namespace Ample.Storage.Projects;

/// <summary>A starting point for a new song.</summary>
/// <param name="Id">The id kept in the settings (<c>blank</c>, <c>beat</c>, <c>patterns</c>, <c>loop</c>, <c>demo</c>, <c>full</c> or <c>advanced</c>).</param>
/// <param name="Label">The name in the New song dialog.</param>
/// <param name="Description">One line under the name.</param>
/// <param name="Tempo">The tempo the dialog suggests for it (the person can change it).</param>
public sealed record SongTemplate(string Id, string Label, string Description, double Tempo);

/// <summary>
/// The starting points of a new song (blank, a beat to click on, a basic loop, a short and a longer demo song, an advanced demo) and the rules
/// for the title and the tempo that the New song dialog asks for.
/// The loop is <see cref="StarterSong"/> (the web has the same text); all three use built-in synths only, so they sound in an empty project.
/// </summary>
public static class SongTemplates
{
    /// <summary>The id of the template a new song starts from until the person picks another.</summary>
    public const string DefaultId = "loop";

    /// <summary>The id of the template with four empty drum channels: the one the Nectar workflow starts from.</summary>
    public const string BeatId = "beat";

    /// <summary>The id of the template with one sequencer whose patterns lie on tracks.</summary>
    public const string PatternsId = "patterns";

    /// <summary>The tempo the dialog starts with.</summary>
    public const double DefaultTempo = 100;

    /// <summary>The longest title.</summary>
    public const int MaxTitle = 100;

    /// <summary>Gets the templates, in dialog order.</summary>
    public static IReadOnlyList<SongTemplate> All { get; } =
    [
        new("blank", "Blank", "Only the composition line.", DefaultTempo),
        new(BeatId, "Beat", "A line for every sound: four drum channels without steps, a bass and a synth.", 130),
        new(PatternsId, "Patterns", "One sequencer whose patterns lie on tracks, with a drum block.", 124),
        new("loop", "Basic loop", "Chords, bass, kick and hat through a mixer. Plays at once.", DefaultTempo),
        new("demo", "Demo song (short)", "Eight bars of house beat: kick, clap, hats, bass, stabs and a lead.", 124),
        new("full", "Demo song (full)", "Sixteen bars that build up: intro, beat, lead and arpeggio.", 128),
        new("advanced", "Advanced demo", "A 96-bar festival track in F minor: build-ups, two drops, sidechain pumping and an effect chain on the lead.", 140),
    ];

    // the demo songs are written as songs in Templates/*.body.txt (the text after the composition line) and kept in the assembly
    private static string Body(string id)
    {
        System.Reflection.Assembly assembly = typeof(SongTemplates).Assembly;
        string name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("." + id + ".body.txt", StringComparison.Ordinal));
        using Stream stream = assembly.GetManifestResourceStream(name)!;
        using StreamReader reader = new(stream, System.Text.Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>Finds a template by id; an unknown id gives the default one.</summary>
    /// <param name="id">The id, or null.</param>
    /// <returns>The template.</returns>
    public static SongTemplate Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All.First(t => t.Id == DefaultId);

    /// <summary>Gives the templates with one in front (the one the workflow starts from), the others in their own order.</summary>
    /// <param name="first">The id of the template that goes in front; an unknown one changes nothing.</param>
    /// <returns>The templates.</returns>
    public static IReadOnlyList<SongTemplate> WithFirst(string? first) => [.. All.Where(t => t.Id == first), .. All.Where(t => t.Id != first)];

    /// <summary>Makes the text of a new song from a template.</summary>
    /// <param name="templateId">The template (an unknown id gives the default).</param>
    /// <param name="title">The title on the composition line (see <see cref="TitleError"/>).</param>
    /// <param name="tempo">The tempo in beats per minute.</param>
    /// <param name="masterSeed">The master seed.</param>
    /// <returns>The text of the song, with line feeds.</returns>
    public static string Text(string? templateId, string title, double tempo, ulong masterSeed)
    {
        string tempoText = tempo.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        string seedText = masterSeed.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Find(templateId).Id switch
        {
            "blank" => $"composition \"{title}\" {{ {Ample.Language.AmpleVersions.Stated}  tempo {tempoText}  master-seed {seedText} }}\n\n",
            BeatId or PatternsId or "demo" or "full" or "advanced" => $"composition \"{title}\" {{ {Ample.Language.AmpleVersions.Stated}  tempo {tempoText}  master-seed {seedText} }}\n"
                + Body(Find(templateId).Id).ReplaceLineEndings("\n") + "\n",
            _ => StarterSong.Text(title, tempoText, seedText),
        };
    }

    /// <summary>The title a file name suggests: no ".amplet", dashes and underscores as spaces, runs of spaces as one.</summary>
    /// <param name="fileName">A file name or the text typed for one.</param>
    /// <returns>The title (empty when nothing is left).</returns>
    public static string TitleFromFile(string fileName)
    {
        string name = (fileName ?? string.Empty).Trim();
        if (name.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)) name = name[..^".amplet".Length];
        return string.Join(' ', name.Replace('-', ' ').Replace('_', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Why a text cannot be the title (it sits inside quotes on the composition line), or null when it can.</summary>
    /// <param name="title">The title.</param>
    /// <returns>The reason, or null.</returns>
    public static string? TitleError(string? title)
    {
        string text = title?.Trim() ?? string.Empty;
        if (text.Length == 0) return "Type a title.";
        if (text.Length > MaxTitle) return $"The title is too long ({MaxTitle} characters at most).";
        if (text.Any(c => c is '"' or '\\' || char.IsControl(c))) return "A title cannot contain \" or \\ or control characters.";
        return null;
    }

    /// <summary>Why a text cannot be the tempo, or null when it can.</summary>
    /// <param name="text">What was typed.</param>
    /// <param name="spec">The language limits (the tempo range).</param>
    /// <param name="tempo">The tempo when it is right.</param>
    /// <returns>The reason, or null.</returns>
    public static string? TempoError(string? text, Ample.Language.SpecData spec, out double tempo)
    {
        tempo = 0;
        string typed = (text ?? string.Empty).Trim().Replace(',', '.');
        if (!double.TryParse(typed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
            return "Type a number for the tempo.";
        if (value < spec.MinTempo || value > spec.MaxTempo) return $"The tempo is between {spec.MinTempo:0.###} and {spec.MaxTempo:0.###}.";
        tempo = value;
        return null;
    }
}
