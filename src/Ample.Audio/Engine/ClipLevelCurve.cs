using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The volume, expression and pan of a clip over the sound of the block that plays it: the one reader for the build (<see cref="ClipControls.Apply"/>) and for
/// everything that plays live. A place is a frame counted from bar 1 of the clock the notes are read on, so a range gives the same values as the whole. What it reads
/// is the <c>controls</c> of the notes as they are: the clip decides there what its version hears (<c>drawn</c>), a reader never asks for a version.
/// An instance remembers the place it read last, so it belongs to one reader (<see cref="Again"/>); reading a frame allocates nothing.
/// </summary>
public sealed class ClipLevelCurve
{
    private readonly Line[] levels;
    private readonly Line? pan;

    private ClipLevelCurve(Line[] levels, Line? pan, string key)
    {
        this.levels = levels;
        this.pan = pan;
        Key = key;
    }

    /// <summary>Gets a text that is equal only when the levels sound the same: every volume, expression and pan as read, the frames of a bar and the rate.</summary>
    public string Key { get; }

    /// <summary>Gets a value indicating whether a level moves: only then the place in the song decides what a frame gets.</summary>
    public bool Moves => (pan?.Moves ?? false) || levels.Any(l => l.Moves);

    /// <summary>Gets a value indicating whether the clip writes a pan (a mono sound then becomes stereo).</summary>
    public bool HasPan => pan is not null;

    /// <summary>Whether the build turns the sound of a block down by the levels of its clip: a gm and a midi-render play them themselves, a tracker plays none.</summary>
    /// <param name="blockType">The block type.</param>
    public static bool AppliesTo(string blockType) => blockType is not ("gm" or "midi-render" or "tracker");

    /// <summary>Reads the levels of a notes input.</summary>
    /// <param name="notes">The JSON of the notes the block plays; null or anything else than a JSON object has no levels.</param>
    /// <param name="samplesPerBar">The frames of a bar at <paramref name="rate"/>.</param>
    /// <param name="rate">The sample rate of the sound.</param>
    /// <returns>The curves, or null when the clip writes no volume, expression or pan.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5371 when a curve is malformed.</exception>
    public static ClipLevelCurve? Read(byte[]? notes, int samplesPerBar, int rate)
    {
        if (notes is null || notes.Length == 0 || notes[0] != '{' || notes.AsSpan().IndexOf("\"controls\""u8) < 0) return null;
        using JsonDocument doc = JsonDocument.Parse(notes);
        if (!doc.RootElement.TryGetProperty("controls", out JsonElement controls) || controls.ValueKind != JsonValueKind.Array) return null;
        List<Line> levels = [];
        Line? pan = null;
        StringBuilder key = new();
        key.Append(CultureInfo.InvariantCulture, $"levels;bar={samplesPerBar};rate={rate}");
        foreach (JsonElement entry in controls.EnumerateArray())
        {
            string unit = entry.TryGetProperty("unit", out JsonElement u) ? u.GetString() ?? "raw" : "raw";
            if (unit is not ("db" or "pan")) continue;
            string text = ClipControlSyntax.Plain(entry.GetProperty("value").GetString() ?? string.Empty);
            JsonValueKind mark = entry.TryGetProperty("drawn", out JsonElement said) ? said.ValueKind : JsonValueKind.Undefined;
            bool drawn = mark == JsonValueKind.True;
            // false: points made of a random curve that only a gm and a midi-render follow (ClipCurves), so here it is 0 dB or the centre, as the curve itself is
            IReadOnlyList<(long Sample, int Value)> points = mark == JsonValueKind.False ? [(0, 0)] : Automation.Is(text) ? Automation.ParseSamples(text, samplesPerBar, rate, 100)
                : drawn && RandomCurves.Is(text) ? [.. RandomCurves.Points(text, samplesPerBar, rate).Select(p => (p.Sample, (int)Math.Clamp(p.Value * 100L, -1000000, 1000000)))]
                : [(0, Decibels.Hundredths(text, 0))];
            key.Append('\n').Append(unit).Append(drawn ? "!" : mark == JsonValueKind.False ? "-" : "=").Append(text);
            if (unit == "db") levels.Add(new Line(points, -9600, 0));
            else pan = new Line(points, -10000, 10000);
        }

        return levels.Count == 0 && pan is null ? null : new ClipLevelCurve([.. levels], pan, key.ToString());
    }

