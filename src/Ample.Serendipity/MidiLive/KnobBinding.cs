namespace Ample.Serendipity.MidiLive;

/// <summary>What the values of a controller mean.</summary>
public enum KnobEncoding
{
    /// <summary>The place of the knob, 0 to 127.</summary>
    Absolute,

    /// <summary>Steps around 64: 65 is one up, 63 is one down.</summary>
    Relative64,

    /// <summary>Steps in two's complement: 1 is one up, 127 is one down.</summary>
    Twos,

    /// <summary>Steps with a sign bit: 1 is one up, 65 is one down.</summary>
    SignBit,
}

/// <summary>What happens when a knob does not stand where its parameter is.</summary>
public enum KnobTakeover
{
    /// <summary>The parameter jumps to the knob.</summary>
    Direct,

    /// <summary>The parameter waits until the knob passes it.</summary>
    Pickup,

    /// <summary>The parameter moves by the part of the way the knob goes, so both reach the end together.</summary>
    Scale,
}

/// <summary>How a controller drives its target.</summary>
/// <param name="Encoding">What its values mean.</param>
/// <param name="Takeover">What it does when it does not stand where the parameter is (an absolute controller only).</param>
public sealed record KnobMode(KnobEncoding Encoding = KnobEncoding.Absolute, KnobTakeover Takeover = KnobTakeover.Pickup)
{
    /// <summary>Gets what a binding without a mode does.</summary>
    public static KnobMode Default { get; } = new();
}

/// <summary>The words and the arithmetic of the encodings, one place for learn, the knobs and the jog wheels.</summary>
public static class KnobEncodings
{
    /// <summary>Gets the encodings as they are stored.</summary>
    public static IReadOnlyList<(KnobEncoding Encoding, string Word, string Label)> All { get; } =
    [
        (KnobEncoding.Absolute, "absolute", "Absolute"), (KnobEncoding.Relative64, "relative64", "Relative (64)"),
        (KnobEncoding.Twos, "twos", "Relative (two's complement)"), (KnobEncoding.SignBit, "signbit", "Relative (sign bit)"),
    ];

    /// <summary>Gets the takeovers as they are stored.</summary>
    public static IReadOnlyList<(KnobTakeover Takeover, string Word, string Label)> Takeovers { get; } =
        [(KnobTakeover.Direct, "direct", "Jump"), (KnobTakeover.Pickup, "pickup", "Pick up"), (KnobTakeover.Scale, "scale", "Scale")];

    /// <summary>Reads an encoding; an unknown word is null.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The encoding.</returns>
    public static KnobEncoding? Read(string? word) => All.Where(e => e.Word == word).Select(e => (KnobEncoding?)e.Encoding).FirstOrDefault();

    /// <summary>Reads a takeover; an unknown word is null.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The takeover.</returns>
    public static KnobTakeover? ReadTakeover(string? word) => Takeovers.Where(e => e.Word == word).Select(e => (KnobTakeover?)e.Takeover).FirstOrDefault();

    /// <summary>The word of an encoding.</summary>
    /// <param name="encoding">The encoding.</param>
    /// <returns>The word.</returns>
    public static string Word(KnobEncoding encoding) => All.First(e => e.Encoding == encoding).Word;

    /// <summary>The word of a takeover.</summary>
    /// <param name="takeover">The takeover.</param>
    /// <returns>The word.</returns>
    public static string Word(KnobTakeover takeover) => Takeovers.First(e => e.Takeover == takeover).Word;

    /// <summary>The steps of a value of a relative controller; 0 for an absolute one.</summary>
    /// <param name="value">The value, 0 to 127.</param>
    /// <param name="encoding">The encoding.</param>
    /// <returns>The steps, signed.</returns>
    public static int Ticks(int value, KnobEncoding encoding)
    {
        int v = Math.Clamp(value, 0, 127);
        return encoding switch
        {
            KnobEncoding.Relative64 => v - 64,
            KnobEncoding.Twos => v is 64 ? 0 : v < 64 ? v : v - 128,
            KnobEncoding.SignBit => v < 64 ? v : 64 - v,
            _ => 0,
        };
    }
}

/// <summary>
/// Recognises the encoding from the first values of a controller that was just learned. A knob with a place never sends the same value twice in a row; a knob
/// that sends steps does so all the time. Steps of 65 and up alone mean one up around 64 (learn asks to turn to the right).
/// </summary>
public sealed class EncodingGuess
{
    /// <summary>How many values are looked at.</summary>
    public const int Values = 24;

    private const int Fewest = 4;
    private const int Farthest = 15;   // steps are small

    private int seen;
    private int same;
    private int last = -1;
    private bool other;   // a value no kind of step has
    private bool low;      // 1 to 15
    private bool below;    // 49 to 63
    private bool above;    // 65 to 79
    private bool high;     // 113 to 127

    /// <summary>Gets a value indicating whether enough values were seen.</summary>
    public bool Done => seen >= Values;

