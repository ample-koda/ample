using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>A bake or detach that cannot be done; the code is the diagnostic code the caller reports.</summary>
/// <param name="code">The diagnostic code.</param>
/// <param name="message">The message.</param>
public sealed class NoteBakeException(string code, string message) : Exception(message)
{
    /// <summary>Gets the diagnostic code.</summary>
    public string Code { get; } = code;
}

/// <summary>The result of a bake or a detach: the new text of the song and, when the notes were put in a file, that file.</summary>
/// <param name="Text">The new song text.</param>
/// <param name="FilePath">The project-relative file the notes were written for, or null.</param>
/// <param name="FileContent">The content of that file, or null.</param>
/// <param name="Notes">The number of notes stored.</param>
/// <param name="Stage">The name of the stage (empty for a detach).</param>
/// <param name="NotesHash">The signature of the stored notes (empty for a detach).</param>
/// <param name="InputHash">The recipe hash of the stage (empty for a detach).</param>
public sealed record BakeOutcome(string Text, string? FilePath, string? FileContent, int Notes, string Stage, string NotesHash, string InputHash);

/// <summary>
/// The bake of a note pipeline (docs/language/12-note-pipelines.md section 6): the notes of a pipeline up to a <c>bake</c> stage are stored in that stage with the hash of what they were made from and
/// their own signature, inline or in a file. Pure text work: the caller writes the text (and the file) in one journaled step, so a failure leaves the song as it was.
/// </summary>
public static class NoteBake
{
    private const int LineWidth = 96;

    /// <summary>Bakes the pipeline of a clip up to a stage.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language spec.</param>
    /// <param name="block">The midi-clip block.</param>
    /// <param name="stage">The stage to bake, or null for the last one (a stage called <c>baked</c> is added when there is none).</param>
    /// <param name="filePath">A project-relative file to keep the notes in, or null to keep them in the stage.</param>
    /// <param name="options">The options of the project (its capabilities, its files, its MIDI files and the note limit); the host takes them from its factory.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The outcome.</returns>
    public static BakeOutcome Bake(string songText, SpecData spec, string block, string? stage, string? filePath, ParseOptions options, CancellationToken cancellation = default) =>
        OverLines(songText, spec, text => BakeLines(text, spec, block, stage, filePath, options, cancellation));

