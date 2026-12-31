using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The curve of one parameter, for the menu of a control (issue 1).</summary>
public sealed partial class SongDocument
{
    /// <summary>Whether a parameter follows a curve now.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>True when it does.</returns>
    public bool FollowsCurve(string block, string parameter) =>
        AutomationModel.IsAutomation(CurveCalls.Canonical(CurveTargets.Written(Parsed?.Blocks.FirstOrDefault(b => b.Name == block), parameter) ?? string.Empty));

    /// <summary>
    /// Why a reset of a value writes nothing (a double click, "Reset to default"): a curve or a control moves it, and a number written over it takes that away.
    /// Null when neither does. One rule for every control that resets.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="label">The name of the control, for the line.</param>
    /// <returns>The line for the person.</returns>
    public string? WhyNoReset(string block, string parameter, string label) =>
        FollowsCurve(block, parameter) ? $"{label} has automation"
        : Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node && MixChannels.Steered(node, parameter) ? $"{label} is moved by a control" : null;

    /// <summary>Says on the status line why a reset writes nothing (<see cref="WhyNoReset"/>).</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="label">The name of the control.</param>
    /// <returns>True when nothing has to be written.</returns>
    public bool RefusesReset(string block, string parameter, string label)
    {
        if (WhyNoReset(block, parameter, label) is not { } why) return false;
        StatusChanged?.Invoke(why);
        return true;
    }

    /// <summary>Why a parameter can get no curve, or null when it can.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The reason.</returns>
    public string? WhyNoCurve(string block, string parameter) =>
        Parsed is not { } model || model.Blocks.FirstOrDefault(b => b.Name == block) is not { } node ? $"The song has no block {block} now."
            : CurveTargets.WhyNot(ComponentTemplates.For(model, node, session.Spec), parameter);

    /// <summary>
    /// Gives a parameter a flat curve at the value it has now, so the sound stays the same until somebody draws in it. A value a curve cannot hold exactly opens the editor: only Apply writes there.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public void CreateCurve(string block, string parameter)
    {
        if (Parsed is not { } model || model.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        if (CurveTargets.ValueNow(ComponentTemplates.For(model, node, session.Spec), node, parameter) is not { } now || Math.Abs(now - Math.Round(now, CurveTargets.Decimals)) > 1e-9)
        {
            EditAutomation(block, parameter);
            return;
        }

        SongEditResult? made = EditSong(
            (text, context) => CurveEdits.Set(text, context, block, parameter, []),
            $"{parameter} of {block} follows a curve now. It sounds the same until you draw in it.");
        if (made is null) return;
        if (ShowLane(LanePart.Playlist)) playlist.ShowCurve(block, parameter);   // the lanes: on the Playlist, chosen, with its points to drag
        else ViewIndex = 2;   // the arrangement shows the curve
    }
}
