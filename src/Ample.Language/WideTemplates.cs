using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Ample.Language;

/// <summary>
/// The template of a mixer or bus that has more inputs than the template lists. The files under <c>spec/templates</c> list 16 inputs (audio1 to audio16, gain1 to gain16, pan1 to pan16) and
/// that never changes: what a take is made of is read from them, so a mixer with 16 inputs or fewer keeps its identity. A block that needs more gets this template, which adds the ports
/// audio17 and up and the parameters gain17 and up and pan17 and up, written like the last listed input.
/// </summary>
internal static class WideTemplates
{
    private const int Step = 16;   // a template is made for 32, 48, ... inputs, so a song with many sizes does not fill the cache

    private static readonly ConcurrentDictionary<(TemplateSpec Template, int Inputs), TemplateSpec> Made = new();

    /// <summary>The template with room for a number of inputs.</summary>
    /// <param name="template">The template of the spec.</param>
    /// <param name="inputs">The inputs the block needs.</param>
    /// <returns>The template itself when it lists that many; for a block that is no mixer or bus too.</returns>
    public static TemplateSpec Of(TemplateSpec template, int inputs)
    {
        if (template.Id is not ("mixer" or "bus") || inputs <= MixChannels.Listed || !template.Parameters.ContainsKey("gain16")) return template;
        int width = Math.Min(MixChannels.Most, (inputs + Step - 1) / Step * Step);
        return Made.GetOrAdd((template, width), key => Make(key.Template, key.Inputs));
    }

    private static TemplateSpec Make(TemplateSpec template, int width)
    {
        PortSpec lastPort = template.Inputs.First(p => p.Name == "in" + MixChannels.Listed.ToString(CultureInfo.InvariantCulture));
        List<PortSpec> ports = [.. template.Inputs];
        Dictionary<string, string> parameters = new(template.Parameters, StringComparer.Ordinal);
        Dictionary<string, TemplateParameterSpec> specs = new(template.ParameterSpecs, StringComparer.Ordinal);
        List<PortSpec> controls = [.. template.ControlInputs];
        foreach (string kind in new[] { "gain", "pan" })
        {
            string last = MixChannels.Name(kind, MixChannels.Listed);
            TemplateParameterSpec lastSpec = template.ParameterSpecs[last];
            PortSpec? lastControl = template.ControlInputs.FirstOrDefault(c => c.Name == last);
            for (int k = MixChannels.Listed + 1; k <= width; k++)
            {
                string number = k.ToString(CultureInfo.InvariantCulture), name = kind + number;
                string? doc = lastSpec.Documentation?.Replace("input 16 (audio16)", $"input {number} (audio{number})", StringComparison.Ordinal).Replace("item 16 of", $"item {number} of", StringComparison.Ordinal);
                parameters[name] = template.Parameters[last];
                specs[name] = lastSpec with { Name = name, Label = lastSpec.Label.Replace("16", number, StringComparison.Ordinal), Documentation = doc };
                if (lastControl is not null) controls.Add(lastControl with { Name = name, Title = lastControl.Title.Replace("16", number, StringComparison.Ordinal), Description = lastControl.Description.Replace("16", number, StringComparison.Ordinal) });
            }
        }

        for (int k = MixChannels.Listed + 1; k <= width; k++)
        {
            string number = k.ToString(CultureInfo.InvariantCulture);
            ports.Add(lastPort with { Name = "in" + number, Stream = "audio" + number, Title = lastPort.Title.Replace("16", number, StringComparison.Ordinal), Description = lastPort.Description.Replace("16", number, StringComparison.Ordinal) });
        }

        return template with { Inputs = ports, Parameters = parameters, ParameterSpecs = specs, ControlInputs = controls };
    }
}

/// <summary>The ports a cable can go into, kept per template (<see cref="TemplateSpec.CableInputs"/>).</summary>
internal static class CablePorts
{
    // by the object: a template never changes, and a copy made with "with" is another object
    private static readonly ConditionalWeakTable<TemplateSpec, IReadOnlyList<PortSpec>> Made = new();

    /// <summary>The ports of a template.</summary>
    /// <param name="template">The template.</param>
    /// <returns>The inputs, and the control inputs that are not among them.</returns>
    public static IReadOnlyList<PortSpec> Of(TemplateSpec template) => template.ControlInputs.Count == 0 ? template.Inputs : Made.GetValue(template, Make);

    private static IReadOnlyList<PortSpec> Make(TemplateSpec template)
    {
        HashSet<string> names = [.. template.Inputs.Select(i => i.Name)];
        return [.. template.Inputs, .. template.ControlInputs.Where(c => !names.Contains(c.Name))];
    }
}
