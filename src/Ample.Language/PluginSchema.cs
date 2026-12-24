using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>One parameter an installed plugin declares.</summary>
/// <param name="Id">Its id in the plugin.</param>
/// <param name="Name">The name a person reads.</param>
/// <param name="Min">The lowest value.</param>
/// <param name="Max">The highest value.</param>
/// <param name="Default">The value when nothing is written.</param>
/// <param name="Step">The step, or null for a continuous value.</param>
/// <param name="Labels">Names for the whole numbers from <paramref name="Min"/>, or null.</param>
/// <param name="Unit">The unit, or null.</param>
/// <param name="Documentation">What it does, or null.</param>
public sealed record PluginSchemaParam(
    string Id, string Name, double Min, double Max, double Default, double? Step = null, IReadOnlyList<string>? Labels = null, string? Unit = null,
    string? Documentation = null)
{
    /// <summary>Gets whether it is an on/off switch.</summary>
    public bool Toggle { get; init; }
}

/// <summary>
/// What a <c>plugin-instrument</c> block of one installed plugin accepts: every parameter of the plugin is a line of the block, next to
/// the block's own. The checks of the language use it where the host knows the plugin; where it does not, the extra lines are left alone.
/// </summary>
/// <param name="Id">The plugin.</param>
/// <param name="Version">The version that was picked.</param>
/// <param name="Params">Its parameters.</param>
/// <param name="Presets">Its preset names.</param>
public sealed record PluginSchema(string Id, string Version, IReadOnlyList<PluginSchemaParam> Params, IReadOnlyList<string> Presets)
{
    /// <summary>Gets what a VST3 plugin accepts with the old host (<see cref="Vst3Host"/>), or null: another format, or it is not known here.</summary>
    public PluginSchema? Old { get; init; }

    /// <summary>Gets whether only the old host can use the plugin (its scan with the right one failed).</summary>
    public bool OnlyOld { get; init; }

    /// <summary>What a block of a song accepts of this plugin: with the host its version and its <c>vst3-host</c> line ask for; null when that is not known.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public PluginSchema? For(BlockNode block, int songVersion) => Vst3Host.IsLegacy(block, songVersion) ? Old : OnlyOld ? null : this;

    /// <summary>The block type of plugin instruments.</summary>
    public const string BlockType = "plugin-instrument";

    /// <summary>The block type of plugin effects.</summary>
    public const string EffectType = "plugin-effect";

    /// <summary>Whether a block type is one of a plugin.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>True for an instrument or an effect of a plugin.</returns>
    public static bool IsPluginBlock(string type) => type is BlockType or EffectType;

    // lines the block has itself: a plugin parameter with such an id is written param-<id>
    private static readonly string[] Own = ["plugin", "version", "preset", "settings", "gain", "state", "tail", Vst3Host.Parameter];

    /// <summary>The line of a block that sets a parameter.</summary>
    /// <param name="id">The parameter id.</param>
    /// <returns>The line name.</returns>
    public static string LineOf(string id) => Own.Contains(id, StringComparer.Ordinal) ? "param-" + id : id;

    /// <summary>The template of a block with this plugin: the base template with a line for every parameter of the plugin.</summary>
    /// <param name="basis">The plugin-instrument template.</param>
    /// <returns>The template.</returns>
    public TemplateSpec Extend(TemplateSpec basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        Dictionary<string, TemplateParameterSpec> specs = basis.ParameterSpecs.Where(p => p.Key != "voice").ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        Dictionary<string, string> defaults = basis.Parameters.Where(p => p.Key != "voice").ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (specs.TryGetValue("preset", out TemplateParameterSpec? preset) && Presets.Count > 0) specs["preset"] = preset with { Options = Presets };
        foreach (PluginSchemaParam p in Params)
        {
            string line = LineOf(p.Id);
            string value = Text(p, p.Default);
            bool chosen = p.Toggle || p.Labels is { Count: > 0 };
            IReadOnlyList<string>? options = p.Toggle ? ["off", "on"] : p.Labels;
            string doc = (p.Documentation ?? p.Name) + string.Create(CultureInfo.InvariantCulture, $" ({Id} {Version}; default {value}")
                + (chosen ? ")." : string.Create(CultureInfo.InvariantCulture, $", {p.Min} to {p.Max})."));
            specs[line] = new TemplateParameterSpec(
                line, p.Name, chosen ? "text" : "number", value, doc, false, false, chosen ? "text" : "number", options,
                chosen ? null : p.Min, chosen ? null : p.Max, chosen ? null : p.Step, p.Unit);
            defaults[line] = value;
        }

        // the settings section lists the parameters of the plugin with their unit and range: the parser checks every value against it
        List<SectionOption> settings = [.. Params.Select(p => SettingOf(p))];
        SectionSpec section = new("settings", "none", [], null, settings);
        // the ui section: one line per parameter saying how it is shown; the line is read as text and checked by PluginUi
        SectionSpec ui = new("ui", "none", [], null, [.. Params.Select(p => new SectionOption(p.Id, "How " + p.Name + " is shown.", "text"))]);
        return basis with
        {
            Parameters = defaults,
            ParameterSpecs = specs,
            Sections = [.. basis.Sections.Where(s => s.Kind is not ("settings" or "ui")), section, ui],
        };
    }

