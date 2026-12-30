using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The pure rules of the synth 2.0 editor window: adding, removing and replacing sections as text edits, the curves it draws, and the patch presets.</summary>
public static class SynthEditing
{
    /// <summary>The kinds of section a synth 2.0 block can get, with the text of a new one (the number is filled in).</summary>
    public static IReadOnlyDictionary<string, string> NewSections { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["osc"] = "osc {n} { wave saw  level -6 dB }",
        ["filter"] = "filter {n} { type lowpass  model clean  cutoff 2000 Hz  resonance 10 % }",
        ["env"] = "env {n} { attack 5 ms  decay 300 ms  sustain 0 %  release 200 ms }",
        ["lfo"] = "lfo {n} { shape sine  rate 4 Hz }",
        ["macro"] = "macro {n} { name \"Macro {n}\"  value 50 % }",
        ["mod"] = "mod {n} { from lfo1  to filter1.cutoff  amount 20 % }",
        ["op"] = "op {n} { wave sine  ratio 1  level 100 %  output 0 % }",
        ["link"] = "link {n} { from 2  to 1  type phase  index 1 }",
        ["algorithm"] = "algorithm { number 1  index 1 }",
        ["voice"] = "voice { new-note continue }",
    };

    /// <summary>The kinds of section a sampler 2.0 block can get, with the text of a new one (the number is filled in).</summary>
    public static IReadOnlyDictionary<string, string> NewSamplerSections { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["play"] = "play { start 0 ms }",
        ["loop"] = "loop { mode forward  start 0 ms  end 0 ms }",
        ["sustain-loop"] = "sustain-loop { mode forward  start 0 ms  end 0 ms }",
        ["voice"] = "voice { new-note continue }",
        ["tracking"] = "tracking { pitch 100 % }",
        ["velocity"] = "velocity { pitch 0 cents }",
        ["choke"] = "choke { self on }",
        ["amp"] = "amp { attack 3 ms  release 250 ms }",
        ["filter"] = "filter {n} { type lowpass  cutoff 3000 Hz }",
        ["env"] = "env {n} { attack 5 ms  decay 300 ms  sustain 0 %  release 200 ms }",
        ["lfo"] = "lfo {n} { shape sine  rate 4 Hz }",
        ["mod"] = "mod {n} { from lfo1  to filter1.cutoff  amount 20 % }",
    };

    /// <summary>The sections of which a block has at most one (no number).</summary>
    private static readonly HashSet<string> Single = new(StringComparer.Ordinal)
    {
        "algorithm", "play", "loop", "sustain-loop", "voice", "tracking", "velocity", "choke", "amp",
    };

    /// <summary>The patch presets: the text of the sections (without the block lines).</summary>
    public static IReadOnlyDictionary<string, string> Presets { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Init saw"] = "osc 1 { wave saw }\nfilter 1 { type lowpass  model clean  cutoff 4000 Hz }\namp { attack 5 ms  decay 300 ms  sustain 80 %  release 200 ms }",
        ["Pluck"] = "osc 1 { wave saw }\nfilter 1 { type lowpass  model ladder  cutoff 600 Hz  resonance 15 % }\namp { attack 2 ms  decay 350 ms  sustain 0 %  release 150 ms }\n"
            + "env 1 { attack 2 ms  decay 300 ms  sustain 0 %  release 150 ms }\nmod 1 { from env1  to filter1.cutoff  amount 60 % }",
        ["Slow pad"] = "osc 1 { wave saw  unison { voices 5  detune 15 cents  spread 80 % } }\nfilter 1 { type lowpass  model ladder  cutoff 900 Hz }\n"
            + "amp { attack 600 ms  decay 400 ms  sustain 85 %  release 1500 ms }\nlfo 1 { shape sine  rate 0.2 Hz }\nmod 1 { from lfo1  to filter1.cutoff  amount 10 % }",
        ["Sub bass"] = "osc 1 { wave sine  level -3 dB }\nosc 2 { wave square  octave -1  level -12 dB }\nfilter 1 { type lowpass  model clean  cutoff 400 Hz }\n"
            + "amp { attack 3 ms  decay 200 ms  sustain 90 %  release 100 ms }",
    };