    /// <summary>Looks at a value.</summary>
    /// <param name="value">The value, 0 to 127.</param>
    /// <returns>The encoding as far as it can be told, or null when it is too early.</returns>
    public KnobEncoding? See(int value)
    {
        if (!Done)
        {
            seen++;
            if (value == last) same++;
            last = value;
            low |= value is >= 1 and <= Farthest;
            below |= value is >= 64 - Farthest and < 64;
            above |= value is > 64 and <= 64 + Farthest;
            high |= value is >= 128 - Farthest;
            other |= value is 0 or 64 or (> Farthest and < 64 - Farthest) or (> 64 + Farthest and < 128 - Farthest);
        }

        if (seen < Fewest) return null;
        if (other || same < 2) return KnobEncoding.Absolute;
        if (high && !below && !above) return KnobEncoding.Twos;
        if (low && above && !below && !high) return KnobEncoding.SignBit;
        if ((below || above) && !low && !high) return KnobEncoding.Relative64;
        return low && !below && !high ? KnobEncoding.Twos : KnobEncoding.Absolute;
    }
}

/// <summary>
/// Follows the controllers that turn a parameter: steps move it from where it is, a place is taken over without a jump. One instance per window; places are 0 to
/// 1 over the range of the parameter. Pure.
/// </summary>
public sealed class KnobFollower
{
    private const double Step = 1 / 127.0;
    private const double Same = 1e-6;

    private readonly Dictionary<string, State> states = new(StringComparer.Ordinal);

    private sealed class State
    {
        public double? Knob { get; set; }        // where the controller stood last

        public double Wanted { get; set; }       // where the parameter goes, before it is rounded to its own steps

        public double Landed { get; set; } = double.NaN;   // where it came after that rounding

        public bool Holds { get; set; }          // the knob has the parameter
    }

    /// <summary>A controller moved.</summary>
    /// <param name="key">The controller.</param>
    /// <param name="mode">How it drives.</param>
    /// <param name="value">Its value, 0 to 127.</param>
    /// <param name="current">Where the parameter is now.</param>
    /// <returns>Where the parameter goes, or null when it stays.</returns>
    public double? Move(string key, KnobMode mode, int value, double current)
    {
        ArgumentNullException.ThrowIfNull(mode);
        if (!states.TryGetValue(key, out State? s)) states[key] = s = new State();
        bool moved = !(Math.Abs(current - s.Landed) <= Same);   // something else turned the parameter (the mouse, an undo, another song)
        if (moved)
        {
            s.Wanted = current;
            s.Holds = false;
        }

        if (mode.Encoding != KnobEncoding.Absolute)
        {
            int ticks = KnobEncodings.Ticks(value, mode.Encoding);
            if (ticks == 0) return null;
            s.Wanted = Math.Clamp(s.Wanted + (ticks * Step), 0, 1);
            return s.Wanted;
        }

        double place = Math.Clamp(value, 0, 127) * Step;
        double? before = s.Knob;
        s.Knob = place;
        switch (mode.Takeover)
        {
            case KnobTakeover.Direct:
                s.Holds = true;
                break;
            case KnobTakeover.Scale when !s.Holds:
                if (before is not { } from) return Math.Abs(place - s.Wanted) <= Step ? Take(s, place) : null;
                double way = place - from;
                double room = way > 0 ? 1 - from : from, left = way > 0 ? 1 - s.Wanted : s.Wanted;
                if (way == 0 || room <= 0) return null;
                s.Wanted = Math.Clamp(s.Wanted + (way * left / room), 0, 1);
                return s.Wanted;
            case KnobTakeover.Pickup when !s.Holds:
                bool near = Math.Abs(place - current) <= Step + Same;
                bool passed = before is { } old && (old - current) * (place - current) <= 0;
                if (!near && !passed) return null;
                break;
        }

        return Take(s, place);
    }

    /// <summary>Where the parameter came after a move, in the steps it takes.</summary>
    /// <param name="key">The controller.</param>
    /// <param name="place">Where it is.</param>
    public void Landed(string key, double place)
    {
        if (states.TryGetValue(key, out State? s)) s.Landed = place;
    }

    /// <summary>Forgets a controller, or all of them.</summary>
    /// <param name="key">The controller, or null for all.</param>
    public void Forget(string? key = null)
    {
        if (key is null) states.Clear();
        else states.Remove(key);
    }

    private static double Take(State s, double place)
    {
        s.Holds = true;
        s.Wanted = place;
        return place;
    }
}

/// <summary>When a controller that is bound to a command presses it: a button goes up past the middle, or sends the same high value every time.</summary>
public sealed class CommandPress
{
    private readonly Dictionary<string, int> last = new(StringComparer.Ordinal);

    /// <summary>A value came in.</summary>
    /// <param name="key">The controller.</param>
    /// <param name="value">Its value, 0 to 127.</param>
    /// <returns>True when it is a press.</returns>
    public bool Is(string key, int value)
    {
        bool known = last.TryGetValue(key, out int before);
        last[key] = value;
        return value >= 64 && (!known || before < 64 || before == value);
    }
}
