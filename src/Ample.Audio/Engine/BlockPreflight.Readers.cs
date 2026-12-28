using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <content>The checks that run the readers of the build on texts the parser does not know: the options of sections, drum grids, the text of a sequence, the points of a curve.</content>
public static partial class BlockPreflight
{
    private const string RefusedToo = "The build refuses this value too.";

    // what the check reads besides: the same readers as the build, so the same words. A build does not run them, it gives the error at the block itself
    private static void CheckReaders(string? root, IReadOnlyList<BlockNode> blocks, SpecData spec, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        foreach (BlockNode block in blocks.Where(b => !b.Skipped && !IsOff(b)))
        {
            if (block.Sections.Count > 0 && spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) CheckSections(block, template, lines, found);
            if (block.Type is "drums" or "drum-voice") CheckGrids(block, lines, found);
            else if (block.Type == "sequencer") CheckSequence(root, block, lines, found);
            else if (block.Type == "curve") CheckCurve(block, lines, found);
            else if (block.Type == "fire") CheckFire(block, blocks, lines, found);
        }
    }

    private static string Plain(BlockNode block, string name) =>
        Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();

    // the build makes no sound of it, so what stands in it stops nothing
    private static bool IsOff(BlockNode block) => block.Flags.Contains("disabled") || Plain(block, "enabled") == "off";

    // the options of the sections, read into the patch the block plays with
    private static void CheckSections(BlockNode block, TemplateSpec template, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        // a value that follows a control is worked out by the engine before it is read
        if (block.ControlRefs.Count > 0 || AllSections(block.Sections).Any(s => s.Parameters.Any(p => ControlExpression.LooksLike(p.Value)))) return;
        IReadOnlyList<SectionSpec> specs = template.Sections;
        IReadOnlyList<SectionNode> sections = UnitValues.Normalize(block, specs).Sections;
        SampleMath unused = SampleMath.Legacy;   // legacy: the patch is read and thrown away, no sample is made
        try
        {
            _ = block.Type switch
            {
                "synth" => SynthPatchReader.Read(block.Name, sections, specs, 44100, 0, out _, unused, allowFollow: true),
                "sampler" => SynthPatchReader.ReadSampler(block.Name, sections, specs, unused),
                "delay" => SynthPatchReader.ReadDelay(block.Name, sections, specs, 120),
                "compressor" => SynthPatchReader.ReadCompressor(block.Name, sections, specs),
                "limiter" => SynthPatchReader.ReadLimiter(block.Name, sections, specs),
                "gate" => SynthPatchReader.ReadGate(block.Name, sections, specs),
                "eq" => SynthPatchReader.ReadEq(block.Name, sections, specs),
                "peq" => SynthPatchReader.ReadPeq(block.Name, sections, specs),
                "distortion" => SynthPatchReader.ReadDistortion(block.Name, sections, specs),
                "bitcrusher" => SynthPatchReader.ReadBitcrusher(block.Name, sections, specs),
                "chorus" => SynthPatchReader.ReadChorus(block.Name, sections, specs, 120),
                "reverb" => SynthPatchReader.ReadReverb(block.Name, sections, specs),
                "width" => SynthPatchReader.ReadWidth(block.Name, sections, specs),
                _ => (object?)null,
            };
        }
        catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5351")
        {
            found.Add(AtOption(block, ex.Message, lines));
        }
    }

    private static IEnumerable<SectionNode> AllSections(IEnumerable<SectionNode> sections) => sections.SelectMany(s => AllSections(s.Sections).Prepend(s));

    // the reader says "<block>: <section>: <option> ...": the diagnostic goes to that option, else to the section, else to the block
    private static Diagnostic AtOption(BlockNode block, string message, IReadOnlyList<string> lines)
    {
        string rest = message.StartsWith(block.Name + ": ", StringComparison.Ordinal) ? message[(block.Name.Length + 2)..] : message, about = rest;
        SectionNode? at = null;
        foreach (SectionNode section in AllSections(block.Sections))
        {
            foreach (string name in new[] { section.Path.Replace('.', ' '), section.Path, section.Label is { } l ? section.Kind + " " + l : section.Kind })
            {
                if (at is not null || !rest.StartsWith(name + ": ", StringComparison.Ordinal)) continue;
                at = section;
                about = rest[(name.Length + 2)..];
            }
        }

        Parameter? option = at?.Parameters.LastOrDefault(p => about.StartsWith(p.Name + " ", StringComparison.Ordinal))
            ?? at?.Parameters.LastOrDefault(p => p.Name == "points" && about.Contains("point", StringComparison.Ordinal));   // "the time of the point 1x:0.3 is not a number"
        if (option is not null) return At(option, lines, "AMP5351", message, RefusedToo);
        int line = at?.Line ?? block.Line, col = at?.Column ?? 0;
        return new Diagnostic("AMP5351", Severity.Error, line + 1, col + 1, col + 1 + (at?.Kind.Length ?? 1), message, RefusedToo, null, null);
    }

