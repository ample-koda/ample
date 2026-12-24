namespace Ample.Tracker.Foundations;

/// <summary>The pitches of a scale: one group of steps that repeats at a ratio (an octave, mostly). Immutable.</summary>
public sealed partial class TuningTable
{
    /// <summary>Equal steps.</summary>
    /// <param name="steps">How many in the ratio, 1 to 1024.</param>
    /// <param name="ratio">The ratio of the group, above 1.</param>
    /// <returns>The scale.</returns>
    public static partial TuningTable Equal(int steps, double ratio);

    /// <summary>The steps by their ratios to the first note; the last one is the ratio of the group.</summary>
    /// <param name="ratios">The ratios, without the 1 of the first note.</param>
    /// <param name="name">A name.</param>
    /// <returns>The scale.</returns>
    public static partial TuningTable FromRatios(IReadOnlyList<double> ratios, string name);

    /// <summary>Reads the text of a Scala file (.scl).</summary>
    /// <param name="text">The text.</param>
    /// <param name="table">The scale.</param>
    /// <param name="error">What is wrong, with the line.</param>
    /// <param name="line">The line from 1, or 0.</param>
    /// <returns>False when the text is wrong.</returns>
    public static partial bool TryParseScala(string text, out TuningTable? table, out string error, out int line);

    /// <summary>Writes a Scala file.</summary>
    /// <returns>The text.</returns>
    public partial string ToScala();

    /// <summary>The ratio of a step to the root.</summary>
    /// <param name="step">Steps from the root; negative is below.</param>
    /// <returns>The ratio.</returns>
    public partial double Ratio(int step);

    /// <summary>The cents of a step above the root.</summary>
    /// <param name="step">Steps from the root; negative is below.</param>
    /// <returns>Cents.</returns>
    public partial double Cents(int step);

    /// <summary>The number of steps in a group.</summary>
    public partial int Steps { get; }

    /// <summary>The ratio at which the steps repeat.</summary>
    public partial double GroupRatio { get; }

    /// <summary>The name.</summary>
    public partial string Name { get; }
}
