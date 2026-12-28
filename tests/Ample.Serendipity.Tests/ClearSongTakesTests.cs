using System.IO;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Tools > Clear the takes of this song: the imported songs on request, the memory of the session (waveforms, controls, measures) cleared with the disk,
/// a stop halfway, a build at the same time, and a build afterwards that makes the same sound again.
/// </summary>
public sealed class ClearSongTakesTests
{
    private const string Inner = """
        composition "inner" { ample 3  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        master out {
          from lead.audio -> audio
        }
        """;

    private const string Outer = """
        composition "outer" { ample 3  tempo 120  master-seed 5 }

        import-amplet intro at 1 for 2 {
          file songs/inner
        }

        master top {
          from intro.audio -> audio
        }
        """;

    private static async Task<T> InProject<T>(Func<StudioSession, Task<T>> body)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-clear-" + Guid.NewGuid().ToString("N"));
        StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), StudioSession.FindAmpleRoot());
        try
        {
            Directory.CreateDirectory(Path.Combine(session.ProjectRoot, "songs"));
            File.WriteAllText(Path.Combine(session.ProjectRoot, "songs", "inner.amplet"), Inner);
            return await body(session);
        }
        finally
        {
            session.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<(BuildOutcome Outcome, byte[] Master)> Build(StudioSession session)
    {
        BuildOutcome outcome = await session.BuildAsync(session.FirstSong, Outer);
        Assert.True(outcome.Audio is not null, outcome.Message);
        using MemoryStream copy = new();
        await outcome.Audio!.CopyToAsync(copy);
        await outcome.Audio.DisposeAsync();
        return (outcome, copy.ToArray());
    }

    [Fact]
    public Task The_blocks_of_the_imported_songs_count_only_when_asked() => InProject(session =>
    {
        IReadOnlySet<string> alone = session.SongBlockNames(Outer, false);
        IReadOnlySet<string> with = session.SongBlockNames(Outer, true);
        Assert.Contains("intro", alone);
        Assert.DoesNotContain("lead", alone);
        Assert.Contains("lead", with);
        Assert.Contains("melody", with);
        Assert.Contains("out", with);
        Assert.Equal(["songs/inner.amplet"], session.ImportedSongPaths(Outer));
        return Task.FromResult(0);
    });

    // tempo 120: bar 3 is second 4
    [Fact]
    public Task The_meter_of_a_block_with_a_place_moves_where_the_block_plays() => InProject(async session =>
    {
        const string placed = """
            composition "placed" { ample 3  tempo 120  master-seed 7 }

            midi-clip melody {
              notes 1:0:4:60:110
              bars 1
            }

            synth late at 3 for 1 {
              from melody.notes -> notes
            }

            synth first at 1 for 1 {
              from melody.notes -> notes
            }

            mixer mix {
              from late.audio -> audio1
              from first.audio -> audio2
            }

            master out {
              from mix.audio -> audio
            }
            """;
        BuildOutcome outcome = await session.BuildAsync(session.FirstSong, placed);
        Assert.True(outcome.Audio is not null, outcome.Message);
        await outcome.Audio!.DisposeAsync();
        Assert.Equal([("late", 4.0), ("first", 0.0)], outcome.Lanes!.Select(l => (l.Source, l.Start)));
        Dictionary<(string Mixer, int Index), float[]> read = session.LaneEnvelopes(outcome.Lanes!, CancellationToken.None);
        float At(int lane, double second) => LaneLevels.PeakAt(read[("mix", lane)], TimeSpan.FromSeconds(second));
        Assert.Equal(0f, At(0, 1));
        Assert.True(At(0, 5) > 0.01f, "no level at bar 3");
        Assert.True(At(1, 1) > 0.01f, "no level at bar 1");
        return 0;
    });

    [Fact]
    public Task Clearing_empties_the_disk_and_the_memory_and_the_next_build_sounds_the_same() => InProject(async session =>
    {
        (BuildOutcome first, byte[] master) = await Build(session);
        session.WavePeaksFor(first.Waves!, CancellationToken.None);   // warm memory: the waveforms of the takes
        Assert.True(session.TakesInMemory > 0);
        LaneSource[] lanes = [.. first.Waves!.Select((w, i) => new LaneSource("mix", i, w.DataId))];
        Assert.NotEmpty(lanes);
        List<string> given = [];
        Dictionary<(string Mixer, int Index), float[]> read = session.LaneEnvelopes(lanes, CancellationToken.None, (lane, _) => { lock (given) given.Add(lane.Mixer + lane.Index); });
        Assert.Equal(lanes.Select(l => l.Mixer + l.Index).Order(), given.Order());   // each lane by itself
        Dictionary<(string Mixer, int Index), float[]> known = session.LaneEnvelopes(lanes, CancellationToken.None);
        Assert.All(read, lane => Assert.Same(lane.Value, known[lane.Key]));   // the second time from memory

        (StorageCleanPlan plan, IReadOnlySet<string> blocks) = await session.PlanSongClearAsync(Outer, true, CancellationToken.None);
        Assert.NotEmpty(plan.TakeIds);
        List<StorageProgress> steps = [];
        long freed = await session.ClearSongAsync(plan, blocks, new Steps(steps), CancellationToken.None);
        Assert.True(freed > 0);
        Assert.NotEmpty(steps);
        Assert.Equal(steps[^1].Total, steps[^1].Done);   // the last step is the whole
        Assert.Equal(0, session.TakesInMemory);   // nothing of a removed take is shown from memory
        Assert.Empty((await session.PlanSongClearAsync(Outer, true, CancellationToken.None)).Plan.TakeIds);   // cold disk: nothing of the song left

        (_, byte[] again) = await Build(session);
        Assert.Equal(master, again);   // the takes are made again, the same
        return 0;
    });

    [Fact]
    public Task A_stop_halfway_leaves_a_store_that_a_second_clear_finishes() => InProject(async session =>
    {
        await Build(session);
        (StorageCleanPlan plan, IReadOnlySet<string> blocks) = await session.PlanSongClearAsync(Outer, true, CancellationToken.None);
        Assert.True(plan.TakeIds.Count > 1);
        using CancellationTokenSource stop = new();
        StopAfterOne halfway = new(stop);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ClearSongAsync(plan, blocks, halfway, stop.Token));
        Assert.Equal(0, session.TakesInMemory);

        (StorageCleanPlan rest, IReadOnlySet<string> restBlocks) = await session.PlanSongClearAsync(Outer, true, CancellationToken.None);
        Assert.True(rest.TakeIds.Count < plan.TakeIds.Count);
        await session.ClearSongAsync(rest, restBlocks, null, CancellationToken.None);
        Assert.Empty((await session.PlanSongClearAsync(Outer, true, CancellationToken.None)).Plan.TakeIds);
        await Build(session);   // and it builds again
        return 0;
    });

    [Fact]
    public Task A_build_at_the_same_time_waits_and_ends_whole() => InProject(async session =>
    {
        (_, byte[] master) = await Build(session);
        (StorageCleanPlan plan, IReadOnlySet<string> blocks) = await session.PlanSongClearAsync(Outer, true, CancellationToken.None);
        Task<long> clearing = session.ClearSongAsync(plan, blocks, null, CancellationToken.None);
        Task<(BuildOutcome, byte[] Master)> building = Build(session);
        await Task.WhenAll(clearing, building);
        Assert.Equal(master, (await building).Master);   // before or after the clear: the same sound, never a half-removed take
        return 0;
    });

    // reports at once (Progress<T> posts to a context the test has not)
    private sealed class Steps(List<StorageProgress> steps) : IProgress<StorageProgress>
    {
        public void Report(StorageProgress value) => steps.Add(value);
    }

    private sealed class StopAfterOne(CancellationTokenSource stop) : IProgress<StorageProgress>
    {
        public void Report(StorageProgress value) => stop.Cancel();
    }
}