    /// <summary>The same levels for another reader (each reader remembers its own place).</summary>
    public ClipLevelCurve Again() => new([.. levels.Select(l => l.Again())], pan?.Again(), Key);

    /// <summary>The volume and expression together at a frame, in hundredths of a dB (each 0 down to -9600, added).</summary>
    /// <param name="frame">The frame, counted from bar 1.</param>
    public int LevelAt(long frame)
    {
        int sum = 0;
        foreach (Line line in levels) sum += line.At(frame);
        return sum;
    }

    /// <summary>The pan at a frame in hundredths (-10000 left, 10000 right); 0 when the clip writes none.</summary>
    /// <param name="frame">The frame, counted from bar 1.</param>
    public int PanAt(long frame) => pan?.At(frame) ?? 0;

    /// <summary>One frame of a 16-bit take with its levels, as the build makes it.</summary>
    /// <param name="frame">The frame, counted from bar 1.</param>
    /// <param name="left">The left side (the sound itself when it is mono).</param>
    /// <param name="right">The right side; a mono sound gets one here (with <see cref="HasPan"/> the two sides differ).</param>
    /// <param name="stereo">Whether the sound is stereo: a pan is then a balance.</param>
    public void Step(long frame, ref int left, ref int right, bool stereo)
    {
        int gain = GainQ15(LevelAt(frame));
        long l = (long)left * gain >> 15, r = (long)(stereo ? right : left) * gain >> 15;
        if (pan is not null)
        {
            (int toLeft, int toRight) = PanQ15(pan.At(frame));
            l = l * toLeft >> 15;
            r = r * toRight >> 15;
        }

        left = (int)Math.Clamp(l, short.MinValue, short.MaxValue);
        right = (int)Math.Clamp(r, short.MinValue, short.MaxValue);
    }

    /// <summary>One frame of a float take with its levels, as the build makes it: the same factors, no rounding to 16 bits.</summary>
    /// <param name="frame">The frame, counted from bar 1.</param>
    /// <param name="left">The left side (the sound itself when it is mono).</param>
    /// <param name="right">The right side; a mono sound gets one here (with <see cref="HasPan"/> the two sides differ).</param>
    /// <param name="stereo">Whether the sound is stereo: a pan is then a balance.</param>
    public void Step(long frame, ref float left, ref float right, bool stereo)
    {
        double gain = GainQ15(LevelAt(frame)) / 32768.0;
        double l = left * gain, r = (stereo ? right : left) * gain;
        if (pan is not null)
        {
            (int toLeft, int toRight) = PanQ15(pan.At(frame));
            l = l * toLeft / 32768.0;
            r = r * toRight / 32768.0;
        }

        left = (float)l;
        right = (float)r;
    }

    // the gain of a level in Q15 (32768 is 1): silent from -60 dB down
    private static int GainQ15(int centi) => centi <= -6000 ? 0 : FixedAudio.GainFromCentiDb(Math.Min(centi, 1200));

    private static (int Left, int Right) PanQ15(int centi)
    {
        int position = centi * PanTable.Range / 100;   // hundredths of a pan step
        return (PanTable.LeftGainCenti(position), PanTable.RightGainCenti(position));
    }

    // points joined by straight lines, a frame at a time: the numbers of Automation.CurveFrom
    private sealed class Line
    {
        private readonly long[] places;
        private readonly int[] values;
        private int last;

        public Line(IReadOnlyList<(long Sample, int Value)> points, int min, int max)
            : this([.. points.Select(p => p.Sample)], [.. points.Select(p => Math.Clamp(p.Value, min, max))])
        {
        }

        private Line(long[] places, int[] values) => (this.places, this.values) = (places, values);

        public bool Moves => values.Any(v => v != values[0]);

        public Line Again() => new(places, values);

        public int At(long frame)
        {
            if (frame < places[0]) return values[0];
            if (frame < places[last])
            {
                int found = Array.BinarySearch(places, frame);
                last = found >= 0 ? found : ~found - 1;
            }

            while (last + 1 < places.Length && frame >= places[last + 1]) last++;
            if (last + 1 >= places.Length) return values[^1];
            long from = places[last], to = places[last + 1];
            return (int)(values[last] + ((values[last + 1] - (long)values[last]) * (frame - from) / Math.Max(1, to - from)));
        }
    }
}
