using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>What a parameter becomes at a position of an encoder.</summary>
/// <param name="Block">The block that is written.</param>
/// <param name="Name">Its parameter.</param>
/// <param name="Value">The whole value as the song writes it.</param>
/// <param name="Text">What the display shows.</param>
/// <param name="SendDb">The level of a send in dB (then <paramref name="Name"/> is reverb or delay and the song edit of the sends writes it), or null.</param>
/// <param name="Lane">The lane of a send, 0 for the first.</param>
public sealed record LaunchkeyWrite(string Block, string Name, string Value, string Text, double? SendDb = null, int Lane = 0)
{
    /// <summary>Gets the one item of a list of the mixer that changes (<see cref="Lane"/> is its place), or null for a value that is written as it is.</summary>
    public string? Item { get; init; }

    /// <summary>Gets the default of an item of that list.</summary>
    public string Fallback { get; init; } = string.Empty;

    /// <summary>Gets the list as it was written, or null.</summary>
    public string? List { get; init; }
}

/// <summary>Something of the song that an encoder turns, and how.</summary>
/// <param name="Knob">What the surface shows.</param>
/// <param name="At">What is written at a position, 0 to 1.</param>
public sealed record LaunchkeyParameter(LaunchkeyKnob Knob, Func<double, LaunchkeyWrite> At);

/// <summary>
/// What the encoders of the Launchkey turn in a song (M25, LK8): the parameters of a block, the volumes and the sends of the mixer lanes. Pure. Every value it gives
/// is valid (<see cref="OptionValues"/>); a parameter that follows a curve or a control is left out, because an encoder would write one number over it.
/// </summary>
public static class LaunchkeyParameters
{
    /// <summary>The lowest volume of a lane in dB, as the mixer.</summary>
    public const double LowDb = -60;

    /// <summary>The highest volume of a lane in dB, as the mixer.</summary>
    public const double HighDb = 12;

    /// <summary>The parameters of a block: numbers that can follow a curve first, then the other numbers, then what its sections have, then the choices; each in the order of the template.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The block, or null.</param>
    /// <returns>The parameters.</returns>
    public static IReadOnlyList<LaunchkeyParameter> OfBlock(AmpleDocument? doc, SpecData spec, string? block)
    {
        if (doc?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || ComponentTemplates.For(doc, node, spec) is not { } template) return [];
        List<(int Rank, LaunchkeyParameter Parameter)> found = [];
        foreach (TemplateParameterSpec p in template.ParameterSpecs.Values)
        {
            if (!p.AffectsOutput || p.Name.EndsWith("seed", StringComparison.Ordinal) || (p.Name == "inputs" && (node.Type is "mixer" or "bus"))) continue;
            if (p.Options?.Any(o => o.Contains("legacy", StringComparison.Ordinal)) == true) continue;   // how an old song sounded: not something to play with
            if (SectionRows.IsDead(node, p.Name)) continue;   // its sections replace it: a turn would not be heard
            string? written = node.Parameters.LastOrDefault(w => w.Name == p.Name)?.Value;
            if (written is null && MixChannels.Has(node.Type) && MixChannels.Of(p.Name) is not null) continue;   // the 32 of a mixer: only what the song has
            OptionLimits limits = OptionLimits.Of(node.Type, p);
            bool curve = false;
            if (OptionValues.Judge(limits, written).State == OptionValueState.Expression)
            {
                // a curve: a turn is heard, and a take keeps it. It starts at the value the curve has at bar 1; SongKnobs asks for the place of the song
                if (CurveTargets.Find(template, p.Name) is null || CurvePlace.ValueAt(written, 1) is not { } starts) continue;
                (curve, written) = (true, starts.ToString("0.####", CultureInfo.InvariantCulture) + (p.Unit is { Length: > 0 } unit ? (unit == "%" ? unit : " " + unit) : string.Empty));
            }

            LaunchkeyParameter? made = p.Kind switch
            {
                "number" when p.Min is double lo && p.Max is double hi && hi > lo => Number(node, p, limits, written, lo, hi),
                "choice" when limits.Choices is { Count: > 1 } words => Choice(node, p, written, words),
                _ => null,
            };
            if (made is not null && curve) made = made with { Knob = made.Knob with { Title = "Curve" } };
            if (made is not null) found.Add((p.Kind == "choice" ? 3 : p.Automatable ? 0 : 1, made));
        }

        if (node.Sections.Count > 0) found.AddRange(LaunchkeySections.Of(node, template).Select(made => (2, made)));

        return [.. found.OrderBy(f => f.Rank).Select(f => f.Parameter)];
    }

    /// <summary>The volume of every lane of every mixer and bus.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The volumes.</returns>
    public static IReadOnlyList<LaunchkeyParameter> Volumes(AmpleDocument? doc, SpecData spec)
    {
        List<LaunchkeyParameter> found = [];
        foreach ((BlockNode mixer, int index, MixerLane lane) in Lanes(doc, spec))
        {
            if (SongValues.Level(mixer, index) is not { } level) continue;
            found.Add(new(level.Knob with { Key = $"volume\n{mixer.Name}\n{Text(index)}", Name = lane.Source }, norm =>
            {
                LaunchkeyWrite write = level.At(norm);
                return new(write.Block, write.Name, write.Value, write.Text);
            }));
        }

        return found;
    }

