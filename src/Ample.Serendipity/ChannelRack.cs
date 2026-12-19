using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// The rules of the channel rack (the step grid of the patterns view): what a click, a right click, a drag and the wheel do to the steps of a voice, and the
/// strength a step is drawn with. The text stays the truth: every rule gives the new steps, and the view writes them as one change of the song.
/// </summary>
public static class ChannelRack
{
    /// <summary>The steps after a click on one: a rest becomes a hit, any hit becomes a rest.</summary>
    /// <param name="steps">The steps.</param>
    /// <param name="index">The step clicked.</param>
    /// <param name="width">The steps of a bar.</param>
    /// <returns>The new steps.</returns>
    public static string Toggle(string steps, int index, int width) => Set(steps, index, IsRest(At(steps, index)) ? 'x' : '.', width);

    /// <summary>The steps with one step set to a value (a drag paints the value of its first step over the row; a right click sets a rest).</summary>
    /// <param name="steps">The steps.</param>
    /// <param name="index">The step.</param>
    /// <param name="value">The value.</param>
    /// <param name="width">The steps of a bar.</param>
    /// <returns>The new steps.</returns>
    public static string Set(string steps, int index, char value, int width)
    {
        char[] cells = StepPatterns.Full(steps, width).ToCharArray();
        if (index >= 0 && index < cells.Length) cells[index] = value;
        return new string(cells);
    }

    /// <summary>Whether a step is a rest.</summary>
    /// <param name="value">The step.</param>
    /// <returns>True for a rest.</returns>
    public static bool IsRest(char value) => value is '.' or '-' or ' ' or '\0';

    /// <summary>The velocity of a step from 0 (a rest) to 9: a ghost is 3, a hit 7, an accent 9, a digit itself.</summary>
    /// <param name="value">The step.</param>
    /// <returns>0 to 9.</returns>
    public static int Level(char value) => value switch
    {
        'o' => 3,
        'x' => 7,
        'X' => 9,
        >= '1' and <= '9' => value - '0',
        _ => IsRest(value) ? 0 : 7,
    };

    /// <summary>The steps after the wheel over a hit: its velocity one up or down, written as a digit (1 to 9); a rest stays a rest.</summary>
    /// <param name="steps">The steps.</param>
    /// <param name="index">The step.</param>
    /// <param name="up">Up (louder) or down.</param>
    /// <param name="width">The steps of a bar.</param>
    /// <returns>The new steps.</returns>
    public static string Nudge(string steps, int index, bool up, int width)
    {
        char value = At(steps, index);
        if (IsRest(value)) return StepPatterns.Full(steps, width);
        int level = Math.Clamp(Level(value) + (up ? 1 : -1), 1, 9);
        return Set(steps, index, (char)('0' + level), width);
    }

    /// <summary>The text a step shows in its tip: rest, ghost, hit, accent or a velocity.</summary>
    /// <param name="value">The step.</param>
    /// <returns>The text.</returns>
    public static string Describe(char value) => value switch
    {
        'o' => "ghost",
        'x' => "hit",
        'X' => "accent",
        >= '1' and <= '9' => "velocity " + value.ToString(CultureInfo.InvariantCulture),
        _ => IsRest(value) ? "rest" : "hit",
    };

    /// <summary>The value of a knob after a vertical drag: up is more, 4 pixels a unit, inside the limits.</summary>
    /// <param name="start">The value at the press.</param>
    /// <param name="pixelsUp">How far the mouse went up (negative: down).</param>
    /// <param name="min">The least value.</param>
    /// <param name="max">The most value.</param>
    /// <returns>The value.</returns>
    public static int Drag(int start, double pixelsUp, int min, int max) => Math.Clamp(start + (int)Math.Round(pixelsUp / 4), min, max);

    /// <summary>The swing of the block as a number (the written value without its unit), or 0.</summary>
    /// <param name="written">The value as written.</param>
    /// <returns>0 to 60.</returns>
    public static int SwingOf(string? written)
    {
        string text = (written ?? string.Empty).Trim().TrimEnd('%').Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? Math.Clamp((int)Math.Round(value), 0, 60) : 0;
    }

    private static char At(string steps, int index) => index >= 0 && index < (steps ?? string.Empty).Length ? steps![index] : '.';
}
