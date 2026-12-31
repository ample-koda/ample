using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The values of a song that a MIDI control can turn and that are no plain number of a block: the lanes of a mixer or bus ("gain 2", "reverb send 1"), an option in a
/// section ("filter1.cutoff"), a knob of a drum voice ("voice.kick.decay") and a switch. Pure. A value that follows a curve or a control is no target.
/// </summary>
internal static partial class SongValues
{
    /// <summary>The words of a lane of a mixer, in front of its number.</summary>
    public const string Gain = "gain", Pan = "pan", Mute = "mute", Solo = "solo", ReverbSend = "reverb send", DelaySend = "delay send";

    private const double PanEnd = 32;

    /// <summary>The name of a value of a lane.</summary>
    /// <param name="what">One of the words.</param>
    /// <param name="index">The lane, 0 for the first.</param>
    /// <returns>"gain 2".</returns>
    public static string OfLane(string what, int index) => what + " " + (index + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The value a target names, or null when the song has none that can be turned.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="target">The target.</param>
    /// <returns>The value.</returns>
    /// <param name="at">For an option of a section or an input of a mixer with a curve: the value that holds now; null for the one it starts with.</param>
    public static LaunchkeyParameter? Find(AmpleDocument doc, SpecData spec, LearnTarget target, double? at = null)
    {
        if (doc.Blocks.FirstOrDefault(b => b.Name == target.Block) is not { } node) return null;
        if (LaneOf(target.Name) is { } lane && node.Type is "mixer" or "bus") return Lane(doc, spec, node, lane.What, lane.Index, at);
        if (node.Type == "drum-voice" && DrumVoiceKnobs.Find(node, target.Name) is { } drum) return drum;
        if (ComponentTemplates.For(doc, node, spec) is not { } template) return null;
        if (!target.Name.Contains('.', StringComparison.Ordinal))
        {
            if (!template.ParameterSpecs.TryGetValue(target.Name, out TemplateParameterSpec? p) || !IsSwitch(p.Options)) return null;
            string? written = node.Parameters.LastOrDefault(w => w.Name == p.Name)?.Value;
            return OptionValues.Judge(OptionLimits.Of(node.Type, p), written).State == OptionValueState.Expression ? null : Switch(node.Name, p.Name, written ?? p.Default);
        }

        if (RowOf(node, template, target.Name) is not { } row) return null;
        return OfRow(node, template, row, at);
    }

    /// <summary>The value of an option in a section, or null when nobody can turn it.</summary>
    /// <param name="node">The block.</param>
    /// <param name="template">Its template.</param>
    /// <param name="row">The option.</param>
    /// <param name="at">The value that holds now for one with a curve; null for the one it starts with.</param>
    /// <returns>The value.</returns>
    public static LaunchkeyParameter? OfRow(BlockNode node, TemplateSpec template, SectionRow row, double? at)
    {
        // an option with a curve is turned as a parameter with one: heard, and kept by a take
        bool curve = CurveTargets.Find(template, row.Path) is not null && AutomationModel.IsAutomation(CurveCalls.Canonical(row.Value));
        if (!curve) return Option(node.Name, row);
        if ((at ?? CurvePlace.ValueAt(row.Value, 1)) is not { } now) return null;
        string value = (now.ToString("0.####", CultureInfo.InvariantCulture) + " " + row.Unit).TrimEnd();
        return Option(node.Name, row with { Value = value }) is { } made ? made with { Knob = made.Knob with { Title = "Curve" } } : null;
    }

    /// <summary>The range of a value, for the fields of a mapping; null for a switch, a choice, and a scale that is not told by its ends.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="target">The target.</param>
    /// <returns>The range.</returns>
    public static ParameterRange? RangeOf(AmpleDocument doc, SpecData spec, LearnTarget target)
    {
        if (doc.Blocks.FirstOrDefault(b => b.Name == target.Block) is not { } node) return null;
        if (LaneOf(target.Name) is { } lane && node.Type is "mixer" or "bus")
        {
            return lane.What switch
            {
                Gain => new(LaunchkeyParameters.LowDb, LaunchkeyParameters.HighDb, "dB", 1, false),
                Pan => new(-PanEnd, PanEnd, string.Empty, 0, false),
                ReverbSend or DelaySend => new(SendEdits.OffDb, 0, "dB", 0, false),
                _ => null,
            };
        }

        if (node.Type == "drum-voice" && DrumVoiceKnobs.RangeOf(target.Name) is { } drum) return drum;
        if (!target.Name.Contains('.', StringComparison.Ordinal) || ComponentTemplates.For(doc, node, spec) is not { } template) return null;
        return RowOf(node, template, target.Name) is { } row && OptionCardLogic.KindOf(row) == OptionControlKind.Slider && !OptionCardLogic.IsLog(row)
            ? new(row.Min ?? 0, row.Max ?? 1, row.Unit ?? string.Empty, 2, false) : null;
    }

    /// <summary>A list of a mixer with some items replaced; a shorter list is filled with the default first, and its quotes stay.</summary>
    /// <param name="list">The list as written, or null.</param>
    /// <param name="fallback">The default of an item.</param>
    /// <param name="items">The lanes and what they become.</param>
    /// <returns>The list.</returns>
    public static string WithItems(string? list, string fallback, IEnumerable<(int Index, string Item)> items)
    {
        List<string> now = Items(list);
        foreach ((int index, string item) in items)
        {
            while (now.Count <= index) now.Add(fallback);
            now[index] = item;
        }

        string joined = string.Join(' ', now);
        return now.Count > 1 || list?.Trim().StartsWith('"') == true ? "\"" + joined + "\"" : joined;
    }

    private static (string What, int Index)? LaneOf(string name)
    {
        Match m = LaneName().Match(name);
        return m.Success ? (m.Groups[1].Value, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) - 1) : null;   // three digits at most (512 inputs)
    }