    /// <summary>The sends of every mixer lane: to the reverb for each lane, then to the delay for each lane.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The sends.</returns>
    public static IReadOnlyList<LaunchkeyParameter> Sends(AmpleDocument? doc, SpecData spec)
    {
        List<LaunchkeyParameter> found = [];
        foreach (string kind in new[] { "reverb", "delay" })
        {
            foreach ((BlockNode mixer, int index, MixerLane lane) in Lanes(doc, spec))
            {
                if (mixer.Type != "mixer" || !lane.Straight) continue;
                (string Send, double Level)? send = SendEdits.Of(doc!, lane, kind);
                if (send is { } there && Moves(doc!, there.Send)) continue;
                double db = send?.Level ?? SendEdits.OffDb;
                string name = lane.Source + " " + kind;
                LaunchkeyKnob knob = new($"send\n{mixer.Name}\n{Text(index)}\n{kind}", mixer.Name, name, (db - SendEdits.OffDb) / -SendEdits.OffDb, SendText(db));
                found.Add(new(knob, norm =>
                {
                    double level = Math.Round(SendEdits.OffDb * (1 - Math.Clamp(norm, 0, 1)), MidpointRounding.AwayFromZero) + 0.0;
                    return new(mixer.Name, kind, Text(level), SendText(level), level, index);
                }));
            }
        }

        return found;
    }

    /// <summary>Whether a control turns a parameter by the same ratio everywhere: a frequency, a time.</summary>
    /// <param name="lo">The lowest value.</param>
    /// <param name="hi">The highest value.</param>
    /// <returns>True for a wide range above 0.</returns>
    internal static bool IsLog(double lo, double hi) => lo > 0 && hi / lo >= 50;

    private static LaunchkeyParameter Number(BlockNode node, TemplateParameterSpec p, OptionLimits limits, string? written, double lo, double hi)
    {
        int decimals = EffectPanels.Decimals(node.Type, p.Name, p.Unit ?? string.Empty, lo, p.Step);
        bool log = IsLog(lo, hi);
        double now = OptionValues.Judge(limits, written).Number ?? OptionValues.Judge(limits, p.Default).Number ?? lo;
        LaunchkeyWrite At(double norm)
        {
            double value = EffectMath.Denormalize(Math.Clamp(norm, 0, 1), lo, hi, log);
            string text = EffectPanels.ValidWritten(limits, value, decimals);
            return new(node.Name, p.Name, text, text);
        }

        string shown = OptionValues.Judge(limits, written).State == OptionValueState.Valid && !string.IsNullOrWhiteSpace(written)
            ? written.Trim().Trim('"') : EffectPanels.ValidWritten(limits, now, decimals);
        return new(new(Key(node, p), node.Name, p.Label, Math.Clamp(EffectMath.Normalize(Math.Clamp(now, lo, hi), lo, hi, log), 0, 1), shown), At);
    }

    private static LaunchkeyParameter Choice(BlockNode node, TemplateParameterSpec p, string? written, IReadOnlyList<string> words)
    {
        string now = (written ?? p.Default).Trim().Trim('"');
        int index = Math.Max(0, words.ToList().IndexOf(now));
        LaunchkeyWrite At(double norm)
        {
            string word = words[(int)Math.Floor((Math.Clamp(norm, 0, 1) * (words.Count - 1)) + 0.5)];
            return new(node.Name, p.Name, word.Any(char.IsWhiteSpace) ? "\"" + word + "\"" : word, word);
        }

        return new(new(Key(node, p), node.Name, p.Label, index / (double)(words.Count - 1), now), At);
    }

    private static IEnumerable<(BlockNode Mixer, int Index, MixerLane Lane)> Lanes(AmpleDocument? doc, SpecData spec)
    {
        if (doc is null) yield break;
        foreach (BlockNode mixer in doc.Blocks.Where(b => b.Type is "mixer" or "bus"))
        {
            foreach (int index in mixer.Froms.Where(f => !f.Disabled).Select(f => LaneLevels.LaneOf(f.Input)).Where(i => i >= 0).Distinct().Order())
            {
                if (MixerLane.Of(doc, spec, mixer.Name, index) is { } lane) yield return (mixer, index, lane);
            }
        }
    }

    // a curve or a control moves the level of a send: nobody can turn it
    private static bool Moves(AmpleDocument doc, string send) =>
        MixChannels.FirstOfCurve(SendEdits.LevelText(doc, send)) is not null || doc.Blocks.FirstOrDefault(b => b.Name == send) is { } block && MixChannels.Steered(block, "level1");

    private static string Key(BlockNode node, TemplateParameterSpec p) => "parameter\n" + node.Name + "\n" + p.Name;

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Tenth(double db) => (Math.Round(db, 1, MidpointRounding.AwayFromZero) + 0.0).ToString("0.#", CultureInfo.InvariantCulture);

    private static string Db(double db) => Tenth(db) + " dB";

    private static string SendText(double db) => db <= SendEdits.OffDb ? "Off" : Db(db);
}
