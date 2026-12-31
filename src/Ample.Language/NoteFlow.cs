using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>One note expression of a document, with its result.</summary>
/// <param name="Block">The midi-clip block.</param>
/// <param name="Parameter">Its <c>notes</c> parameter.</param>
/// <param name="IsExpression">Whether the value is an expression (and not a plain literal).</param>
/// <param name="Result">What evaluating it gave (the notes, or the problems).</param>
/// <param name="StageIssues">The problems found at its bake stages (stale, dirty, no notes yet).</param>
public sealed record FlowEntry(BlockNode Block, Parameter Parameter, bool IsExpression, PipeResult Result, IReadOnlyList<PipeIssue> StageIssues)
{
    /// <summary>Gets the value up to the stage the evaluation was asked to stop at, or null.</summary>
    public PipeValue? Stopped { get; init; }

    /// <summary>Gets an upper bound of the number of notes the expression can make (worked out without running it).</summary>
    public System.Numerics.BigInteger Estimate { get; init; }

    /// <summary>Gets the result before the clip's <c>loop</c> was applied (the part once), or null when the clip has no loop.</summary>
    public PipeResult? Unlooped { get; init; }

    /// <summary>Gets the recipe hash of that stage, or null.</summary>
    public string? StoppedInputHash { get; init; }
}

/// <summary>
/// The note pipelines of a whole document: every midi-clip whose notes are an expression is evaluated, in dependency order, with the notes of the other clips as the things a
/// <c>block.notes</c> reference reads. The result is used by the parser (diagnostics, <c>for auto</c>), by the build (the expression is replaced by the notes it makes) and by the bake.
/// </summary>
public static class NoteFlow
{
    /// <summary>
    /// The most clips that may read each other in a row (b0 reads b1, b1 reads b2 and so on) before one of them was worked out. JavaScript twin: <c>MAX_CHAIN</c> in
    /// web/lib/note-pipeline.mjs.
    /// </summary>
    public const int MaxChain = 256;

