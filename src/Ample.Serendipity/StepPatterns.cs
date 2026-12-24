using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One voice of a drum pattern: its name, its grid (as wide as the grid of the block), how many steps it really has, and its options.</summary>
/// <param name="Name">The voice (a sample of the kit, lower case).</param>
/// <param name="Steps">The cells: . rest, x hit, X accent, o ghost, 1 to 9 a velocity.</param>
/// <param name="Length">The steps it has (a shorter grid repeats).</param>
/// <param name="Mute">Muted.</param>
/// <param name="Level">Level in dB (-24 to 12).</param>
/// <param name="Pan">Pan (-32 to 32).</param>
/// <param name="Swing">Own swing in percent, or -1 for the block's.</param>
/// <param name="Tune">Pitch in semitones (-24 to 24).</param>
/// <param name="Tokens">The text of every step as the song writes it (NT11: x7, r3, x?30), widened like the cells; a cell that still shows the level of its step is written back as this text.</param>
public sealed record DrumVoice(string Name, string Steps, int Length, bool Mute = false, int Level = 0, int Pan = 0, int Swing = -1, int Tune = 0, IReadOnlyList<string>? Tokens = null)
{
    /// <summary>Gets the steps behind the grid that is shown, as they are written; they are written back behind it (<see cref="StepPatterns.GridWidth"/>).</summary>
    public string Rest { get; init; } = string.Empty;

    /// <summary>Two voices are the same when every field is, the tokens compared by their texts.</summary>
    /// <param name="other">The other voice.</param>
    /// <returns>True when they are the same.</returns>
    public bool Equals(DrumVoice? other) =>
        other is not null && Name == other.Name && Steps == other.Steps && Length == other.Length && Mute == other.Mute && Level == other.Level && Pan == other.Pan
        && Swing == other.Swing && Tune == other.Tune && Rest == other.Rest && (Tokens is null ? other.Tokens is null : other.Tokens is not null && Tokens.SequenceEqual(other.Tokens));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Name, Steps, Length, Mute, Level, Pan, Swing, Tune);
}

/// <summary>
/// The texts of the step editors of the sample instruments (plan/native-studio-gaps.md F7), the twin of the web's <c>web/lib/stepseq-model.js</c> and of the parsers
/// in <c>src/Ample.Audio/Engine/SamplerRenderers.cs</c>: a drum pattern "kick:x... snare:..x.@m,l-3" (or a named one) and a guitar strum "D...D...|D.u.D.u.".
/// </summary>
public static partial class StepPatterns
{
    /// <summary>The order a click goes through the cells of a drum step: rest, hit, accent, ghost.</summary>
    public static readonly IReadOnlyList<char> DrumCycle = ['.', 'x', 'X', 'o'];

    /// <summary>Shift+click: a step with an exact velocity: rest, 3, 5, 7, 9.</summary>
    public static readonly IReadOnlyList<char> VelocityCycle = ['.', '3', '5', '7', '9'];

    /// <summary>The order of a strum step: rest (let it ring), down, soft down, up, soft up, mute.</summary>
    public static readonly IReadOnlyList<char> StrumCycle = ['.', 'D', 'd', 'U', 'u', 'x'];

