using System.Globalization;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>How a figure of the latency is known.</summary>
public enum FigureKind
{
    /// <summary>Set by the person or granted by the device.</summary>
    Configured,

    /// <summary>Worked out from other figures, not observed.</summary>
    Estimated,

    /// <summary>Observed on this machine while it ran.</summary>
    Measured,
}

/// <summary>One figure of the latency, with how it is known.</summary>
/// <param name="Id">What it is, for the metrics: a fixed word, never shown.</param>
/// <param name="Label">What it is, for a window.</param>
/// <param name="Ms">The milliseconds, or null when there is no figure.</param>
/// <param name="Kind">How it is known.</param>
/// <param name="Missing">For a total: the part that is not in it, or an empty text.</param>
/// <param name="Note">How it is known when the words of the kind do not say it, or an empty text.</param>
public sealed record LatencyFigure(string Id, string Label, double? Ms, FigureKind Kind, string Missing = "", string Note = "")
{
    /// <summary>Gets the number for a window: "-" when it is not known, "over" when a part is missing: beside a whole total it must not look like the shorter way.</summary>
    public string Value => Ms is not { } ms ? "-"
        : Missing.Length > 0 ? string.Create(CultureInfo.InvariantCulture, $"over {Math.Floor(ms + 1e-6):0} ms")
        : string.Create(CultureInfo.InvariantCulture, $"{ms:0.0} ms");

    /// <summary>Gets how it is known, in words.</summary>
    public string How => Note.Length > 0 ? Note : (Ms, Kind) switch
    {
        (null, FigureKind.Measured) => "not measured",
        (null, _) => "not known yet",
        (_, FigureKind.Configured) => "set",
        (_, FigureKind.Estimated) => Missing.Length > 0 ? "estimated, without " + Missing : "estimated",
        _ => "measured",
    };

    /// <summary>Gets one word for how it is known, for a narrow place next to the number; empty without a number.</summary>
    public string Word => Ms is null ? string.Empty : Kind switch
    {
        FigureKind.Configured => Note.Length > 0 ? "given" : "set",   // "set" is only said when the device gave what was asked
        FigureKind.Estimated => "estimated",
        _ => "measured",
    };

    /// <summary>
    /// The way of a note from the key to the sound (plan M25, UX part 6). An estimate is never given as a measurement, and no number stands twice: what the clock of the
    /// device has not told is null, and the total then says that it is missing.
    /// </summary>
    /// <param name="output">The report of the output, or null while nothing is played live: then its numbers are not known.</param>
    /// <param name="keysMs">The delay of the effects on the keys, or null when no sound is loaded.</param>
    /// <param name="padsMs">The delay of the effects on the pads, or null when no sound is loaded.</param>
    /// <returns>The figures, in the order of the way.</returns>
    public static IReadOnlyList<LatencyFigure> Of(OutputLatencyReport? output, double? keysMs, double? padsMs)
    {
        double? buffer = output?.PeriodMs, device = output is { MeasuredMs: > 0 } known ? known.MeasuredMs : null;
        List<LatencyFigure> found = [new("buffer", "Buffer", buffer, FigureKind.Configured, Note: GivenBy(output))];
        if (keysMs is not null || padsMs is null) found.Add(new("effects-keys", "Effects on the keys", keysMs, FigureKind.Estimated));
        if (padsMs is not null) found.Add(new("effects-pads", "Effects on the pads", padsMs, FigureKind.Estimated));
        found.Add(new("output", "Output", device, FigureKind.Measured));
        // a note waits one buffer before it is mixed, so that it starts on its own frame
        LatencyFigure Total(string id, string label, double effects) =>
            new(id, label, buffer + effects + (device ?? 0), FigureKind.Estimated, buffer is not null && device is null ? "the output" : string.Empty);
        if (padsMs is null || keysMs is not null) found.Add(Total("total-keys", padsMs is null ? "Total" : "Total, keys", keysMs ?? 0));
        if (padsMs is { } pads) found.Add(Total("total-pads", keysMs is null ? "Total" : "Total, pads", pads));
        return found;
    }

    // what was asked and what the device gave are two things: "set" is only said when they are one
    private static string GivenBy(OutputLatencyReport? output)
    {
        if (output is not { } o || Math.Abs(o.AskedMs - o.PeriodMs) < 0.05) return string.Empty;
        string asked = o.AskedMs > 0 ? o.AskedMs.ToString("0.#", CultureInfo.InvariantCulture) + " ms" : "the smallest";
        return $"given by the device (asked: {asked})";
    }
}
