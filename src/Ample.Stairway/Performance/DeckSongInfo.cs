using System.Globalization;

namespace Ample.Stairway.Performance;

/// <summary>The key of a song (PF10): a pitch class (0 is C) and whether it is minor.</summary>
/// <param name="Tonic">The pitch class of the tonic, 0 to 11.</param>
/// <param name="Minor">True for a minor key.</param>
public readonly record struct MusicalKey(int Tonic, bool Minor)
{
    private static readonly string[] Names = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];

    /// <summary>The key as text: <c>F minor</c>, <c>Ab major</c>.</summary>
    public override string ToString() => Names[((Tonic % 12) + 12) % 12] + (Minor ? " minor" : " major");

    /// <summary>The relative key: the minor key of a major key and the other way (they share their notes).</summary>
    public MusicalKey Relative => Minor ? new MusicalKey((Tonic + 3) % 12, false) : new MusicalKey((Tonic + 9) % 12, true);

    /// <summary>The position on the circle of fifths: how many fifths from C the tonic is, for the major key it shares its notes with (0 for C major and A minor).</summary>
    public int Fifths
    {
        get
        {
            int major = Minor ? (Tonic + 3) % 12 : Tonic;   // the major key with the same notes
            return (major * 7) % 12;   // each step of 7 semitones is a fifth
        }
    }
}

/// <summary>How well two keys go together when one song comes in over the other (PF10): the same notes, a fifth apart, or not.</summary>
public enum KeyFit
{
    /// <summary>The same key or its relative: all the notes are shared.</summary>
    Same,

    /// <summary>A fifth up or down (one note differs): it mixes well.</summary>
    Fifth,

    /// <summary>It will clash.</summary>
    Clash,

    /// <summary>One of the keys is not known.</summary>
    Unknown,
}

/// <summary>Guesses the key of a song from its notes and says how two keys fit: pure, small, so it can be tested and shown on a deck.</summary>
public static class KeyGuess
{
    // the profiles of Krumhansl and Kessler: how much each pitch class (from the tonic) belongs to a major and a minor key
    private static readonly double[] Major = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    private static readonly double[] Minor = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];

    /// <summary>The most likely key for the lengths (in beats) the notes of each pitch class sound.</summary>
    /// <param name="weights">Twelve numbers: the time of each pitch class (index 0 is C).</param>
    /// <returns>The key, or null when there are too few notes to say.</returns>
    public static MusicalKey? Of(IReadOnlyList<double> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (weights.Count != 12 || weights.Sum() < 4 || weights.Count(w => w > 0) < 3) return null;
        double best = double.MinValue;
        MusicalKey? key = null;
        for (int tonic = 0; tonic < 12; tonic++)
        {
            foreach (bool minor in new[] { false, true })
            {
                double[] profile = minor ? Minor : Major;
                double score = Correlation(weights, profile, tonic);
                if (score > best)
                {
                    best = score;
                    key = new MusicalKey(tonic, minor);
                }
            }
        }

        return key;
    }

    /// <summary>The weights of the pitch classes for a list of notes.</summary>
    /// <param name="notes">The notes (pitch and length in beats).</param>
    /// <returns>Twelve numbers.</returns>
    public static double[] Weights(IEnumerable<(int Midi, double Length)> notes)
    {
        double[] weights = new double[12];
        foreach ((int midi, double length) in notes) weights[((midi % 12) + 12) % 12] += Math.Max(0.01, length);
        return weights;
    }

    /// <summary>How two keys fit.</summary>
    /// <param name="a">The key of the song that plays.</param>
    /// <param name="b">The key of the song that comes in.</param>
    /// <returns>The fit.</returns>
    public static KeyFit Fit(MusicalKey? a, MusicalKey? b)
    {
        if (a is not { } x || b is not { } y) return KeyFit.Unknown;
        int distance = Math.Abs(x.Fifths - y.Fifths);
        distance = Math.Min(distance, 12 - distance);
        return distance == 0 ? KeyFit.Same : distance == 1 ? KeyFit.Fifth : KeyFit.Clash;
    }

    /// <summary>A line that says how the key of the song that comes in fits (the mark of the deck: relative or fifth, or a clash).</summary>
    /// <param name="a">The key that plays.</param>
    /// <param name="b">The key that comes in.</param>
    /// <returns>The text, for example <c>Ab major (relative of F minor ✓)</c>.</returns>
    public static string Text(MusicalKey? a, MusicalKey? b)
    {
        if (b is not { } y) return "key unknown";
        KeyFit fit = Fit(a, b);
        string name = y.ToString();
        return fit switch
        {
            KeyFit.Same when a is { } x && x.Relative == y => $"{name} (relative of {x} ✓)",
            KeyFit.Same => $"{name} (same key ✓)",
            KeyFit.Fifth => $"{name} (a fifth away ✓)",
            KeyFit.Clash => $"{name} (clashes with {a})",
            _ => name,
        };
    }

    private static double Correlation(IReadOnlyList<double> weights, double[] profile, int tonic)
    {
        double meanW = weights.Average(), meanP = profile.Average(), top = 0, a = 0, b = 0;
        for (int i = 0; i < 12; i++)
        {
            double w = weights[(i + tonic) % 12] - meanW, p = profile[i] - meanP;
            top += w * p;
            a += w * w;
            b += p * p;
        }

        return a <= 0 || b <= 0 ? 0 : top / Math.Sqrt(a * b);
    }
}

/// <summary>A song of the project as a deck sees it (PF9): its name and tempo, how long it is, its key, its sections and the blocks a set can be made from.</summary>
/// <param name="Path">The full path of the song file.</param>
/// <param name="Title">The name shown on the deck.</param>
/// <param name="Tempo">The tempo in beats a minute.</param>
/// <param name="BeatsPerBar">The beats of a bar.</param>
/// <param name="Bars">The bars of the song (the end of the last placed block).</param>
/// <param name="Key">The key guessed from the notes, or null.</param>
/// <param name="Sections">The sections (the same stretches Quick start makes scenes of).</param>
/// <param name="Blocks">The blocks of the song as Quick start reads them.</param>
public sealed record DeckSongInfo(string Path, string Title, double Tempo, double BeatsPerBar, int Bars, MusicalKey? Key, IReadOnlyList<QuickSection> Sections, IReadOnlyList<QuickBlock> Blocks)
{
    /// <summary>The seconds of one bar at the tempo of the song.</summary>
    public double SecondsPerBar => BeatsPerBar * 60.0 / Math.Max(1, Tempo);

    /// <summary>The length of the song as <c>m:ss</c>.</summary>
    public string Length
    {
        get
        {
            int seconds = (int)Math.Round(Bars * SecondsPerBar);
            return (seconds / 60).ToString(CultureInfo.InvariantCulture) + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