    /// <summary>The named drum patterns of the engine, written as grids.</summary>
    public static readonly IReadOnlyDictionary<string, string> Named = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["beat-A"] = "kick:x.......x....... snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
        ["beat-B"] = "kick:x.....x.x.....x. snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
    };

    /// <summary>The steps of a bar for a meter: 16 in 4/4, 12 in 3/4 and 6/8, 20 in 5/4.</summary>
    public static int StepsPerBar(double beatsPerBar) => Math.Max(1, (int)WebRounding.HalfUp(4 * beatsPerBar));

    /// <summary>The width of the grid of a drums block: its steps parameter (a whole number, 1 to 64), else the steps of a bar.</summary>
    public static int StepsOfBlock(string? text, double beatsPerBar)
    {
        string bare = (text ?? string.Empty).Trim().Trim('"').Trim();
        return int.TryParse(bare, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1   // as the build reads it (DrumPatternBlock.StepsPerBar)
            ? Math.Min(DrumPatternBlock.MaxStepsPerBar, n)
            : StepsPerBar(beatsPerBar);
    }

    /// <summary>The most steps a grid shows: a longer pattern keeps the rest of its steps as they are written.</summary>
    public const int MostSteps = 1024;

    /// <summary>The width of the grid of a pattern: the whole bars of its longest voice, so that a pattern of several bars is shown and written back whole.</summary>
    /// <param name="text">The pattern, or its name.</param>
    /// <param name="bar">The steps of a bar.</param>
    /// <param name="version">The AMPLE version of the song.</param>
    /// <returns>The steps.</returns>
    public static int GridWidth(string? text, int bar, int version = Ample.Language.AmpleVersions.Current)
    {
        string value = (text ?? string.Empty).Trim().Trim('"');
        int longest = Separators().Split(Named.TryGetValue(value, out string? named) ? named : value)
            .Where(p => p.Contains(':', StringComparison.Ordinal))
            .Select(p => Ample.Language.DrumGrid.Parse(p[(p.IndexOf(':', StringComparison.Ordinal) + 1)..].Split('@')[0], out _, version)?.Count ?? 0).DefaultIfEmpty(1).Max();
        return bar * Math.Clamp((longest + bar - 1) / bar, 1, Math.Max(1, MostSteps / bar));
    }

    /// <summary>A grid padded or repeated to the width (a shorter grid repeats, as the engine plays it).</summary>
    public static string Full(string steps, int width)
    {
        if (string.IsNullOrEmpty(steps)) return new string('.', width);
        char[] cells = new char[width];
        for (int i = 0; i < width; i++) cells[i] = steps[i % steps.Length];
        return new string(cells);
    }

    /// <summary>Reads a drum pattern (a name or voice grids); no voices and the reason when it cannot be read.</summary>
    /// <param name="text">The value of the pattern.</param>
    /// <param name="width">The steps of a bar.</param>
    /// <param name="version">The AMPLE version of the song (before ample 2, x7 is two steps).</param>
    public static (IReadOnlyList<DrumVoice> Voices, string? Named, string? Error) ParseDrums(string? text, int width, int version = Ample.Language.AmpleVersions.Current)
    {
        string value = (text ?? string.Empty).Trim().Trim('"');
        string? named = Named.ContainsKey(value) ? value : null;
        string grid = named is null ? value : Named[named];
        List<DrumVoice> voices = [];
        foreach (string part in Separators().Split(grid).Where(p => p.Length > 0))
        {
            int colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) return ([], null, $"\"{part}\" is not voice:steps");
            string name = part[..colon].ToLowerInvariant();
            string steps = part[(colon + 1)..];
            bool mute = false;
            int level = 0, pan = 0, swing = -1, tune = 0;
            int at = steps.IndexOf('@', StringComparison.Ordinal);
            if (at >= 0)
            {
                foreach (string option in steps[(at + 1)..].Split(',').Select(o => o.Trim()).Where(o => o.Length > 0))
                {
                    if (option == "m") mute = true;
                    else if (Option(option, 'l', true) is int l) level = Math.Clamp(l, -24, 12);
                    else if (Option(option, 'p', true) is int p) pan = Math.Clamp(p, -32, 32);
                    else if (Option(option, 's', false) is int s) swing = Math.Clamp(s, 0, 60);
                    else if (Option(option, 't', true) is int t) tune = Math.Clamp(t, -24, 24);
                    else return ([], null, $"\"{option}\" is not an option of {part[..colon]} (m, l<dB>, p<pan>, s<swing> or t<semitones>)");
                }

                steps = steps[..at];
            }

            // NT11: a step can be more than one character (x7, r3, x?30); the editor shows its level and keeps the text of every step it does not change
            IReadOnlyList<Ample.Language.DrumStep>? cells = Ample.Language.DrumGrid.Parse(steps, out string? gridError, version);
            if (cells is null) return ([], null, $"the grid of {part[..colon]} may only hold {Ample.Language.DrumGrid.Allowed}: {gridError}");
            string levels = string.Concat(cells.Select(c => c.Level));
            string[] tokens = [.. Enumerable.Range(0, width).Select(i => cells.Count == 0 ? "." : cells[i % cells.Count].Text)];
            voices.Add(new DrumVoice(name, Full(levels, width), Math.Min(width, Math.Max(1, cells.Count)), mute, level, pan, swing, tune,
                tokens)
            { Rest = string.Concat(cells.Skip(width).Select(c => c.Text)) });
        }

        return voices.Count == 0 ? ([], null, "the pattern is empty") : (voices, named, null);
    }

    /// <summary>The options of a voice as written after its @.</summary>
    public static string OptionsOf(DrumVoice v)
    {
        ArgumentNullException.ThrowIfNull(v);
        IEnumerable<string> parts = new[]
        {
            v.Mute ? "m" : string.Empty,
            v.Level != 0 ? "l" + v.Level.ToString(CultureInfo.InvariantCulture) : string.Empty,
            v.Pan != 0 ? "p" + v.Pan.ToString(CultureInfo.InvariantCulture) : string.Empty,
            v.Swing >= 0 ? "s" + v.Swing.ToString(CultureInfo.InvariantCulture) : string.Empty,
            v.Tune != 0 ? "t" + v.Tune.ToString(CultureInfo.InvariantCulture) : string.Empty,
        }.Where(o => o.Length > 0);
        return string.Join(',', parts);
    }

    /// <summary>Writes voices back as one line.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="version">The AMPLE version of the song the line is written into.</param>
    public static string FormatDrums(IEnumerable<DrumVoice> voices, int version = Ample.Language.AmpleVersions.Current) => string.Join(' ', (voices ?? []).Select(v =>
    {
        string options = OptionsOf(v);
        return $"{v.Name}:{Ample.Language.DrumGrid.Merge(v.Steps[..Math.Min(v.Length, v.Steps.Length)], v.Tokens, version)}"
            + (v.Tokens is { } shown && v.Length >= shown.Count ? v.Rest : string.Empty) + (options.Length > 0 ? "@" + options : string.Empty);
    }));

    /// <summary>A grid with one cell changed to the next value of a cycle.</summary>
    public static string CycleCell(string steps, int index, IReadOnlyList<char> cycle, int width)
    {
        ArgumentNullException.ThrowIfNull(cycle);
        char[] cells = Full(steps, width).ToCharArray();
        if (index < 0 || index >= width) return new string(cells);
        int at = -1;
        for (int i = 0; i < cycle.Count; i++)
        {
            if (cycle[i] == cells[index]) at = i;
        }

        cells[index] = cycle[(at + 1) % cycle.Count];
        return new string(cells);
    }

    /// <summary>Solo: every other voice is muted (in the text); soloing the only unmuted voice again unmutes all.</summary>
    public static IReadOnlyList<DrumVoice> ToggleSolo(IReadOnlyList<DrumVoice> voices, int index)
    {
        ArgumentNullException.ThrowIfNull(voices);
        bool alone = voices.Select((v, i) => i == index ? !v.Mute : v.Mute).All(b => b);
        return [.. voices.Select((v, i) => v with { Mute = !alone && i != index })];
    }

    /// <summary>Reads a strum: bars separated by | (or spaces), each as wide as the grid; the bars and the reason when it cannot be read.</summary>
    public static (IReadOnlyList<string> Bars, string? Error) ParseStrum(string? text, int width)
    {
        List<string> bars = [];
        foreach (string b in (text ?? string.Empty).Trim().Trim('"').Split(['|', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (b.Length > width && b.Length % width == 0) bars.AddRange(Enumerable.Range(0, b.Length / width).Select(i => b.Substring(i * width, width)));
            else bars.Add(b);
        }

        if (bars.Count == 0) return ([new string('.', width)], "the strum is empty");
        string? error = bars.Any(b => b.Any(c => c is not ('.' or 'x' or 'D' or 'd' or 'U' or 'u'))) ? "a strum may only hold D d U u x and ." : null;
        return ([.. bars.Select(b => Full(b, width))], error);
    }

    /// <summary>Writes strum bars back.</summary>
    public static string FormatStrum(IEnumerable<string> bars) => string.Join('|', bars ?? []);

    private static int? Option(string option, char letter, bool signed)
    {
        if (option.Length < 2 || option[0] != letter) return null;
        string number = option[1..], digits = signed && number[0] == '-' ? number[1..] : number;
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)) return null;
        // the build reads no number of a million or more (Decibels.Hundredths), so the editor does not either: it is no option, never a held value
        double value = double.Parse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return Math.Abs(value) < 1_000_000 ? (int)value : null;
    }

    [GeneratedRegex("[\\s|;]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Separators();
}