    private static BakeOutcome BakeLines(string songText, SpecData spec, string block, string? stage, string? filePath, ParseOptions options, CancellationToken cancellation)
    {
        bool crlf = songText.Contains("\r\n", StringComparison.Ordinal);
        string text = songText.Replace("\r\n", "\n", StringComparison.Ordinal);
        (_, Parameter p) = Find(text, spec, block, options, out AmpleDocument doc);
        List<PipeIssue> issues = [];
        IReadOnlyList<BakeStage> stages = NotePipeline.Stages(p.Value, issues);
        if (issues.Count > 0) throw new NoteBakeException("AMP1111", issues[0].Message + ".");
        string name = stage ?? (stages.Count > 0 ? stages[^1].Name : "baked");
        if (stages.All(s => s.Name != name))
        {
            string indent = Indent(doc, p, p.Value.Length);
            string added = p.Value.TrimEnd() + "\n" + indent + "  |> bake " + name;
            text = Replace(text, doc, p, added);
            (_, p) = Find(text, spec, block, options, out doc);
            stages = NotePipeline.Stages(p.Value, issues);
        }

        string tempo = (doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);
        IReadOnlyDictionary<string, FlowEntry> flow = NoteFlow.Analyze(
            doc.Blocks, tempo, options.NoteLimit, options.ReadFile, block, name, options.MidiSource, doc.Project?.MasterSeed ?? 0, cancellation,
            doc.HelperTable, LangLimits.From(doc.Settings), null, doc.CapabilityPolicy, null, null, doc.Project?.BeatsPerBar ?? 4.0,
                version: AmpleVersions.Of(doc), bars: b => ClipBars.Of(doc.Project, b));
        FlowEntry entry = flow[block];
        if (entry.Result.Errors.Count > 0) throw new NoteBakeException("AMP2024", entry.Result.Errors[0].Message + ".");
        PipeValue value = entry.Stopped ?? throw new NoteBakeException("AMP2034", $"The stage \"{name}\" was not reached.");
        BakeStage target = stages.First(s => s.Name == name);
        // the notes are written as a bar and a beat in the bars the flow reads them in: those of the clip where the language works out the notes with the meter (HelperBars), and in a
        // pipeline of steps alone from ample 4; older songs wrote 4/4 bars
        BlockNode clip = doc.Blocks.First(b => b.Name == block);
        int version = AmpleVersions.Of(doc);
        bool inMeter = doc.HelperTable.WorksOut(p.Value) ? HelperBars.InMeter(clip, version) : version >= AmpleVersions.HelperBarsMeterFrom;
        using IDisposable meter = inMeter ? NotePipeline.UseMeter(ClipBars.Of(doc.Project, clip)) : NotePipeline.UseMeter(4m);
        string notes = NotePipeline.WriteNotes(value.Events);
        string notesHash = NotePipeline.NotesHash(value);
        string input = entry.StoppedInputHash ?? string.Empty;
        bool barsAreFour = (doc.Project?.BeatsPerBar ?? 4.0) == 4.0 && !SongPlaces.Changes(doc.Project);   // song-clock-ok: the next part asks the changes
        string body = StageText(name, target.Strict, input, notesHash, NoteFlow.SpanText(value.Span, barsAreFour), filePath is null ? notes : null, filePath, Indent(doc, p, target.Start));
        string newValue = p.Value[..target.Start] + body + p.Value[target.End..];
        string result = Replace(text, doc, p, newValue);
        return new BakeOutcome(crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result, filePath, filePath is null ? null : notes + "\n", value.Events.Count, name, notesHash, input);
    }

    /// <summary>Turns the pipeline of a clip into plain notes (what it makes now), the way to go back to an ordinary clip.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language spec.</param>
    /// <param name="block">The midi-clip block.</param>
    /// <param name="options">The options of the project (its capabilities, its files, its MIDI files and the note limit); the host takes them from its factory.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The outcome.</returns>
    public static BakeOutcome Detach(string songText, SpecData spec, string block, ParseOptions options, CancellationToken cancellation = default) =>
        OverLines(songText, spec, text => DetachLines(text, spec, block, options, cancellation));

    private static BakeOutcome DetachLines(string songText, SpecData spec, string block, ParseOptions options, CancellationToken cancellation)
    {
        bool crlf = songText.Contains("\r\n", StringComparison.Ordinal);
        string text = songText.Replace("\r\n", "\n", StringComparison.Ordinal);
        (_, Parameter p) = Find(text, spec, block, options, out AmpleDocument doc);
        string tempo = (doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);
        FlowEntry entry = NoteFlow.Analyze(doc.Blocks, tempo, options.NoteLimit, options.ReadFile, null, null, options.MidiSource, doc.Project?.MasterSeed ?? 0, cancellation,
            doc.HelperTable, LangLimits.From(doc.Settings), null, doc.CapabilityPolicy, null, null, doc.Project?.BeatsPerBar ?? 4.0,
                version: AmpleVersions.Of(doc), bars: b => ClipBars.Of(doc.Project, b))[block];
        if (entry.Result.Notes is null) throw new NoteBakeException("AMP2024", (entry.Result.Errors.FirstOrDefault()?.Message ?? "The notes could not be worked out") + ".");
        // the loop line stays, so the plain notes are the part once (the looped notes under the same loop would play it twice over)
        string result = Replace(text, doc, p, (entry.Unlooped ?? entry.Result).Notes ?? entry.Result.Notes);
        return new BakeOutcome(crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result, null, null, entry.Result.Value!.Events.Count, string.Empty, string.Empty, string.Empty);
    }