    private static SectionOption SettingOf(PluginSchemaParam p)
    {
        bool chosen = p.Toggle || p.Labels is { Count: > 0 };
        string doc = p.Documentation ?? p.Name;
        string fallback = Text(p, p.Default);
        if (chosen) return new SectionOption(p.Id, doc, "choice", p.Toggle ? ["off", "on"] : p.Labels, null, null, null, fallback);
        return new SectionOption(p.Id, doc, "number", null, p.Unit, p.Min, p.Max, fallback);
    }

    /// <summary>A value as a block writes it.</summary>
    /// <param name="p">The parameter.</param>
    /// <param name="value">The number.</param>
    /// <returns>The label, on or off, or the number.</returns>
    public static string Text(PluginSchemaParam p, double value)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.Toggle) return value >= 0.5 ? "on" : "off";
        int index = (int)Math.Round(value - p.Min);
        return p.Labels is { } labels && index >= 0 && index < labels.Count ? labels[index] : value.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>Reads what a block wrote for a parameter: a number, a label, or on and off.</summary>
    /// <param name="p">The parameter.</param>
    /// <param name="text">The text.</param>
    /// <param name="value">The number (not cut to the range).</param>
    /// <returns>True when it was understood.</returns>
    public static bool TryRead(PluginSchemaParam p, string text, out double value)
    {
        ArgumentNullException.ThrowIfNull(p);
        string raw = (text ?? string.Empty).Trim().Trim('"');
        for (int i = 0; i < (p.Labels?.Count ?? 0); i++)
        {
            if (!string.Equals(p.Labels![i], raw, StringComparison.OrdinalIgnoreCase)) continue;
            value = p.Min + i;
            return true;
        }

        if (p.Toggle && (raw is "on" or "off"))
        {
            value = raw == "on" ? 1 : 0;
            return true;
        }

        // a number may carry the unit of the parameter ("2.5 s")
        if (p.Unit is { Length: > 0 } unit && raw.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) raw = raw[..^unit.Length].Trim();
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value)) return true;
        value = 0;
        return false;
    }

    /// <summary>What is wrong with a line of a block, or null: the value of a parameter, a preset name, or a pair of <c>settings</c>.</summary>
    /// <param name="line">The line name.</param>
    /// <param name="text">What it says.</param>
    /// <returns>The problem in a sentence, or null.</returns>
    public string? Problem(string line, string text)
    {
        string raw = (text ?? string.Empty).Trim().Trim('"');
        if (line == "preset")
        {
            return raw.Length == 0 || Presets.Contains(raw, StringComparer.OrdinalIgnoreCase) ? null : $"{Id} has no preset \"{raw}\". It has: {string.Join(", ", Presets)}.";
        }

        if (line == "state")
        {
            return raw.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(raw, @"\A(?:sha256:)?[0-9a-f]{64}\z") ? null
                : "state is sha256: and 64 hex characters, the id of a state file of the project.";
        }

        if (line == "tail")
        {
            return raw.Length == 0 || (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds is >= 0 and <= 60) ? null
                : "tail is a number of seconds from 0 to 60.";
        }

        if (line == "settings")
        {
            foreach (string pair in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = pair.IndexOf('=', StringComparison.Ordinal);
                PluginSchemaParam? named = equals < 1 ? null : Params.FirstOrDefault(p => p.Id == pair[..equals]);
                if (named is null) return $"\"{pair}\" in settings is not name=value of a parameter of {Id}.";
                if (!TryRead(named, pair[(equals + 1)..], out _)) return Wrong(named, pair[(equals + 1)..]);
            }

            return null;
        }

        PluginSchemaParam? param = Params.FirstOrDefault(p => LineOf(p.Id) == line);
        if (param is null || raw.Length == 0) return null;
        if (!TryRead(param, raw, out double value)) return Wrong(param, raw);
        // a number out of range is the range warning of every block; a choice out of range is wrong
        return (param.Toggle || param.Labels is { Count: > 0 }) && (value < param.Min || value > param.Max) ? Wrong(param, raw) : null;
    }

    private static string Wrong(PluginSchemaParam p, string raw) =>
        p.Toggle ? $"{p.Id} is on or off, not \"{raw}\"."
        : p.Labels is { Count: > 0 } labels ? $"{p.Id} is one of {string.Join(", ", labels)}, not \"{raw}\"."
        : $"{p.Id} is a number, not \"{raw}\".";
}

