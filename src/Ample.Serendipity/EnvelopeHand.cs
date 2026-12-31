namespace Ample.Serendipity;

/// <summary>
/// What a handle of the drawn envelope tells and writes: only the stages it moved. A stage it did not touch can follow a curve, which a number would replace.
/// </summary>
/// <param name="texts">The stages as the song would write them, by their paths.</param>
internal sealed class EnvelopeHand(Func<(double A, double D, double S, double R), (string Name, string Value)[]> texts)
{
    private (string Name, string Value)[] written = [], told = [];
    private readonly HashSet<string> touched = new(StringComparer.Ordinal);

    /// <summary>Starts at the values the envelope shows.</summary>
    /// <param name="values">Attack, decay, sustain and release.</param>
    public void Start((double A, double D, double S, double R) values)
    {
        written = told = texts(values);
        touched.Clear();
    }

    /// <summary>A handle moved.</summary>
    /// <param name="values">The values now.</param>
    /// <returns>The stages that changed since the last time, to be heard.</returns>
    public (string Name, string Value)[] Moved((double A, double D, double S, double R) values)
    {
        (string Name, string Value)[] now = texts(values), changed = [.. now.Except(told)];
        told = now;
        foreach ((string name, _) in changed) touched.Add(name);
        return changed;
    }

    /// <summary>A handle was let go.</summary>
    /// <param name="values">The values now.</param>
    /// <returns>The stages to write: those that changed; while a take listens those that moved, so that their movement is closed.</returns>
    public (string Name, string Value)[] Written((double A, double D, double S, double R) values)
    {
        (string Name, string Value)[] now = texts(values), changed = KnobTape.IsOpen ? [.. now.Where(n => touched.Contains(n.Name))] : [.. now.Except(written)];
        written = told = now;
        touched.Clear();
        return changed;
    }

    /// <summary>Gets the paths of the stages.</summary>
    public IEnumerable<string> Paths => written.Select(w => w.Name);
}
