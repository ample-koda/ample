using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>
/// The <c>lfo(...)</c> values that the build refuses (AMP5371), said by <c>ample check</c> and the editors (#3293). There is no second rule here for which setting reads a curve and
/// when: a block with a value that <see cref="Automation"/> cannot read is given to its own renderer for one bar, with silence and at most one
/// note, and what that refuses is the answer.
/// So a value the build never reads (a setting that follows no curve, a filter that is off) stays without an error.
/// </summary>
internal static class CurvePreflight
{
    private const int Rate = 44100;
    private const string Code = "AMP5371";

    // they read or start something outside the song before they come to their curves
    private static readonly HashSet<string> Outside = new(StringComparer.Ordinal) { "import-audio", "import-amplet", "ambience", "acestep", "variants" };

    private static readonly Dictionary<string, IBlockRenderer> Renderers = BuiltInRenderers.All.ToDictionary(r => r.BlockType, StringComparer.Ordinal);

    /// <summary>Checks a song.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="doc">The song as it was read.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="token">Ends the check.</param>
    /// <returns>An error for a block that leads to the master (the song cannot be built), an information for a block that nothing hears.</returns>
    public static IReadOnlyList<Diagnostic> Check(string projectRoot, AmpleDocument doc, SpecData spec, CancellationToken token)
    {
        ILookup<string, Parameter> suspects = doc.Blocks.Where(b => !b.Skipped)
            .SelectMany(b => Values(b).Where(p => Malformed(p) && !SaidAlready(b, p)).Select(p => (b.Name, p)))
            .ToLookup(x => x.Name, x => x.p, StringComparer.Ordinal);
        if (suspects.Count == 0) return [];
        List<Diagnostic> found = [];
        Reach reach = new(doc);
        AmpleDocument played = AmpleVersions.ForBuild(doc);
        foreach (BlockNode block in played.Blocks.Where(b => !b.Skipped && reach.Renders(b.Name)))
        {
            token.ThrowIfCancellationRequested();
            Try(block, [.. suspects[block.Name]], null);
            // the curves of a clip are read by the block that plays its notes
            if (ClipOf(played, block) is { } clip) Try(block, [.. suspects[clip.Name]], clip);
        }

        return [.. found.DistinctBy(d => (d.Line, d.Col, d.EndCol)).OrderBy(d => d.Line)];

        void Try(BlockNode block, List<Parameter> values, BlockNode? clip)
        {
            if (values.Count == 0) return;
            // some blocks read a curve for a stereo input only (width); what the input is, only a build knows, so what is refused there alone is said and stops nothing
            bool stereo = false;
            string? first = Refusal(projectRoot, played, spec, block, clip, stereo, token);
            if (first is null) first = Refusal(projectRoot, played, spec, block, clip, stereo = true, token);
            if (first is null) return;
            foreach (Parameter p in values)
            {
                // with more than one of them each is judged alone: the renderer stops at the first
                string? why = values.Count == 1 ? first
                    : Refusal(projectRoot, played, spec, clip is null ? Without(block, values, p) : block, clip is null ? null : Without(clip, values, p), stereo, token);
                if (why is null || !why.Contains(Text(p), StringComparison.Ordinal)) continue;
                string line = p.Line < doc.Lines.Count ? doc.Lines[p.Line] : string.Empty;
                int col = Math.Max(0, line.LastIndexOf(Text(p), StringComparison.Ordinal));
                (Severity severity, string hint) = !reach.Heard(block.Name) ? (Severity.Info, "The build refuses this block; nothing that is heard needs it.")
                    : stereo ? (Severity.Info, "The build refuses this value when the sound that comes in is stereo.")
                    : (Severity.Error, "The build refuses this value too.");
                found.Add(new Diagnostic(Code, severity, p.Line + 1, col + 1, col + 1 + Text(p).Length, why, hint, null, null));
            }
        }
    }

    // the words of the build about a value of the block, or null when it renders or fails on something else
    private static string? Refusal(string projectRoot, AmpleDocument doc, SpecData spec, BlockNode block, BlockNode? clip, bool stereo, CancellationToken token)
    {
        if (Outside.Contains(block.Type) || !Renderers.TryGetValue(block.Type, out IBlockRenderer? renderer) || !spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) return null;
        try
        {
            byte[] notes = NotesOf(projectRoot, doc, spec, clip ?? ClipOf(doc, block), token);
            RenderRequest request = Request(projectRoot, doc, block, template, 1, notes, stereo);
            BuildEngine.CheckCurves(request, token);
            if (GainCurve.Has(request.Block))
            {
                _ = GainCurve.Settle(request.Block, template, request.SamplesPerBar, Rate, 1, 1);
                request = request with { Block = GainCurve.Without(request.Block) };
            }

            _ = Render(renderer, request, token);
            return null;
        }
        catch (AmpleException e) when (e.DiagnosticCode == Code)
        {
            return e.Message;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;   // it fails on something else (a file that is not there, an input this check does not make): the build says that, this check has nothing to say
        }
    }