    /// <summary>
    /// The source note of every note of a clip whose notes are a chain (note-origin plan, step 3): where it starts and how long it is (micro-beats),
    /// its pitch and its origin (null for a note an operator made).
    /// Empty for a clip whose notes are not a pipeline, and when the chain cannot be worked out.
    /// </summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language specification.</param>
    /// <param name="block">The name of the clip.</param>
    /// <param name="options">The options of the project (its capabilities, its files, its MIDI files and the note limit); the host takes them from its factory.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The notes with their origin, in the order of the chain's result.</returns>
    public static IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)> Origins(
        string songText, SpecData spec, string block, ParseOptions options, CancellationToken cancellation = default)
    {
        return OriginsOf(songText, spec, [block], options, cancellation).TryGetValue(block, out IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)>? found) ? found : [];
    }

    /// <summary>The same for several clips of a song, which is read and worked out once for all of them.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language specification.</param>
    /// <param name="blocks">The names of the clips.</param>
    /// <param name="options">The options of the project (its capabilities, its files, its MIDI files and the note limit); the host takes them from its factory.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The notes by clip; a clip whose notes are not a pipeline or cannot be worked out is left out.</returns>
    public static IReadOnlyDictionary<string, IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)>> OriginsOf(
        string songText, SpecData spec, IReadOnlyCollection<string> blocks, ParseOptions options, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        Dictionary<string, IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)>> found = new(StringComparer.Ordinal);
        if (blocks.Count == 0) return found;
        AmpleDocument doc = Parser.Parse(songText.Replace("\r\n", "\n", StringComparison.Ordinal), spec, options);
        string[] wanted = [.. blocks.Distinct(StringComparer.Ordinal).Where(name => IsPipelineClip(doc, name))];
        if (wanted.Length == 0) return found;
        string tempo = (doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);
        IReadOnlyDictionary<string, FlowEntry> flow = NoteFlow.Analyze(
            doc.Blocks, tempo, options.NoteLimit, options.ReadFile, null, null, options.MidiSource, doc.Project?.MasterSeed ?? 0, cancellation,
            doc.HelperTable, LangLimits.From(doc.Settings), null, doc.CapabilityPolicy, null, null, doc.Project?.BeatsPerBar ?? 4.0, version: AmpleVersions.Of(doc),
            bars: b => ClipBars.Of(doc.Project, b));
        foreach (string name in wanted)
        {
            if (flow.TryGetValue(name, out FlowEntry? entry) && entry.Result.Value is { } value) found[name] = [.. value.Events.Select(n => (n.At, n.Len, n.Pitch, n.Origin))];
        }

        return found;
    }

    private static bool IsPipelineClip(AmpleDocument doc, string name) =>
        doc.Blocks.FirstOrDefault(b => b.Type == "midi-clip" && b.Name == name)?.Parameters.FirstOrDefault(p => p.Name == "notes") is { } notes
        && NotePipeline.IsExpression(notes.Value);

    /// <summary>
    /// What a clip whose notes are a pipeline makes (NT18): the notes text and, for every written note of it in the order of the text, the step that made or last
    /// moved it (<see cref="PipeResult.NoteSteps"/>, empty where no step says anything). Null when the notes are not a pipeline or have errors.
    /// </summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language specification.</param>
    /// <param name="block">The name of the clip.</param>
    /// <param name="options">The options of the project (its capabilities, its files, its MIDI files and the note limit); the host takes them from its factory.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The notes text and the steps, or null.</returns>
    public static (string Text, IReadOnlyList<string> Steps)? Made(
        string songText, SpecData spec, string block, ParseOptions options, CancellationToken cancellation = default)
    {
        try
        {
            _ = Find(songText.Replace("\r\n", "\n", StringComparison.Ordinal), spec, block, options, out AmpleDocument doc);
            FlowEntry entry = Entries(doc, options, cancellation)[block];
            return entry.IsExpression && entry.Result.Value is not null && entry.Result.Notes is { } text ? (text, entry.Result.NoteSteps) : null;
        }
        catch (NoteBakeException)
        {
            return null;
        }
    }

    /// <summary>What the pipelines of all clips make, with one reading of the song: for a view that shows many clips.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language specification.</param>
    /// <param name="options">The options of the project.</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <returns>The notes text of every clip with a pipeline that gives notes, by its name.</returns>
    public static IReadOnlyDictionary<string, string> MadeAll(string songText, SpecData spec, ParseOptions options, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(songText);
        ArgumentNullException.ThrowIfNull(options);
        AmpleDocument doc = Parser.Parse(songText.Replace("\r\n", "\n", StringComparison.Ordinal), spec, options);
        return Entries(doc, options, cancellation).Where(e => e.Value.IsExpression && e.Value.Result.Value is not null && e.Value.Result.Notes is not null)
            .ToDictionary(e => e.Key, e => e.Value.Result.Notes!, StringComparer.Ordinal);
    }

    private static IReadOnlyDictionary<string, FlowEntry> Entries(AmpleDocument doc, ParseOptions options, CancellationToken cancellation) => NoteFlow.Analyze(
        doc.Blocks, (doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture), options.NoteLimit, options.ReadFile, null, null, options.MidiSource,
        doc.Project?.MasterSeed ?? 0, cancellation, doc.HelperTable, LangLimits.From(doc.Settings), null,
        doc.CapabilityPolicy, null, null, doc.Project?.BeatsPerBar ?? 4.0,
        version: AmpleVersions.Of(doc), bars: b => ClipBars.Of(doc.Project, b));

    /// <summary>The hover tip of a note of a pipeline (NT18, owner): "E3 · made by echo#1", or "E3 · from the source (no step changed it)"; null without a step
    /// list (the web says the same with <c>whyNoteTip</c>).</summary>
    /// <param name="steps">The step of every note, in the order of the text, or null.</param>
    /// <param name="index">The place of the note.</param>
    /// <param name="name">The name of its pitch.</param>
    /// <returns>The tip, or null.</returns>
    public static string? WhyTip(IReadOnlyList<string>? steps, int index, string name)
    {
        if (steps is null || index < 0 || index >= steps.Count) return null;
        return steps[index] is { Length: > 0 } step ? $"{name} · made by {step}" : $"{name} · from the source (no step changed it)";
    }

    /// <summary>What the piano roll says about the selected notes of a pipeline it shows (NT18; the web says the same with <c>whyNoteText</c>).</summary>
    /// <param name="steps">The step of every note, in the order of the text.</param>
    /// <param name="selected">The places of the selected notes.</param>
    /// <returns>The text.</returns>
    public static string WhyText(IReadOnlyList<string> steps, IReadOnlyList<int> selected)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(selected);
        if (selected.Count != 1 || selected[0] < 0 || selected[0] >= steps.Count) return "What the pipeline makes, read-only (changes here are not kept): select one note to see which step made it.";
        return steps[selected[0]] is { Length: > 0 } step ? $"This note was made by {step}." : "This note comes from the source: no step changed it.";
    }

    /// <summary>How a copy of a clip relates to the stable random namespaces of the original (docs/language/13-randomness.md section 5).</summary>
    public enum SeedCopyMode
    {
        /// <summary>Keep the names: the copy makes exactly the same random choices.</summary>
        Reuse,

        /// <summary>Append a fork label to every stable seed: its own deterministic branch of the same parents.</summary>
        Fork,

        /// <summary>New song-global names (pulse_2, pulse_3, ...): a separate family.</summary>
        Independent,
    }

    /// <summary>Rewrites the stable seeds of a clip that was just copied, so that the copy reuses, forks or no longer shares the random namespaces of the original.</summary>
    /// <param name="songText">The text of the song (the copy is already in it).</param>
    /// <param name="spec">The language spec.</param>
    /// <param name="block">The copied clip.</param>
    /// <param name="mode">What the copy should do.</param>
    /// <returns>The new text of the song.</returns>
    public static string CopySeeds(string songText, SpecData spec, string block, SeedCopyMode mode) => OverLines(songText, spec, text => CopySeedsLines(text, spec, block, mode));

    private static string CopySeedsLines(string songText, SpecData spec, string block, SeedCopyMode mode)
    {
        if (mode == SeedCopyMode.Reuse) return songText;
        bool crlf = songText.Contains("\r\n", StringComparison.Ordinal);
        string text = songText.Replace("\r\n", "\n", StringComparison.Ordinal);
        AmpleDocument doc = Parser.Parse(text, spec);
        BlockNode b = doc.Blocks.FirstOrDefault(x => x.Type == "midi-clip" && x.Name == block) ?? throw new NoteBakeException("AMP5501", $"The block \"{block}\" is not a midi-clip.");
        HashSet<string> taken = new(StringComparer.Ordinal);
        foreach (BlockNode other in doc.Blocks.Where(x => x.Type == "midi-clip"))
        {
            foreach (Parameter p in other.Parameters)
            {
                if (p.Name == "notes") foreach (NotePipeline.SeedSite s in NotePipeline.SeedSites(p.Value)) { if (s.Stable is { } n) taken.Add(n); }
                else if (p.Name.StartsWith("random-stream:", StringComparison.Ordinal) && NotePipeline.StableNameOf(p.Value) is { } sn) taken.Add(sn);
            }
        }

        Dictionary<string, string> renamed = new(StringComparer.Ordinal);
        string Fresh(string name)
        {
            if (renamed.TryGetValue(name, out string? known)) return known;
            string baseName = System.Text.RegularExpressions.Regex.Replace(name, "_[0-9]+$", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            for (int n = 2; ; n++)
            {
                string candidate = baseName + "_" + n.ToString(CultureInfo.InvariantCulture);
                if (taken.Add(candidate)) { renamed[name] = candidate; return candidate; }
            }
        }

        string label = "copy-" + block;
        string Rewrite(string value)
        {
            IReadOnlyList<NotePipeline.SeedSite> sites = NotePipeline.SeedSites(value);
            StringBuilder sb = new(value);
            foreach (NotePipeline.SeedSite site in sites.Where(s => s.Stable is not null).OrderByDescending(s => s.Start))
            {
                string replaced = mode == SeedCopyMode.Fork
                    ? site.Text + ".fork(\"" + label + "\")"
                    : site.Text.Replace("stable(\"" + site.Stable + "\")", "stable(\"" + Fresh(site.Stable!) + "\")", StringComparison.Ordinal);
                sb.Remove(site.Start, site.End - site.Start).Insert(site.Start, replaced);
            }

            return sb.ToString();
        }

        string RewriteStream(string value)
        {
            string? name = NotePipeline.StableNameOf(value);
            if (name is null) return value;
            return mode == SeedCopyMode.Fork ? value.TrimEnd() + ".fork(\"" + label + "\")" : value.Replace("stable(\"" + name + "\")", "stable(\"" + Fresh(name) + "\")", StringComparison.Ordinal);
        }

        List<string> lines = [.. text.Split('\n')];
        // later lines first, so that the line numbers of the earlier ones stay right
        foreach (Parameter p in b.Parameters.OrderByDescending(p => p.Line))
        {
            if (p.Name == "notes" && NotePipeline.IsExpression(p.Value))
            {
                string rewritten = Rewrite(p.Value);
                string prefix = lines[p.Line][..Math.Min(p.ValueColumn, lines[p.Line].Length)];
                lines.RemoveRange(p.Line, p.EndLine - p.Line + 1);
                lines.InsertRange(p.Line, (prefix + rewritten).Split('\n'));
            }
            else if (p.Name.StartsWith("random-stream:", StringComparison.Ordinal))
            {
                string name = p.Name["random-stream:".Length..];
                int at = lines[p.Line].IndexOf(name, lines[p.Line].IndexOf("random-stream", StringComparison.Ordinal) + 13, StringComparison.Ordinal) + name.Length;
                lines[p.Line] = lines[p.Line][..at] + " " + RewriteStream(p.Value);
            }
        }

        string result = string.Join('\n', lines);
        return crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result;
    }

    /// <summary>Replaces every <c>random-seed()</c> of the song by a whole number chosen from OS randomness, once: from then on it is an ordinary explicit seed and the song is reproducible.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="pick">Gives a fresh random number (the OS random generator in the server).</param>
    /// <returns>The new text and how many seeds were picked.</returns>
    public static (string Text, int Count) PickSeeds(string songText, Func<long> pick)
    {
        int count = 0;
        List<string> lines = [.. songText.Split('\n')];
        IReadOnlyList<bool> note = Comments.InNoteLanguage(songText);
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            int hash = NotePipeline.CommentStart(line, note[i]);
            string code = hash < 0 ? line : line[..hash], comment = hash < 0 ? string.Empty : line[hash..];
            System.Text.RegularExpressions.Regex spelled = new(@"(?:random-seed|randomSeed)\(\s*\)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            while (spelled.Match(code) is { Success: true } found)
            {
                int at = found.Index;
                code = code[..at] + pick().ToString(CultureInfo.InvariantCulture) + code[(at + found.Length)..];
                count++;
            }

            lines[i] = code + comment;
        }

        return (string.Join('\n', lines), count);
    }

    /// <summary>Copies a clip (its whole block) under a new name, right after the original, and applies the seed mode to the copy.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language spec.</param>
    /// <param name="block">The clip to copy.</param>
    /// <param name="newName">The name of the copy.</param>
    /// <param name="mode">What the copy does with the stable random namespaces of the original.</param>
    /// <returns>The new text of the song.</returns>
    public static string DuplicateClip(string songText, SpecData spec, string block, string newName, SeedCopyMode mode) =>
        OverLines(songText, spec, text => DuplicateClipLines(text, spec, block, newName, mode));

    private static string DuplicateClipLines(string songText, SpecData spec, string block, string newName, SeedCopyMode mode)
    {
        bool crlf = songText.Contains("\r\n", StringComparison.Ordinal);
        string text = songText.Replace("\r\n", "\n", StringComparison.Ordinal);
        AmpleDocument doc = Parser.Parse(text, spec);
        BlockNode b = doc.Blocks.FirstOrDefault(x => x.Type == "midi-clip" && x.Name == block) ?? throw new NoteBakeException("AMP5501", $"The block \"{block}\" is not a midi-clip.");
        if (doc.Blocks.Any(x => x.Name == newName)) throw new NoteBakeException("AMP5285", $"There is already a block called \"{newName}\".");
        if (b.CloseLine < b.Line) throw new NoteBakeException("AMP5501", $"The block \"{block}\" is not closed.");
        List<string> lines = [.. text.Split('\n')];
        List<string> copy = lines.GetRange(b.Line, b.CloseLine - b.Line + 1);
        string header = "^(\\s*\\S+\\s+)(\"?)" + System.Text.RegularExpressions.Regex.Escape(b.RawName.Trim('"')) + "(\"?)";
        copy[0] = System.Text.RegularExpressions.Regex.Replace(copy[0], header, Renamed, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        lines.InsertRange(b.CloseLine + 1, ["", .. copy]);
        string result = CopySeedsLines(string.Join('\n', lines), spec, newName, mode);
        return crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result;

        string Renamed(System.Text.RegularExpressions.Match m) => m.Groups[1].Value + m.Groups[2].Value + newName + m.Groups[3].Value;
    }

    /// <summary>Where the randomness of a clip comes from: every use of a seed (operator, seed, derived key, values drawn), its random-streams, and the stable names of the whole song with how often each is used.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language spec.</param>
    /// <param name="block">The clip.</param>
    /// <param name="options">The options of the project (its capabilities, its files, its MIDI files and the note limit); the host takes them from its factory.</param>
    /// <returns>The provenance.</returns>
    public static (IReadOnlyList<SeedUseInfo> Seeds, IReadOnlyList<StreamUseInfo> Streams, IReadOnlyList<(string Name, int Count)> Names) Provenance(
        string songText, SpecData spec, string block, ParseOptions options)
    {
        AmpleDocument doc = Parser.Parse(songText.Replace("\r\n", "\n", StringComparison.Ordinal), spec, options);
        string tempo = (doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);
        IReadOnlyDictionary<string, FlowEntry> flow = NoteFlow.Analyze(doc.Blocks, tempo, options.NoteLimit, options.ReadFile, null, null, options.MidiSource, doc.Project?.MasterSeed ?? 0, default,
            doc.HelperTable, LangLimits.From(doc.Settings), null, doc.CapabilityPolicy, null, null, doc.Project?.BeatsPerBar ?? 4.0,
                version: AmpleVersions.Of(doc), bars: b => ClipBars.Of(doc.Project, b));
        flow.TryGetValue(block, out FlowEntry? mine);
        Dictionary<string, int> names = new(StringComparer.Ordinal);
        foreach (FlowEntry e in flow.Values)
        {
            if (e.IsExpression) foreach (NotePipeline.SeedSite s in NotePipeline.SeedSites(e.Parameter.Value)) { if (s.Stable is { } n) names[n] = names.GetValueOrDefault(n) + 1; }
            foreach (Parameter p in e.Block.Parameters.Where(p => p.Name.StartsWith("random-stream:", StringComparison.Ordinal))) { if (NotePipeline.StableNameOf(p.Value) is { } sn) names[sn] = names.GetValueOrDefault(sn) + 1; }
        }

        return (mine?.Result.Seeds ?? [], mine?.Result.Streams ?? [], [.. names.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => (x.Key, x.Value))]);
    }

    private static (BlockNode Block, Parameter Notes) Find(string text, SpecData spec, string block, ParseOptions options, out AmpleDocument doc)
    {
        doc = Parser.Parse(text, spec, options);
        BlockNode b = doc.Blocks.FirstOrDefault(x => x.Type == "midi-clip" && x.Name == block) ?? throw new NoteBakeException("AMP5501", $"The block \"{block}\" is not a midi-clip.");
        Parameter p = b.Parameters.FirstOrDefault(x => x.Name == "notes") ?? throw new NoteBakeException("AMP5702", $"The clip \"{block}\" has no notes.");
        if (!NotePipeline.IsExpression(p.Value)) throw new NoteBakeException("AMP5702", $"The notes of \"{block}\" are not a pipeline: write one first (for example notes {block}.notes |> bake name).");
        return (b, p);
    }

    // The edits below write and remove lines of a clip: a clip on one line is written over several lines for them (what stood after its notes on that line was lost,
    // and the song no longer loaded), and the blocks that the edit left as they were go back to their one line
    private static string OverLines(string songText, SpecData spec, Func<string, string> edit) =>
        SpreadText.Of(songText, spec) is { } spread ? spread.Back(edit(spread.Text)) : edit(songText);

    private static BakeOutcome OverLines(string songText, SpecData spec, Func<string, BakeOutcome> edit)
    {
        if (SpreadText.Of(songText, spec) is not { } spread) return edit(songText);
        BakeOutcome made = edit(spread.Text);
        return made with { Text = spread.Back(made.Text) };
    }

    private static string Indent(AmpleDocument doc, Parameter p, int offset)
    {
        string value = p.Value;
        int s = Math.Clamp(offset, 0, value.Length), nl = 0, lineStart = 0;
        for (int k = 0; k < s; k++) if (value[k] == '\n') { nl++; lineStart = k + 1; }
        string line = nl == 0 ? doc.Lines[p.Line] : value[lineStart..];
        return line[..(line.Length - line.TrimStart().Length)];
    }

    private static string Replace(string text, AmpleDocument doc, Parameter p, string newValue)
    {
        List<string> lines = [.. text.Split('\n')];
        string prefix = lines[p.Line][..Math.Min(p.ValueColumn, lines[p.Line].Length)];
        lines.RemoveRange(p.Line, p.EndLine - p.Line + 1);
        lines.InsertRange(p.Line, (prefix + newValue).Split('\n'));
        _ = doc;
        return string.Join('\n', lines);
    }

    /// <summary>Rewrites one hand-written <c>editable { }</c> piece of a clip's pipeline (the roll writes here), keeping everything else of the song as it is.</summary>
    /// <param name="songText">The text of the song.</param>
    /// <param name="spec">The language spec.</param>
    /// <param name="block">The midi-clip block.</param>
    /// <param name="index">Which editable piece (0 is the first one in the text).</param>
    /// <param name="notes">The new notes of the piece, as compact notes text.</param>
    /// <returns>The new song text.</returns>
    public static string SetEditable(string songText, SpecData spec, string block, int index, string notes) =>
        OverLines(songText, spec, text => SetEditableLines(text, spec, block, index, notes));

    private static string SetEditableLines(string songText, SpecData spec, string block, int index, string notes)
    {
        bool crlf = songText.Contains("\r\n", StringComparison.Ordinal);
        string text = songText.Replace("\r\n", "\n", StringComparison.Ordinal);
        (_, Parameter p) = Find(text, spec, block, new ParseOptions(), out AmpleDocument doc);   // only the text of the clip is read, nothing is evaluated
        IReadOnlyList<(int Start, int End, string Entries)> pieces = NotePipeline.Editables(p.Value);
        if (index < 0 || index >= pieces.Count) throw new NoteBakeException("AMP5702", $"The clip \"{block}\" has no editable piece number {index + 1}.");
        List<PipeIssue> issues = [];
        _ = NotePipeline.ReadNotes(notes, issues);
        if (issues.Count > 0) throw new NoteBakeException("AMP2012", issues[0].Message + ".");
        (int start, int end, _) = pieces[index];
        string indent = Indent(doc, p, start), pad = indent + "  ";
        string body = "editable {\n" + NotesLines(pad, notes) + "\n" + indent + "}";
        string result = Replace(text, doc, p, p.Value[..start] + body + p.Value[end..]);
        return crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result;
    }

    private static string NotesLines(string pad, string notes)
    {
        StringBuilder sb = new();
        StringBuilder line = new(pad + "notes");
        foreach (string entry in notes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length + entry.Length + 1 > LineWidth && line.Length > pad.Length + 6) { sb.Append(line).Append('\n'); line = new StringBuilder(pad + "      "); }
            line.Append(' ').Append(entry);
        }

        sb.Append(line);
        return sb.ToString();
    }

    private static string StageText(string name, bool strict, string inputHash, string notesHash, string span, string? notes, string? file, string indent)
    {
        StringBuilder sb = new();
        sb.Append("bake ").Append(name).Append(" {\n");
        if (strict) sb.Append(indent).Append("  strict\n");
        sb.Append(indent).Append("  input-hash \"").Append(inputHash).Append("\"\n");
        sb.Append(indent).Append("  notes-hash \"").Append(notesHash).Append("\"\n");
        sb.Append(indent).Append("  span ").Append(span).Append('\n');
        if (file is not null) sb.Append(indent).Append("  file \"").Append(file).Append("\"\n");
        else
        {
            string pad = indent + "  ";
            StringBuilder line = new(pad + "notes");
            foreach (string entry in (notes ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length + entry.Length + 1 > LineWidth && line.Length > pad.Length + 6) { sb.Append(line).Append('\n'); line = new StringBuilder(pad + "      "); }
                line.Append(' ').Append(entry);
            }

            sb.Append(line).Append('\n');
        }

        sb.Append(indent).Append('}');
        return sb.ToString();
    }
}