    /// <summary>The parameter of an input a lane value is written in when the input has one of its own: "gain 2" is <c>gain2</c>. Null for every other name.</summary>
    /// <param name="node">The mixer or bus.</param>
    /// <param name="name">"gain 2" or "pan 1".</param>
    /// <returns>The parameter, or null when the value stands in a list.</returns>
    public static string? OwnOf(BlockNode node, string name)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!MixChannels.Has(node.Type) || LaneOf(name) is not { What: Gain or Pan } lane) return null;
        return MixChannels.Own(WrittenIn(node), lane.What, lane.Index + 1) is null ? null : MixChannels.Name(lane.What, lane.Index + 1);
    }

    /// <summary>The level of an input of a mixer, or null when nobody can turn it: a control moves it.</summary>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="index">The input, 0 for audio1.</param>
    /// <returns>The level.</returns>
    public static LaunchkeyParameter? Level(BlockNode mixer, int index) => LevelOrPan(mixer, Gain, index, null);

    private static Func<string, string?> WrittenIn(BlockNode node) => name => node.Parameters.LastOrDefault(p => p.Name == name)?.Value;

    // the own parameter of the input when it has one (gain2), else its item of the list
    private static LaunchkeyParameter? LevelOrPan(BlockNode mixer, string what, int index, double? at)
    {
        string own = MixChannels.Name(what, index + 1), list = MixChannels.List(what);
        if (MixChannels.Steered(mixer, own)) return null;
        Func<string, string?> written = WrittenIn(mixer);
        bool single = MixChannels.Own(written, what, index + 1) is not null, curve = false;
        if (!single && written(list)?.Contains('(', StringComparison.Ordinal) == true) return null;
        string text = MixChannels.Text(written, what, index + 1);
        if (single && AutomationModel.IsAutomation(CurveCalls.Canonical(text)))
        {
            // a curve: a turn is heard, and a take keeps it
            if ((at ?? CurvePlace.ValueAt(text, 1)) is not { } now) return null;
            (curve, text) = (true, now.ToString("0.####", CultureInfo.InvariantCulture));
        }

        string fallback = what == Gain ? "0" : "c";
        (double Norm, string Text, Func<double, (string Item, string Text)> At)? made = what == Gain ? LevelAt(text) : PanAt(text, mixer.Type == "bus");
        if (made is not { } knob) return null;
        return new(
            new(mixer.Name + "\n" + OfLane(what, index), curve ? "Curve" : mixer.Name, OfLane(what, index), knob.Norm, knob.Text),
            place =>
            {
                (string next, string shown) = knob.At(Math.Clamp(double.IsFinite(place) ? place : 0, 0, 1));
                return single ? new(mixer.Name, own, shown, shown)
                    : new(mixer.Name, list, WithItems(written(list), fallback, [(index, next)]), shown, null, index) { Item = next, Fallback = fallback, List = written(list) };
            });
    }

    private static (double, string, Func<double, (string, string)>)? LevelAt(string text)
    {
        string bare = text.EndsWith("dB", StringComparison.OrdinalIgnoreCase) ? text[..^2] : text;
        if (!double.TryParse(bare, NumberStyles.Float, CultureInfo.InvariantCulture, out double db) || !double.IsFinite(db)) return null;
        const double Low = LaunchkeyParameters.LowDb, Span = LaunchkeyParameters.HighDb - LaunchkeyParameters.LowDb;
        return (Math.Clamp((db - Low) / Span, 0, 1), Number(db) + " dB", At);

        static (string Item, string Text) At(double place)
        {
            string level = Number(Low + (place * Span));
            return (level, level + " dB");
        }
    }

    private static (double, string, Func<double, (string, string)>) PanAt(string text, bool threePlaces)
    {
        int pan = text switch
        {
            "l" => -32,
            "r" => 32,
            _ => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double at) && double.IsFinite(at) ? (int)Math.Clamp(Math.Round(at), -32, 32) : 0,
        };
        return ((pan + PanEnd) / (2 * PanEnd), PanText(pan), At);

        (string Item, string Text) At(double place)
        {
            int to = (int)Math.Round((place * 2 * PanEnd) - PanEnd, MidpointRounding.AwayFromZero);
            if (threePlaces) to = to <= -16 ? -32 : to >= 16 ? 32 : 0;   // a bus has three places
            return (PanText(to), PanText(to));
        }
    }

    private static LaunchkeyParameter? Lane(AmpleDocument doc, SpecData spec, BlockNode mixer, string what, int index, double? at)
    {
        if (!mixer.Froms.Any(f => !f.Disabled && LaneLevels.LaneOf(f.Input) == index)) return null;
        if (what is ReverbSend or DelaySend)
        {
            string key = string.Create(CultureInfo.InvariantCulture, $"send\n{mixer.Name}\n{index}\n{what[..what.IndexOf(' ', StringComparison.Ordinal)]}");
            return LaunchkeyParameters.Sends(doc, spec).FirstOrDefault(p => p.Knob.Key == key);
        }

        if (what is Gain or Pan) return LevelOrPan(mixer, what, index, at);
        const string fallback = "off";
        string name = what == Mute ? "mutes" : "solos";
        string? list = mixer.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if (list?.Contains('(', StringComparison.Ordinal) == true) return null;   // a curve
        string item = Items(list).ElementAtOrDefault(index) ?? fallback;
        bool on = item == "on";
        return new(
            new(mixer.Name + "\n" + OfLane(what, index), mixer.Name, OfLane(what, index), on ? 1 : 0, on ? "on" : "off"),
            place =>
            {
                string next = double.IsFinite(place) && place >= 0.5 ? "on" : "off";
                return new(mixer.Name, name, WithItems(list, fallback, [(index, next)]), next, null, index) { Item = next, Fallback = fallback, List = list };
            });
    }

    private static SectionRow? RowOf(BlockNode node, TemplateSpec template, string path) => RowsOf(node, template, absent: true).FirstOrDefault(r => r.Path == path);

    /// <summary>The options in the sections of a block. An envelope that a synth or a sampler does not write is there too: it plays its defaults.</summary>
    /// <param name="node">The block.</param>
    /// <param name="template">Its template.</param>
    /// <param name="absent">Whether the bands an equalizer does not write are there.</param>
    /// <returns>The options; one that can follow a curve has the range of it when the template names none.</returns>
    public static IEnumerable<SectionRow> RowsOf(BlockNode node, TemplateSpec template, bool absent = false)
    {
        BlockNode read = node;
        if (node.Type is "synth" or "sampler" && node.Sections.Count > 0 && node.Sections.All(s => s.Kind != "amp"))
        {
            read = node.CopyHeader([.. node.Sections, new SectionNode { Kind = "amp", Path = "amp" }]);
            read.Parameters.AddRange(node.Parameters);
        }

        return SectionRows.Of(read, template).Where(g => absent || !g.Absent).SelectMany(g => g.Rows).Select(r =>
            r.Min is null && r.Max is null && r.Choices is null && CurveTargets.Find(template, r.Path) is { } range
                ? r with { Min = range.Min, Max = range.Max, Unit = r.Unit ?? (range.Unit.Length > 0 ? range.Unit : null) } : r);
    }

    // the places of an option are those of its knob on the card, so a mapping means the same with the editor open and closed
    private static LaunchkeyParameter? Option(string block, SectionRow row)
    {
        if (!row.Enabled || OptionValues.Judge(row.Limits, row.Value).State == OptionValueState.Expression) return null;
        string now = (row.Value.Length > 0 ? row.Value : row.Default ?? string.Empty).Trim().Trim('"');
        if (IsSwitch(row.Choices)) return Switch(block, row.Path, now);
        LaunchkeyKnob Knob(double norm, string text) => new(block + "\n" + row.Path, block, row.Path, norm, text);
        if (row.Choices is { Count: > 1 } words)
        {
            int last = words.Count - 1;
            return new(Knob(Math.Max(0, words.ToList().IndexOf(now)) / (double)last, now), place =>
            {
                string word = words[(int)Math.Floor((Math.Clamp(place, 0, 1) * last) + 0.5)];
                return new(block, row.Path, word, word);
            });
        }

        if (OptionCardLogic.KindOf(row) != OptionControlKind.Slider) return null;
        double value = SectionRows.NumberIn(now, row.Unit) is { } written ? OptionValues.Nearest(row.Limits, written) : row.Min ?? 0;
        // an encoder shows and writes "%" right after the number, as ValidWritten does for a flat option and the web's Launchkey does for both
        string Written(double v) => OptionCard.Written(row, v).Replace(" %", "%", StringComparison.Ordinal);
        return new(Knob(OptionCard.PlaceOf(row, value), Written(value)), place =>
        {
            string text = Written(OptionCard.ValueAt(row, Math.Clamp(place, 0, 1)));
            return new(block, row.Path, text, text);
        });
    }

    private static bool IsSwitch(IReadOnlyList<string>? words) => words is { Count: 2 } && words.Contains("on") && words.Contains("off");

    private static LaunchkeyParameter Switch(string block, string name, string now)
    {
        bool on = now.Trim().Trim('"') == "on";
        return new(new(block + "\n" + name, block, name, on ? 1 : 0, on ? "on" : "off"), place => new(block, name, place >= 0.5 ? "on" : "off", place >= 0.5 ? "on" : "off"));
    }

    private static List<string> Items(string? list) =>
        [.. (list ?? string.Empty).Trim().Trim('"').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(i => !i.Equals("dB", StringComparison.OrdinalIgnoreCase))];

    private static string Number(double value) => (Math.Round(value, 1, MidpointRounding.AwayFromZero) + 0.0).ToString("0.#", CultureInfo.InvariantCulture);

    private static string PanText(int pan) => pan switch { <= -32 => "l", 0 => "c", >= 32 => "r", _ => pan.ToString(CultureInfo.InvariantCulture) };

    [GeneratedRegex(@"^(gain|pan|mute|solo|reverb send|delay send) ([1-9][0-9]{0,2})\z", RegexOptions.CultureInvariant, 200)]
    private static partial Regex LaneName();
}

