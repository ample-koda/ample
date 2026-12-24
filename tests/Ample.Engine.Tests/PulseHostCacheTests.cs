using System.Diagnostics;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The checkpoint cache of a host that opens every song in a new temporary folder (addendum C of plan-seek): the keys do not name the folder, a second open finds what the first
/// walked, and a change of the song, of a file or of the clock still misses. The store's cap removes the oldest files first.
/// </summary>
public sealed class PulseHostCacheTests(ITestOutputHelper output)
{
    private const int Bars = 12;

    private static string Song(string feedback = "40") => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G Am F C G\n}}\n"
        + $"synth pad at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"delay fx {{\n  time 300 ms\n  feedback {feedback} %\n  from pad.audio -> audio\n}}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    private static PulseOptions Exact(string folder) => PulseOptions.Default with { Mode = PulseMode.Exact, CheckpointFolder = folder, CheckpointBytes = 1L << 30 };

    private static string NewCacheFolder() => Path.Combine(Path.GetTempPath(), "ample-host-cache-test-" + Guid.NewGuid().ToString("N"));

    // the checkpoints of the whole song: every block the walk keeps a state of has reached the last bar line, made by the walk or by the feeder on its way (with
    // LearnStates the feeder writes the state at every bar it makes; since the walk starts after the first start, it finds this short song already done:
    // "walked 0 bars in 90 s" was the old wait, for bars of the walk only). A background job: waited for up to a deadline
    private async Task<bool> CoveredAsync(PulseSession session)
    {
        Stopwatch watch = Stopwatch.StartNew();
        SegmentPlanner planner = session.CheckpointPlanner;
        bool Covered() => planner.WalkedBlocks.Count > 0 && planner.WalkedBlocks.All(b => planner.WalkFrontier(b) >= Bars - 1);
        while (!Covered() && watch.Elapsed < TimeSpan.FromSeconds(90)) await Task.Delay(50);
        output.WriteLine($"{string.Join(", ", planner.WalkedBlocks.Select(b => b + " at bar " + planner.WalkFrontier(b)))} after {watch.Elapsed.TotalSeconds:0.0} s "
            + $"({planner.WalkedBars} bars by the walk)");
        return Covered();
    }

    // seeks to the start of a bar and pulls one bar of sound (or fails after a minute)
    private static async Task PullAfterSeekAsync(PulseSession session, int bar)
    {
        session.Input.Seek(bar * P.Bar);
        short[] left = new short[512], right = new short[512];
        Stopwatch watch = Stopwatch.StartNew();
        long got = 0;
        while (got < P.Bar && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) await Task.Delay(2);
            got += n;
        }

        Assert.True(got >= P.Bar, "no sound after the seek");
    }

    private static async Task<PulseSession> OpenAsync(EngineRig rig, string song, string folder) =>
        await PulseSession.OpenAsync(rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot, Exact(folder));

    /// <summary>Pins: with a host folder the walk at open writes the checkpoints there (not in the project), and a second open in ANOTHER project folder finds them and renders no bar.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_second_open_of_the_same_song_in_another_folder_reuses_the_checkpoints_and_a_seek_renders_no_bar()
    {
        string cache = NewCacheFolder();
        try
        {
            using (EngineRig first = await EngineRig.CreateAsync())
            using (PulseSession one = await OpenAsync(first, Song(), cache))
            {
                Assert.True(await CoveredAsync(one), "the first open made no checkpoint of the whole song");
                Assert.False(Directory.Exists(Path.Combine(first.ProjectRoot, ".ample", "pulse-state")), "the project's own folder was used");
            }

            Assert.NotEmpty(Directory.GetFiles(cache, "*", SearchOption.AllDirectories));
            using EngineRig second = await EngineRig.CreateAsync();   // another project folder, as another temporary stage is
            Assert.NotEqual(Path.GetFullPath(second.ProjectRoot), Path.GetFullPath(second.ProjectRoot + "x"));
            using PulseSession two = await OpenAsync(second, Song(), cache);
            two.Input.Seek(9L * P.Bar);
            short[] left = new short[512], right = new short[512];
            Stopwatch watch = Stopwatch.StartNew();
            long got = 0;
            while (got < P.Bar && watch.Elapsed < TimeSpan.FromSeconds(60))
            {
                int n = two.Input.Pull(left, right);
                if (n == 0) await Task.Delay(2);
                got += n;
            }

            Assert.True(got >= P.Bar, "no sound after the seek");
            output.WriteLine($"second open: {two.CheckpointPlanner.AdvancedBars.Count} bars rendered, {two.CheckpointPlanner.DiskTransitions} transitions from disk");
            Assert.Empty(two.CheckpointPlanner.AdvancedBars);   // no bar was replayed: the walk of the first open covered the whole song
            Assert.True(two.CheckpointPlanner.DiskTransitions > 0, "nothing was read from the cache");
        }
        finally
        {
            if (Directory.Exists(cache)) Directory.Delete(cache, recursive: true);
        }
    }

    /// <summary>Pins: a changed block misses (the delay's feedback and what follows it are made again) while the block before it hits, so the key still names the song.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_changed_song_misses_for_the_changed_block_and_hits_before_it()
    {
        string cache = NewCacheFolder();
        try
        {
            using (EngineRig first = await EngineRig.CreateAsync())
            using (PulseSession one = await OpenAsync(first, Song("40"), cache))
            {
                Assert.True(await CoveredAsync(one), "the first open made no checkpoint of the whole song");
            }

            // a seek far in asks every block for its state there: the pad's comes from the store, the changed delay's cannot (its key names the feedback)
            using EngineRig second = await EngineRig.CreateAsync();
            using PulseSession two = await OpenAsync(second, Song("41"), cache);
            await PullAfterSeekAsync(two, 9);
            string[] fromDisk = [.. two.CheckpointPlanner.DiskSourcedBlocks];
            output.WriteLine("from the store: " + string.Join(", ", fromDisk));
            Assert.Contains("pad", fromDisk);
            Assert.DoesNotContain("fx", fromDisk);
        }
        finally
        {
            if (Directory.Exists(cache)) Directory.Delete(cache, recursive: true);
        }
    }

    /// <summary>Pins: the clock is part of the scope: another tempo is another scope, and a moved project folder is the same scope (portable keys), where without them it is not.</summary>
    [Fact]
    public async Task The_scope_follows_the_clock_and_not_the_project_folder()
    {
        using EngineRig a = await EngineRig.CreateAsync();
        using EngineRig b = await EngineRig.CreateAsync();
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        SegmentPlanner Make(EngineRig rig, string song, bool portable) =>
            new(EngineRig.Spec, EngineRig.Parse(song), notes, Bars, P.FromStart, PlannerStart.Sequential) { ProjectRoot = rig.ProjectRoot, PortableKeys = portable };
        string slower = Song().Replace("tempo 120", "tempo 100", StringComparison.Ordinal);
        Assert.NotEqual(Song(), slower);
        Assert.Equal(Make(a, Song(), true).DiskScope, Make(b, Song(), true).DiskScope);
        Assert.NotEqual(Make(a, Song(), true).DiskScope, Make(a, slower, true).DiskScope);
        string entry = Path.Combine(a.ProjectRoot, "k.wav") + "|10|20|aa";
        Assert.Equal(entry, Make(a, Song(), false).Portable(entry));   // not portable: the text is returned as it is
        Assert.Equal("<project>" + Path.DirectorySeparatorChar + "k.wav|10|aa", Make(a, Song(), true).Portable(entry));
    }

    /// <summary>Pins: when the store is over its cap the files that were written first are removed first, and what was written last stays.</summary>
    [Fact]
    public void The_cap_removes_the_oldest_state_files_first()
    {
        string folder = NewCacheFolder();
        try
        {
            // states that do not compress (a fixed random stream): eight of them are about 13 kB, so the cap of 6000 bytes must remove the first ones
            CheckpointDisk disk = new(folder, 6000);
            string[] hashes = new string[8];
            Random random = new(17);
            for (int i = 0; i < hashes.Length; i++)
            {
                long[] state = [.. Enumerable.Range(0, 200).Select(_ => random.NextInt64())];
                hashes[i] = StateLedger.HashOf(state);
                disk.StoreState(hashes[i], state);
                foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => f.Contains(hashes[i], StringComparison.Ordinal)))
                {
                    File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, i, 0, DateTimeKind.Utc));
                }
            }

            Assert.False(disk.HasState(hashes[0]), "the oldest file stayed");
            Assert.True(disk.HasState(hashes[^1]), "the newest file was removed");
            Assert.True(Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) <= 6000, "the folder is over its cap");
            Assert.True(disk.Stats().Evicted > 0);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    // the producers: every file entry is "<path>|<size>|<ticks>|<content>" or "<path>|missing", after a prefix and before a suffix, as SampleFingerprints.Describe writes it

    /// <summary>Pins: a file in the project gives the same text in two folders, with no write time.</summary>
    [Theory]
    [InlineData("file=")]
    [InlineData("font=")]
    [InlineData("")]
    public void An_entry_in_the_project_reads_the_same_in_another_folder(string prefix)
    {
        string one = $"{prefix}C:\\stage1\\project\\samples\\kick.wav|1234|638000000000000000|abc123";
        string two = $"{prefix}D:\\other\\project\\samples\\kick.wav|1234|638999999999999999|abc123";
        Assert.Equal(PortableKeyText.Of(one, "C:\\stage1\\project"), PortableKeyText.Of(two, "D:\\other\\project"));
        Assert.Equal($"{prefix}<project>\\samples\\kick.wav|1234|abc123", PortableKeyText.Of(one, "C:\\stage1\\project"));
    }

    /// <summary>Pins: a changed size or content hash, and a missing file, still read differently.</summary>
    [Fact]
    public void A_changed_size_content_or_missing_file_still_misses()
    {
        const string root = "C:\\s\\project";
        string Of(string tail) => PortableKeyText.Of($"{root}\\a.wav|{tail}", root);
        Assert.NotEqual(Of("100|1|aaa"), Of("101|1|aaa"));
        Assert.NotEqual(Of("100|1|aaa"), Of("100|1|aab"));
        Assert.NotEqual(Of("100|1|aaa"), Of("missing"));
        Assert.Equal(Of("100|1|aaa"), Of("100|2|aaa"));   // the write time alone is not a change: the content hash says it
    }

    /// <summary>Pins: a file outside the project keeps its path and write time, an sfz line keeps its suffix, a sibling folder is not the project, and a line with no root is untouched.</summary>
    [Fact]
    public void Only_entries_inside_the_project_are_changed()
    {
        const string root = "C:\\s\\project";
        const string outside = "font=D:\\packs\\fonts\\gm.sf2|900|638000000000000001|ff00";
        Assert.Equal(outside, PortableKeyText.Of(outside, root));
        Assert.Equal("sfz=<project>\\k.sfz|50|beef|reading=3\nsnare.wav=ab12\n", PortableKeyText.Of("sfz=C:\\s\\project\\k.sfz|50|638000000000000002|beef|reading=3\nsnare.wav=ab12\n", root));
        const string sibling = "file=C:\\s\\project2\\a.wav|10|20|aa";
        Assert.Equal(sibling, PortableKeyText.Of(sibling, root));
        Assert.Equal("file=missing", PortableKeyText.Of("file=missing", root));
        Assert.Equal("a|b", PortableKeyText.Of("a|b", string.Empty));
    }
}