    private static BlockNode? ClipOf(AmpleDocument doc, BlockNode block) =>
        block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "notes") is { } from ? doc.Blocks.FirstOrDefault(c => c.Name == from.Block && c.Type == "midi-clip") : null;

    // the notes of the clip with its first note only, put in the first bar: some values are read when a note begins, and a clip without a note reads none of them
    private static byte[] NotesOf(string projectRoot, AmpleDocument doc, SpecData spec, BlockNode? clip, CancellationToken token)
    {
        byte[] none = "{\"ppq\":960,\"notes\":[]}"u8.ToArray();
        if (clip is null) return none;
        try
        {
            int bars = BuildEngine.EffectiveBars(clip, doc, BuildFiles.None, spec);
            JsonNode made = JsonNode.Parse(Render(Renderers[clip.Type], Request(projectRoot, doc, clip, spec.Templates[clip.Type], bars, none, false), token)[0].Data)!;
            JsonArray notes = made["notes"]!.AsArray();
            while (notes.Count > 1) notes.RemoveAt(notes.Count - 1);
            if (notes.Count == 1) notes[0]!["bar"] = 1;
            return JsonSerializer.SerializeToUtf8Bytes(made);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return none;   // the notes of a pipeline that only a build works out: the values that are read without a note are still judged
        }
    }

    private static IReadOnlyList<RenderOutput> Render(IBlockRenderer renderer, RenderRequest request, CancellationToken token) =>
        Task.Run(async () => await renderer.RenderAsync(request, token).ConfigureAwait(false), token).GetAwaiter().GetResult();

    private static RenderRequest Request(string projectRoot, AmpleDocument doc, BlockNode block, TemplateSpec template, int bars, byte[] notes, bool stereo)
    {
        int bar = SongClock.Of(doc.Project, Rate).BarFrames(1);
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal);
        foreach (PortSpec port in template.Inputs.Where(p => p.Type is "audio" or "midi" && block.Froms.Any(f => !f.Disabled && f.Input == p.Name)))
        {
            inputs[port.Name] = port.Type != "audio" ? notes : stereo ? StereoWav.Encode(new StereoBuffer(new short[bar], new short[bar]), Rate) : Wav.Encode(new short[bar], Rate);
        }

        return new RenderRequest(UnitValues.Normalize(block, template.Sections), template, Rate, bar, 1, bars, Enumerable.Range(1, bars).ToHashSet(), inputs, 0, projectRoot)
        {
            // song-clock-ok: this renders from bar 1, with silent inputs of one bar
            BeatsPerBar = doc.Project?.BeatsPerBar ?? 4.0,
            AmpleVersion = AmpleVersions.Of(doc.Project),
            FloatTakes = doc.Project?.FloatTakes == true,
            FloatAll = doc.Project?.FloatAll == true,
            Blocks = block.Type is "drums" or "drum-voice" ? DrumKitSources.VoiceBlocks(doc.Blocks) : null,
        };
    }

    private static IEnumerable<Parameter> Values(BlockNode block) => block.Parameters.Concat(block.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters)).Distinct();

    private static string Text(Parameter p) => Comments.WithoutTrailing(p.Value).Trim().Trim('"').Trim();

    // a unit in a curve of the block itself has its own error (AMP2292); that check does not look in the sections
    private static bool SaidAlready(BlockNode block, Parameter p) => block.Parameters.Contains(p) && CurveUnits.ForeignIn(Text(p)).Count > 0;

    // an lfo that no reader of the build can read: the widest reading (values with two decimals) refuses it
    private static bool Malformed(Parameter p)
    {
        string text = Text(p);
        if (!text.StartsWith("lfo(", StringComparison.Ordinal) || !text.EndsWith(')') || ControlBinding.Is(text)) return false;
        try
        {
            _ = Automation.Parse(text, 100);
            return false;
        }
        catch (AmpleException)
        {
            return true;
        }
    }

    // the block without the other refused values
    private static BlockNode Without(BlockNode block, List<Parameter> values, Parameter kept)
    {
        bool Stays(Parameter p) => p.Line == kept.Line && p.Name == kept.Name || !values.Any(v => v.Line == p.Line && v.Name == p.Name);
        SectionNode Copy(SectionNode s)
        {
            SectionNode copy = new() { Kind = s.Kind, Label = s.Label, Path = s.Path, Line = s.Line };
            copy.Parameters.AddRange(s.Parameters.Where(Stays));
            copy.Sections.AddRange(s.Sections.Select(Copy));
            return copy;
        }

        BlockNode made = block.CopyHeader([.. block.Sections.Select(Copy)]);
        made.Parts.AddRange(block.Parts);
        made.Flags.AddRange(block.Flags);
        made.Froms.AddRange(block.Froms);
        made.ControlRefs.AddRange(block.ControlRefs);
        made.Parameters.AddRange(block.Parameters.Where(Stays));
        return made;
    }

    // which blocks a build renders and which of them the master needs; careful to the side of "not", because an error stops a song
    private sealed class Reach
    {
        private readonly Dictionary<string, BlockNode> blocks;
        private readonly Dictionary<string, bool> renders = new(StringComparer.Ordinal);
        private readonly HashSet<string> heard = new(StringComparer.Ordinal);

        public Reach(AmpleDocument doc)
        {
            blocks = doc.Blocks.Where(b => !b.Skipped).GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            Stack<BlockNode> todo = new(blocks.Values.Where(b => b.Type == "master" && Renders(b.Name)));
            while (todo.TryPop(out BlockNode? block))
            {
                if (!heard.Add(block.Name)) continue;
                foreach (FromLine from in block.Froms.Where(f => !f.Disabled && Renders(f.Block))) todo.Push(blocks[from.Block]);
            }
        }

        public bool Heard(string name) => heard.Contains(name);

        // not switched off, not frozen (that plays its old take), and with its inputs: a sum needs one of them, every other block all
        public bool Renders(string name)
        {
            if (renders.TryGetValue(name, out bool known)) return known;
            renders[name] = false;   // a circle of blocks renders nothing
            if (!blocks.TryGetValue(name, out BlockNode? block) || block.Flags.Contains("disabled") || block.Flags.Contains("bake")) return false;
            bool sum = block.Type is "mixer" or "bus";
            return renders[name] = block.Froms.Count == 0 || (sum ? block.Froms.Any(f => !f.Disabled && Renders(f.Block)) : block.Froms.All(f => !f.Disabled && Renders(f.Block)));
        }
    }
}
