namespace Ample.Serendipity;

/// <summary>One choice of the snap of the piano roll.</summary>
/// <param name="Id">The id in the settings.</param>
/// <param name="Name">The name in the menu.</param>
/// <param name="Value">The note value beside it, and what the button shows.</param>
/// <param name="Beats">The step in beats, or null when it depends on the zoom or the meter.</param>
public sealed record SnapChoice(string Id, string Name, string Value, double? Beats);

/// <summary>
/// The snap of the piano roll (issue 11): the lines notes go to. The steps are fractions of a beat; a place is counted as a whole number of steps and rounded at the end
/// (<see cref="RollTies.Settle(double)"/>), so three triplets fill a beat exactly. The choice is one of the person, never part of the song.
/// </summary>
public static class RollSnap
{
    /// <summary>The finest line that shows at the zoom of now.</summary>
    public const string Line = "line";

    /// <summary>A sixteenth: what the roll does when nobody chose.</summary>
    public const string Step = "step";

    /// <summary>A whole bar.</summary>
    public const string Bar = "bar";

    /// <summary>No snap, as while Alt is held.</summary>
    public const string None = "none";

    /// <summary>The pixels between two lines that still show apart.</summary>
    public const double MinPixels = 6;

    /// <summary>Gets the choices in the order of the menu.</summary>
    public static IReadOnlyList<SnapChoice> Choices { get; } =
    [
        new(Line, "Line", "finest line", null),
        new(Step, "Step", "1/16", 0.25),
        new("half-step", "1/2 step", "1/32", 0.125),
        new("third-step", "1/3 step", "1/16 T", 1.0 / 12),
        new("beat", "Beat", "1/4", 1),
        new("half-beat", "1/2 beat", "1/8", 0.5),
        new("third-beat", "1/3 beat", "1/8 T", 1.0 / 3),
        new(Bar, "Bar", "bar", null),
        new(None, "None (hold Alt)", "none", null),
    ];

    /// <summary>The choice with an id, or the sixteenth for one that is not known.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The choice.</returns>
    public static SnapChoice Of(string? id) => Choices.FirstOrDefault(c => c.Id == id) ?? Choices.First(c => c.Id == Step);

    /// <summary>The choice before or after another one (the wheel over the button), staying inside the list.</summary>
    /// <param name="id">The id of now.</param>
    /// <param name="by">-1 or 1.</param>
    /// <returns>The choice.</returns>
    public static SnapChoice Next(string? id, int by)
    {
        int at = Choices.ToList().FindIndex(c => c.Id == Of(id).Id);
        return Choices[Math.Clamp(at + by, 0, Choices.Count - 1)];
    }

    /// <summary>The step of a choice in beats. Without a snap it is a sixteenth: the length of a first note and the step of the arrow keys.</summary>
    /// <param name="id">The choice.</param>
    /// <param name="barBeats">The beats of a bar.</param>
    /// <param name="pixelsPerBeat">The zoom.</param>
    /// <returns>The step.</returns>
    public static double Beats(string? id, double barBeats, double pixelsPerBeat)
    {
        SnapChoice choice = Of(id);
        if (choice.Beats is { } beats) return beats;
        if (choice.Id == Bar) return barBeats;
        if (choice.Id == None) return 0.25;
        double step = 1.0 / 64;
        while (step * pixelsPerBeat < MinPixels) step = Coarser(step);
        return step;
    }

    /// <summary>The next step that is drawn when the lines of this one are too close: twice as wide while that divides a beat, else a beat.</summary>
    /// <param name="step">The step in beats.</param>
    /// <returns>The wider step.</returns>
    public static double Coarser(double step)
    {
        double twice = step * 2;
        if (step >= 1) return twice;
        double inBeat = 1 / twice;
        return Math.Abs(inBeat - Math.Round(inBeat)) < 1e-6 ? twice : 1;
    }
}
