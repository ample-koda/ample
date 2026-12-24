using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// What the tempo box makes of a drag, a typed text and taps (issue 72). Pure; the web has the same in <c>web/lib/tempo-line.mjs</c>, the shared cases are spec-tests/nectar/tempo.json.
/// </summary>
public static class TempoTyping
{
    /// <summary>The slowest and the fastest tempo a song can have.</summary>
    public const double Min = 20, Max = 300;

    /// <summary>A tempo as the song writes it: at most four decimals and no zeros behind them.</summary>
    /// <param name="tempo">The tempo.</param>
    /// <returns>The text.</returns>
    public static string Text(double tempo) => tempo.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>What somebody typed: a comma is a point, "bpm" behind it is fine.</summary>
    /// <param name="typed">The text.</param>
    /// <returns>The tempo, or why it is none in a sentence.</returns>
    public static (double Tempo, string? Error) Read(string? typed)
    {
        string said = (typed ?? string.Empty).Trim(), text = said;
        if (text.EndsWith("bpm", StringComparison.OrdinalIgnoreCase)) text = text[..^3].TrimEnd();
        text = text.Replace(',', '.');
        if (text.StartsWith('.') || text.EndsWith('.') || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number))
        {
            return (0, $"\"{said}\" is no tempo: type a number from {Text(Min)} to {Text(Max)}.");
        }

        double tempo = number > 100_000 ? Max + 1 : (double)Math.Round(number, 4, MidpointRounding.AwayFromZero);
        return tempo is < Min or > Max ? (0, $"The tempo must be between {Text(Min)} and {Text(Max)}.") : (tempo, null);
    }

    /// <summary>The tempo after a drag: 1 for every 4 pixels up, a tenth of that when fine.</summary>
    /// <param name="from">The tempo at the start.</param>
    /// <param name="pixelsUp">The pixels moved up.</param>
    /// <param name="fine">Whether Ctrl is held.</param>
    /// <returns>The tempo.</returns>
    public static double Dragged(double from, double pixelsUp, bool fine) => Math.Clamp(Math.Round(from + (Math.Truncate(pixelsUp / 4) * (fine ? 0.1 : 1)), 4), Min, Max);
}

/// <summary>Taps on a beat: the tempo of the last eight; two seconds of silence start again.</summary>
public sealed class TempoTaps
{
    private readonly List<double> taps = [];

    /// <summary>Hears a tap.</summary>
    /// <param name="milliseconds">When, on a clock that only goes on.</param>
    /// <returns>The tempo to a tenth, or null before the second tap.</returns>
    public double? Hear(double milliseconds)
    {
        if (taps.Count > 0 && milliseconds - taps[^1] > 2000) taps.Clear();
        taps.Add(milliseconds);
        if (taps.Count > 8) taps.RemoveAt(0);
        if (taps.Count < 2) return null;
        double every = (taps[^1] - taps[0]) / (taps.Count - 1);
        return every > 0 ? Math.Clamp(Math.Floor((600_000 / every) + 0.5) / 10, TempoTyping.Min, TempoTyping.Max) : null;
    }

    /// <summary>Forgets the taps.</summary>
    public void Reset() => taps.Clear();
}
