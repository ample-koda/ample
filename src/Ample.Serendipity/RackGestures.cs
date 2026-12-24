namespace Ample.Serendipity;

/// <summary>What the right button does on a clip.</summary>
public enum ClipRightClick
{
    /// <summary>The menu of the clip opens.</summary>
    Menu,

    /// <summary>The clip goes.</summary>
    Delete,
}

/// <summary>
/// What the mouse means on steps and clips, in both schemes (the behaviour <c>mouse.scheme</c>). The web has the same rules (web/lib/rack-gestures.mjs); the table that both must give
/// is spec-tests/nectar/rack-gestures.json.
/// </summary>
public static class RackGestures
{
    private const string Strengths = "xXo";

    /// <summary>Gets whether the Nectar scheme holds now.</summary>
    internal static bool Nectar => StudioBehaviour.Of("mouse.scheme") == Workflow.Nectar;

    /// <summary>What a drag that begins on a step draws: the right button clears; the left one sets in the Nectar scheme, and in the AMPLE scheme the first step decides.</summary>
    /// <param name="right">Whether it is the right button.</param>
    /// <param name="first">The step the drag began on.</param>
    /// <param name="nectar">Whether the Nectar scheme holds.</param>
    /// <returns>The step that is drawn.</returns>
    public static char PaintValue(bool right, char first, bool nectar) => right ? '.' : nectar || !Ample.Language.SequenceSteps.IsHit(first) ? 'x' : '.';

    /// <summary>What a click on a step makes of it in the Nectar scheme.</summary>
    /// <param name="first">The step.</param>
    /// <param name="shift">Whether Shift is held: the strength of a step that sounds goes round.</param>
    /// <param name="key">Whether it is made with the keyboard: then it switches the step.</param>
    /// <returns>The step after it, the same one when nothing happens.</returns>
    public static char ClickValue(char first, bool shift, bool key)
    {
        bool on = Ample.Language.SequenceSteps.IsHit(first);
        if (shift && on) return Strength(first, 1);
        if (key) return on ? '.' : 'x';
        return on ? first : 'x';
    }

    /// <summary>The next strength of a step that sounds: a hit, an accent, soft and back.</summary>
    /// <param name="step">The step.</param>
    /// <param name="by">1 for the next, -1 for the one before.</param>
    /// <returns>The step.</returns>
    public static char Strength(char step, int by)
    {
        int at = Math.Max(0, Strengths.IndexOf(step, StringComparison.Ordinal));
        return Strengths[(at + (by < 0 ? Strengths.Length - 1 : 1)) % Strengths.Length];
    }

    /// <summary>What the right button does on a clip: in the Nectar scheme it takes the clip away, but not on its name, with Alt, with a finger or in a song that cannot be changed.</summary>
    /// <param name="nectar">Whether the Nectar scheme holds.</param>
    /// <param name="touch">Whether it is a finger.</param>
    /// <param name="alt">Whether Alt is held.</param>
    /// <param name="onName">Whether the press is on the name of the clip.</param>
    /// <param name="locked">Whether the clip cannot be changed.</param>
    /// <returns>What happens.</returns>
    public static ClipRightClick RightClick(bool nectar, bool touch = false, bool alt = false, bool onName = false, bool locked = false) =>
        nectar && !touch && !alt && !onName && !locked ? ClipRightClick.Delete : ClipRightClick.Menu;

    /// <summary>The width of a clip where its name stands: the first 60 pixels, or less than half of a short clip.</summary>
    /// <param name="width">The width of the clip.</param>
    /// <returns>The width of the name.</returns>
    public static double NameWidth(double width) => Math.Min(60, width * 0.4);
}
