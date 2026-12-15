namespace Ample.Plugins.Standard;

/// <summary>What a layer (the plugin, the project, a song, a block) says about how one parameter is shown. Unset parts are null.</summary>
/// <param name="Kind">knob, fader, toggle, rotary or wave (slider and choice are the old names of fader and rotary).</param>
/// <param name="Style">standard or alt.</param>
/// <param name="Label">The caption.</param>
/// <param name="Min">The lowest value that can be set.</param>
/// <param name="Max">The highest value that can be set.</param>
/// <param name="Scale">The size of the control (1 is normal).</param>
/// <param name="Group">The group title it is shown under.</param>
/// <param name="Color">The tint of the lit parts.</param>
/// <param name="Reset">True: the layers before this one are dropped, the plugin's own choice is the start.</param>
public sealed record ControlHint(
    string? Kind = null, string? Style = null, string? Label = null, double? Min = null, double? Max = null, double? Scale = null, string? Group = null, string? Color = null, bool Reset = false);

/// <summary>How a parameter is shown, after the layers are laid over each other.</summary>
/// <param name="Kind">knob, fader, toggle, rotary or wave.</param>
/// <param name="Alt">True for the alternative look.</param>
/// <param name="Label">The caption.</param>
/// <param name="Min">The lowest value that can be set (never below the plugin's).</param>
/// <param name="Max">The highest value that can be set (never above the plugin's).</param>
/// <param name="Scale">The size of the control, kept between the limits (1 is normal).</param>
/// <param name="Group">The group title it is shown under, or null for the plugin's own group.</param>
/// <param name="Color">The tint of the lit parts (a palette name or #RRGGBB), or null for the standard accent.</param>
public sealed record ResolvedControl(string Kind, bool Alt, string Label, double Min, double Max, double Scale = 1, string? Group = null, string? Color = null);

/// <summary>
/// Which control a parameter gets: the plugin's own words (<c>control</c> and <c>name</c> in plugin.json) are hints, the project, the song and the block
/// each can say more, the deepest layer wins (block, then song, then project, then the plugin), and a layer can only narrow the range of the plugin.
/// </summary>
public static class PluginControlHints
{
    /// <summary>The kinds a control can have.</summary>
    public static IReadOnlyList<string> Kinds => Ample.Language.PluginUi.Kinds;

    private static readonly string[] WaveNames = ["sine", "sin", "triangle", "tri", "saw", "sawtooth", "square", "pulse", "noise"];

    /// <summary>The kind for a name, with the old names turned into the new ones.</summary>
    /// <param name="text">What was written.</param>
    /// <returns>The kind, or null when it is not one.</returns>
    public static string? KindOf(string? text) => Ample.Language.PluginUi.KindOf(text);

    /// <summary>The control a parameter gets when nobody says: choices with wave names a wave, other choices a rotary, an on/off switch a toggle, the rest a knob.</summary>
    /// <param name="p">The parameter.</param>
    /// <returns>The kind.</returns>
    public static string Guess(PluginParam p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.Labels is { Count: >= 2 } labels)
        {
            int waves = labels.Count(l => WaveNames.Any(w => l.Contains(w, StringComparison.OrdinalIgnoreCase)));
            return waves >= 2 ? "wave" : "rotary";
        }

        return p.Control == "toggle" || (p.Step == 1 && p.Min == 0 && p.Max == 1) ? "toggle" : "knob";
    }

    private static bool IsStyle(string style) => style.Equals("alt", StringComparison.OrdinalIgnoreCase) || style.Equals("standard", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a kind can show the parameter: rotary and wave need choices, a toggle needs two values, a knob and a fader need a range.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="p">The parameter.</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(string kind, PluginParam p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return Ample.Language.PluginUi.Fits(kind, p.ToSchema());
    }

    /// <summary>The hint a <c>ui</c> line makes.</summary>
    /// <param name="spec">What the line says.</param>
    /// <returns>The hint.</returns>
    public static ControlHint From(Ample.Language.UiSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new ControlHint(spec.Kind, spec.Style, spec.Label, spec.Min, spec.Max, spec.Scale, spec.Group, spec.Color, spec.Reset);
    }

    /// <summary>The control of a parameter.</summary>
    /// <param name="p">The parameter, with the plugin's own <c>control</c> and <c>name</c>.</param>
    /// <param name="layers">The project, the song and the block, in that order; null for a layer that says nothing.</param>
    /// <returns>What to draw.</returns>
    public static ResolvedControl Resolve(PluginParam p, params ControlHint?[] layers)
    {
        ArgumentNullException.ThrowIfNull(p);
        string kind = Guess(p);
        if (KindOf(p.Control) is { } own && Fits(own, p)) kind = own;
        bool alt = p.Style == "alt";
        string label = p.Name;
        double min = p.Min, max = p.Max, scale = 1;
        string? group = null, color = null;
        foreach (ControlHint? layer in layers ?? [])
        {
            if (layer is null) continue;
            if (layer.Reset)
            {
                kind = Guess(p);
                if (KindOf(p.Control) is { } own2 && Fits(own2, p)) kind = own2;
                alt = p.Style == "alt";
                label = p.Name;
                min = p.Min;
                max = p.Max;
                scale = 1;
                group = color = null;
            }

            if (KindOf(layer.Kind) is { } k && Fits(k, p)) kind = k;
            if (layer.Style is { } style && IsStyle(style)) alt = style.Equals("alt", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(layer.Label)) label = layer.Label.Trim();
            if (!string.IsNullOrWhiteSpace(layer.Group)) group = layer.Group.Trim();
            if (Ample.Language.PluginUi.TryColor(layer.Color, out _)) color = layer.Color!.Trim().ToLowerInvariant();
            if (layer.Scale is { } size) scale = Math.Clamp(size, Ample.Language.PluginUi.MinScale, Ample.Language.PluginUi.MaxScale);
            double lo = layer.Min is { } a ? Math.Clamp(a, p.Min, p.Max) : min, hi = layer.Max is { } b ? Math.Clamp(b, p.Min, p.Max) : max;
            if (lo < hi)
            {
                min = lo;
                max = hi;
            }
        }

        return new ResolvedControl(kind, alt, label, min, max, scale, group, color);
    }
}
