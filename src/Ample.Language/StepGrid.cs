namespace Ample.Language;

/// <summary>
/// The steps of a chop. Up to ample 3 every step had the length of the first, rounded to a whole sample, so a long pattern drifted from the beat (a step of 5512.5 samples gave 8 samples in
/// 16 steps). From ample 4 on every step starts on its own place on the beat (<c>step-grid beat</c>, the default); <c>step-grid ample-legacy-v0.3.2</c> keeps the old steps. In a song whose
/// tempo changes the steps were on the beat already. The browser twin is <c>chopChannel</c> in <c>web/lib/clientside-chop.mjs</c>.
/// </summary>
public static class StepGrid
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "step-grid";

    /// <summary>The word for steps on the beat (the default from ample 4 on).</summary>
    public const string Beat = "beat";

    /// <summary>The word that keeps the steps of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a chop that says nothing keeps to the beat.</summary>
    public const int BeatFrom = 4;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, Beat, Legacy, BeatFrom, new HashSet<string>(StringComparer.Ordinal) { "chop" }, _ => true)
    {
        DiffersInSong = (_, song) => song.OneTempo,
    };
}