    // the grids of a kit; the sound of 0.1.32 leaves out what it cannot read, so it has no such error
    private static void CheckGrids(BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        if (block.Type == "drums" && DrumKits.NameOf(block) == DrumKits.Legacy) return;
        foreach (Parameter p in block.Parameters.Where(p => p.Name is "pattern" or "patterns"))
        {
            foreach ((int start, string part) in GridParts(p.Value))
            {
                try
                {
                    _ = SampledInstruments.ParseVoices(part);
                }
                catch (AmpleException ex)
                {
                    if (ex.Message.Contains(": a chance is", StringComparison.Ordinal)) continue;   // the parser says this one (AMP2105)
                    (int line, int col) = DrumPreflight.Place(p, start, lines);
                    found.Add(new Diagnostic(ex.DiagnosticCode, Severity.Error, line + 1, col + 1, col + 1 + part.Length, ex.Message, RefusedToo, null, null));
                }
            }
        }
    }

    // the voice:grid parts of a pattern with their places; the names of "patterns" (name=voice:grid / name=...) are no part
    private static IEnumerable<(int Start, string Part)> GridParts(string value)
    {
        static bool Ends(char c) => char.IsWhiteSpace(c) || c is '|' or ';' or '/' or '"';
        int at = 0;
        while (at < value.Length)
        {
            if (Ends(value[at]))
            {
                at++;
                continue;
            }

            int start = at;
            while (at < value.Length && !Ends(value[at])) at++;
            string part = value[start..at];
            int name = part.LastIndexOf('=') + 1;
            if (part.IndexOf(':', name) > name) yield return (start + name, part[name..]);
        }
    }

    // the text of a sequence: its lines, then what every channel that plays reads from its rows
    private static void CheckSequence(string? root, BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        Parameter? own = block.Parameters.LastOrDefault(p => p.Name == "sequence" && p.Value.Trim().Length > 0);
        if ((own ?? block.Parameters.LastOrDefault(p => p.Name == "file")) is not { } from || SequenceText(root, block) is not { } text) return;
        string[] rows = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        Diagnostic On(string code, Severity severity, string message, string hint, string needle, int row)
        {
            if (own is null) return At(from, lines, code, message, hint) with { Severity = severity };
            (int line, string shown) = SongLine(rows, row, from.Line, lines);
            int at = needle.Length > 0 ? shown.IndexOf(needle, StringComparison.Ordinal) : -1, start = at >= 0 ? at : shown.Length - shown.TrimStart().Length;
            int length = Math.Max(1, at >= 0 ? needle.Length : shown.Trim().Length);
            return new Diagnostic(code, severity, line + 1, start + 1, start + 1 + length, message, hint, null, null);
        }

        SequenceFile seq;
        try
        {
            seq = SequenceFile.Parse(text);
        }
        catch (AmpleException ex)
        {
            found.Add(On(ex.DiagnosticCode, Severity.Error, ex.Message, RefusedToo, string.Empty, SequenceFile.LineOfFault(ex.Message) - 1));
            return;
        }

        foreach (SequencerRenderer.TextFault fault in SequencerRenderer.FaultsOf(seq, AmpleVersions.Current))
        {
            int row = fault.Pattern is { } pattern ? RowOf(rows, fault.Channel, null, pattern)
                : fault.Channel.Length > 0 ? RowOf(rows, "channel", fault.Channel, null) : RowOf(rows, "clip", fault.Needle, null);
            found.Add(On(fault.Code, fault.Severity, fault.Message, fault.Hint.Length > 0 ? fault.Hint : RefusedToo, fault.Needle, row));
        }
    }

    // the line of a sequence that starts with these words, inside a pattern when one is named; -1 when there is none
    private static int RowOf(string[] rows, string first, string? second, string? pattern)
    {
        string within = string.Empty;
        for (int i = 0; i < rows.Length; i++)
        {
            string[] words = rows[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words[0] == "pattern") within = words[1];
            if (words.Length > 0 && words[0] == first && (second is null || (words.Length > 1 && words[1] == second)) && (pattern is null || within == pattern)) return i;
        }

        return -1;
    }