/// <summary>One slider of a drum voice: what the window draws and what a MIDI control turns, from one list.</summary>
/// <param name="Option">The option of the voice.</param>
/// <param name="Label">The words beside the slider.</param>
/// <param name="Min">The lowest value.</param>
/// <param name="Max">The highest value.</param>
/// <param name="Unit">The unit.</param>
/// <param name="Now">Its value in a voice.</param>
internal sealed record DrumVoiceKnob(string Option, string Label, double Min, double Max, string Unit, Func<Ample.Audio.Voice.DrumVoiceSpec, double> Now)
{
    /// <summary>Gets the level of the layer it belongs to, or null.</summary>
    public Func<Ample.Audio.Voice.DrumVoiceSpec, double>? Layer { get; init; }

    /// <summary>The place of a value on the slider.</summary>
    /// <param name="value">The value.</param>
    /// <returns>0 to 1.</returns>
    public double PlaceOf(double value) => Math.Clamp((value - Min) / (Max - Min), 0, 1);

    /// <summary>The value at a place.</summary>
    /// <param name="place">0 to 1.</param>
    /// <returns>The value.</returns>
    public double ValueAt(double place) => Min + (Math.Clamp(place, 0, 1) * (Max - Min));
}

/// <summary>The sliders of the drum voice editor.</summary>
internal static class DrumVoiceKnobs
{
    /// <summary>The end of the cutoff sweep; the song writes it into <c>cutoff</c>, behind the start.</summary>
    public const string SweepEnd = "cutoff-end";