    /// <summary>Evaluates every midi-clip notes parameter of the blocks.</summary>
    /// <param name="blocks">The blocks of the document.</param>
    /// <param name="tempo">The song tempo as a decimal text.</param>
    /// <param name="limit">The largest number of notes a value may hold.</param>
    /// <param name="readFile">How a file of the project is read (for a bake that keeps its notes in a file), or null.</param>
    /// <param name="stopBlock">The block whose evaluation stops at a bake stage (to bake it), or null.</param>
    /// <param name="stopAt">The name of that stage, or null.</param>
    /// <param name="midiSource">How the notes of a <c>midi</c> block (a MIDI file) are read, or null (the editors: a placeholder is used so that the rest of the pipeline can still be checked).</param>
    /// <param name="masterSeed">The master-seed of the song (the root of every stable seed).</param>
    /// <param name="cancellation">Cancellation.</param>
    /// <param name="helpers">The helpers, type aliases and constants of the file, or null.</param>
    /// <param name="limits">The limits of helper code, or null for the defaults.</param>
    /// <param name="clock">The clock of the volatile built-ins, or null for the system clock.</param>
    /// <param name="capabilities">The capability policy of the song, or null to allow everything.</param>
    /// <param name="environment">How environment(name) reads a value, or null.</param>
    /// <param name="isComponent">Whether a block is an instance of a component, or null. In the editors (no <paramref name="midiSource"/>) the notes of an instance are a placeholder so that the rest of the pipeline can be checked; the build and the bake read the expanded song, where an instance is a clip.</param>
    /// <param name="beatsPerBar">The beats of a bar in quarter notes (4 in 4/4; the meter of the song).</param>
    /// <param name="observations">The optional sink shared by the roots of this analysis.</param>
    /// <param name="observationOptions">Resolves the options of a block's observation session.</param>
    /// <param name="observationHelperSites">The source of expanded component helpers.</param>
    /// <param name="version">The AMPLE version of the song: a clip is read as the build reads it (AmpleVersions.UpgradeBlock).</param>
    /// <param name="bars">The bars of a block in a song that changes its meter (<see cref="ClipBars.Of(ProjectInfo?, BlockNode)"/>), or null: every bar has <paramref name="beatsPerBar"/>.</param>
    /// <param name="cache">What earlier analyses of this document made, or null to work every pipeline out (never used when a stage is asked to stop).</param>
    /// <returns>The entries by block name.</returns>
#pragma warning disable CA1068 // the cancellation token stays where the callers put it
    public static IReadOnlyDictionary<string, FlowEntry> Analyze(
        IReadOnlyList<BlockNode> blocks, string tempo, int limit, Func<string, string?>? readFile,
        string? stopBlock = null, string? stopAt = null, Func<BlockNode, PipeValue?>? midiSource = null,
        ulong masterSeed = 0, CancellationToken cancellation = default, NotePipeline.HelperTable? helpers = null,
        LangLimits? limits = null, Func<DateTime>? clock = null, CapabilityPolicy? capabilities = null,
        Func<string, string?>? environment = null, Func<BlockNode, bool>? isComponent = null, double beatsPerBar = 4.0,
        ObservationSink? observations = null, Func<BlockNode, ObservationConfig>? observationOptions = null,
        IReadOnlyDictionary<string, SourceSite>? observationHelperSites = null, int version = AmpleVersions.Current, NoteFlowCache? cache = null, Func<BlockNode, ClipBars>? bars = null)
#pragma warning restore CA1068
    {
        using IDisposable meterScope = NotePipeline.UseMeter((decimal)beatsPerBar);
        // a stage asked to stop, a cancel and a debugger that wants to stop at every statement of helper code all need the evaluation to really run
        if (stopBlock is not null || stopAt is not null || cancellation.IsCancellationRequested || NotePipeline.AmbientDebug.Value is not null) cache = null;
        cache?.BeginRun();
        try
        {
            return AnalyzeBlocks(
                blocks, tempo, limit, readFile, stopBlock, stopAt, midiSource, masterSeed, cancellation, helpers, limits, clock, capabilities, environment, isComponent,
                beatsPerBar, observations, observationOptions, observationHelperSites, version, cache, bars ?? (_ => ClipBars.Of(beatsPerBar)));
        }
        finally
        {
            cache?.EndRun();
        }
    }

#pragma warning disable CA1068 // the cancellation token stays where the callers put it
    private static Dictionary<string, FlowEntry> AnalyzeBlocks(
        IReadOnlyList<BlockNode> blocks, string tempo, int limit, Func<string, string?>? readFile,
        string? stopBlock, string? stopAt, Func<BlockNode, PipeValue?>? midiSource,
        ulong masterSeed, CancellationToken cancellation, NotePipeline.HelperTable? helpers,
        LangLimits? limits, Func<DateTime>? clock, CapabilityPolicy? capabilities,
        Func<string, string?>? environment, Func<BlockNode, bool>? isComponent, double beatsPerBar,
        ObservationSink? observations, Func<BlockNode, ObservationConfig>? observationOptions,
        IReadOnlyDictionary<string, SourceSite>? observationHelperSites, int version, NoteFlowCache? cache, Func<BlockNode, ClipBars> bars)
#pragma warning restore CA1068
    {
        Dictionary<string, FlowEntry> done = new(StringComparer.Ordinal);
        HashSet<string> active = new(StringComparer.Ordinal);
        NotePipeline.AssertionBudget assertions = new();
        // the clips with notes by name, the first of a name: a song can hold thousands that read each other
        Dictionary<string, BlockNode> clips = new(StringComparer.Ordinal);
        foreach (BlockNode b in blocks.Where(b => !b.Skipped && b.Type == "midi-clip" && b.Parameters.Any(p => p.Name == "notes"))) clips.TryAdd(b.Name, b);
        BlockNode? Clip(string name) => clips.GetValueOrDefault(name);

        // a midi-clip without notes but with a melody or chords: its notes as compact text, and its length in bars when it says it (bars, or the length of its first part)
        (string Text, int? Bars, ClipBars Meter)? Shorthand(string name)
        {
            BlockNode? written = blocks.FirstOrDefault(b => !b.Skipped && b.Type == "midi-clip" && b.Name == name && b.Parameters.All(p => p.Name != "notes"));
            if (written is null) return null;
            ClipBars meter = bars(written);
            return ShorthandOf(written, version, meter) is { } made ? (made.Text, made.Bars, meter) : null;
        }

        NotePipeline.SourceInfo? PeekSource(string name) =>
            done.TryGetValue(name, out FlowEntry? entry) && entry.Result.Value is { } value
                ? new NotePipeline.SourceInfo(value, entry.Result.Recipe, null) { Sensitive = entry.Result.Sensitive }
                : null;

        // the clips that give nothing in a gap of theirs (GapNotes), by name. One with a clip "for auto" is as long as its notes, which are not known yet, and has none behind them.
        Dictionary<string, IReadOnlyList<int>> gaps = new(StringComparer.Ordinal);
        foreach (BlockNode b in blocks.Where(b => !b.Skipped && b.Type == "midi-clip" && !b.Parts.Any(p => p.Auto) && GapNotes.SilencesIn(b, version))) gaps.TryAdd(b.Name, GapNotes.GapBars(b));

        NotePipeline.SourceInfo Source(string name)
        {
            NotePipeline.SourceInfo all = Whole(name);
            if (all.Value is not { } value || !gaps.TryGetValue(name, out IReadOnlyList<int>? silent)) return all;
            using IDisposable own = NotePipeline.UseMeter(bars(clips.GetValueOrDefault(name) ?? blocks.First(b => b.Name == name && b.Type == "midi-clip")));
            return all with { Value = GapNotes.Without(value, silent), Recipe = "sha256:" + Hex(all.Recipe + "\ngap=" + string.Join(',', silent)) };
        }

        NotePipeline.SourceInfo Whole(string name)
        {
            BlockNode? block = Clip(name);
            BlockNode? midi = block is null ? blocks.FirstOrDefault(b => !b.Skipped && b.Type == "midi" && b.Name == name) : null;
            if (midi is not null)
            {
                if (midiSource is null) return new NotePipeline.SourceInfo(new PipeValue { Span = NotePipeline.Bar }, "midi:" + name, null);
                PipeValue? read = midiSource(midi);
                if (read is not null && NotePipeline.TooManyPieces(read.Events)) return new NotePipeline.SourceInfo(null, null, $"The notes of \"{name}\" are too long to read");
                return read is null ? new NotePipeline.SourceInfo(null, null, $"The MIDI file of \"{name}\" cannot be read") : new NotePipeline.SourceInfo(read, "midi:" + NotePipeline.NotesHash(read), null);
            }

            if (block is null && blocks.FirstOrDefault(b => !b.Skipped && b.Name == name && isComponent?.Invoke(b) == true) is { } instance)
            {
                return midiSource is null
                    ? new NotePipeline.SourceInfo(new PipeValue { Span = NotePipeline.Bar }, "component:" + name, null)
                    : new NotePipeline.SourceInfo(null, null, $"\"{name}\" is an instance of the component {instance.Type}: the notes of an instance are only known in the expanded song");
            }

            // a clip written with melody or chords: the notes it plays (the renderer's code, ClipShorthand), read like a clip with notes (2026-11-17)
            if (block is null && Shorthand(name) is { } shorthand)
            {
                using IDisposable own = NotePipeline.UseMeter(shorthand.Meter);
                List<PipeIssue> bad = [];
                List<PipeNote> events = NotePipeline.ReadNotes(shorthand.Text, bad);
                if (bad.Count > 0) return new NotePipeline.SourceInfo(null, null, $"The notes of \"{name}\" have problems");
                long span = Math.Max(SpanOf(events), shorthand.Bars is int said ? NotePipeline.BarStart(said + 1) : 0);
                string recipe = "sha256:" + Hex("lit:" + NotePipeline.WriteNotes(events) + "\nspan=" + span.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return new NotePipeline.SourceInfo(new PipeValue { Events = events, Span = span }, recipe, null);
            }

            if (block is null)
            {
                bool exists = blocks.Any(b => !b.Skipped && b.Name == name);
                return new NotePipeline.SourceInfo(null, null, exists ? $"\"{name}\" has no notes to read: only a midi-clip with notes can be read" : $"There is no block \"{name}\"");
            }

            if (active.Contains(name)) return new NotePipeline.SourceInfo(null, null, "cycle");
            // every clip of a chain is worked out inside the one that reads it: how long a chain may be is ours to say, never the stack of the process
            if (!done.ContainsKey(name) && (active.Count >= MaxChain || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack()))
                return new NotePipeline.SourceInfo(null, null, $"The notes of \"{name}\" are not read: more than {MaxChain} clips read each other in a row");
            // a longer chain goes on where the stack has the same size on every machine and for every caller
            FlowEntry entry = active.Count < 32 ? Resolve(block) : NotePipeline.EvaluationStack.Run(() => Resolve(block));
            return entry.Result.Value is null
                ? new NotePipeline.SourceInfo(null, null, $"The notes of \"{name}\" have problems")
                : new NotePipeline.SourceInfo(entry.Result.Value, entry.Result.Recipe, null) { Sensitive = entry.Result.Sensitive };
        }

        static bool Repeats(BlockNode block) => ClipPlaces.Restarts(block) || block.Parameters.Any(p => p.Name == "loop");

        FlowEntry Resolve(BlockNode block)
        {
            if (done.TryGetValue(block.Name, out FlowEntry? known)) return known;
            EvaluationAllowance.Read();
            Parameter notes = block.Parameters.First(p => p.Name == "notes");
            string value = notes.Value;
            ClipBars clipBars = bars(block);
            using IDisposable own = NotePipeline.UseMeter(clipBars);
            FlowEntry entry;
            if (!NotePipeline.IsExpression(value))
            {
                Parameter? ppq = block.Parameters.FirstOrDefault(p => p.Name == "ppq");
                if (ppq is not null && ppq.Value.Trim() != "1000000")
                {
                    entry = new FlowEntry(block, notes, false, new PipeResult { Errors = [new PipeIssue("unknown-reference", $"\"{block.Name}\" counts in ticks (ppq {ppq.Value.Trim()}); only clips with the default ppq can be read by a pipeline", 0, 1)] }, []);
                }
                else
                {
                    List<PipeIssue> bad = [];
                    List<PipeNote> events = NotePipeline.ReadNotes(value.Trim().Trim('"'), bad);
                    // a note over a bar line is one note for a chain that reads the clip. Only a clip that begins again in bars of another length keeps its pieces,
                    // because the build cuts each of them at the end of its bar.
                    if (notes.Untied is { } whole && bad.Count == 0 && (clipBars.Same || !Repeats(block)))
                    {
                        events = NotePipeline.ReadNotes(whole.Trim().Trim('"'), bad);
                    }
                    else if (notes.Untied is { } untied)
                    {
                        IReadOnlyList<(int Index, string Entry, int Bar)> pieces = OverBarNotes.Pieces(untied, StructuredMidiNotes.MicrobeatsPerBeat, clipBars);
                        if (pieces.Count == events.Count) events = [.. events.Select((e, i) => e with { Origin = new NoteOrigin(block.Name, pieces[i].Index) })];
                    }

                    PipeValue v = new() { Events = events, Span = SpanOf(events) };
                    entry = new FlowEntry(block, notes, false, bad.Count > 0 ? new PipeResult { Errors = bad } : new PipeResult { Notes = NotePipeline.WriteNotes(events), Span = v.Span, Value = v, Recipe = "sha256:" + Hex("lit:" + NotePipeline.WriteNotes(events)) }, []);
                }
            }
            else
            {
                active.Add(block.Name);
                try
                {
                    Dictionary<string, string> streams = block.Parameters.Where(p => p.Name.StartsWith("random-stream:", StringComparison.Ordinal)).ToDictionary(p => p.Name["random-stream:".Length..], p => p.Value, StringComparer.Ordinal);
                    List<NoteFlowCache.Touch> touched = [];
                    List<(string Path, string Hash)> filesRead = [];
                    bool peeked = false;
                    ObservationConfig? observing = observationOptions?.Invoke(block);
                    NotePipeline.Context context = new()
                    {
                        Tempo = tempo,
                        AmpleVersion = AmpleVersions.OfBlock(block, version),   // strum and humanize read ties from ample 2 on
                        ExactSteps = NoteSteps.Word.IsNew(block, version),
                        HelperBarsInMeter = HelperBars.InMeter(block, version),
                        BeatsPerBar = (decimal)clipBars.FirstBeats,
                        Bars = clipBars.Same ? null : clipBars,   // Evaluate opens a meter scope of its own: without this it is 4/4, and repeat and concat counted 4 beats a bar in a 3/4 or 6/8 song
                        Limit = limit,
                        Source = cache is null ? Source : name => { NotePipeline.SourceInfo got = Source(name); touched.Add(new NoteFlowCache.Touch(name, NoteFlowCache.Describe(got))); return got; },
                        PeekSource = cache is null ? PeekSource : name => { peeked = true; return PeekSource(name); },
                        Observations = observations,
                        ObservationOptions = observing,
                        ObservationRoot = block.Name,
                        Assertions = assertions,
                        ObservationHelperSites = observationHelperSites,
                        ReadFile = cache is null || readFile is null ? readFile : path => { string? text = readFile(path); filesRead.Add((path, NoteFlowCache.FileHash(text))); return text; },
                        Cancellation = cancellation,
                        StopAt = block.Name == stopBlock ? stopAt : null,
                        MasterSeed = masterSeed,
                        Streams = streams.Count > 0 ? streams : null,
                        Helpers = helpers,
                        Limits = limits ?? new LangLimits(),
                        Clock = clock,
                        Capabilities = capabilities,
                        Environment = environment,
                    };
                    string slot = block.Name + "|" + (midiSource is null ? "e" : "m") + (readFile is null ? "n" : "f");
                    string key = cache is null ? string.Empty : KeyOf(value, context, observing, helpers, capabilities, block.Name);
                    if (cache?.Find(slot, key) is { } cached && StillSame(cached))
                    {
                        cache.CountReused();
                        entry = new FlowEntry(block, notes, true, cached.Result, cached.StageIssues) { Estimate = cached.Estimate };
                    }
                    else
                    {
                        cache?.CountComputed();
                        long touchesBefore = observations?.Touches ?? 0;
                        long assertionsBefore = assertions.Remaining;   // not Available: that stays at the statement cap until the session budget is nearly gone
                        System.Numerics.BigInteger estimate = NotePipeline.Estimate(value, context);
                        PipeResult result = NotePipeline.Evaluate(value, context);
                        entry = new FlowEntry(block, notes, true, result, [.. context.StageIssues])
                        {
                            Stopped = context.StoppedValue,
                            StoppedInputHash = context.StoppedInputHash,
                            Estimate = estimate,
                        };
                        // kept only when nothing but the key and the things it read decided it: no clock, environment or machine randomness, no observation or assertion
                        // statement, no error (an error can be a time cap or a cancel), no stage asked to stop
                        bool keep = cache is not null && !peeked && !result.Dynamic && !result.Tainted && result.Errors.Count == 0 && !cancellation.IsCancellationRequested
                            && context.StoppedValue is null && (observations?.Touches ?? 0) == touchesBefore && assertions.Remaining == assertionsBefore;
                        if (keep) cache!.Store(slot, new NoteFlowCache.Entry(key, result, entry.StageIssues, estimate, touched, filesRead));
                    }
                }
                finally
                {
                    active.Remove(block.Name);
                }
            }

            entry = Looped(block, entry);
            done[block.Name] = entry;
            return entry;
        }

        // what the notes of another block and the files an earlier evaluation read give now: the same, or the evaluation is made again
        bool StillSame(NoteFlowCache.Entry cached)
        {
            foreach (NoteFlowCache.Touch touch in cached.Touches)
            {
                if (NoteFlowCache.Describe(Source(touch.Name)) != touch.Seen) return false;
            }

            foreach ((string path, string hash) in cached.Files)
            {
                if (readFile is null || NoteFlowCache.FileHash(readFile(path)) != hash) return false;
            }

            return true;
        }

        // everything outside the text of the expression that an evaluation reads: the song and the clip, the helpers, the limits and the policies
        string KeyOf(string value, NotePipeline.Context context, ObservationConfig? observing, NotePipeline.HelperTable? table, CapabilityPolicy? policy, string name)
        {
            StringBuilder key = new();
            key.Append("note-flow/1\n").Append(name).Append('\n').Append(context.Tempo).Append('|')
                .Append(context.Bars?.Identity ?? context.BeatsPerBar.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(context.Limit.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(context.AmpleVersion.ToString(CultureInfo.InvariantCulture)).Append(context.HelperBarsInMeter ? "|" : "h|")
                .Append(context.ExactSteps ? "1|" : "0|")
                .Append(context.MasterSeed.ToString(CultureInfo.InvariantCulture)).Append('\n');
            if (context.Streams is not null)
            {
                foreach (KeyValuePair<string, string> stream in context.Streams.OrderBy(s => s.Key, StringComparer.Ordinal)) key.Append(stream.Key).Append('=').Append(stream.Value).Append('\u0001');
            }

            key.Append('\n').Append(table?.Signature).Append('\n').Append(context.Limits).Append('\n').Append(policy?.Signature).Append('\n').Append(observing?.Signature)
                .Append('\n').Append(observations is null ? "no-sink" : "sink").Append('\n').Append(clock is null ? "c" : "C").Append(environment is null ? "e" : "E").Append('\n').Append(value);
            return key.ToString();
        }

        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type == "midi-clip" && b.Parameters.Any(p => p.Name == "notes"))) Resolve(block);
        return done;

        // the loop option of a clip with notes: the same function as the renderer's (ClipLoop.Apply); the length of the clip is its bars, its first placement, or 8 as an unplaced clip
        FlowEntry Looped(BlockNode block, FlowEntry entry)
        {
            string? text = block.Parameters.FirstOrDefault(p => p.Name == "loop")?.Value;
            if (!ClipLoop.TryParse(text, out ClipLoop? loop) || entry.Result.Value is not { } value) return entry;
            // placements restart: the notes (with their loop) once for every placement; a placement "for auto" is as long as the notes
            int hidden = ClipWindow.Hidden(block);
            IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(block, Math.Max(1, BarsOf(SpanOf(value.Events)) - hidden));
            if (loop is null && places is null) return entry;
            ClipLoop rule = loop ?? new ClipLoop(1, int.MaxValue);
            bool goesOn = places is not null && !(ClipPlaces.Restarts(block) && block.Parts.Count > 1);
            int all = BarsOf(SpanOf(value.Events));
            int length = places is null ? LoopTakeBars(block) : !goesOn ? ClipPlaces.Longest(places) : loop is null ? all : LoopTakeBars(block) + hidden;
            // a clip that goes on gives what it holds behind its last bar too, with hidden bars as without
            if (goesOn) places = [new ClipPlace(0, Math.Max(places![0].Bars, all), hidden)];
            List<string> steps = [];

            // a copy lies the same number of bars later; in a shorter bar a note past its end is left out and one over its end is cut there
            PipeNote? Copy(PipeNote e, int offset)
            {
                if (offset == 0) return e;
                (int bar, long inBar, long length) = NotePipeline.PlaceOf(e.At);
                long start = NotePipeline.BarStart(bar + offset), there = NotePipeline.BarStart(bar + offset + 1) - start;
                if (there == length) return e with { At = start + inBar };
                return inBar >= there ? null : e with { At = start + inBar, Len = Math.Min(e.Len, there - inBar) };
            }

            // with the round of the loop that a note is of: the pieces of a held note have the same tie in every round
            List<(PipeNote Note, int Round)> rounds =
            [
                .. rule.Apply(value.Events, e => NotePipeline.PlaceOf(e.At).Bar - 1, length, (e, copy, offset) => (Note: Copy(e, offset), Round: copy), NotePipeline.MaxEvents + 1)
                    .Where(e => e.Note is not null).Select(e => (e.Note!, e.Round)),
            ];
            List<PipeNote> events = [.. rounds.Select(e => e.Note)];
            if (places is not null)
            {
                // a note that hangs over the end of its placement stops there: the next placement begins with the first note
                IReadOnlyList<PipeNote> once = hidden == 0 ? events
                    : [.. ClipWindow.WithoutHeld(rounds, NotePipeline.BarStart(hidden + 1),
                        e => (e.Note.At, e.Note.At + e.Note.Len, GapNotes.TieOf(e.Note) is { } tie ? (tie, e.Note.Pitch, e.Round) : null)).Select(e => e.Note)];
                events =
                [
                    .. ClipPlaces.Apply(places, once, e => NotePipeline.PlaceOf(e.At).Bar - 1).Select(n => Copy(n.Note, n.Offset) is { } note
                        ? note with { Len = Math.Min(note.Len, NotePipeline.BarStart(places[n.Place].Offset + places[n.Place].Bars + 1) - note.At) }
                        : (PipeNote?)null).OfType<PipeNote>().Take(NotePipeline.MaxEvents + 1),
                ];
            }

            if (events.Count > NotePipeline.MaxEvents)
            {
                PipeResult capped = new() { Errors = [.. entry.Result.Errors, new PipeIssue("cap-events", $"More than {NotePipeline.MaxEvents} notes", 0, 1)] };
                return entry with { Result = capped, Unlooped = entry.Result };
            }

            if (NotePipeline.TooManyPieces(events))
            {
                PipeResult capped = new() { Errors = [.. entry.Result.Errors, NotePipeline.PiecesIssue(0, 1)] };
                return entry with { Result = capped, Unlooped = entry.Result };
            }

            long seen = hidden == 0 ? value.Span : NotePipeline.BarStart(Math.Max(1, BarsOf(value.Span) - hidden) + 1);
            PipeValue looped = new() { Events = events, Span = Math.Max(seen, SpanOf(events)) };
            PipeResult result = new()
            {
                Notes = NotePipeline.WriteNotes(events, steps),
                NoteSteps = entry.Result.NoteSteps.Count == 0 ? [] : steps,   // each copy keeps the step of its source note
                Span = looped.Span,
                Warnings = entry.Result.Warnings,
                Errors = entry.Result.Errors,
                Recipe = entry.Result.Recipe is null ? null : "sha256:"
                    + Hex(entry.Result.Recipe + (loop is null ? string.Empty : "|loop=" + text!.Trim()) + (places is null ? string.Empty : "|placements=" + ClipPlaces.Words(places))),
                Value = looped,
                Seeds = entry.Result.Seeds,
                Streams = entry.Result.Streams,
                Dynamic = entry.Result.Dynamic,
                Tainted = entry.Result.Tainted,
                Sensitive = entry.Result.Sensitive,
                DynamicInputs = entry.Result.DynamicInputs,
                BakedDynamic = entry.Result.BakedDynamic,
                Fuel = entry.Result.Fuel,
            };
            return entry with { Result = result, Unlooped = entry.Result };
        }
    }

    /// <summary>Warnings about the stable names of the song: a name used once that is within two edits of a name used elsewhere is probably a typo (a new namespace would silently change the music).</summary>
    /// <param name="entries">The entries of the document.</param>
    /// <returns>The problems, each with the entry it belongs to.</returns>
    public static IReadOnlyList<(FlowEntry Entry, PipeIssue Issue)> SeedLint(IReadOnlyCollection<FlowEntry> entries)
    {
        List<(FlowEntry Entry, NotePipeline.SeedSite Site, string Name)> uses = [];
        Dictionary<string, int> count = new(StringComparer.Ordinal);
        foreach (FlowEntry e in entries)
        {
            foreach (Parameter p in e.Block.Parameters.Where(p => p.Name.StartsWith("random-stream:", StringComparison.Ordinal)))
            {
                if (NotePipeline.StableNameOf(p.Value) is { } streamName) count[streamName] = count.GetValueOrDefault(streamName) + 1;
            }

            if (!e.IsExpression) continue;
            foreach (NotePipeline.SeedSite site in NotePipeline.SeedSites(e.Parameter.Value))
            {
                if (site.Stable is not { } name) continue;
                uses.Add((e, site, name));
                count[name] = count.GetValueOrDefault(name) + 1;
            }
        }

        List<(FlowEntry, PipeIssue)> issues = [];
        foreach ((FlowEntry entry, NotePipeline.SeedSite site, string name) in uses.Where(u => count[u.Name] == 1))
        {
            string? best = null;
            int bestDistance = 3;
            foreach ((string other, int n) in count.Where(c => c.Value >= 2 && c.Key != name))
            {
                int d = Distance(name, other);
                if (d < bestDistance || (d == bestDistance && best is not null && n > count[best])) { best = other; bestDistance = d; }
            }

            if (best is not null) issues.Add((entry, new PipeIssue("seed-typo", $"The stable name \"{name}\" is used only once, and \"{best}\" is used elsewhere: a new name starts a new random family and changes the music", site.Start, site.End, best)));
        }

        return issues;
    }

    private static int Distance(string a, string b)
    {
        int[] row = [.. Enumerable.Range(0, b.Length + 1)];
        for (int i = 1; i <= a.Length; i++)
        {
            int prev = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int keep = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = keep;
            }
        }

        return row[b.Length];
    }

