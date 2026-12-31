using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// What the encoders turn in a block with sections: the options that block reads, by their paths (<c>filter1.cutoff</c>). The flat options its sections replace are told by
/// <see cref="SectionRows.IsFlatReplaced(BlockNode?, string, string)"/>, for the Properties panel and for the encoders. The lists are those of web/lib/launchkey-sections.mjs.
/// </summary>
internal static class LaunchkeySections
{
    // the first encoders of a block with sections. A name after | is taken when the block has none of those before it
    private static readonly Dictionary<string, string[]> Order = new(StringComparer.Ordinal)
    {
        ["synth"] = ["filter1.cutoff", "filter1.resonance", "amp.attack", "amp.decay", "amp.sustain", "amp.release", "osc1.unison.detune|osc1.fine", "gain"],
        ["sampler"] = ["filter1.cutoff", "filter1.resonance", "amp.attack", "amp.decay", "amp.sustain", "amp.release", "gain", "tracking.tune"],
        ["opl"] = ["gain", "op1.level", "op2.level", "op1.attack", "op1.decay", "op2.attack", "op2.decay", "op2.release"],
        ["reverb"] =
        [
            "room.time", "room.predelay", "room.damping", "mix", "room.dry", "room.diffusion",
            "nectar.decay", "nectar.size", "nectar.damping", "nectar.predelay", "nectar.colour", "nectar.wet", "nectar.dry",
            "freeverb.room-size", "freeverb.damping", "freeverb.width", "freeverb.wet", "freeverb.dry",
        ],
        ["delay"] = ["time", "taps.gain-step", "taps.pan-step", "taps.pitch-step", "feedback", "mix", "echo.dry", "loop.low-cut", "loop.high-cut", "loop.saturation", "duck.amount"],
        ["chorus"] = ["depth", "period", "mix", "stereo-ensemble.depth", "stereo-ensemble.level", "voices.delay", "feedback.amount", "stereo.spread", "tone.low-cut", "tone.high-cut"],
        ["compressor"] = ["threshold", "ratio", "attack", "release", "makeup", "output.mix", "curve.range", "detector.link"],
        ["limiter"] = ["input.gain", "ceiling", "release", "clip.amount", "output.mix", "lookahead"],
        ["gate"] = ["threshold", "attack", "hold", "release", "curve.range", "curve.ratio", "output.mix"],
        ["eq"] = ["low|low.gain", "mid|mid.gain", "high|high.gain", "low_hz|low.hz", "high_hz|high.hz", "output.gain"],
        ["width"] = ["image.width", "image.mid", "image.side", "image.mono-below"],
        ["distortion"] = ["drive", "tone", "level", "mix"],
        ["bitcrusher"] = ["bits", "downsample", "mix"],
        ["tracker"] = ["speed", "pitch", "separation", "tail", "gain"],
        ["drums"] = ["swing", "humanize", "nudge"],
        ["drum-voice"] = ["swing", "humanize", "nudge"],
        ["plugin-effect"] = ["mix"],
    };

    // after those: the options of each kind of section, in this order. An instrument has too many to give them all; an effect gives every number it has
    private static readonly (string Kind, string[] Options)[] Kinds =
    [
        ("filter", ["cutoff", "resonance", "drive", "env-amount", "type"]),
        ("osc", ["level", "fine", "pan", "pulse-width", "wave"]),
        ("osc.unison", ["detune", "spread", "blend"]),
        ("op", ["level", "output", "feedback", "attack", "decay", "sustain", "release"]),
        ("amp", ["attack", "decay", "sustain", "release"]),
        ("env", ["attack", "decay", "sustain", "release"]),
        ("lfo", ["rate"]),
        ("mod", ["amount"]),
        ("macro", ["value"]),
        ("shaper", ["drive", "mix"]),
        ("tracking", ["tune"]),
        ("channel", ["gain", "pan", "cutoff"]),
    ];

    private static readonly HashSet<string> Instruments = new(StringComparer.Ordinal) { "synth", "sampler", "opl", "tracker" };

    // an old name of a flat option and where it is now; the first one the block has
    private static readonly Dictionary<string, string> Homes = new(StringComparer.Ordinal)
    {
        ["synth.cutoff"] = "filter1.cutoff",
        ["synth.attack"] = "amp.attack",
        ["synth.decay"] = "amp.decay",
        ["synth.sustain"] = "amp.sustain",
        ["synth.release"] = "amp.release",
        ["synth.detune"] = "osc1.unison.detune",   // never osc1.fine: an old mapping would put the oscillator out of tune
        ["synth.wave"] = "osc1.wave",
        ["sampler.release"] = "amp.release",
        ["width.width"] = "image.width",
        ["reverb.decay"] = "nectar.decay|room.time",
        ["reverb.size"] = "nectar.size|freeverb.room-size",
        ["reverb.mix"] = "nectar.wet|freeverb.wet|kcybercity.dry-wet|alien-spaceship.wet",
        ["chorus.depth"] = "stereo-ensemble.depth",
        ["chorus.mix"] = "stereo-ensemble.level",
        ["eq.low"] = "low.gain",
        ["eq.mid"] = "mid.gain",
        ["eq.high"] = "high.gain",
        ["eq.low_hz"] = "low.hz",
        ["eq.high_hz"] = "high.hz",
    };