    /// <summary>Gets the sliders of a voice, in their order.</summary>
    public static IReadOnlyList<DrumVoiceKnob> Voice { get; } =
    [
        new("pitch-decay", "Pitch fall (ms)", 1, 2000, "ms", s => s.PitchDecayMs) { Layer = s => s.ToneLevel },
        new("tone-decay", "Tone decay (ms)", 5, 4000, "ms", s => s.ToneDecayMs) { Layer = s => s.ToneLevel },
        new("noise-decay", "Noise decay (ms)", 5, 4000, "ms", s => s.NoiseDecayMs) { Layer = s => s.NoiseLevel },
        new("cutoff", "Noise cutoff (Hz)", 100, 20000, "Hz", s => s.NoiseCutoff) { Layer = s => s.NoiseLevel },
        new(SweepEnd, "Cutoff sweep end (Hz)", 100, 20000, "Hz", s => s.NoiseCutoffEnd ?? s.NoiseCutoff) { Layer = s => s.NoiseLevel },
        new("cutoff-decay", "Cutoff sweep time (ms)", 1, 4000, "ms", s => s.NoiseCutoffDecayMs) { Layer = s => s.NoiseLevel },
        new("decay", "Decay (ms)", 5, 4000, "ms", s => s.DecayMs),
        new("drive", "Drive (%)", 0, 100, "%", s => s.Drive),
        new("level", "Level (dB)", -30, 12, "dB", s => s.LevelDb),
        new("gain", "Gain (dB)", -60, 24, "dB", s => s.GainDb),
    ];

