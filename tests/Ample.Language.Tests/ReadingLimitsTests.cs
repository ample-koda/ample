using System.Diagnostics;

namespace Ample.Language.Tests;

/// <summary>
/// A text from outside never decides how deep the parser calls itself (a stack that is full ends the whole server) and never how long it reads
/// (issues 3266, 3267, 3269 and 3295). The sizes are those of a text that Remix takes; without the limits the first group ends the test process.
/// </summary>
public sealed class ReadingLimitsTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";
    private const string Clip = "midi-clip theme at 1 for 1 {\n  notes 1:0:1:60:100\n}\n";
    private const string TooDeep = "chained or nested too deeply";

    private static string Many(int count, Func<int, string> one) => string.Concat(Enumerable.Range(0, count).Select(one));

    private static string Repeat(string text, int count) => Many(count, _ => text);

    private static string Component(string name, string body) =>
        $"component koda.notes.{name} version 1.0.0 {{\n  input source: Notes\n  output notes: Notes\n  process {{\n    emit {body}\n  }}\n}}\n";

    private static string Chain(int clips) =>
        Head + Many(clips - 1, i => $"midi-clip b{i} at 1 for 1 {{\n  notes b{i + 1}.notes |> transpose(0st)\n}}\n")
        + $"midi-clip b{clips - 1} at 1 for 1 {{\n  notes 1:0:1:60:100\n}}\n";

    /// <summary>The songs of issues 3314, 3315 and 3339: each of them ended the process of the server.</summary>
    [Theory]
    [InlineData("let")]
    [InlineData("type")]
    [InlineData("conditional")]
    [InlineData("property")]
    public void A_song_that_ended_the_server_gets_a_message(string shape)
    {
        string nested = Repeat("1?", 60_000) + "1" + Repeat(":1", 60_000);
        string song = Head + shape switch
        {
            "let" => Many(20_000, i => $"let k{i}=k{i + 1}\n") + "let k20000=1\n" + Clip + "midi-clip n at 1 for 1 {\n  notes theme.notes |> transpose(k0)\n}\n",
            "type" => "helper f(" + Repeat("a<", 80_000) + "b" + Repeat(">", 80_000) + " x) { return 0 }\n" + Clip,
            "conditional" => "helper h(Int x) -> Int {\n  return " + nested + "\n}\n" + Clip,
            _ => "component koda.notes.c version 1.0.0 {\n  property p: Int = " + nested + "\n  input source: Notes\n  output notes: Notes\n  process {\n    emit source\n  }\n}\n" + Clip,
        };
        Assert.Contains(Parse(song).Diagnostics, d => d.Severity == Severity.Error);
    }

    /// <summary>The limit is a count. The real stack held more or fewer constants as .NET had optimized the evaluator, so the same song passed or failed.</summary>
    [Fact]
    public void Constants_that_read_each_other_in_a_row_have_a_counted_limit()
    {
        static string Row(int constants) => Head + Many(constants - 1, i => $"let k{i} = k{i + 1}\n") + $"let k{constants - 1} = 1st\n" + Clip
            + "midi-clip n at 1 for 1 {\n  notes theme.notes |> transpose(k0)\n}\n";
        Assert.DoesNotContain(Parse(Row(NotePipeline.MaxConstantDepth)).Diagnostics, d => d.Severity == Severity.Error);
        Diagnostic error = Assert.Single(Parse(Row(NotePipeline.MaxConstantDepth + 1)).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("AMP5712", error.Code);
        Assert.Contains($"More than {NotePipeline.MaxConstantDepth} constants", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A note is written once per bar it crosses: a few characters asked for 250 million pieces (issue 3332).</summary>
    [Theory]
    [InlineData("1:0:999999999:60:100", 1)]
    [InlineData("1:0:40000:60:100", 101)]   // each is allowed, together they are too long
    public void Notes_that_cross_too_many_bars_are_refused(string note, int count)
    {
        List<PipeIssue> issues = [];
        Assert.Empty(NotePipeline.ReadNotes(string.Join(' ', Enumerable.Repeat(note, count)), issues));
        Assert.Equal("cap-events", Assert.Single(issues).Id);
    }

    [Fact]
    public void A_note_of_ten_thousand_bars_is_still_written()
    {
        List<PipeIssue> issues = [];
        List<PipeNote> events = NotePipeline.ReadNotes("1:0:40000:60:100", issues);
        Assert.Empty(issues);
        Assert.Equal(10_000, NotePipeline.WriteNotes(events).Split(' ').Length);
    }

    [Fact]
    public void Steps_that_make_notes_too_long_are_told_and_not_written()
    {
        AmpleDocument doc = Parse(Head + Clip + "midi-clip n at 1 for 1 {\n  notes theme.notes" + Repeat(" |> stretch(64)", 4) + "\n}\n");
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP5701" && d.Message.Contains("cross more than 1000000 bars", StringComparison.Ordinal));
        Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => NotePipeline.WriteNotes([new PipeNote(0, long.MaxValue / 2048, 60, 100, "", "")]));
    }

    /// <summary>The indent grew with every level, so the text grew with the square of the depth: 48 KB asked for gigabytes (issue 3342).</summary>
    [Theory]
    [InlineData("helper h(Int x) -> Int {\n")]
    [InlineData("view {\n")]
    public void Formatting_a_deep_song_stays_small(string open)
    {
        string song = Head + open + Repeat("{\n", 60_000) + "let a = 1\n" + Repeat("}\n", 60_000) + "}\n";
        string formatted = Formatter.Format(song, Corpus.Spec);
        Assert.InRange(formatted.Length, song.Length, 131L * 121_000);
        Assert.Equal(formatted, Formatter.Format(formatted, Corpus.Spec));
        Assert.Equal(Words(song), Words(formatted));   // only the spaces at the start of a line change
    }

    private static string Words(string text) => string.Join('\n', text.Split('\n').Select(l => l.Trim())).Trim();

    // what a stranger gets, on a machine that is busy with other tests: the same work with ten times the time
    private static AmpleDocument Parse(string song, double seconds = 30)
    {
        using IDisposable inForce = new EvaluationAllowance(long.MaxValue, TimeSpan.FromSeconds(seconds), 1L << 40).Use();
        return Parser.Parse(song, Corpus.Spec);
    }

    [Theory]
    [InlineData("a {")]
    [InlineData("a { x 1  b 2 {")]
    [InlineData("a {\n")]
    public void Sections_in_sections_end_at_eight_levels_whatever_the_text_asks(string open)
    {
        foreach (string end in new[] { string.Empty, Repeat("}", 20_000 * open.Count(c => c == '{')) + "\n}\n" + Clip })
        {
            AmpleDocument doc = Parse(Head + "synth s at 1 for 1 {\n  " + Repeat(open, 20_000) + end);
            Assert.Single(doc.Diagnostics, d => d.Message.Contains("at most 8 deep", StringComparison.Ordinal));
            if (end.Length > 0) Assert.Contains(doc.Blocks, b => b.Name == "theme");   // the rest of the song is read
        }
    }

    [Fact]
    public void Clips_that_read_each_other_in_a_row_have_a_limit()
    {
        Assert.Empty(Parse(Chain(NoteFlow.MaxChain)).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message));
        foreach (int clips in new[] { NoteFlow.MaxChain + 1, 5000 })
        {
            AmpleDocument doc = Parse(Chain(clips));
            Diagnostic first = doc.Diagnostics.First(d => d.Severity == Severity.Error && d.Message.Contains("clips read each other in a row", StringComparison.Ordinal));
            Assert.Equal("AMP2028", first.Code);
            Assert.Contains($"more than {NoteFlow.MaxChain} clips", first.Message, StringComparison.Ordinal);
            Assert.Equal(clips, doc.Blocks.Count);
        }
    }

    [Fact]
    public void A_long_chain_of_clips_that_is_read_from_its_end_is_no_chain()
    {
        // every clip reads the one above it, which is worked out already
        string song = Head + Clip + Many(2000, i => $"midi-clip b{i} at 1 for 1 {{\n  notes {(i == 0 ? "theme" : $"b{i - 1}")}.notes |> transpose(0st)\n}}\n");
        Assert.DoesNotContain(Parse(song).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("notes f(", "a=", "1)")]
    [InlineData("notes theme.notes |> transpose(", "1 == 1 ? 1st : ", "1st)")]
    public void A_chain_without_brackets_has_the_limit_of_the_tree(string before, string link, string after)
    {
        foreach (int links in new[] { 201, 20_000 })
        {
            AmpleDocument doc = Parse(Head + Clip + "midi-clip b at 1 for 1 {\n  " + before + Repeat(link, links) + after + "\n}\n");
            Assert.Contains(doc.Diagnostics, d => d.Message.Contains(TooDeep, StringComparison.Ordinal));
        }

        AmpleDocument few = Parse(Head + Clip + "midi-clip b at 1 for 1 {\n  " + before + Repeat(link, 50) + after + "\n}\n");
        Assert.DoesNotContain(few.Diagnostics, d => d.Message.Contains(TooDeep, StringComparison.Ordinal));
    }

    [Fact]
    public void A_type_in_types_has_the_limit_of_the_tree()
    {
        string deep = Repeat("List<", 20_000) + "Int" + Repeat(">", 20_000);
        Assert.Contains(Parse(Head + "type t = " + deep + "\n" + Clip).Diagnostics, d => d.Message.Contains(TooDeep, StringComparison.Ordinal));
        Assert.Contains(Parse(Head + "helper f(" + deep + " x) -> Int { return 1 }\n" + Clip).Diagnostics, d => d.Message.Contains(TooDeep, StringComparison.Ordinal));
    }

    [Fact]
    public void Constants_and_calls_of_components_in_each_other_end()
    {
        Assert.Contains(Parse(Head + Many(9000, i => $"let c{i} = {(i < 8999 ? $"c{i + 1}" : "1")}\n") + Clip).Blocks, b => b.Name == "theme");
        string calls = Component("a", "source") + Component("b", Repeat("koda.notes.a(", 6000) + "source" + Repeat(")", 6000));
        Assert.Contains(Parse(calls + Head + Clip).Diagnostics, d => d.Severity == Severity.Error);
    }

    private static string Audio(string name, string body) =>
        $"component koda.audio.{name} version 1.0.0 current {{\n  input source: Audio\n  output audio: Audio\n  process audio {{\n{body}  }}\n}}\n";

    [Theory]
    [InlineData("(")]
    [InlineData("mix(source, ")]
    public void An_expression_of_an_audio_process_has_a_depth(string open)
    {
        string Of(int levels) => Audio("b", "    emit " + Repeat(open, levels) + "source" + new string(')', levels) + "\n") + Head;
        AmpleDocument deep = Parse(Of(20_000));
        Assert.Single(deep.Diagnostics, d => d.Message.Contains("nested too deeply", StringComparison.Ordinal));
        Assert.Empty(Parse(Of(60)).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Message));
    }

    [Fact]
    public void An_audio_component_that_is_called_many_times_on_every_level_is_built_once()
    {
        // each calls the next 60 times, so the last would be built 60 * 60 * 60 * 60 times
        string song = Many(5, i => Audio($"c{i}", i == 4 ? "    emit source |> gain(-1dB)\n" : Many(60, k => $"    let a{k} = source |> koda.audio.c{i + 1}()\n") + "    emit a0\n"));
        Stopwatch clock = Stopwatch.StartNew();
        Assert.Empty(Parse(song + Head).Diagnostics.Select(d => d.Message));
        // test-pattern-ok: a liveness bound: well under a second against minutes, not a budget
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 20);
    }

    [Fact]
    public void A_component_is_worked_out_once_however_many_ways_lead_to_it()
    {
        // each calls the next two: 60 of them have more ways through than can ever be walked
        string song = Many(60, i => Component($"c{i}", "source" + (i < 59 ? $" |> koda.notes.c{i + 1}()" : string.Empty) + (i < 58 ? $" |> koda.notes.c{i + 2}()" : string.Empty)));
        AmpleDocument doc = Parse(song + Head + Clip);
        Assert.Equal(60 - ComponentNesting.MaxDepth - 1, doc.Diagnostics.Count(d => d.Code == "AMP2233"));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP5701");
    }

    [Fact]
    public void A_ring_of_components_is_told_in_a_message_that_fits()
    {
        AmpleDocument doc = Parse(Many(400, i => Component($"c{i}", $"source |> koda.notes.c{(i + 1) % 400}()")) + Head + Clip);
        Assert.Equal(400, doc.Diagnostics.Count(d => d.Code == "AMP2247"));
        Assert.All(doc.Diagnostics.Where(d => d.Code == "AMP2247"), d => Assert.InRange(d.Message.Length, 10, 2000));   // not all 400 names, 400 times
    }

    [Theory]
    [InlineData("sum")]
    [InlineData("sections")]
    [InlineData("places")]
    [InlineData("helpers")]
    public void A_text_of_the_size_Remix_takes_is_read_in_time(string shape)
    {
        string song = shape switch
        {
            "sum" => Head + "helper f(Int x) -> Int {\n  return x" + Repeat("+x", 32_000) + "\n}\n" + Clip,
            "sections" => Head + "synth s at 1 for 1 {\n" + Many(15_000, i => $"  a b{i} {{ }}\n") + "}\n",
            "places" => Head + "midi-clip theme at " + string.Join(", ", Enumerable.Range(1, 20_000).Select(i => $"{i} for 1")) + " {\n  notes 1:0:1:60:100\n}\n",
            _ => Head + Many(5000, i => $"helper f{i}(Int x) -> Int {{ return {(i < 4999 ? $"f{i + 1}(x)" : "x")} }}\n") + Clip,
        };

        // reading work is counted by a clock that stands still, so what is left is the time itself: far under what each of these took before (4 to 20 s)
        Stopwatch clock = Stopwatch.StartNew();
        AmpleDocument doc = Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP5701");
        // test-pattern-ok: a liveness bound: well under a second against minutes, not a budget
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 15);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Reading_ends_at_twice_the_allowance_with_one_message(int what)
    {
        // a clock that goes on by a second each time it is read, or next to no memory
        long ticks = 0;
        EvaluationAllowance allowance = what == 0
            ? new(long.MaxValue, TimeSpan.FromSeconds(5), 1L << 40, () => ticks += Stopwatch.Frequency)
            : new(long.MaxValue, TimeSpan.FromHours(1), 200_000);
        string song = Head + Many(3000, i => $"midi-clip b{i} at 1 for 1 {{\n  notes 1:0:1:60:100\n}}\n");
        AmpleDocument doc;
        using (allowance.Use()) doc = Parser.Parse(song, Corpus.Spec);
        Diagnostic only = Assert.Single(doc.Diagnostics);
        Assert.Equal("AMP5701", only.Code);
        Assert.Contains("not read further", only.Message, StringComparison.Ordinal);
        Assert.True(allowance.ReadingStopped);
        if (what == 0) Assert.InRange(ticks / Stopwatch.Frequency, 10, 12);

        using (allowance.Use())
        {
            Assert.Throws<ReadingStoppedException>(() => Sections.Read(["voice kick { decay 900ms }"], 0, 0, []));   // nobody after it goes on
        }

        Assert.Equal(3000, Parser.Parse(song, Corpus.Spec).Blocks.Count);   // and without an allowance nothing changes
    }

    [Fact]
    public void Very_many_messages_on_one_line_are_placed_in_time()
    {
        const int Count = 300_000;
        Stopwatch clock = Stopwatch.StartNew();
        AmpleDocument read = Parse(Head + "synth s at 1 for 1 {\n  é𝄞" + Repeat("}", Count) + "\n");
        // test-pattern-ok: a liveness bound: under a second against a minute, not a budget
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 10);

        // each is one column on from the one before; the clef is two chars and one column
        int[] columns = [.. read.Diagnostics.Where(d => d.Code == "AMP1100").Select(d => d.Col).Order()];
        Assert.InRange(columns.Length, Count - 2, Count);
        Assert.Equal(columns.Length, columns.Distinct().Count());
        Assert.Equal(2 + 2 + Count, columns[^1]);
    }

    /// <summary>
    /// Everything that opens something, twenty thousand times in every place of a song that is read by a reader of its own. A reader that calls itself without a limit ends
    /// this process: a new one of those is found here, also when nobody thought of it (the audio process was missed in 2026-11 and 2026-12).
    /// </summary>
    [Theory]
    [MemberData(nameof(Places))]
    public void No_place_of_a_song_can_be_nested_until_the_process_ends(string place)
    {
        string[] openers =
        [
            "(", "[", "{", "a {", "a(", "a.b(", "a[", "a = ", "a=", "x + ", "x |> ", "x |> f(", "-", "!", "not ", "if x { ", "if (", "else if x { ", "1 ? 2 : ", "x => ",
            "List<", "{a: ", "try { ", "for i in 0..2 { ", "let a = ", "mix(", "mix(source, ", "source |> duck(key=(", "\"", "<", "x -> ", "kick + ", "kick then ", "#[", "/*", "/**", "$(",
        ];
        foreach (string opener in openers)
        {
            // left open, and closed: what each opener opens, from the last one back
            string closers = string.Concat(opener.Reverse().Select(c => "([{<".IndexOf(c, StringComparison.Ordinal) is >= 0 and int i ? ")]}>"[i].ToString() : string.Empty));
            foreach (string end in closers.Length == 0 ? ["x"] : new[] { string.Empty, "x" + Repeat(closers, 20_000) })
            {
                Assert.NotNull(Parse(place.Replace("@", Repeat(opener, 20_000) + end, StringComparison.Ordinal), 1).Diagnostics);
            }
        }
    }

    /// <summary>The places of a song, each with an @ for the text.</summary>
    public static TheoryData<string> Places => new(
        "@",
        "composition \"t\" { ample 4  @ }\n",
        Head + "synth s at 1 for 1 {\n  @\n}\n",
        Head + "synth s at 1 for 1 {\n  cutoff @\n}\n",
        Head + "synth s at 1 for 1 {\n  osc 1 { @ }\n}\n",
        Head + "synth s at @ {\n  cutoff 100 Hz\n}\n",
        Head + "midi-clip c at 1 for 1 {\n  notes @\n}\n",
        Head + "midi-clip c at 1 for 1 {\n  volume @\n}\n",
        Head + "drums d at 1 for 1 {\n  pattern \"@\"\n}\n",
        Head + "drums d at 1 for 1 {\n  snare = @\n}\n",
        Head + "sequencer q at 1 for 1 {\n  @\n}\n",
        Head + "view v {\n  @\n}\n",
        Head + "timeline {\n  @\n}\n",
        Head + "settings {\n  @\n}\n",
        Head + "let a = @\n",
        Head + "type t = @\n",
        Head + "error E { @ }\n",
        Head + "helper f(@) -> Int { return 1 }\n",
        Head + "helper f(Int x) -> Int {\n  @\n}\n",
        Head + "helper f(Int x) -> Int {\n  return @\n}\n",
        "import @\n" + Head,
        "module m {\n  @\n}\n" + Head,
        "component koda.notes.a version 1.0.0 current {\n  @\n}\n" + Head,
        "component koda.notes.a version 1.0.0 current {\n  input source: Notes\n  property p: @\n  output notes: Notes\n  process {\n    emit source\n  }\n}\n" + Head,
        "component koda.notes.a version 1.0.0 current {\n  input source: Notes\n  output notes: Notes\n  ui {\n    @\n  }\n  process {\n    emit source\n  }\n}\n" + Head,
        "component koda.notes.a version 1.0.0 current {\n  input source: Notes\n  output notes: Notes\n  process {\n    @\n  }\n}\n" + Head,
        "component koda.notes.a version 1.0.0 current {\n  input source: Notes\n  output notes: Notes\n  process {\n    emit @\n  }\n}\n" + Head,
        "component koda.audio.a version 1.0.0 current {\n  input source: Audio\n  output audio: Audio\n  process audio {\n    @\n  }\n}\n" + Head,
        "component koda.audio.a version 1.0.0 current {\n  input source: Audio\n  output audio: Audio\n  process audio {\n    emit @\n  }\n}\n" + Head,
        "component koda.audio.a version 1.0.0 current {\n  input source: Audio\n  output audio: Audio\n  process audio {\n    let v = @\n    emit source |> gain(v)\n  }\n}\n" + Head,
        "component koda.audio.a version 1.0.0 current {\n  input source: Audio\n  output audio: Audio\n  process audio {\n    if @ {\n    emit source\n    }\n  }\n}\n" + Head);
}
