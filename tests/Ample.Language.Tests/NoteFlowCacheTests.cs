using System.Globalization;

namespace Ample.Language.Tests;

/// <summary>
/// The note pipelines of a document are kept from one analysis to the next (<see cref="NoteFlowCache"/>): a change that touches no input of a pipeline
/// does not work it out again, and every input that a pipeline reads makes it be worked out again. Each case counts <c>Computed</c> and <c>Reused</c> and
/// compares the result with the same analysis without a cache (notes, span, recipe, errors, warnings, estimate, stage problems).
/// </summary>
public sealed class NoteFlowCacheTests
{
    private const string Header = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n";
    private const string NotesA = "1:0:1:60:100 1:1:1:62:100 1:2:1:64:100";
    private const string NotesOther = "1:0:1:61:100 1:1:1:63:100 1:2:1:66:100";
    private const string Variation = "dynamic helper variation() -> Int { return currentTime().minute % 8 }";

    private static string Clip(string name, string notes) => $"midi-clip {name} at 1 for 1 {{\n  notes \"{notes}\"\n}}\n\n";

    private static string Pipe(string name, string body) => $"midi-clip {name} at 2 for auto {{\n  notes {body}\n}}\n\n";

    private static string Song(string source = NotesA, string b = "a.notes |> transpose(+3)", int drive = 12) =>
        Header + Clip("a", source) + Pipe("b", b) + Pipe("c", "b.notes |> transpose(+2)") + $"distortion d at 1 for 1 {{\n  drive {drive}\n}}\n";

    private static NotePipeline.HelperTable Helpers(string text) => NotePipeline.HelperTable.Build([(text, 0)], []);

    private static IReadOnlyDictionary<string, FlowEntry> Run(
        string song, NoteFlowCache? cache, string tempo = "120", double beatsPerBar = 4.0, int version = 3, ulong masterSeed = 1, int limit = 100_000,
        NotePipeline.HelperTable? helpers = null, Func<string, string?>? readFile = null, Func<BlockNode, PipeValue?>? midiSource = null,
        Func<DateTime>? clock = null, Func<string, string?>? environment = null, LangLimits? limits = null, CapabilityPolicy? capabilities = null,
        ObservationSink? observations = null, Func<BlockNode, ObservationConfig>? options = null) =>
        NoteFlow.Analyze(
            Parser.Parse(song, Corpus.Spec).Blocks, tempo, limit, readFile, midiSource: midiSource, masterSeed: masterSeed, helpers: helpers, limits: limits,
            clock: clock, capabilities: capabilities, environment: environment, beatsPerBar: beatsPerBar, observations: observations,
            observationOptions: options, version: version, cache: cache);

    private static string Issues(IEnumerable<PipeIssue> issues) => string.Join(";", issues.Select(i => $"{i.Id}|{i.Message}|{i.Start}|{i.End}|{i.Suggestion}"));