/// <summary>What an installed instrument plugin accepts, for the checks.</summary>
public sealed partial class ParseOptions
{
    /// <summary>Gets or sets what an installed plugin accepts, by id and version requirement; null where the host knows no plugins (a server, the command line).</summary>
    public Func<string, string, PluginSchema?>? PluginSchema { get; set; }
}

/// <summary>The checks of a <c>plugin-instrument</c> block.</summary>
public static partial class Parser
{
    private sealed partial class Run
    {
        // a plugin instrument takes the parameters of its plugin as lines; where the plugin is not known they are left alone (AMP5001 says it is missing)
        partial void ExtendSections(BlockNode b, ref TemplateSpec t)
        {
            if (!Ample.Language.PluginSchema.IsPluginBlock(b.Type)) return;
            string Said(string name) => b.Parameters.LastOrDefault(x => x.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
            if (options.PluginSchema?.Invoke(Said("plugin"), Said("version"))?.For(b, statedAmple) is { } plugin) t = plugin.Extend(t);
        }

        partial void ExtendBlock(BlockNode b, ref TemplateSpec t, ref bool looseParameters)
        {
            if (!Ample.Language.PluginSchema.IsPluginBlock(b.Type)) return;
            string Said(string name) => b.Parameters.LastOrDefault(x => x.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
            // a version without a hash: the take is not guaranteed to be reproducible
            if (Said("version").Length > 0 && Said("hash").Length == 0)
            {
                Add(b.Line, "AMP5007", Severity.Warning, $"{b.Name} names a plugin version but no hash: the take is not guaranteed to be reproducible.",
                    new Opts { Hint = "Add: hash \"sha256:<64 hex>\" (the Plugins window shows the hash)." });
            }

            if (Said("hash") is { Length: > 0 } hash && !HashShape().IsMatch(hash))
            {
                Add(b.Line, "AMP5007", Severity.Warning, $"{b.Name}: the hash must be sha256: and 64 hex digits; no plugin file fits it, so the block is not run.", new Opts { Needle = "hash" });
            }

            PluginSchema? plugin = options.PluginSchema?.Invoke(Said("plugin"), Said("version"))?.For(b, statedAmple);
            looseParameters = plugin is null;
            if (plugin is null) return;
            t = plugin.Extend(t);
            // in the settings section a parameter has its own name (gain), as a line of the block it is param-gain
            foreach (Parameter p in b.Parameters)
            {
                if (plugin.Problem(p.Name, p.Value) is { } wrong) Add(p.Line, "AMP5351", Severity.Error, wrong, new Opts { Needle = p.Name });
            }

            foreach (Parameter p in b.Sections.Where(s => s.Kind == "settings").SelectMany(s => s.Parameters))
            {
                if (plugin.Problem(Ample.Language.PluginSchema.LineOf(p.Name), p.Value) is { } wrong) Add(p.Line, "AMP5351", Severity.Error, wrong, new Opts { Needle = p.Name });
            }

            // a ui line that cannot be used is a warning: the control the plugin suggests (or the host's guess) is used
            foreach (Parameter p in b.Sections.Where(s => s.Kind == "ui").SelectMany(s => s.Parameters))
            {
                PluginSchemaParam? known = plugin.Params.FirstOrDefault(x => x.Id == p.Name);
                if (known is null) continue;
                if (Ample.Language.PluginUi.Problem(known, p.Value) is { } unusable)
                {
                    Add(p.Line, "AMP5005", Severity.Warning, $"{p.Name}: {unusable} The control of the plugin is used.", new Opts { Needle = p.Name });
                }
            }

            // a parameter named in a song ui line that this plugin does not have: said once per plugin, never silently ignored
            foreach (((string id, string name), int line) in parameterUiLines.Where(u => u.Key.Id == Said("plugin")).ToList())
            {
                if (plugin.Params.Any(x => x.Id == name) || !uiUnknownSaid.Add((id, name))) continue;
                Add(line, "AMP5005", Severity.Warning, $"{name}: {id} has no parameter {name}; the ui line for it is ignored.", new Opts { Needle = name });
            }

            // a value in the settings section is cut to the range of the parameter when the block is built: say so, as a flat line does
            foreach (Parameter p in b.Sections.Where(s => s.Kind == "settings").SelectMany(s => s.Parameters))
            {
                PluginSchemaParam? known = plugin.Params.FirstOrDefault(x => x.Id == p.Name);
                if (known is null || known.Toggle || known.Labels is { Count: > 0 } || !Ample.Language.PluginSchema.TryRead(known, p.Value, out double number)) continue;
                if (number >= known.Min && number <= known.Max)
                {
                    SayOutsideUiRange(b, Said("plugin"), known, p, number);
                    continue;
                }

                string range = string.Create(CultureInfo.InvariantCulture, $"{known.Min} to {known.Max}");
                Add(p.Line, "AMP2021", Severity.Warning,
                    $"{p.Name} {p.Value}: {p.Value} is outside the range of {b.Type} {p.Name} ({range}); it is cut to the nearest limit when the block is built.",
                    new Opts { Needle = p.Name, Hint = "Use a value inside the range." });
            }
        }

        // the ui lines (song, then the block) can narrow the range of a parameter: a value of the settings section outside it is said, as the control cannot reach it
        private void SayOutsideUiRange(BlockNode b, string pluginId, PluginSchemaParam known, Parameter p, double number)
        {
            UiSpec? layered = null;
            if (parameterUi.TryGetValue(pluginId, out IReadOnlyDictionary<string, string>? song) && song.TryGetValue(known.Id, out string? songWords))
            {
                layered = Ample.Language.PluginUi.Parse(songWords, out _);
            }

            foreach (Parameter u in b.Sections.Where(x => x.Kind == "ui").SelectMany(x => x.Parameters).Where(x => x.Name == known.Id))
            {
                layered = Ample.Language.PluginUi.Merge(layered, Ample.Language.PluginUi.Parse(u.Value, out _));
            }

            double low = Math.Max(known.Min, layered?.Min ?? known.Min), high = Math.Min(known.Max, layered?.Max ?? known.Max);
            if (low >= high || (number >= low && number <= high)) return;
            string range = string.Create(CultureInfo.InvariantCulture, $"{low} to {high}");
            Add(p.Line, "AMP5005", Severity.Warning,
                $"{p.Name} {p.Value}: {p.Value} is outside the range of its ui line ({range}); the control cannot reach it, the value is used as written.",
                new Opts { Needle = p.Name, Hint = "Widen the min and max of the ui line, or use a value inside it." });
        }

        /// <summary>The name of the feature switch of plugins.</summary>
        private const string PluginSwitch = "plugins";

        private bool PluginsOn() => features.TryGetValue(PluginSwitch, out bool on) ? on : statedAmple >= AmpleVersions.PluginsOnByDefaultFrom;

        // one warning per song (at the first plugin block): the blocks do nothing until the song switches plugins on
        private bool pluginsWarned;

        [GeneratedRegex(@"\Asha256:[0-9a-fA-F]{64}\z")]
        private static partial Regex HashShape();

        private readonly HashSet<(string Id, string Name)> uiUnknownSaid = [];

        private void PluginsNotSwitchedOn(BlockNode b)
        {
            if (pluginsWarned) return;
            pluginsWarned = true;
            const string hint = "Plugins are off in this song: its plugin blocks do nothing until the composition line says features { plugins on }.";
            Fix? fix = null;
            if (Project is { Line: >= 0 } song && song.Line < lines.Length && lines[song.Line].LastIndexOf('}') is var close and >= 0)
            {
                int col = CodePointColumn(lines[song.Line], close) + 1;
                fix = new Fix("Add features { plugins on }", "replace", "features { plugins on } ", song.Line + 1, col, col, false);
            }

            diagnostics.Add(new Diagnostic("AMP1152", Severity.Warning, b.Line + 1, 1, CodePointColumn(lines[b.Line], lines[b.Line].Length) + 1,
                $"Block \"{b.Name}\" is a plugin block, but this song does not switch plugins on.", hint, fix, null));
        }

        partial void CheckExtended(BlockNode b)
        {
            if (!Ample.Language.PluginSchema.IsPluginBlock(b.Type)) return;
            // a song says that it uses plugins: features { plugins on } (the machine has its own switch; a song cannot turn it on)
            if (!PluginsOn()) PluginsNotSwitchedOn(b);
            string wanted = b.Parameters.LastOrDefault(p => p.Name == "plugin")?.Value.Trim().Trim('"') ?? string.Empty;
            if (options.InstalledPlugins.Contains(wanted)) return;
            string what = wanted.Length == 0 ? "names no plugin" : $"needs the plugin \"{wanted}\", which is not available here";
            Add(b.Line, "AMP5001", Severity.Warning, $"Block \"{b.Name}\" {what}.",
                new Opts
                {
                    Needle = b.Type,
                    Hint = "Plugins are installed per computer and run in the native AMPLE Studio only. "
                        + "A plugin file of another maker also waits until it is approved: Settings, Plugins.",
                });
        }
    }
}