    /// <summary>The notes a midi-clip without <c>notes</c> plays from its <c>melody</c> or <c>chords</c>, as compact note text, and its length in bars when it says it
    /// (<c>bars</c>, a loop, or the length of its first part). The one reader for the flow, and for the piano roll that shows such a clip read-only.</summary>
    /// <param name="written">The clip.</param>
    /// <param name="version">The AMPLE version of the song.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <returns>The text and the bars, or null when the clip has neither a melody nor chords.</returns>
    public static (string Text, int? Bars)? ShorthandOf(BlockNode written, int version, ClipBars meter)
    {
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(meter);
        BlockNode clip = AmpleVersions.UpgradeBlock(written, version);   // an older song reads its clip as the build does (AmpleVersions.ForBuild)
        string? Value(string key) => clip.Parameters.FirstOrDefault(p => p.Name == key)?.Value;
        bool said = int.TryParse(Value("bars")?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int b) && b > 0;
        bool legacyLengths = ClipShorthand.IsLegacyLengths(Value("melody-lengths"));
        ClipLoop? loop = ClipLoop.TryParse(Value("loop"), out ClipLoop? parsedLoop) ? parsedLoop : null;
        // a loop repeats the part to the end of the build's take (LoopTakeBars), never towards int.MaxValue bars; without a loop (or `loop off`), as before
        bool loops = loop is { } l && l != new ClipLoop(1, int.MaxValue);
        int? bars = loops ? LoopTakeBars(clip) : said ? b : clip.Parts.Count > 0 ? clip.Parts[0].Length : null;
        bool legacyBarLine = ClipShorthand.IsLegacyBarLine(written, version);
        // a clip that hides its first bars and says no length is as long as what is left of them
        int hidden = ClipWindow.Hidden(clip);
        int? left = hidden == 0 || bars is not null ? bars : Math.Max(1, (int)((Value("melody") ?? string.Empty).Trim().Trim('"') is { Length: > 0 } sung
            ? ClipShorthand.BarsOf(ClipShorthand.MelodyBeats(sung, legacyLengths, legacyBarLine), meter) : ClipShorthand.ChordList(Value("chords")).Count) - hidden);
        IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(clip, left);
        string? text = ClipShorthand.ClipNotes(Value("melody"), Value("chords"), bars, meter, loop, legacyLengths, longNotes: LongNotes.Word.IsNew(clip, version),
            legacyChords: ClipChords.IsLegacy(Value(ClipChords.Parameter)), places, legacyBarLine);
        if (places is not null) bars = places[^1].Offset + places[^1].Bars;
        // a clip that does not say its length and plays a melody is as long as the melody, trailing rests and a silent melody included (at least one bar)
        if (bars is null && (Value("melody") ?? string.Empty).Trim().Trim('"').Length > 0)
        {
            bars = ClipShorthand.BarsOf(ClipShorthand.MelodyBeats(Value("melody")!, legacyLengths, legacyBarLine), meter);
        }

        return text is null ? null : (text, bars);
    }

