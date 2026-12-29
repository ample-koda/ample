using System.Globalization;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// How long an echo rings after its input ends (<see cref="EchoRing"/>): until it has fallen by 60 dB, worked out from the values of the block alone, so the length of a take is known
/// before it is made. A value that moves counts at its longest. At most <see cref="MostSeconds"/>, also for a room that is held (freeze) or whose fall is not known.
/// </summary>
internal static class EchoRingLength
{
    /// <summary>The longest ring.</summary>
    internal const double MostSeconds = 20;

    private const double Floor = 0.001;   // 60 dB down
    private const double LongestComb = (1617 + 23) / 44100.0;   // the longest comb of the room of reverb 1.x at size 50 (AudioEffects.Reverb, right side)

    /// <summary>The ring of a block in seconds.</summary>
    /// <param name="block">The block.</param>
    /// <param name="secondsPerQuarter">The length of the longest quarter note of the song.</param>
    /// <returns>The seconds; 0 for a block that adds nothing.</returns>
    internal static double Seconds(BlockNode block, double secondsPerQuarter)
    {
        if (Text(block, "enabled") is "off") return 0;
        if (Text(block, "mix") is { Length: > 0 } && !Moves(block, "mix") && Number(block, "mix", 0) <= 0) return 0;
        double seconds = block.Type switch
        {
            "delay" => Delay(block, secondsPerQuarter),
            "reverb" => Reverb(block),
            "convolution" => Value(block, "length", 3, 0.05, 20) + (Value(block, "predelay", 0, 0, 500) / 1000),
            "galactic" => MostSeconds,
            _ => 0,
        };
        return Math.Min(MostSeconds, seconds);
    }

    private static double Delay(BlockNode block, double quarter)
    {
        double time = Text(block, "sync") is { Length: > 0 } sync && sync != "off" ? TimeOf(sync, quarter) : Value(block, "time", 250, 1, 2000) / 1000;
        double feedback = Value(block, "feedback", 35, 0, 90) / 100;
        double echoes = feedback <= 0 ? 1 : Math.Ceiling(EngineMath.Log(Floor) / EngineMath.Log(feedback)) + 1;
        if (block.Sections.Count == 0) return time * echoes;

        if (Held(block, "loop")) return MostSeconds;
        foreach (string side in (string[])["left", "right"])
            if (Option(block, "echo", side) is { Length: > 0 } own) time = Math.Max(time, TimeOf(own, quarter));
        if (NumberOf(Option(block, "echo", "count"), 0) is > 0 and double count) echoes = count;
        double ring = time * echoes;
        if (NumberOf(Option(block, "taps", "count"), 0) is > 0 and double taps)
            ring = Math.Max(ring, taps * (Option(block, "taps", "time") is { Length: > 0 } step ? TimeOf(step, quarter) : time));
        return ring + 0.1;   // the wobble of the time (up to 50 ms) and the window of a tap
    }

    private static double Reverb(BlockNode block)
    {
        if (block.Sections.Count > 0)
        {
            // the measured rooms and those of others have knobs without a time
            if (Held(block, "room") || Option(block, "room", "model") is { Length: > 0 } and not "ample") return MostSeconds;
            return NumberOf(Option(block, "room", "time"), 1.5) + (NumberOf(Option(block, "room", "predelay"), 0) / 1000) + 0.1;
        }

        double around = 0.7 + (0.28 * Value(block, "decay", 60, 0, 95) / 95);
        return LongestComb * (60 + Value(block, "size", 50, 1, 100)) / 110 * (EngineMath.Log(Floor) / EngineMath.Log(around));
    }

    private static bool Held(BlockNode block, string section) => Option(block, section, "freeze") is { Length: > 0 } and not ("off" or "0" or "0 %" or "0%");

    // a note value (1/8, 1/8t, 1/8d), bars, seconds or milliseconds; a value that moves or is not known counts as two seconds
    private static double TimeOf(string text, double quarter)
    {
        string t = text.EndsWith(" step", StringComparison.Ordinal) ? text[..^5].TrimEnd() : text;
        int slash = t.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0) return NumberOf(t, double.NaN) is var plain && double.IsNaN(plain) ? 2 : t.EndsWith("bars", StringComparison.Ordinal) || t.EndsWith("bar", StringComparison.Ordinal)
            ? plain * 4 * quarter : t.EndsWith("ms", StringComparison.Ordinal) || !t.EndsWith('s') ? plain / 1000 : plain;
        double above = NumberOf(t[..slash], double.NaN), below = NumberOf(t[(slash + 1)..], double.NaN);
        if (double.IsNaN(above) || double.IsNaN(below) || below <= 0) return 2;
        return 4 * quarter * above / below * (t.EndsWith('t') ? 2.0 / 3 : t.EndsWith('d') || t.EndsWith('.') ? 1.5 : 1);
    }

    private static double Value(BlockNode block, string name, double fallback, double least, double most) =>
        Moves(block, name) ? most : Math.Clamp(Number(block, name, fallback), least, most);

    private static bool Moves(BlockNode block, string name) =>
        block.ControlRefs.Any(c => c.Parameter == name) || Text(block, name).Contains('(', StringComparison.Ordinal) || Text(block, name).StartsWith("ctl:", StringComparison.Ordinal);

    private static double Number(BlockNode block, string name, double fallback)
    {
        string text = Text(block, name);
        double number = NumberOf(text, fallback);
        return name == "time" && text.EndsWith('s') && !text.EndsWith("ms", StringComparison.Ordinal) ? number * 1000 : number;
    }

    private static string Text(BlockNode block, string name) => Clean(block.Parameters.LastOrDefault(p => p.Name == name)?.Value);

    private static string Option(BlockNode block, string section, string name) =>
        Clean(block.Sections.Where(s => s.Kind == section).SelectMany(s => s.Parameters).LastOrDefault(o => o.Name == name)?.Value);

    private static string Clean(string? value) => Comments.WithoutTrailing(value ?? string.Empty).Trim().Trim('"').Trim();

    private static double NumberOf(string text, double fallback)
    {
        string number = new([.. text.TakeWhile(c => char.IsAsciiDigit(c) || c is '.' or '-' or '+')]);
        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
    }
}