    /// <summary>Gets the layers of a voice: a check box each.</summary>
    public static IReadOnlyList<(string Option, string Label, Func<Ample.Audio.Voice.DrumVoiceSpec, double> Level)> Layers { get; } =
        [("tone", "Tone", s => s.ToneLevel), ("noise", "Noise", s => s.NoiseLevel), ("click", "Click", s => s.ClickLevel)];

    /// <summary>The sliders of a section in a voice, with the value of an option that is not written.</summary>
    /// <param name="kind">"mode" or "metal".</param>
    /// <returns>The sliders.</returns>
    public static IReadOnlyList<(DrumVoiceKnob Knob, double Fallback)> Nested(string kind) => kind switch
    {
        "mode" => Modes,
        "metal" => Metal,
        _ => [],
    };

    /// <summary>A number as the editor writes it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string Text(double value) => (Math.Round(value, 1) + 0.0).ToString(CultureInfo.InvariantCulture);

    /// <summary>What a slider of a voice writes.</summary>
    /// <param name="spec">The voice.</param>
    /// <param name="knob">The slider.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The option and its text.</returns>
    public static (string Option, string Text) Write(Ample.Audio.Voice.DrumVoiceSpec spec, DrumVoiceKnob knob, double value)
    {
        if (knob.Option == SweepEnd) return ("cutoff", Text(spec.NoiseCutoff) + "Hz.." + Text(value) + "Hz");
        if (knob.Option == "cutoff" && spec.NoiseCutoffEnd is { } end) return ("cutoff", Text(value) + "Hz.." + Text(end) + "Hz");
        return (knob.Option, Text(value) + " " + knob.Unit);
    }

    /// <summary>What switching a layer writes: on is the level of the preset.</summary>
    /// <param name="section">The voice.</param>
    /// <param name="option">The layer.</param>
    /// <param name="on">On or off.</param>
    /// <returns>The text.</returns>
    public static string LayerText(SectionNode section, string option, bool on)
    {
        if (!on) return "0 %";
        string? name = section.Parameters.LastOrDefault(p => p.Name == "preset")?.Value.Trim();
        Ample.Audio.Voice.DrumVoiceSpec preset = name is not null && Ample.Audio.Voice.DrumVoice.Presets.TryGetValue(name, out Ample.Audio.Voice.DrumVoiceSpec? p) ? p : new();
        double level = Layers.First(l => l.Option == option).Level(preset);
        return Math.Round(100 * (level > 0 ? level : 1)).ToString(CultureInfo.InvariantCulture) + " %";
    }

    /// <summary>The number an option of a nested section has.</summary>
    /// <param name="section">The section.</param>
    /// <param name="option">The option.</param>
    /// <param name="fallback">The value when it is not written.</param>
    /// <returns>The number.</returns>
    public static double NumberOf(SectionNode section, string option, double fallback) =>
        section.Parameters.LastOrDefault(p => p.Name == option) is { } p && SectionRows.Number(p.Value) is { } number ? number : fallback;

