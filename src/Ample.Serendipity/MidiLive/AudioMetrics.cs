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
    /// <param name="report">The report of the output.</param>
    /// <param name="figures">The figures that are shown.</param>
    /// <param name="last">The last measured round trip, or null; it is left out when it belongs to another device, mode or buffer.</param>
    /// <param name="mode">The mode of the settings.</param>
    /// <param name="deviceId">The id of the open device.</param>
    /// <param name="rate">Its rate.</param>
    /// <param name="now">The time.</param>
    /// <param name="plugins">The plugin blocks that play live; the line has their number and sums, never a name.</param>
    /// <returns>One line of JSON.</returns>
    public static string Line(
        OutputLatencyReport report, IReadOnlyList<LatencyFigure> figures, LoopbackNote? last, string mode, string deviceId, int rate, DateTimeOffset now,
        IReadOnlyList<PluginLiveCount>? plugins = null)
    {
        ArgumentNullException.ThrowIfNull(figures);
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
        Put("sample_rate", rate, FigureKind.Configured);
        if (plugins is { Count: > 0 })
        {
            Put("plugin_blocks", plugins.Count, FigureKind.Measured);
            Put("plugin_underruns", plugins.Sum(p => p.Underruns), FigureKind.Measured);
            Put("plugin_restarts", plugins.Sum(p => p.Restarts), FigureKind.Measured);
            Put("plugin_missed_frames", plugins.Sum(p => p.Missed), FigureKind.Measured);
            Put("plugin_lost_changes", plugins.Sum(p => p.Dropped), FigureKind.Measured);
        }

        if (last is not null && Fits(last, mode, deviceId, report.PeriodMs))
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
            device = HashOf(deviceId),
            mode,
            status = "passed",
            values,
            kinds,
        });
    }

    /// <summary>Whether a measured round trip still says something of the output as it is now.</summary>
    /// <param name="last">The measurement.</param>
    /// <param name="mode">The mode of now.</param>
    /// <param name="deviceId">The device of now.</param>
    /// <param name="bufferMs">The buffer of now.</param>
    /// <returns>True when all three are the same.</returns>
    public static bool Fits(LoopbackNote last, string mode, string deviceId, double bufferMs)
    {
        ArgumentNullException.ThrowIfNull(last);
        return last.Mode == mode && last.DeviceId == deviceId && Math.Abs(last.BufferMs - bufferMs) < 0.05;
    }

    /// <summary>The device in 8 signs: the same device gives the same ones, and they say nothing of it.</summary>
    /// <param name="deviceId">The id of Windows.</param>
    /// <returns>The hash.</returns>
    public static string HashOf(string deviceId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(deviceId ?? string.Empty)))[..8].ToLowerInvariant();
}
