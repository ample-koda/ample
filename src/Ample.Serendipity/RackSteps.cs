using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The steps of one row of the rack that were copied: every step, and for a drum voice the text of each as the song writes it.</summary>
/// <param name="Steps">The steps, one character each.</param>
/// <param name="Tokens">The texts of the steps, or null.</param>
internal sealed record CopiedSteps(string Steps, IReadOnlyList<string>? Tokens);

/// <summary>What the menu of a row does with all its steps: copy, paste and turn round. Pure, without WPF.</summary>
internal static class RackSteps
{
    /// <summary>Gets or sets the steps that were copied last; they go from one row and one song to another.</summary>
    internal static CopiedSteps? Copied { get; set; }

    /// <summary>Takes the steps of a voice, written out over the pattern.</summary>
    /// <param name="voice">The voice.</param>
    /// <param name="width">The steps of the pattern.</param>
    /// <returns>The steps.</returns>
    public static CopiedSteps Of(DrumVoice voice, int width)
    {
        ArgumentNullException.ThrowIfNull(voice);
        return new(StepPatterns.Full(voice.Steps, width), voice.Tokens is { Count: > 0 } t ? [.. Enumerable.Range(0, width).Select(i => t[i % t.Count])] : null);
    }

    /// <summary>Gives a voice other steps; fewer steps than the pattern has repeat.</summary>
    /// <param name="voice">The voice.</param>
    /// <param name="steps">The steps.</param>
    /// <param name="width">The steps of the pattern.</param>
    /// <returns>The voice.</returns>
    public static DrumVoice With(DrumVoice voice, CopiedSteps steps, int width)
    {
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(steps);
        return voice with
        {
            Steps = StepPatterns.Full(steps.Steps, width),
            Tokens = steps.Tokens is { Count: > 0 } t ? [.. Enumerable.Range(0, width).Select(i => t[i % t.Count])] : null,
            Length = width,
        };
    }

    /// <summary>Turns steps round: what falls off one end comes in at the other.</summary>
    /// <param name="steps">The steps.</param>
    /// <param name="by">How many places to the right; less than 0 goes to the left.</param>
    /// <returns>The steps.</returns>
    public static CopiedSteps Turned(CopiedSteps steps, int by)
    {
        ArgumentNullException.ThrowIfNull(steps);
        int count = steps.Steps.Length;
        if (count == 0) return steps;
        int From(int at) => (((at - by) % count) + count) % count;
        return new(
            new string([.. Enumerable.Range(0, count).Select(i => steps.Steps[From(i)])]),
            steps.Tokens is { } t && t.Count == count ? [.. Enumerable.Range(0, count).Select(i => t[From(i)])] : null);
    }

    /// <summary>Writes all steps of a drum row of a sequence. A strength from 1 to 9 of a drum voice becomes soft, a hit or an accent: a channel knows no others.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="row">The row of the rack.</param>
    /// <param name="steps">The steps; fewer than the row has repeat.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Write(string text, RackRow row, string steps)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Steps is not { Count: > 0 } cells || string.IsNullOrEmpty(steps)) return SongEditResult.Of(text);
        SongEditResult made = SequenceEdits.PaintRow(text, row.Pattern, row.Name, [.. cells.Select(c => (c.Bar, c.Step))], ".", row.Width);   // a painted hit leaves a step that sounds as it is
        foreach (IGrouping<char, RackCell> same in cells.Select((c, i) => c with { Value = Plain(steps[i % steps.Length]) }).Where(c => c.Value != '.').GroupBy(c => c.Value))
        {
            if (!made.Ok) return made;
            made = SequenceEdits.PaintRow(made.Text!, row.Pattern, row.Name, [.. same.Select(c => (c.Bar, c.Step))], same.Key.ToString(), row.Width);
        }

        return made;
    }

    private static char Plain(char step) => step switch
    {
        'x' or 'X' or 'o' => step,
        >= '1' and <= '3' => 'o',
        >= '8' and <= '9' => 'X',
        >= '4' and <= '7' => 'x',
        _ => SequenceSteps.IsHit(step) ? 'x' : '.',
    };
}