    // the bars of the take of a midi-clip, as the build gives them (BlockTiming.Bars): from its first part to the end of its last one, else its `bars`, else 8;
    // a loop repeats the part to the end of that take, so the note pipeline uses the same length
    private static int LoopTakeBars(BlockNode block)
    {
        if (block.Parts.Count > 0) return block.Parts.Max(p => p.At + p.Length) - block.Parts.Min(p => p.At);
        string? text = block.Parameters.FirstOrDefault(p => p.Name == "bars")?.Value.Trim();
        return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int said) && said > 0 ? said : 8;
    }

    private static long SpanOf(List<PipeNote> events) => NotePipeline.WholeBars(events.Count == 0 ? 0 : events.Max(e => e.At + e.Len));

    private static string Hex(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    /// <summary>The number of whole bars a span covers (at least one).</summary>
    /// <param name="span">The span in micro-beats.</param>
    /// <returns>The bars.</returns>
    public static int BarsOf(long span) => NotePipeline.BarsOf(span);

    /// <summary>Formats a span for a bake stage (for example 8bars, or beats when it is not whole bars).</summary>
    /// <param name="span">The span in micro-beats.</param>
    /// <param name="barsAreFour">Whether a bar of the song is four quarters: elsewhere a number of bars would be read in the bars of the song (NoteSteps), so beats are written.</param>
    /// <returns>The text.</returns>
    public static string SpanText(long span, bool barsAreFour = true) => barsAreFour && span % NotePipeline.Bar == 0
        ? (span / NotePipeline.Bar).ToString(CultureInfo.InvariantCulture) + "bars" : (span / (double)NotePipeline.Beat).ToString("0.######", CultureInfo.InvariantCulture) + "beats";
}
