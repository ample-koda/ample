using System.Globalization;

namespace Ample.Language;

/// <summary>
/// Turns a synth without sections into one with sections (issue 8): the same wave, envelope, detune and low pass, written as <c>osc</c>,
/// <c>filter</c>, <c>amp</c> and <c>voice</c> with the values that come
/// as near as the two engines allow. The sound can change a little; what cannot be the same is said (<see cref="Differs"/>).
/// </summary>
public static class SynthSectionEdits
{
    // the flat values that sections replace; gain, ties, channels and math stay as they are
    private static readonly string[] Replaced = ["wave", "attack", "decay", "sustain", "release", "detune", "cutoff"];

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("synth.sections", (text, op, ctx) => Make(text, ctx, op.Text("block"))),
    ];

    /// <summary>Whether a block can be turned: a synth without sections.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it can.</returns>
    public static bool Can(BlockNode? block) => block is { Type: "synth", Sections.Count: 0, CloseLine: >= 0 };

    /// <summary>What will not sound the same, in sentences for the person; the list is empty when only rounding differs.</summary>
    /// <param name="block">The synth.</param>
    /// <returns>The sentences.</returns>
    public static IReadOnlyList<string> Differs(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        List<string> said = [];
        if (Word(block, "wave") == "noise") said.Add("The noise becomes white noise: it no longer follows the pitch of the note, and a low cutoff makes it softer.");
        string[] moving = [.. Replaced.Where(p => p is not ("wave" or "cutoff") && MixChannels.FirstOfCurve(Written(block, p)) is not null)];
        if (moving.Length > 0) said.Add($"{string.Join(", ", moving)} {(moving.Length == 1 ? "follows a curve: it keeps" : "follow a curve: they keep")} the first value of it.");
        if (MixChannels.FirstOfCurve(Written(block, "gain")) is not null) said.Add("gain follows a curve, and a synth with sections reads one number: put a Volume block behind it for the curve.");
        return said;
    }

    /// <summary>The question before the change: what happens, and what will not be the same.</summary>
    /// <param name="block">The synth.</param>
    /// <returns>The sentences.</returns>
    public static IReadOnlyList<string> Question(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return
        [
            // long-lines-ok: one text, as the web says it (web/lib/synth-sections.mjs; a test compares them)
            $"{block.Name} becomes a synth with sections. The sound can change a little. Undo brings the plain synth back.",
            .. Differs(block),
        ];
    }

    /// <summary>The same change as an action in the source, for the editors that have no window for a synth (Lite); it always asks.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="doc">The parse of the song.</param>
    /// <param name="block">The block on the line.</param>
    /// <returns>The action, or null when the block cannot be turned.</returns>
    public static LineAction? Action(string text, SongEditContext context, AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(text);
        if (!Can(block) || Make(text, context, block.Name) is not { Ok: true, Text: { } made }) return null;
        string[] now = made.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int close = block.CloseLine + now.Length - text.Split('\n').Length;   // nothing outside the block changes
        return new LineAction("synth.sections", "Make it a synth with sections…", block.Line, block.CloseLine, now[block.Line..(close + 1)])
        {
            Items = int.MaxValue,
            Question = string.Join(' ', Question(block))
        };
    }

    /// <summary>Turns a synth into one with sections: one step of Undo.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The synth.</param>
    /// <returns>The result; the block stays chosen.</returns>
    public static SongEditResult Make(string text, SongEditContext context, string block)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return SongEditResult.Refuse($"There is no block named \"{block}\".");
        if (node.Type != "synth") return SongEditResult.Refuse($"{block} is no synth.");
        if (node.Sections.Count > 0) return SongEditResult.Refuse($"{block} has sections already.");
        if (node.CloseLine < 0) return SongEditResult.Refuse($"Block \"{block}\" is not closed.");
        TemplateSpec? template = steps.Spec.Templates.GetValueOrDefault("synth");
        IReadOnlyList<string> sections = SectionsOf(node, name => template?.Parameters.GetValueOrDefault(name) ?? string.Empty);
        foreach (string name in Replaced)
        {
            if (node.Parameters.Any(p => p.Name == name)) steps.Do(doc => WithItsLine(doc, Edits.RemoveParameter(doc, block, name)));
        }

        if (node.Parameters.FirstOrDefault(p => p.Name == "gain") is { } gain && MixChannels.FirstOfCurve(gain.Value) is { } first) steps.Do(doc =>
            Edits.SetParameter(doc, block, "gain", first + " dB"));
        steps.Do(doc => Inserted(doc, doc.Blocks.First(b => b.Name == block), sections));
        if (steps.Error is null
            && steps.Doc.Diagnostics.Any(d => d.Code == "AMP1124")) return SongEditResult.Refuse($"{block} or its song is of a version that takes no sections: bring it to the newest version first.");
        return steps.Result(SongSelection.Block(block));
    }

    /// <summary>The sections that sound as the flat values of a synth.</summary>
    /// <param name="block">The synth.</param>
    /// <param name="standard">Gives the default of a flat parameter.</param>
    /// <returns>One line per section.</returns>
    public static IReadOnlyList<string> SectionsOf(BlockNode block, Func<string, string> standard)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(standard);
        string Text(string name) => Written(block, name) is { Length: > 0 } own ? own : standard(name);
        double Number(string name, double fallback, string unit) => CurveTargets.PlainNumber(MixChannels.FirstOfCurve(Text(name)) ?? Text(name), unit) ?? fallback;
        string wave = Word(Text("wave"));
        double detune = Math.Clamp(Number("detune", 0, string.Empty), 0, 50);
        // the plain synth: a square at 20000 of 32768; its sine and triangle start downwards; two detuned waves are added and halved; no wave is band-limited
        // the noise of the plain synth jumps between two levels; white noise lies evenly between them, which is 1.73 times as soft
        double level = wave switch { "square" => 20 * Math.Log10(20000 / 32768.0), "noise" => 20 * Math.Log10(20000 / 32768.0 * Math.Sqrt(3)), _ => 0 };
        bool two = detune > 0 && wave != "noise";
        if (two) level += 20 * Math.Log10(0.5);
        string shape = wave == "noise" ? "white" : wave is "sine" or "triangle" or "square" ? wave : "saw", turned = shape is "sine" or "triangle" ? "  invert on" : string.Empty;
        string loud = Math.Abs(level) > 0.0005 ? $"  level {Plain(level, 3)} dB" : string.Empty, quality = wave == "noise" ? string.Empty : "  quality draft";
        List<string> made = [$"osc 1 {{ wave {shape}{quality}{turned}{loud} }}"];
        if (two) made.Add($"osc 2 {{ wave {shape}{quality}{turned}{loud}  fine {Plain(detune, 2)} }}");
        string cutoff = Text("cutoff");
        if (MixChannels.FirstOfCurve(cutoff) is not null) made.Add($"filter 1 {{ type lowpass  model clean  slope 6  cutoff {cutoff} }}");
        else if (Number("cutoff", 8000, "Hz") is < 19000 and var hz) made.Add($"filter 1 {{ type lowpass  model clean  slope 6  cutoff {Plain(CutoffOf(hz, 44100), 1)} Hz }}");
        made.Add($"amp {{ attack {Plain(Number("attack", 10, "ms"), 2)} ms  decay {Plain(Number("decay", 200, "ms"), 2)} ms"
            + $"  sustain {Plain(Number("sustain", 70, "%"), 2)} %  release {Plain(Number("release", 250, "ms"), 2)} ms"
            + "  attack-curve linear  decay-curve linear  release-curve linear }");
        made.Add("voice { voices 64 }");   // the plain synth never steals a voice; 16 is the number without this line
        return made;
    }

    /// <summary>
    /// The cutoff that the low pass of the sections needs to be 3 dB down where the one-pole filter of the plain synth is: that one moves by x / (1 +
    /// x) of the way in every sample with x = 2 pi fc / rate,
    /// which lands lower than the number says, the more so the higher it is.
    /// </summary>
    /// <param name="hertz">The cutoff of the plain synth.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <returns>The cutoff in hertz.</returns>
    public static double CutoffOf(double hertz, double rate)
    {
        double x = 2 * Math.PI * hertz / rate, cosine = 1 - (x * x / (2 * (1 + x)));
        return Math.Clamp(cosine <= -1 ? 20000 : Math.Acos(cosine) * rate / (2 * Math.PI), 20, 20000);
    }

    private static string? Written(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim();

    private static string Word(BlockNode block, string name) => Word(Written(block, name));

    private static string Word(string? text) => (text ?? string.Empty).Trim().Trim('"').Trim();

    private static string Plain(double value, int decimals) => Math.Round(value, decimals).ToString("0.####", CultureInfo.InvariantCulture);

    // after the last option of the block, in the indent of its lines; a block on one line gets its sections before the brace
    private static EditResult Inserted(AmpleDocument doc, BlockNode block, IReadOnlyList<string> sections)
    {
        if (block.CloseLine == block.Line)
        {
            int brace = doc.Lines[block.CloseLine].LastIndexOf('}');
            return brace < 0 ? EditResult.Refuse($"Block \"{block.Name}\" is not closed.")
                : EditResult.Of(new TextEdit(block.CloseLine + 1, brace + 1, block.CloseLine + 1, brace + 1, "\n" + string.Concat(sections.Select(s => "  " + s + "\n"))));
        }

        int after = block.Parameters.Count > 0 ? block.Parameters.Max(p => p.EndLine) : block.Line;
        string indent = new(' ', doc.Lines[block.Line].Length - doc.Lines[block.Line].TrimStart().Length + 2);
        return EditResult.Of(new TextEdit(after + 2, 1, after + 2, 1, string.Concat(sections.Select(s => indent + s + "\n"))));
    }

    // an option that is taken away with the line it had to itself, so that no empty line stays
    private static EditResult WithItsLine(AmpleDocument doc, EditResult removed) =>
        removed is { Ok: true, Edits: [{ StartCol: 1, NewText: "" } e] } && e.EndLine == e.StartLine && e.EndCol > doc.Lines[e.StartLine - 1].Length
            ? EditResult.Of(new TextEdit(e.StartLine, 1, e.StartLine + 1, 1, string.Empty))
            : removed;
}