    // everything a caller of the analysis reads from an entry
    private static string Format(IReadOnlyDictionary<string, FlowEntry> flow) => string.Join(
        "\n", flow.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => string.Join(
            "\n", e.Key, e.Value.IsExpression, e.Value.Result.Notes, e.Value.Result.Span.ToString(CultureInfo.InvariantCulture), e.Value.Result.Recipe,
            e.Value.Result.Dynamic, e.Value.Result.Tainted, e.Value.Result.Sensitive, e.Value.Result.Fuel.ToString(CultureInfo.InvariantCulture),
            e.Value.Estimate.ToString(CultureInfo.InvariantCulture), string.Join(",", e.Value.Result.NoteSteps), Issues(e.Value.Result.Errors),
            Issues(e.Value.Result.Warnings), Issues(e.Value.StageIssues))));

    private static string Diagnostics(AmpleDocument doc) => string.Join(
        "\n", doc.Diagnostics.Select(d => $"{d.Code}|{d.Severity}|{d.Line}|{d.Col}|{d.EndCol}|{d.Message}|{d.Hint}"));

    // the same inputs twice are taken from the cache (else the case proves nothing), then one input changes: the pipeline is worked out again, to what a
    // fresh analysis gives, and (when the change must be heard) to something other than before
    private static void Recomputes(
        Func<NoteFlowCache?, IReadOnlyDictionary<string, FlowEntry>> before, Func<NoteFlowCache?, IReadOnlyDictionary<string, FlowEntry>> after, bool differs = true)
    {
        NoteFlowCache cache = new();
        IReadOnlyDictionary<string, FlowEntry> first = before(cache);
        long reused = cache.Reused;
        before(cache);
        Assert.True(cache.Reused > reused, "the same inputs a second time are not taken from the cache, so this case proves nothing");
        long computed = cache.Computed;
        IReadOnlyDictionary<string, FlowEntry> second = after(cache);
        Assert.True(cache.Computed > computed, "the changed input did not make the pipeline be worked out again");
        Assert.Equal(Format(after(null)), Format(second));
        if (differs) Assert.NotEqual(Format(first), Format(second));
    }

    [Fact]
    public void A_change_that_touches_no_pipeline_works_none_out_again()
    {
        NoteFlowCache cache = new();
        Run(Song(drive: 12), cache);
        Assert.Equal(2, cache.Computed);
        Assert.Equal(0, cache.Reused);
        IReadOnlyDictionary<string, FlowEntry> knob = Run(Song(drive: 13), cache);
        Assert.Equal(2, cache.Computed);
        Assert.Equal(2, cache.Reused);
        Assert.Equal(Format(Run(Song(drive: 13), null)), Format(knob));
    }

    [Fact]
    public void A_parse_after_a_knob_write_gives_the_diagnostics_of_a_fresh_parse_and_works_no_pipeline_out()
    {
        NoteFlowCache cache = new();
        Parser.Parse(Song(drive: 12), Corpus.Spec, new ParseOptions { NoteFlowCache = cache });
        Assert.True(cache.Computed > 0);
        long computed = cache.Computed;
        AmpleDocument knob = Parser.Parse(Song(drive: 13), Corpus.Spec, new ParseOptions { NoteFlowCache = cache });
        Assert.Equal(computed, cache.Computed);
        Assert.True(cache.Reused > 0);
        Assert.True(cache.TypesReused > 0);
        Assert.Equal(Diagnostics(Parser.Parse(Song(drive: 13), Corpus.Spec)), Diagnostics(knob));
    }

    [Fact]
    public void The_typed_check_of_an_expression_is_kept_by_its_text_and_by_the_helpers()
    {
        NotePipeline.HelperTable three = Helpers("helper up(Notes n) -> Notes { return n |> transpose(+3) }");
        NotePipeline.HelperTable five = Helpers("helper up(Notes n) -> Notes { return n |> transpose(+5) }");
        const string text = "up(a.notes) |> transpose(+1)";
        NoteFlowCache cache = new();
        IReadOnlyList<PipeIssue> first = cache.CheckTypes(text, three);
        Assert.Equal(Issues(NotePipeline.CheckTypes(text, three)), Issues(first));
        cache.CheckTypes(text, three);
        Assert.Equal(1, cache.TypesComputed);
        Assert.Equal(1, cache.TypesReused);
        cache.CheckTypes(text, five);
        Assert.Equal(2, cache.TypesComputed);
        cache.CheckTypes(text + " |> transpose(+2)", three);
        Assert.Equal(3, cache.TypesComputed);
    }

    [Fact]
    public void The_text_of_a_pipeline_is_an_input()
    {
        Recomputes(c => Run(Song(b: "a.notes |> transpose(+3)"), c), c => Run(Song(b: "a.notes |> transpose(+5)"), c));
    }

    [Fact]
    public void The_notes_of_a_source_clip_are_an_input()
    {
        Recomputes(c => Run(Song(NotesA), c), c => Run(Song(NotesOther), c));
    }

    [Fact]
    public void A_helper_is_an_input()
    {
        string song = Song(b: "up(a.notes)");
        NotePipeline.HelperTable three = Helpers("helper up(Notes n) -> Notes { return n |> transpose(+3) }");
        NotePipeline.HelperTable five = Helpers("helper up(Notes n) -> Notes { return n |> transpose(+5) }");
        Recomputes(c => Run(song, c, helpers: three), c => Run(song, c, helpers: five));
    }

    [Fact]
    public void The_tempo_is_an_input()
    {
        Recomputes(c => Run(Song(), c, tempo: "120"), c => Run(Song(), c, tempo: "90"), differs: false);
    }

    [Fact]
    public void The_beats_per_bar_are_an_input()
    {
        Recomputes(c => Run(Song(), c, beatsPerBar: 4.0), c => Run(Song(), c, beatsPerBar: 3.0), differs: false);
    }

    [Fact]
    public void The_limit_of_notes_is_an_input()
    {
        Recomputes(c => Run(Song(), c, limit: 100_000), c => Run(Song(), c, limit: 2));
    }

    [Fact]
    public void The_master_seed_is_an_input()
    {
        string song = Song(b: "a.notes |> humanize(timing=30ms, seed=stable(\"verse\"))");
        Recomputes(c => Run(song, c, masterSeed: 1), c => Run(song, c, masterSeed: 2));
    }

    [Fact]
    public void A_random_stream_of_the_clip_is_an_input()
    {
        static string WithStream(string fork) => Header + Clip("a", NotesA)
            + $"midi-clip b at 2 for auto {{\n  random-stream drift stable(\"verse\").fork(\"{fork}\")\n  notes a.notes\n    |> shift(drift.next(0ms..=20ms))\n}}\n";
        Recomputes(c => Run(WithStream("drift"), c), c => Run(WithStream("other"), c));
    }

    [Fact]
    public void The_ample_version_is_an_input()
    {
        Recomputes(c => Run(Song(), c, version: 3), c => Run(Song(), c, version: 2), differs: false);
    }

    [Fact]
    public void The_limits_of_helper_code_are_an_input()
    {
        Recomputes(c => Run(Song(), c), c => Run(Song(), c, limits: new LangLimits { Fuel = 1_000_000 }), differs: false);
    }

    [Fact]
    public void The_capabilities_are_an_input()
    {
        CapabilityPolicy denied = CapabilityPolicy.Denying(new Dictionary<string, string> { ["clock"] = "off" });
        Recomputes(c => Run(Song(), c), c => Run(Song(), c, capabilities: denied), differs: false);
    }

    [Fact]
    public void The_observation_options_are_an_input()
    {
        static Func<BlockNode, ObservationConfig> Level(string level)
        {
            ObservationConfig config = ObservationConfig.Resolve([new ConfigLayerInput(
                new ConfigSource(ConfigLayer.Song, "song", 3), new Dictionary<string, (string, int)> { ["logging.level"] = (level, 3) })]);
            return _ => config;
        }

        ObservationSink sink = new(level: LogLevel.Debug);
        Recomputes(c => Run(Song(), c, observations: sink, options: Level("debug")), c => Run(Song(), c, observations: sink, options: Level("info")), differs: false);
    }

    [Fact]
    public void A_file_the_pipeline_read_is_an_input()
    {
        string song = Header + Clip("a", NotesA) + Pipe("b", "a.notes\n    |> transpose(+3)\n    |> bake s");
        BakeOutcome outcome = NoteBake.Bake(song, Corpus.Spec, "b", "s", "bakes/b.notes", new ParseOptions());
        Func<string, string?> written = path => path == "bakes/b.notes" ? outcome.FileContent : null;
        Func<string, string?> edited = path => path == "bakes/b.notes" ? "1:0:1:64:100 1:1:1:65:100 1:2:1:67:100\n" : null;
        Recomputes(c => Run(outcome.Text, c, readFile: written), c => Run(outcome.Text, c, readFile: edited));
    }

    [Fact]
    public void The_notes_of_a_midi_source_are_an_input()
    {
        string song = Header + "midi song at 1 for 1 {\n  file song.mid\n}\n\n" + Pipe("b", "song.notes |> transpose(+1)");
        static PipeValue Read(int pitch) => new() { Events = [new PipeNote(0, NotePipeline.Beat, pitch, 100, string.Empty, string.Empty)], Span = NotePipeline.Bar };
        Recomputes(c => Run(song, c, midiSource: _ => Read(60)), c => Run(song, c, midiSource: _ => Read(62)));
    }

    [Fact]
    public void The_placeholder_of_a_parse_without_a_midi_reader_is_not_taken_for_the_notes_of_the_file()
    {
        string song = Header + "midi song at 1 for 1 {\n  file song.mid\n}\n\n" + Pipe("b", "song.notes |> transpose(+1)");
        NoteFlowCache cache = new();
        IReadOnlyDictionary<string, FlowEntry> placeholder = Run(song, cache);
        IReadOnlyDictionary<string, FlowEntry> real = Run(song, cache, midiSource: _ => new PipeValue
        {
            Events = [new PipeNote(0, NotePipeline.Beat, 70, 100, string.Empty, string.Empty)],
            Span = NotePipeline.Bar,
        });
        Assert.Equal(0, cache.Reused);
        Assert.NotEqual(Format(placeholder), Format(real));
    }

    [Fact]
    public void A_source_that_made_other_notes_under_one_recipe_is_not_taken_for_the_same()
    {
        PipeValue low = new() { Events = [new PipeNote(0, NotePipeline.Beat, 60, 100, string.Empty, string.Empty)], Span = NotePipeline.Bar };
        PipeValue high = new() { Events = [new PipeNote(0, NotePipeline.Beat, 62, 100, string.Empty, string.Empty)], Span = NotePipeline.Bar };
        Assert.NotEqual(
            NoteFlowCache.Describe(new NotePipeline.SourceInfo(low, "sha256:same", null)),
            NoteFlowCache.Describe(new NotePipeline.SourceInfo(high, "sha256:same", null)));
    }

    [Fact]
    public void A_clip_that_reads_a_clip_that_read_the_clock_is_worked_out_again_for_the_new_notes()
    {
        string song = Header + Clip("a", NotesA) + Pipe("s", "a.notes |> transpose(variation())") + Pipe("b", "s.notes |> transpose(+1)");
        NotePipeline.HelperTable table = Helpers(Variation);
        NoteFlowCache cache = new();
        IReadOnlyDictionary<string, FlowEntry> three = Run(song, cache, helpers: table, clock: () => new DateTime(2026, 10, 26, 12, 3, 0));
        IReadOnlyDictionary<string, FlowEntry> six = Run(song, cache, helpers: table, clock: () => new DateTime(2026, 10, 26, 12, 6, 0));
        Assert.Equal(Format(Run(song, null, helpers: table, clock: () => new DateTime(2026, 10, 26, 12, 6, 0))), Format(six));
        Assert.NotEqual(three["b"].Result.Notes, six["b"].Result.Notes);
    }

    [Fact]
    public void A_pipeline_that_reads_the_clock_is_not_kept()
    {
        string song = Header + Clip("a", NotesA) + Pipe("b", "a.notes |> transpose(variation())");
        NotePipeline.HelperTable table = Helpers(Variation);
        NoteFlowCache cache = new();
        IReadOnlyDictionary<string, FlowEntry> three = Run(song, cache, helpers: table, clock: () => new DateTime(2026, 10, 26, 12, 3, 0));
        Assert.Empty(three["b"].Result.Errors);
        Assert.True(three["b"].Result.Dynamic);
        IReadOnlyDictionary<string, FlowEntry> six = Run(song, cache, helpers: table, clock: () => new DateTime(2026, 10, 26, 12, 6, 0));
        Assert.Equal(2, cache.Computed);
        Assert.Equal(0, cache.Reused);
        Assert.NotEqual(three["b"].Result.Notes, six["b"].Result.Notes);
    }

    [Fact]
    public void A_pipeline_that_reads_the_environment_is_not_kept()
    {
        const string helper = "dynamic helper pick() -> Int { return environment(\"AMPLE_CACHE_TEST\") == \"high\" ? 7 : 2 }";
        string song = Header + Clip("a", NotesA) + Pipe("b", "a.notes |> transpose(pick())");
        NotePipeline.HelperTable table = Helpers(helper);
        NoteFlowCache cache = new();
        IReadOnlyDictionary<string, FlowEntry> high = Run(song, cache, helpers: table, environment: _ => "high");
        Assert.Empty(high["b"].Result.Errors);
        Assert.True(high["b"].Result.Dynamic);
        IReadOnlyDictionary<string, FlowEntry> low = Run(song, cache, helpers: table, environment: _ => "low");
        Assert.Equal(2, cache.Computed);
        Assert.Equal(0, cache.Reused);
        Assert.NotEqual(high["b"].Result.Notes, low["b"].Result.Notes);
    }

    [Fact]
    public void A_pipeline_with_an_observation_statement_is_not_kept()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxFeatures.Observe | SyntaxFeatures.Record);
        string song = Header + Clip("a", NotesA) + Pipe("b", "watched(a.notes)");
        NotePipeline.HelperTable table = Helpers("helper watched(Notes n) -> Notes { debug currentTime().hour; return n |> transpose(+7) }");
        NoteFlowCache cache = new();
        ObservationSink sink = new(level: LogLevel.Debug);
        Run(song, cache, helpers: table, observations: sink);
        IReadOnlyDictionary<string, FlowEntry> again = Run(song, cache, helpers: table, observations: sink);
        Assert.Empty(again["b"].Result.Errors);
        Assert.Equal(2, cache.Computed);
        Assert.Equal(0, cache.Reused);
    }

    [Fact]
    public void A_pipeline_with_an_assertion_statement_is_not_kept()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxFeatures.Observe | SyntaxFeatures.Assert | SyntaxFeatures.Record);
        string song = Header + Clip("a", NotesA) + Pipe("b", "verified(a.notes)");
        NotePipeline.HelperTable table = Helpers("helper verified(Notes n) -> Notes {\n  assert 1 > 0\n  return n |> transpose(+1)\n}");
        ObservationConfig on = ObservationConfig.Resolve([new ConfigLayerInput(
            new ConfigSource(ConfigLayer.Song, "song", 3),
            new Dictionary<string, (string, int)> { ["diagnostics.assertions"] = ("on", 3), ["logging.level"] = ("debug", 3) })]);
        NoteFlowCache cache = new();
        ObservationSink sink = new(level: LogLevel.Debug);
        Run(song, cache, helpers: table, observations: sink, options: _ => on);
        IReadOnlyDictionary<string, FlowEntry> again = Run(song, cache, helpers: table, observations: sink, options: _ => on);
        Assert.Empty(again["b"].Result.Errors);
        Assert.Equal(2, cache.Computed);
        Assert.Equal(0, cache.Reused);
    }

    [Fact]
    public void An_evaluation_that_ended_in_an_error_is_not_kept()
    {
        string song = Header + Clip("a", NotesA) + Pipe("b", "nothing.notes |> transpose(+1)");
        NoteFlowCache cache = new();
        Run(song, cache);
        IReadOnlyDictionary<string, FlowEntry> again = Run(song, cache);
        Assert.NotEmpty(again["b"].Result.Errors);
        Assert.Equal(2, cache.Computed);
        Assert.Equal(0, cache.Reused);
    }

    [Fact]
    public void An_analysis_that_asks_a_stage_to_stop_never_uses_the_cache()
    {
        string song = Header + Clip("a", NotesA) + Pipe("b", "a.notes\n    |> transpose(+3)\n    |> bake s");
        NoteFlowCache cache = new();
        for (int i = 0; i < 2; i++)
            NoteFlow.Analyze(Parser.Parse(song, Corpus.Spec).Blocks, "120", 100_000, null, stopBlock: "b", stopAt: "s", cache: cache);
        Assert.Equal(0, cache.Computed + cache.Reused);
        Assert.Equal(0, cache.Count);
        Run(song, cache);
        Assert.True(cache.Computed > 0);
    }

    [Fact]
    public void An_analysis_under_a_debugger_never_uses_the_cache()
    {
        NoteFlowCache cache = new();
        NotePipeline.AmbientDebug.Value = _ => { };
        try
        {
            Run(Song(), cache);
            Run(Song(), cache);
        }
        finally
        {
            NotePipeline.AmbientDebug.Value = null;
        }

        Assert.Equal(0, cache.Computed + cache.Reused);
    }

    [Fact]
    public void Two_caches_share_nothing()
    {
        NoteFlowCache one = new();
        NoteFlowCache two = new();
        Run(Song(), one);
        Run(Song(), one);
        Assert.Equal(2, one.Computed);
        Assert.Equal(2, one.Reused);
        Run(Song(), two);
        Assert.Equal(2, two.Computed);
        Assert.Equal(0, two.Reused);
        Assert.Equal(2, one.Reused);
    }

    [Fact]
    public void Two_songs_with_the_same_names_never_take_each_others_notes()
    {
        NoteFlowCache cache = new();
        IReadOnlyDictionary<string, FlowEntry> first = Run(Song(NotesA), cache);
        IReadOnlyDictionary<string, FlowEntry> other = Run(Song(NotesOther), cache);
        Assert.Equal(Format(Run(Song(NotesOther), null)), Format(other));
        Assert.NotEqual(Format(first), Format(other));
        Assert.Equal(Format(first), Format(Run(Song(NotesA), cache)));
    }

    [Fact]
    public void Two_texts_of_one_pipeline_keep_their_own_entries()
    {
        static string Alone(string step) => Header + Clip("a", NotesA) + Pipe("b", "a.notes |> " + step);
        NoteFlowCache cache = new();
        Run(Alone("transpose(+3)"), cache);
        Run(Alone("transpose(+5)"), cache);
        long computed = cache.Computed;
        Run(Alone("transpose(+3)"), cache);
        Assert.Equal(computed, cache.Computed);
        Assert.Equal(1, cache.Reused);
    }
}