    /// <summary>The place of a parameter among the first encoders of a block with sections.</summary>
    /// <param name="type">The type of the block.</param>
    /// <param name="names">The parameters the block has.</param>
    /// <returns>The first ones, in their order.</returns>
    public static IReadOnlyList<string> First(string type, IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (type == "peq") return [.. Enumerable.Range(1, 8).SelectMany(n => new[] { $"band{n}_gain|band{n}.gain", $"band{n}_hz|band{n}.hz" }).Select(one => Of(one, names)).OfType<string>()];
        return [.. Order.GetValueOrDefault(type, []).Select(one => Of(one, names)).OfType<string>()];
    }

    /// <summary>The options in the sections of a block that an encoder turns.</summary>
    /// <param name="node">The block.</param>
    /// <param name="template">Its template.</param>
    /// <returns>The parameters, by their paths.</returns>
    public static IReadOnlyList<LaunchkeyParameter> Of(BlockNode node, TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(template);
        if (node.Type is "drums" or "drum-voice") return [];   // a voice has its own knobs (DrumVoiceKnobs)
        List<SectionRow> rows = [.. SongValues.RowsOf(node, template).Where(r => r.Enabled && Reads(node, r.Path))];
        IEnumerable<SectionRow> chosen = Instruments.Contains(node.Type)
            ? Kinds.SelectMany(k => rows.Where(r => KindOf(r) == k.Kind).GroupBy(Section).SelectMany(g => k.Options.SelectMany(o => g.Where(r => r.Name == o))))
            : rows.Where(r => r.Choices is null && !LaunchkeyPages.NeverOnAnEncoder(node.Type, r.Name));
        List<LaunchkeyParameter> found = [];
        foreach (SectionRow row in chosen)
        {
            if (row.Value.Length == 0 && string.IsNullOrEmpty(row.Default)) continue;   // what it plays without the option is not one number
            if (SongValues.OfRow(node, template, row, null) is { } made) found.Add(made with { Knob = made.Knob with { Key = "parameter\n" + node.Name + "\n" + row.Path } });
        }

        return found;
    }

    /// <summary>Where a flat option is in a block whose sections replace it.</summary>
    /// <param name="node">The block, or null.</param>
    /// <param name="template">Its template.</param>
    /// <param name="name">The option, as a mapping has it.</param>
    /// <returns>The path; the name itself when the block reads that; null when the block has nothing in its place.</returns>
    public static string? HomeOf(BlockNode? node, TemplateSpec? template, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (node is not { Sections.Count: > 0 } || template is null || !SectionRows.IsFlatReplaced(node, node.Type, name)) return name;
        string? home = node.Type == "peq" ? name.Replace('_', '.') : Homes.GetValueOrDefault(node.Type + "." + name);
        return home is null ? null : Of(home, [.. SongValues.RowsOf(node, template).Where(r => Reads(node, r.Path)).Select(r => r.Path)]);
    }

    private static string? Of(string names, IReadOnlyCollection<string> has) => names.Split('|').FirstOrDefault(has.Contains);

    private static string Section(SectionRow row) => row.Path[..row.Path.LastIndexOf('.')];

    // osc1.unison is osc.unison
    private static string KindOf(SectionRow row) => string.Join('.', Section(row).Split('.').Select(part => part.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')));

    // whether the block, as it is set, reads the section: of the models only the one that is chosen, and nothing a mode refuses
    private static bool Reads(BlockNode node, string path)
    {
        string kind = path[..path.IndexOf('.', StringComparison.Ordinal)];
        switch (node.Type)
        {
            case "synth" when path.Contains(".unison.", StringComparison.Ordinal):
                return Number(node, kind + ".unison", "voices") > 1;
            case "reverb":
                string? room = ReverbVersions.SectionModelOf(node);
                return room is null ? !ReverbVersions.SectionModels.Contains(kind) : kind == room;
            case "chorus":
                return ChorusVersions.IsEnsemble(node) == (kind == "stereo-ensemble");
            case "distortion":
                return kind == DistortionVersions.ModelOf(node);
            case "bitcrusher":
                return kind == BitcrusherVersions.ModelOf(node);
            case "delay":
                return Number(node, "taps", "count") > 0 ? kind == "taps" || path == "echo.dry" : kind != "taps";
            case "compressor" when Flat(node, "mode") == "nectar":
                return kind is "key" or "output";
            default:
                return true;
        }
    }

    private static string? Flat(BlockNode node, string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');

    private static double Number(BlockNode node, string section, string option) =>
        SectionRows.Number(Sections.Find(node.Sections, section)?.Parameters.LastOrDefault(p => p.Name == option)?.Value ?? string.Empty) ?? 0;
}
