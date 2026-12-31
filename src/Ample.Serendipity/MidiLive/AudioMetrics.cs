using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The figures of Audio Setup as one line for AMPLE Metrics (<c>metrics/tools/regress.mjs</c> reads it as a run of scenario <c>studio-audio</c>). The person copies it;
/// nothing is sent or kept. It holds the device as a short hash and the mode, never a name of a device, a person or a project.
/// </summary>
public static class AudioMetrics
{
    /// <summary>The kind of the line.</summary>
    public const string Kind = "ample-audio-probe";

    /// <summary>Makes the line.</summary>
    /// <param name="open">The open output.</param>
    /// <param name="figures">The figures that are shown.</param>
    /// <param name="last">The last measured round trip, or null; it is only in the line when it was made with the output as it is now.</param>
    /// <param name="mode">The mode of the settings.</param>
    /// <param name="now">The time.</param>
    /// <param name="plugins">The plugin blocks that play live; the line has their number and sums, never a name.</param>
    /// <returns>One line of JSON.</returns>
    public static string Line(
        OpenOutput open, IReadOnlyList<LatencyFigure> figures, LoopbackNote? last, string mode, DateTimeOffset now,
        IReadOnlyList<PluginLiveCount>? plugins = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(figures);
        OutputLatencyReport report = open.Latency;
        SortedDictionary<string, object> values = new(StringComparer.Ordinal);
        SortedDictionary<string, string> kinds = new(StringComparer.Ordinal);
        void Put(string name, double value, FigureKind kind)
        {
            values[name] = Math.Round(value, 3);
            kinds[name] = kind switch { FigureKind.Configured => "set", FigureKind.Estimated => "estimated", _ => "measured" };
        }

        foreach (LatencyFigure f in figures)
        {
            if (f.Ms is { } ms && f.Missing.Length == 0) Put(f.Id.Replace('-', '_') + "_ms", ms, f.Kind);
        }

        Put("dropouts", report.Missed, FigureKind.Measured);
        Put("steps_back", report.StepsBack, FigureKind.Measured);
        Put("sample_rate", open.Rate, FigureKind.Configured);
        if (plugins is { Count: > 0 })
        {
            Put("plugin_blocks", plugins.Count, FigureKind.Measured);
            Put("plugin_underruns", plugins.Sum(p => p.Underruns), FigureKind.Measured);
            Put("plugin_restarts", plugins.Sum(p => p.Restarts), FigureKind.Measured);
            Put("plugin_missed_frames", plugins.Sum(p => p.Missed), FigureKind.Measured);
            Put("plugin_lost_changes", plugins.Sum(p => p.Dropped), FigureKind.Measured);
        }

        if (last is not null && LoopbackComparison.Of(last, open).Match == LoopbackMatch.Same)
        {
            Put("round_trip_ms", last.RoundTripMs, FigureKind.Measured);
            Put("round_trip_spread_ms", last.SpreadMs, FigureKind.Measured);
        }

        return JsonSerializer.Serialize(new
        {
            kind = Kind,
            timestampUtc = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            version = typeof(AudioMetrics).Assembly.GetName().Version?.ToString(3) ?? string.Empty,
            machine = "windows",
            device = HashOf(open.DeviceId),
            mode,
            status = "passed",
            values,
            kinds,
        });
    }

    /// <summary>The device in 8 signs: the same device gives the same ones, and they say nothing of it.</summary>
    /// <param name="deviceId">The id of Windows.</param>
    /// <returns>The hash.</returns>
    public static string HashOf(string deviceId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(deviceId ?? string.Empty)))[..8].ToLowerInvariant();
}
