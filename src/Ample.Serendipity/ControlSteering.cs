using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A control of the song that can steer a parameter: the block and its output, the type (<c>control</c> or a typed control) and how people read it.</summary>
/// <param name="Block">The block that makes the control.</param>
/// <param name="Output">Its output.</param>
/// <param name="Type">The port type.</param>
/// <param name="Label">"sweep.level" or "hz.level (Hz)".</param>
public sealed record SongControl(string Block, string Output, string Type, string Label);

/// <summary>
/// Steering a parameter with a control (plan task C1, web/lib/control-choices.mjs): the controls of the song are the outputs whose type is a control; the choice is written as a
/// connection from that output to the control input the parameter has (<c>from sweep.level -> cutoff</c>), and taken out again with Disconnect. Pure, tested without a window.
/// </summary>
public static class ControlSteering
{
    /// <summary>Tells whether a parameter of a block can be steered (the template says it can change over the song).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>True when it has a control input.</returns>
    public static bool CanSteer(AmpleDocument doc, SpecData spec, string block, string parameter)
    {
        BlockNode? node = doc?.Blocks.FirstOrDefault(b => b.Name == block);
        SpecData effective = doc?.Spec ?? spec;
        return node is not null && effective.Templates.TryGetValue(node.Type, out TemplateSpec? template)
            && template.ParameterSpecs.TryGetValue(parameter, out TemplateParameterSpec? p) && p.Automatable;
    }

    /// <summary>Lists the controls of the song, without the outputs of one block (a block does not steer itself).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="except">The block to leave out, or null.</param>
    /// <returns>The controls in the order of the song.</returns>
    public static IReadOnlyList<SongControl> Controls(AmpleDocument doc, SpecData spec, string? except = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        SpecData effective = doc.Spec ?? spec;
        List<SongControl> found = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && b.Name != except))
        {
            if (!effective.Templates.TryGetValue(block.Type, out TemplateSpec? template)) continue;
            foreach (PortSpec output in template.Outputs.Where(o => o.Type.StartsWith("control", StringComparison.Ordinal)))
            {
                string unit = output.Type == "control" ? string.Empty : " (" + output.Type["control".Length..].Trim('<', '>', '(', ')', ':', ' ') + ")";
                found.Add(new SongControl(block.Name, output.Name, output.Type, $"{block.Name}.{output.Name}{unit}"));
            }
        }

        return found;
    }

    /// <summary>Gets the control that steers a parameter now, or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The block and output that steer it.</returns>
    public static (string Block, string Output)? Current(AmpleDocument doc, string block, string parameter) =>
        doc?.Blocks.FirstOrDefault(b => b.Name == block)?.Froms.FirstOrDefault(f => f.Input == parameter) is { } from ? (from.Block, from.Output) : null;

    /// <summary>Lets a control steer a parameter (a connection that was there before is replaced), or takes the control away (null).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The block whose parameter is steered.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="control">The control, or null to disconnect.</param>
    /// <param name="parse">Parses a song text.</param>
    /// <returns>The new text, or the reason it cannot be done.</returns>
    public static (string? Text, string? Error) Steer(string text, SpecData spec, string block, string parameter, SongControl? control, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        string current = text ?? string.Empty;
        AmpleDocument doc = parse(current);
        if (Current(doc, block, parameter) is not null)
        {
            EditResult off = Edits.Disconnect(doc, block, parameter);
            if (!off.Ok) return (null, off.Error);
            current = Edits.Apply(current, off.Edits);
            if (control is null) return (current, null);
            doc = parse(current);
        }
        else if (control is null)
        {
            return (null, $"{parameter} of {block} is not steered by a control.");
        }

        EditResult on = Edits.Connect(doc, spec, control!.Block, control.Output, block, parameter);
        return on.Ok ? (Edits.Apply(current, on.Edits), null) : (null, on.Error ?? "The control cannot steer this parameter.");
    }
}
