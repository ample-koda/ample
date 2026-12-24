using System.Diagnostics;

namespace Ample.Language.Tests;

/// <summary>What a host gives all evaluations of one task together (security finding 164): steps, time and memory, also for a parse inside the parse.</summary>
public sealed class EvaluationAllowanceTests
{
    private static readonly TimeSpan Long = TimeSpan.FromHours(1);

    private const long MuchMemory = 1L << 40;

    /// <summary>A song of clips that each work through a helper of about <paramref name="rounds"/> times 100 loop turns.</summary>
    private static string Song(int clips, int rounds, string settings = "", string body = "x = x + 1") =>
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n" + settings
        + "helper work(Notes s) -> Notes {\n  var x = 0\n  for i in 0.." + rounds + " {\n    for j in 0..100 {\n      " + body + "\n    }\n  }\n  return s\n}\n"
        + "midi-clip theme at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
        + string.Concat(Enumerable.Range(0, clips).Select(i => $"midi-clip c{i} at 1 for auto {{\n  notes theme.notes |> work()\n}}\n"));

    private static int Stopped(AmpleDocument doc) => doc.Diagnostics.Count(d => d.Code == "AMP5701" && d.Message.Contains("the check used", StringComparison.Ordinal));

    private static AmpleDocument Parse(string song, EvaluationAllowance? allowance)
    {
        using IDisposable? inForce = allowance?.Use();
        return Parser.Parse(song, Corpus.Spec);
    }

    [Fact]
    public void The_clips_of_a_song_share_the_steps_and_the_ones_after_the_end_are_not_started()
    {
        string song = Song(8, 50);
        Assert.DoesNotContain(Parse(song, null).Diagnostics, d => d.Severity == Severity.Error);

        // one clip fits in this many steps, eight do not
        EvaluationAllowance allowance = new(100_000, Long, MuchMemory);
        AmpleDocument doc = Parse(song, allowance);
        Assert.InRange(Stopped(doc), 1, 7);
        Assert.Contains("steps", allowance.Spent, StringComparison.Ordinal);
        Assert.Equal(9, doc.Blocks.Count);   // the rest of the check is there

        Assert.DoesNotContain(Parse(song, null).Diagnostics, d => d.Severity == Severity.Error);   // and nothing stays behind on the thread
    }

    [Fact]
    public void The_time_counts_for_the_whole_task()
    {
        // a clock that goes on by a second each time it is read: no waiting, and the same end on every machine
        long ticks = 0;
        EvaluationAllowance allowance = new(long.MaxValue, TimeSpan.FromSeconds(20), MuchMemory, () => ticks += Stopwatch.Frequency);
        AmpleDocument doc = Parse(Song(6, 200), allowance);
        Assert.Contains("20 seconds", allowance.Spent, StringComparison.Ordinal);
        Assert.InRange(Stopped(doc), 1, 6);
        Assert.InRange(ticks / Stopwatch.Frequency, 20, 25);   // nothing worked on after the end
    }

    [Fact]
    public void A_raised_fuel_limit_does_not_raise_the_allowance()
    {
        EvaluationAllowance allowance = new(300_000, Long, MuchMemory);
        AmpleDocument doc = Parse(Song(1, 9000, "settings {\n  limits.fuel 100000000\n}\n"), allowance);
        Assert.Equal(1, Stopped(doc));
    }

    [Fact]
    public void Texts_that_pile_up_stop_at_the_memory()
    {
        const string hoard = "x = x + 1\n      t = t + \"0123456789012345678901234567890123456789012345678901234567890123456789\"";
        string song = Song(1, 100, body: hoard).Replace("  var x = 0\n", "  var x = 0\n  var t = \"\"\n", StringComparison.Ordinal);
        EvaluationAllowance enough = new(long.MaxValue, Long, MuchMemory), little = new(long.MaxValue, Long, 20_000_000);
        Assert.Equal(0, Stopped(Parse(song, enough)));
        Assert.Null(enough.Spent);
        Assert.Equal(1, Stopped(Parse(song, little)));
        Assert.Contains("MB of memory", little.Spent, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pipeline_without_helpers_and_the_voice_lines_of_a_drums_block_count_too()
    {
        const string head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";
        EvaluationAllowance allowance = new(3, Long, MuchMemory);
        AmpleDocument clip = Parse(
            head + "midi-clip theme at 1 for 1 {\n  notes 1:0:1:60:100\n}\nmidi-clip high at 1 for auto {\n  notes theme.notes |> transpose(+12) |> transpose(+1)\n}\n", allowance);
        Assert.Equal(1, Stopped(clip));

        AmpleDocument drums = Parse(
            head + "drums d at 1 for 1 {\n  pattern \"kick:x...x...x...x...\"\n  snare = kick | reverse()\n}\n", new EvaluationAllowance(1, Long, MuchMemory));
        Assert.Contains(drums.Diagnostics, d => d.Code == "AMP2102" && d.Message.Contains("the check used", StringComparison.Ordinal));
    }

    [Fact]
    public void Several_clips_are_worked_out_in_one_go_and_give_what_each_gives_alone()
    {
        string song = Song(3, 1);
        ParseOptions options = new() { NoteLimit = NotePipeline.HardCap };
        var all = NoteBake.OriginsOf(song, Corpus.Spec, ["c0", "c2", "theme", "nobody"], options);
        Assert.Equal(["c0", "c2"], all.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(NoteBake.Origins(song, Corpus.Spec, "c2", options), all["c2"]);
        Assert.NotEmpty(all["c2"]);
    }

    [Fact]
    public void An_evaluation_thread_has_the_allowance_of_the_thread_that_started_it()
    {
        EvaluationAllowance allowance = new(10, Long, MuchMemory);
        using (allowance.Use()) Assert.Same(allowance, NotePipeline.EvaluationStack.Run(() => EvaluationAllowance.Current));   // a fork is made there
        Assert.Null(NotePipeline.EvaluationStack.Run(() => EvaluationAllowance.Current));
    }
}