    // the line of the song that holds a line of the sequence written in it: they stand there in the same order, from the line of the block's sequence on
    private static (int Line, string Shown) SongLine(string[] rows, int row, int from, IReadOnlyList<string> lines)
    {
        string raw = row >= 0 && row < rows.Length ? rows[row].Trim() : string.Empty;
        int before = raw.Length == 0 ? 0 : rows.Take(row).Count(r => r.Trim() == raw);
        for (int i = from; raw.Length > 0 && i < lines.Count; i++)
        {
            if (lines[i].Trim() == raw && before-- == 0) return (i, lines[i]);
        }

        return (from, from < lines.Count ? lines[from] : string.Empty);
    }

    // the sequence a block plays: its own text, or its file when the project has it
    private static string? SequenceText(string? root, BlockNode block)
    {
        string text = block.Parameters.LastOrDefault(p => p.Name == "sequence")?.Value ?? string.Empty;
        if (text.Trim().Length > 0) return text;
        string file = block.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
        if (root is null || file.Length == 0) return null;
        try
        {
            string path = EngineFiles.Resolve(root, file);
            return !File.Exists(path) || new FileInfo(path).Length > 4_000_000 ? null : File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return null;   // the build says why the file cannot be read
        }
    }

    // the points of a curve block, in its own unit: whole numbers
    private static void CheckCurve(BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        if (block.Parameters.LastOrDefault(p => p.Name == "value") is not { } value || CurveUnits.ForeignIn(Plain(block, "value")).Count > 0) return;   // a foreign unit is AMP2292
        try
        {
            _ = CurveRange(block);
        }
        catch (AmpleException ex)
        {
            string hint = ControlTypes.UnitOfBlock(block) is { } unit
                ? $"Write whole numbers in {unit}, without the unit."
                : "Write whole numbers. A curve without a unit runs from 0 to 1000: 0.5 of the way up is 500.";
            found.Add(At(value, lines, ex.DiagnosticCode, ex.Message, hint));
        }
    }

    // the lowest and highest value of a curve block in thousandths, or null for one that is not auto, lfo or env
    private static (long Low, long High)? CurveRange(BlockNode curve)
    {
        string text = Plain(curve, "value");
        if (!Automation.Is(text) || RandomCurves.Is(text) || ControlBinding.Is(text)) return null;
        IReadOnlyList<(long Sample, int Value)> points = Automation.ParseSamples(text, 88200, 44100);
        long each = ControlTypes.UnitOfBlock(curve) is null ? 1 : 1000;   // as the curve is rendered
        return points.Count == 0 ? null : (points.Min(p => (long)p.Value) * each, points.Max(p => (long)p.Value) * each);
    }

    // a fire block straight behind a curve that never goes through its threshold plays no note
    private static void CheckFire(BlockNode fire, IReadOnlyList<BlockNode> blocks, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        if (fire.Froms.FirstOrDefault(f => !f.Disabled && f.Input is "in" or "input") is not { } from
            || blocks.FirstOrDefault(b => !b.Skipped && b.Name == from.Block && b.Type == "curve") is not { } curve || IsOff(curve)) return;
        string written = Plain(fire, "threshold");
        if (ControlExpression.LooksLike(written) || Automation.Is(written)) return;
        long threshold = ControlBlocks.Fixed(written, 500);
        try
        {
            if (CurveRange(curve) is not { } range) return;
            bool falling = Plain(fire, "direction") == "falling";
            if (falling ? range.High > threshold && range.Low <= threshold : range.Low < threshold && range.High >= threshold) return;
            bool plain = ControlTypes.UnitOfBlock(curve) is null;
            string Shown(long value) => (plain ? value : value / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string message = $"\"{fire.Name}\" never fires: \"{curve.Name}\" runs from {Shown(range.Low)} to {Shown(range.High)} "
                + $"and does not go through the threshold, {Shown(threshold)} on that scale.";
            string hint = plain ? "A curve without a unit runs from 0 to 1000; threshold 0.5 is 500 there." : "Move the curve or the threshold.";
            string header = fire.Line < lines.Count ? lines[fire.Line] : string.Empty;
            found.Add(fire.Parameters.LastOrDefault(p => p.Name == "threshold") is { } line
                ? At(line, lines, "AMP2297", message, hint) with { Severity = Severity.Warning }
                : new Diagnostic("AMP2297", Severity.Warning, fire.Line + 1, 1, 1 + Math.Max(1, header.Length), message, hint, null, null));
        }
        catch (AmpleException)
        {
            // the curve itself cannot be read: that is said at the curve
        }
    }
}
