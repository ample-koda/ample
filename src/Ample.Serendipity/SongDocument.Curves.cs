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