    /// <summary>The value a path of a drum voice names, or null.</summary>
    /// <param name="node">The block.</param>
    /// <param name="path">"voice.kick.decay", or a section in the voice.</param>
    /// <returns>The value.</returns>
    public static LaunchkeyParameter? Find(BlockNode node, string path)
    {
        int dot = path.LastIndexOf('.');
        if (dot < 0) return null;
        string at = path[..dot], option = path[(dot + 1)..];
        foreach (SectionNode voice in node.Sections.Where(s => s.Kind == "voice" && s.Label is not null))
        {
            string own = "voice." + voice.Label;
            if (voice.Sections.FirstOrDefault(s => s.Path == at) is { } inner)
            {
                (DrumVoiceKnob? found, double fallback) = Nested(inner.Kind).FirstOrDefault(k => k.Knob.Option == option);
                if (found is not { } nested) return null;
                double value = NumberOf(inner, option, fallback);
                return new(KnobOf(nested, value), place =>
                {
                    string text = (Text(nested.ValueAt(place)) + " " + nested.Unit).TrimEnd();
                    return new(node.Name, path, text, text);
                });
            }

            if (own != at) continue;
            Ample.Audio.Voice.DrumVoiceSpec spec;
            try
            {
                spec = Ample.Audio.Engine.DrumVoiceRenderer.Of(voice);
            }
            catch (AmpleException)
            {
                return null;   // a voice with a value that cannot be read is left as it is, as in the editor
            }

            if (Voice.FirstOrDefault(k => k.Option == option) is { } knob)
            {
                return new(KnobOf(knob, knob.Now(spec)), place =>
                {
                    double value = knob.ValueAt(place);
                    (string name, string text) = Write(spec, knob, value);
                    return new(node.Name, own + "." + name, text, Text(value) + " " + knob.Unit);
                });
            }

            if (Layers.FirstOrDefault(l => l.Option == option) is not { Option: not null } layer) return null;
            bool on = layer.Level(spec) > 0;
            return new(new(node.Name + "\n" + path, node.Name, path, on ? 1 : 0, on ? "on" : "off"), place =>
                new(node.Name, path, LayerText(voice, option, place >= 0.5), place >= 0.5 ? "on" : "off"));
        }

        return null;

        LaunchkeyKnob KnobOf(DrumVoiceKnob knob, double value) => new(node.Name + "\n" + path, node.Name, path, knob.PlaceOf(value), (Text(value) + " " + knob.Unit).TrimEnd());
    }

    /// <summary>The range of a value of a voice, or null for a layer.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The range.</returns>
    public static ParameterRange? RangeOf(string path)
    {
        string option = path[(path.LastIndexOf('.') + 1)..];
        IEnumerable<DrumVoiceKnob> of = path.Count(c => c == '.') > 2 ? Nested(path.Split('.')[^2].StartsWith("mode", StringComparison.Ordinal) ? "mode" : "metal").Select(n => n.Knob) : Voice;
        return of.FirstOrDefault(k => k.Option == option) is { } knob ? new(knob.Min, knob.Max, knob.Unit, 1, false) : null;
    }

    private static IReadOnlyList<(DrumVoiceKnob Knob, double Fallback)> Modes { get; } =
    [
        (new("ratio", "Ratio", 0.1, 16, string.Empty, _ => 0), 1), (new("level", "Level (%)", 0, 100, "%", _ => 0), 50), (new("decay", "Decay (ms)", 0, 4000, "ms", _ => 0), 300),
    ];

    private static IReadOnlyList<(DrumVoiceKnob Knob, double Fallback)> Metal { get; } =
    [
        (new("base", "Base (Hz)", 20, 20000, "Hz", _ => 0), 350), (new("level", "Level (%)", 0, 100, "%", _ => 0), 100), (new("decay", "Decay (ms)", 0, 4000, "ms", _ => 0), 100),
        (new("highpass", "Highpass (Hz)", 20, 20000, "Hz", _ => 0), 7000), (new("bandpass", "Bandpass (Hz)", 20, 20000, "Hz", _ => 0), 10000),
        (new("bandpass-resonance", "Bandpass resonance (%)", 0, 100, "%", _ => 0), 30), (new("punch", "Punch (%)", 0, 500, "%", _ => 0), 0),
    ];
}