    /// <summary>Adds a section of a kind after the last section of the block.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The block.</param>
    /// <param name="kind">The kind (osc, filter, env, lfo, macro, mod).</param>
    /// <returns>The new text or the reason it was refused.</returns>
    public static (string? Text, string? Error) Add(AmpleDocument doc, string text, string block, string kind) => Add(doc, text, block, kind, null);

    /// <summary>Adds a section of a kind with the given text (for example <c>play { start 120 ms }</c>), or with the standard text of the kind when none is given.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The block.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="sectionText">The text of the new section, or null.</param>
    /// <returns>The new text or the reason it was refused.</returns>
    public static (string? Text, string? Error) Add(AmpleDocument doc, string text, string block, string kind, string? sectionText)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (Edits.OnLines(doc, text, block, (d, t) => Add(d, t, block, kind, sectionText)) is { } spread) return spread;
        IReadOnlyDictionary<string, string> table = doc.Blocks.FirstOrDefault(b => b.Name == block)?.Type == "sampler" ? NewSamplerSections : NewSections;
        if (!table.TryGetValue(kind, out string? body)) return (null, $"{kind} cannot be added.");
        if (sectionText is not null) body = sectionText;
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Sections.Count: > 0 } node) return (null, $"{block} has no sections.");
        if (Single.Contains(kind) && node.Sections.Any(x => x.Kind == kind)) return (null, $"{block} has {Grammar.Article(kind)} {kind} already.");
        int number = 1 + node.Sections.Where(s => s.Kind == kind).Select(s => int.TryParse(s.Label, out int n) ? n : 0).DefaultIfEmpty(0).Max();
        SectionNode last = node.Sections.MaxBy(s => s.CloseLine)!;
        string indent = new(' ', doc.Lines[last.Line].Length - doc.Lines[last.Line].TrimStart().Length);
        string line = indent + body.Replace("{n}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) + "\n";
        return (Edits.Apply(text, [new TextEdit(last.CloseLine + 2, 1, last.CloseLine + 2, 1, line)]), null);
    }

    /// <summary>Adds an empty section of a kind inside a section (a loop inside a zone), in the style of the song.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The block.</param>
    /// <param name="parentPath">The path of the section that gets it (zone1).</param>
    /// <param name="kind">The kind of the nested section.</param>
    /// <returns>The new text or the reason it was refused.</returns>
    public static (string? Text, string? Error) AddNested(AmpleDocument doc, string text, string block, string parentPath, string kind)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (Edits.OnLines(doc, text, block, (d, t) => AddNested(d, t, block, parentPath, kind)) is { } spread) return spread;
        SectionNode? parent = Find(doc.Blocks.FirstOrDefault(b => b.Name == block)?.Sections, parentPath);
        if (parent is null) return (null, $"{block} has no section {parentPath}.");
        if (parent.Sections.Any(s => s.Kind == kind)) return (null, $"{parentPath} has {Grammar.Article(kind)} {kind} already.");
        return (Edits.Apply(text, [.. Sections.SetOption(doc.Lines, parent, kind, "{ }")]), null);
    }

    private static SectionNode? Find(IEnumerable<SectionNode>? sections, string path)
    {
        foreach (SectionNode s in sections ?? [])
        {
            if (s.Path == path) return s;
            if (Find(s.Sections, path) is { } inner) return inner;
        }

        return null;
    }

    private static readonly HashSet<string> SamplerDestinations = new(StringComparer.Ordinal) {
        "filter.cutoff", "filter.resonance", "lfo.depth", "amp.level", "amp.pan", "amp.pitch", "shaper.drive", "shaper.bias", "shaper.mix",
    };

    /// <summary>
    /// The destinations a <c>mod</c> slot of a block can name: the engine list (<see cref="Ample.Audio.Voice.ModDestinations.Kinds"/>) with the number of each section the
    /// block has written (osc.pitch becomes osc1.pitch and osc2.pitch). A sampler takes only the destinations its template names.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="type">The block type (synth or sampler).</param>
    /// <returns>The paths, in the order of the engine list.</returns>
    public static IReadOnlyList<string> ModDestinationList(BlockNode block, string type)
    {
        ArgumentNullException.ThrowIfNull(block);
        List<string> list = [];
        foreach (string kind in Ample.Audio.Voice.ModDestinations.Kinds)
        {
            if (type == "sampler" && !SamplerDestinations.Contains(kind)) continue;
            int dot = kind.IndexOf('.', StringComparison.Ordinal);
            string head = kind[..dot], rest = kind[dot..];
            if (head is "amp" or "filters")
            {
                if (type != "sampler" || head == "amp") list.Add(kind);
                continue;
            }

            foreach (SectionNode s in block.Sections.Where(x => x.Kind == head)) list.Add(s.Path + rest);
        }

        return list;
    }

    /// <summary>The options of a section in the editor: the ones the song writes, then the ones its template knows and the song does not write.</summary>
    /// <param name="s">The section.</param>
    /// <param name="spec">The template's spec of the section, or null.</param>
    /// <returns>The option names, each once.</returns>
    public static IReadOnlyList<string> OptionNames(SectionNode s, SectionSpec? spec)
    {
        ArgumentNullException.ThrowIfNull(s);
        return [.. s.Parameters.Select(p => p.Name).Concat((spec?.Options ?? []).Select(o => o.Name)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Takes a section away when it sits on lines of its own.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The block.</param>
    /// <param name="path">The path of the section (osc1, mod2).</param>
    /// <returns>The new text or the reason it was refused.</returns>
    public static (string? Text, string? Error) Remove(AmpleDocument doc, string text, string block, string path)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (Edits.OnLines(doc, text, block, (d, t) => Remove(d, t, block, path)) is { } spread) return spread;
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || Sections.Find(node.Sections, path) is not { } s) return (null, $"{path} is not a section of {block}.");
        string first = doc.Lines[s.Line], last = doc.Lines[s.CloseLine];
        if (first[..s.Column].Trim().Length > 0 || last[(s.CloseColumn + 1)..].Trim().Length > 0) return (null, $"{path} shares its line with other text: remove it in the source.");
        string? user = node.Sections.Where(m => m.Kind == "mod" && m != s).FirstOrDefault(m => References(m, s.Path))?.Path;
        if (user is not null) return (null, $"{path} is used by {user}: change or remove {user} first.");
        return (Edits.Apply(text, [new TextEdit(s.Line + 1, 1, s.CloseLine + 2, 1, string.Empty)]), null);
    }

    /// <summary>The options of a mod slot that name a section: its source, its destination and its via source (SynthPatchReader reads these three).</summary>
    public static readonly IReadOnlyList<string> ReferenceOptions = ["from", "to", "via"];

    /// <summary>
    /// Whether a mod slot names a section (from lfo1, to osc1.pitch, via macro1): the values of from, to and via as the patch reader reads them (trimmed,
    /// without the outer quotes), so from "lfo1" counts and a comment or another option never does; filter1 is not filter10.
    /// </summary>
    /// <param name="mod">The mod section.</param>
    /// <param name="path">The path of the section.</param>
    /// <returns>True when the slot uses it.</returns>
    public static bool References(SectionNode mod, string path)
    {
        ArgumentNullException.ThrowIfNull(mod);
        return mod.All().Prepend(mod).SelectMany(m => m.Parameters).Where(p => ReferenceOptions.Contains(p.Name)).Any(p =>
        {
            string value = p.Value.Trim().Trim('"');
            return value == path || value.StartsWith(path + ".", StringComparison.Ordinal);
        });
    }

    /// <summary>Replaces all sections of the block with a preset.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The block.</param>
    /// <param name="preset">The preset name.</param>
    /// <returns>The new text or the reason it was refused.</returns>
    public static (string? Text, string? Error) ApplyPreset(AmpleDocument doc, string text, string block, string preset)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (Edits.OnLines(doc, text, block, (d, t) => ApplyPreset(d, t, block, preset)) is { } spread) return spread;
        if (!Presets.TryGetValue(preset, out string? body)) return (null, $"{preset} is not a preset.");
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Sections.Count: > 0 } node) return (null, $"{block} has no sections.");
        SectionNode first = node.Sections.MinBy(s => s.Line)!, last = node.Sections.MaxBy(s => s.CloseLine)!;
        if (doc.Lines[first.Line][..first.Column].Trim().Length > 0 || doc.Lines[last.CloseLine][(last.CloseColumn + 1)..].Trim().Length > 0)
        {
            return (null, "Other text shares a line with the sections: replace them in the source.");
        }

        for (int i = first.Line; i <= last.CloseLine; i++)
        {
            if (doc.Lines[i].Trim().Length > 0 && !node.Sections.Any(s => s.Line <= i && i <= s.CloseLine)) return (null, "Other lines sit between the sections: replace them in the source.");
        }

        string indent = new(' ', doc.Lines[first.Line].Length - doc.Lines[first.Line].TrimStart().Length);
        string made = string.Join("\n", body.Split('\n').Select(l => indent + l)) + "\n";
        return (Edits.Apply(text, [new TextEdit(first.Line + 1, 1, last.CloseLine + 2, 1, made)]), null);
    }

    /// <summary>The number of a value in Hz or ms (600 ms gives 600, 2 kHz gives 2000, 1.5 s gives 1500), or the fallback.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="fallback">What to give when there is no number.</param>
    /// <returns>The number.</returns>
    public static double Number(string? value, double fallback)
    {
        if (value is null) return fallback;
        string t = value.Trim();
        int end = 0;
        while (end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] is '.' or '-' or '+')) end++;
        if (!double.TryParse(t[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return fallback;
        string unit = t[end..].Trim();
        return unit.Equals("kHz", StringComparison.OrdinalIgnoreCase) || unit == "k" || unit == "s" ? v * 1000 : v;
    }

    /// <summary>The points of an ADSR curve over time: x in 0..1 of the whole drawing, y in 0..1.</summary>
    /// <param name="attackMs">Attack.</param>
    /// <param name="decayMs">Decay.</param>
    /// <param name="sustain">Sustain 0..1.</param>
    /// <param name="releaseMs">Release.</param>
    /// <returns>The corner points.</returns>
    public static IReadOnlyList<(double X, double Y)> Envelope(double attackMs, double decayMs, double sustain, double releaseMs)
    {
        double a = Math.Max(0, attackMs), d = Math.Max(0, decayMs), r = Math.Max(0, releaseMs), s = Math.Clamp(sustain, 0, 1);
        double hold = Math.Max(1, (a + d + r) / 3), total = a + d + hold + r;
        return [(0, 0), (a / total, 1), ((a + d) / total, s), ((a + d + hold) / total, s), (1, 0)];
    }

    /// <summary>The level of one LFO shape at a phase, 0..1.</summary>
    /// <param name="shape">The shape (sine, triangle, saw, square).</param>
    /// <param name="phase">The phase.</param>
    /// <returns>The level.</returns>
    public static double Lfo(string shape, double phase)
    {
        double p = phase - Math.Floor(phase);
        return shape switch
        {
            "triangle" => p < 0.5 ? 2 * p : 2 - (2 * p),
            "saw" => p,
            "square" => p < 0.5 ? 1 : 0,
            _ => 0.5 + (0.5 * Math.Sin(2 * Math.PI * p)),
        };
    }

    /// <summary>The magnitude in dB of a filter at a frequency (a 2-pole shape with a resonance peak: a drawing, not the engine's response).</summary>
    /// <param name="type">lowpass, highpass, bandpass or notch.</param>
    /// <param name="cutoff">The cutoff in Hz.</param>
    /// <param name="resonance">0..1.</param>
    /// <param name="hz">The frequency.</param>
    /// <returns>The level in dB.</returns>
    public static double FilterDb(string type, double cutoff, double resonance, double hz)
    {
        double w = hz / Math.Max(1, cutoff), q = 0.5 + (Math.Clamp(resonance, 0, 1) * 9.5);
        double den = Math.Sqrt(Math.Pow(1 - (w * w), 2) + Math.Pow(w / q, 2));
        double m = type switch
        {
            "highpass" => (w * w) / den,
            "bandpass" => (w / q) / den,
            "notch" => Math.Abs(1 - (w * w)) / den,
            _ => 1 / den,
        };
        return 20 * Math.Log10(Math.Max(1e-6, m));
    }
}
