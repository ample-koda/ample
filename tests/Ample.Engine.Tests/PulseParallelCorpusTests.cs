using Xunit.Abstractions;
using Corpus = Ample.Core.Tests.PulseParallelCorpus;

namespace Ample.Core.Tests;

/// <summary>
/// T11 step S0: the determinism corpus helper (<see cref="PulseParallelCorpus"/>) run on today's serial planner, and the mutation checks of its comparison.
/// What these tests establish is the reference: a serial run is equal to another serial run, to a run in the opposite order and to Build's bytes. S2 adds the
/// parallel driver with 1, 2, 4 and 8 workers and seeded jitter and compares with the same <see cref="Corpus.Compare"/>.
/// </summary>
[Collection("Performance")]
public sealed class PulseParallelCorpusTests(ITestOutputHelper output)
{
    public static TheoryData<string> CaseNames() => [.. Corpus.Cases.Select(c => c.Name)];

    [Fact]
    public void The_corpus_names_the_risky_shapes_of_the_design()
    {
        string[] all = [.. Corpus.Cases.Select(c => c.Name + " " + c.Song)];
        Assert.Contains(all, s => s.Contains("reverse back", StringComparison.Ordinal));
        Assert.Contains(all, s => s.Contains("convolution verb", StringComparison.Ordinal));
        Assert.Contains(all, s => s.Contains("follow env", StringComparison.Ordinal));
        Assert.Contains(all, s => s.Contains("vocoder v", StringComparison.Ordinal));
        Assert.Contains(all, s => s.Contains("gm lead", StringComparison.Ordinal));
        Assert.Contains(all, s => s.Contains("-> key", StringComparison.Ordinal));
        Assert.Contains(all, s => s.Contains("audio12", StringComparison.Ordinal));
        Assert.Contains(all, s => s.Contains("phaser", StringComparison.Ordinal) && s.Contains("flanger", StringComparison.Ordinal));
        Assert.All(Corpus.Cases, c => Assert.Contains(c.Requests, r => r.Block == "master"));
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    [Trait("Speed", "Slow")]
    public async Task A_serial_run_is_Builds_bytes_and_equals_another_serial_run_and_the_opposite_order(string name)
    {
        CorpusCase corpus = Corpus.Cases.Single(c => c.Name == name);
        using Corpus.Built built = await Corpus.Built.CreateAsync(corpus);
        CorpusRun first = Corpus.Run(built);
        output.WriteLine($"{name}: {first.Keys.Count} keys, {first.SegmentHashes.Count} segment hashes, {first.Transitions.Count} transitions, "
            + $"{first.MadeSegments.Count} made, {first.Advanced} advanced, {first.Reused} reused; {corpus.Risk}");
        Assert.Empty(Corpus.Problems(first));
        Assert.NotEmpty(first.Keys);
        Assert.All(first.ResultHashes.Keys, k => Assert.Contains(first.BuildDiffer, d => d.Key == k));

        Assert.Empty(Corpus.Compare(first, Corpus.Run(built)));

        // the order of the requests changes the work (which bars are advanced from which state) but never what is published or returned
        CorpusRun reversed = Corpus.Run(built, new CorpusOptions(ReverseOrder: true));
        Assert.Empty(Corpus.Problems(reversed));
        Assert.Empty(Corpus.Compare(first, reversed, compareWork: false));
    }

    [Fact]
    public async Task The_serial_driver_refuses_more_than_one_worker_and_never_runs_serially_in_silence()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Corpus.Cases[0]);
        Assert.Throws<NotSupportedException>(() => Corpus.Run(built, new CorpusOptions(Workers: 2), new SerialCorpusDriver()));
    }

    [Fact]
    public void Jitter_is_repeatable_for_a_seed_and_absent_for_seed_zero()
    {
        CorpusJitter none = new(0), a = new(7), b = new(7);
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 50; i++) none.Point("x");
        Assert.True(clock.ElapsedMilliseconds < 50, "seed 0 sleeps");
        for (int i = 0; i < 20; i++)
        {
            a.Point("claim");
            b.Point("claim");
        }

        Assert.Equal(20, a.Points);
        Assert.Equal(a.Points, b.Points);
    }

    // ---------------------------------------------------------------- the mutation checks of the comparison

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_comparison_catches_one_sample_that_differs_and_two_segments_that_traded_places()
    {
        CorpusCase corpus = Corpus.Cases.Single(c => c.Name == "mixer-many-inputs");
        using Corpus.Built built = await Corpus.Built.CreateAsync(corpus);
        CorpusRun run = Corpus.Run(built);
        Assert.Empty(Corpus.Compare(run, run));

        // one sample of one segment off by one least significant bit: its hash must change and the comparison must name that segment
        short[][] frames = [.. built.Wanted["master"].Select(c => c.AsSpan(3 * PulseSegmentPlannerTests.Bar, PulseSegmentPlannerTests.Bar).ToArray())];
        string clean = Corpus.Hash(frames);
        Assert.Equal(clean, run.SegmentHashes["master@3"]);   // the stored segment is Build's bytes, so the clean hash is the one the run recorded
        frames[1][12345] ^= 1;
        string mutated = Corpus.Hash(frames);
        Assert.NotEqual(clean, mutated);
        Dictionary<string, string> hashes = new(run.SegmentHashes, StringComparer.Ordinal) { ["master@3"] = mutated };
        List<string> one = Corpus.Compare(run, run with { SegmentHashes = hashes });
        Assert.Single(one);
        Assert.Contains("master@3", one[0], StringComparison.Ordinal);
        Assert.NotEmpty(Corpus.Compare(run, run with { ResultHashes = new Dictionary<string, string>(run.ResultHashes) { ["master@3+1"] = mutated } }));
        Assert.NotEmpty(Corpus.Problems(run with { BuildDiffer = new Dictionary<string, int>(run.BuildDiffer) { ["master@3+1"] = 1 } }));

        // two segments that traded places (the same bytes, in the wrong place) and a list that lost its order
        string x = run.SegmentHashes["master@0"], y = run.SegmentHashes["master@3"];
        Assert.NotEqual(x, y);
        Dictionary<string, string> swapped = new(run.SegmentHashes, StringComparer.Ordinal) { ["master@0"] = y, ["master@3"] = x };
        Assert.Equal(2, Corpus.Compare(run, run with { SegmentHashes = swapped }).Count);
        Assert.NotEmpty(Corpus.Compare(run, run with { Keys = [.. run.Keys.Reverse()] }));
        Assert.NotEmpty(Corpus.Compare(run, run with { Transitions = [.. run.Transitions.Reverse()] }));
        Assert.NotEmpty(Corpus.Compare(run, run with { MadeSegments = [.. run.MadeSegments, run.MadeSegments[0]] }));   // a segment made twice
        Assert.NotEmpty(Corpus.Problems(run with { MadeSegments = [.. run.MadeSegments, run.MadeSegments[0]] }));
        Assert.Empty(Corpus.Compare(run, run with { Transitions = [.. run.Transitions.Reverse()] }, compareWork: false));   // the work is left out on request
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_whose_gains_are_in_another_order_is_a_different_run()
    {
        CorpusCase corpus = Corpus.Cases.Single(c => c.Name == "mixer-many-inputs");
        CorpusCase reordered = corpus with { Song = Corpus.ManyReorderedGains(12) };
        Assert.NotEqual(corpus.Song, reordered.Song);
        using Corpus.Built a = await Corpus.Built.CreateAsync(corpus);
        using Corpus.Built b = await Corpus.Built.CreateAsync(reordered);
        CorpusRun first = Corpus.Run(a), second = Corpus.Run(b);
        Assert.Empty(Corpus.Problems(second));   // each run is Build's bytes for its own song
        List<string> differences = Corpus.Compare(first, second);
        output.WriteLine(string.Join("\n", differences.Take(6)));
        Assert.Contains(differences, d => d.StartsWith("key ", StringComparison.Ordinal));
        Assert.Contains(differences, d => d.StartsWith("segment hash master@", StringComparison.Ordinal));
        Assert.Contains(differences, d => d.StartsWith("result hash master@", StringComparison.Ordinal));
    }
}
