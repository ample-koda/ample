namespace Ample.Language;

/// <summary>
/// The controls that steer the parameters of a block, in both forms a song writes them: in the value (<c>cutoff 600 + 3000 * sweep.level</c>) and as a connection
/// (<c>from sweep.level -> cutoff</c>). Everything that follows a control or leaves the block to its take asks here: a caller that reads the values only plays a connected
/// control as the fixed value.
/// </summary>
public static class ControlLines
{
    /// <summary>One control of a block.</summary>
    /// <param name="Parameter">The parameter it steers.</param>
    /// <param name="Block">The block that gives the control.</param>
    /// <param name="Output">Its output.</param>
    /// <param name="Key">The name the build hands its content under: <c>~block.output</c> for one in a value, the parameter for a connected one.</param>
    public readonly record struct Line(string Parameter, string Block, string Output, string Key);

    /// <summary>The controls of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="spec">The templates of the song.</param>
    /// <returns>The controls, empty for a block without them.</returns>
    public static IReadOnlyList<Line> Of(BlockNode block, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(spec);
        if (block.ControlRefs.Count == 0 && block.Froms.Count == 0) return [];
        List<Line> found = [.. block.ControlRefs.Select(r => new Line(r.Parameter, r.Block, r.Output, "~" + r.Block + "." + r.Output))];
        TemplateSpec? template = BlockTemplates.Wider(spec.Templates.GetValueOrDefault(block.Type), block);
        if (template is null) return found;
        found.AddRange(block.Froms.Where(f => !f.Disabled && template.ParameterSpecs.GetValueOrDefault(f.Input)?.Automatable == true)
            .Select(f => new Line(f.Input, f.Block, f.Output, f.Input)));
        return found;
    }
}
