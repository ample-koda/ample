using System.Globalization;

namespace Ample.Serendipity;

/// <summary>What the strum editor shows of a guitar: its strum, its named patterns, its sections and the pattern that is chosen. Pure; every change gives a new one.</summary>
/// <param name="Main">The strum line.</param>
/// <param name="Patterns">The named patterns.</param>
/// <param name="Sections">The sections of the song.</param>
/// <param name="Current">The pattern shown (<see cref="DrumPatternSet.Main"/> for the strum line).</param>
/// <param name="Width">The steps of a bar.</param>
/// <param name="Beats">The quarter notes of a bar.</param>
internal sealed record StrumModel(string Main, IReadOnlyList<NamedPattern> Patterns, IReadOnlyList<PatternSection> Sections, string Current, int Width, double Beats)
{
    /// <summary>The strum of a guitar without one.</summary>
    public const string Usual = "D...D...D.u.D.u.";

    /// <summary>The most bars the editor adds.</summary>
    public const int MostBars = 8;

    /// <summary>The strokes in the order of their keys: the letter in the song and the word for a person.</summary>
    public static readonly IReadOnlyList<(char Letter, string Word)> Strokes =
        [('D', "Down"), ('d', "Down, soft"), ('U', "Up"), ('u', "Up, soft"), ('x', "Mute"), ('.', "Let ring")];

    /// <summary>The word of a stroke.</summary>
    /// <param name="stroke">The letter.</param>
    public static string WordOf(char stroke) => Strokes.FirstOrDefault(s => s.Letter == stroke).Word ?? stroke.ToString();

    /// <summary>Reads a guitar.</summary>
    /// <param name="context">The step editor's context of the block.</param>
    public static StrumModel Of(StepEditorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        (IReadOnlyList<NamedPattern> defined, _) = DrumPatternSet.ParsePatterns(context.Value("patterns"));
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(context.Value("song"));
        string current = StepEditors.ChosenPattern(context.Key), main = context.Value("strum").Trim().Trim('"');
        if (defined.All(p => p.Name != current)) current = DrumPatternSet.Main;
        return new StrumModel(main.Length > 0 ? main : Usual, defined, sections, current, context.Width, context.BeatsPerBar);
    }

    /// <summary>Gets the text of the pattern shown.</summary>
    public string Text => Current == DrumPatternSet.Main ? Main : Patterns.First(p => p.Name == Current).Grid;

    /// <summary>Gets the bars of the pattern shown.</summary>
    public IReadOnlyList<string> Bars => StepPatterns.ParseStrum(Text, Width).Bars;

    /// <summary>Gets why the pattern shown cannot be drawn, or null.</summary>
    public string? Problem => StepPatterns.ParseStrum(Text, Width).Error is { } error && error != "the strum is empty" ? error : null;

    /// <summary>Gets what the song says, as one line.</summary>
    public string Line => (Current == DrumPatternSet.Main ? string.Empty : Current + "=") + Text + (Sections.Count > 0 ? "   song " + DrumPatternSet.FormatSong(Sections) : string.Empty);

    /// <summary>The pattern shown with other bars.</summary>
    /// <param name="bars">The bars.</param>
    public StrumModel With(IEnumerable<string> bars)
    {
        string text = StepPatterns.FormatStrum(bars);
        return Current == DrumPatternSet.Main ? this with { Main = text } : this with { Patterns = DrumPatternSet.SetGrid(Patterns, Current, text) };
    }

    /// <summary>What to write for the bars of the pattern shown.</summary>
    public IReadOnlyList<(string Name, string Value)> Change => StepEditors.ShownWrite(Current, "strum", Text, Patterns);

    /// <summary>Which steps ring on: a rest after a stroke, until the next one; a mute ends it.</summary>
    /// <param name="bars">The bars.</param>
    /// <returns>True per step, over all bars.</returns>
    public static IReadOnlyList<bool> Rings(IReadOnlyList<string> bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        bool on = false;
        List<bool> rings = [];
        foreach (char c in bars.SelectMany(b => b))
        {
            if (c != '.') on = c != 'x';
            rings.Add(on && c == '.');
        }

        return rings;
    }

    /// <summary>The steps that stand together: those of a beat, or four when the steps do not fit the beats.</summary>
    /// <param name="width">The steps of a bar.</param>
    /// <param name="beats">The quarter notes of a bar.</param>
    /// <returns>The steps of a group, and whether a group is a beat.</returns>
    public static (int Steps, bool Beat) Group(int width, double beats)
    {
        double each = beats > 0 ? width / beats : 0;
        return each >= 1 && Math.Abs(each - Math.Round(each)) < 1e-9 ? ((int)Math.Round(each), true) : (4, false);
    }

    /// <summary>The word over a step: the count of a player (1 e &amp; a), or its number when the steps do not fit the beats.</summary>
    /// <param name="step">The step in the bar, from 0.</param>
    /// <param name="group">The group of <see cref="Group"/>.</param>
    public static string Count(int step, (int Steps, bool Beat) group)
    {
        if (!group.Beat) return (step + 1).ToString(CultureInfo.InvariantCulture);
        int part = step % group.Steps;
        if (part == 0) return ((step / group.Steps) + 1).ToString(CultureInfo.InvariantCulture);
        return group.Steps switch { 2 => "&", 4 => part switch { 1 => "e", 2 => "&", _ => "a" }, _ => string.Empty };
    }

    /// <summary>The place as bar.beat.step.</summary>
    /// <param name="step">The step over all bars, from 0.</param>
    public string PlaceOf(int step)
    {
        (int steps, _) = Group(Width, Beats);
        int inBar = step % Width;
        return string.Create(CultureInfo.InvariantCulture, $"{(step / Width) + 1}.{(inBar / steps) + 1}.{(inBar % steps) + 1}");
    }
}
