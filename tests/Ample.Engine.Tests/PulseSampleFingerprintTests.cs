using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse: what a sample file holds is its identity in a segment key. A project's memory hashes a file once, watches its folder, and keeps the hashes in a local
/// file, so a file replaced with the same name, size and write time is noticed without hashing on every key.
/// </summary>
public sealed class PulseSampleFingerprintTests : IDisposable
{
    private static readonly DateTime Stamp = new(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
    private readonly string root = Directory.CreateTempSubdirectory("ample-fp-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Project => Path.Combine(root, "project");

    private string Store => Path.Combine(root, "local", "hashes.json");

    private string Wav => Path.Combine(Project, "samples", "one.wav");

    private SampleFingerprints Open(SampleCheckMode mode = SampleCheckMode.Content) => new(Project, Store, mode, packRoots: []);

    // always the same length and the same write time: only the bytes differ
    private void Write(byte fill, string? path = null)
    {
        path ??= Wav;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, 4000).ToArray());
        File.SetLastWriteTimeUtc(path, Stamp);
    }

    private static string Until(Func<string> ask, string not)
    {
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        string got = ask();
        while (got == not && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            Thread.Sleep(20);
            got = ask();
        }

        return got;
    }

    [Fact]
    public void Asking_again_reads_nothing()
    {
        Write(1);
        using SampleFingerprints memory = Open();
        string first = memory.Identity(Wav);
        for (int i = 0; i < 200; i++) Assert.Equal(first, memory.Identity(Wav));
        Assert.Equal(1, memory.Hashed);
        Assert.Equal(1, memory.WatchedFolders);   // the project folder, recursively
    }

    [Theory]
    [InlineData("written in place")]
    [InlineData("renamed over it")]
    [InlineData("folder swapped")]
    public void A_file_replaced_with_the_same_size_and_time_is_noticed_while_watched(string how)
    {
        string bell = Path.Combine(Project, "bell.wav");
        Write(1);
        Write(1, bell);
        using SampleFingerprints memory = Open();
        int reads = 0;
        memory.AfterRead = full =>
        {
            if (Path.GetFileName(full) == "one.wav") reads++;
        };
        string first = memory.Identity(Wav), quiet = memory.Identity(bell);
        if (how == "written in place") Write(2);
        else if (how == "renamed over it")
        {
            string other = Path.Combine(root, "other.wav");
            Write(2, other);
            File.Move(other, Wav, overwrite: true);
        }
        else
        {
            string spare = Path.Combine(Project, "spare");
            Write(2, Path.Combine(spare, "one.wav"));
            Directory.Move(Path.GetDirectoryName(Wav)!, Path.Combine(Project, "old"));
            Directory.Move(spare, Path.GetDirectoryName(Wav)!);
        }

        // Windows tells one write in place more than once (the size, the bytes, the time), and one told while the file is read again makes one more read.
        // So the file is asked for only when all of it was told: a file changed after it, in the same watched folder, is noticed then.
        Write(2, bell);
        Assert.NotEqual(quiet, Until(() => memory.Identity(bell), quiet));
        Assert.Equal(1, reads);   // nobody asked for it yet
        string second = memory.Identity(Wav);
        Assert.NotEqual(first, second);
        Assert.Equal(second, memory.Identity(Wav));
        Assert.Equal(2, reads);
    }

    [Fact]
    public void A_write_that_is_told_again_while_the_file_is_read_costs_one_more_read_and_names_the_new_bytes()
    {
        // outside the project: no watcher of its own, so only the test tells the change
        string outside = Path.Combine(root, "elsewhere", "twice.wav");
        Write(1, outside);
        using SampleFingerprints memory = Open();
        string first = memory.Identity(outside);
        Write(2, outside);
        int reads = 0;
        memory.AfterRead = full =>
        {
            if (++reads == 1) memory.Changed(full);   // the late word about the same write
        };
        string second = memory.Identity(outside);
        Assert.NotEqual(first, second);
        Assert.Equal(Sha(outside), second);
        Assert.Equal(2, reads);
    }

    [Fact]
    public void Watching_holds_no_folder_below_the_project_so_it_can_still_be_renamed()
    {
        string deep = Path.Combine(Project, "samples", "kit", "one.wav");
        Write(1, deep);
        using SampleFingerprints memory = Open();
        memory.Identity(deep);
        Directory.Move(Path.Combine(Project, "samples"), Path.Combine(Project, "renamed"));
        Assert.Equal(SampleFingerprints.Missing, memory.Identity(deep));
    }

    [Theory]
    [InlineData(SampleCheckMode.Content, true)]
    [InlineData(SampleCheckMode.SizeAndDate, false)]
    public void Replaced_while_closed_is_noticed_at_the_next_open_only_by_content(SampleCheckMode mode, bool noticed)
    {
        Write(1);
        string first;
        using (SampleFingerprints before = Open()) first = before.Identity(Wav);
        Write(2);
        using SampleFingerprints after = Open(mode);
        Assert.Equal(noticed, after.Identity(Wav) != first);
        Assert.Equal(noticed ? 1 : 0, after.Hashed);
    }

    [Fact]
    public void Another_size_or_time_is_noticed_by_size_and_date_and_check_now_reads_again()
    {
        Write(1);
        string first;
        using (SampleFingerprints before = Open()) first = before.Identity(Wav);
        Write(2);
        using SampleFingerprints after = Open(SampleCheckMode.SizeAndDate);
        Assert.Equal(first, after.Identity(Wav));
        File.SetLastWriteTimeUtc(Wav, Stamp.AddSeconds(1));
        string second = after.Identity(Wav);
        Assert.NotEqual(first, second);
        File.SetLastWriteTimeUtc(Wav, Stamp);
        Write(3);
        after.Distrust();
        after.Mode = SampleCheckMode.Content;
        int told = 0;
        after.Check([Wav], (done, _) => told = done, CancellationToken.None);
        Assert.Equal(1, told);
        Assert.NotEqual(second, after.Identity(Wav));
    }

    [Fact]
    public void Without_a_watcher_a_content_check_reads_every_time_and_a_lost_watcher_forgets_all()
    {
        Write(1);
        using (SampleFingerprints blind = new(Project, null, packRoots: []) { NoWatching = true })
        {
            string first = blind.Identity(Wav);
            Write(2);
            Assert.NotEqual(first, blind.Identity(Wav));
            Assert.Equal(2, blind.Hashed);
            blind.Mode = SampleCheckMode.SizeAndDate;
            blind.Identity(Wav);
            Assert.Equal(2, blind.Hashed);
        }

        using SampleFingerprints memory = Open();
        memory.Identity(Wav);
        memory.ForgetEverything();
        memory.Identity(Wav);
        Assert.Equal(2, memory.Hashed);
    }

    [Fact]
    public void A_file_outside_the_project_and_the_packs_is_not_watched()
    {
        string outside = Path.Combine(root, "elsewhere", "x.wav");
        Write(1, outside);
        using SampleFingerprints memory = Open();
        memory.Identity(outside);
        memory.Identity(outside);
        Assert.Equal(0, memory.WatchedFolders);
        Assert.Equal(2, memory.Hashed);
        Assert.Equal(SampleFingerprints.Missing, memory.Identity(outside + ".gone"));
    }

    [Fact]
    public void A_change_told_while_the_file_is_read_does_not_leave_its_old_hash_in_the_process_wide_memory()
    {
        // outside the project: no watcher of its own, so only the test tells the change (as the watcher would, while the file is read)
        string outside = Path.Combine(root, "elsewhere", "told.wav");
        Write(1, outside);
        using SampleFingerprints memory = Open();
        memory.AfterRead = full =>
        {
            Write(2, outside);   // the same size and the same write time: only the bytes differ
            memory.Changed(full);
        };
        memory.Identity(outside);
        memory.AfterRead = null;
        string now = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(outside)));
        Assert.Equal(now, FileHashCache.Sha256Hex(outside));   // the plain hash (Build's plans) reads the new bytes
        Assert.Equal(now, memory.Identity(outside));
    }

    private static string Sha(string path) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public void A_file_changed_while_it_is_read_is_not_answered_with_the_hash_of_the_old_bytes()
    {
        string outside = Path.Combine(root, "elsewhere", "now.wav");
        Write(1, outside);
        string old = Sha(outside);
        using SampleFingerprints memory = Open();
        int reads = 0;
        memory.AfterRead = full =>
        {
            if (reads++ > 0) return;
            Write(2, outside);   // the same size and the same write time: only the bytes differ
            memory.Changed(full);
        };
        string got = memory.Identity(outside);
        Assert.NotEqual(old, got);
        Assert.Equal(Sha(outside), got);   // the read was made again, the new bytes are named
        Assert.Equal(got, memory.Identity(outside));
    }

    [Fact]
    public void A_file_that_changes_during_every_read_gets_an_identity_that_is_never_the_same_twice()
    {
        string outside = Path.Combine(root, "elsewhere", "busy.wav");
        Write(1, outside);
        using SampleFingerprints memory = Open();
        byte fill = 1;
        memory.AfterRead = full =>
        {
            Write(++fill, outside);
            memory.Changed(full);
        };
        string first = memory.Identity(outside), second = memory.Identity(outside);
        Assert.StartsWith(SampleFingerprints.Unstable, first, StringComparison.Ordinal);
        Assert.StartsWith(SampleFingerprints.Unstable, second, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
        memory.Save();
        Assert.True(!File.Exists(Store) || !File.ReadAllText(Store).Contains("busy.wav", StringComparison.OrdinalIgnoreCase));   // nothing of it is kept
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_overlapping_saves_never_leave_the_older_snapshot_in_the_file()
    {
        Write(1);
        string other = Path.Combine(Project, "samples", "two.wav");
        Write(2, other);
        using SampleFingerprints memory = Open();
        memory.Identity(Wav);
        using ManualResetEventSlim inFirst = new(false), release = new(false);
        int calls = 0;
        memory.AfterSnapshot = () =>
        {
            if (Interlocked.Increment(ref calls) != 1) return;
            inFirst.Set();
            release.Wait(TimeSpan.FromSeconds(10));
        };
        Task first = Task.Run(memory.Save);
        Assert.True(inFirst.Wait(TimeSpan.FromSeconds(10)));
        memory.Identity(other);   // the file the older snapshot does not know
        Task second = Task.Run(memory.Save);
        Thread.Sleep(300);   // without the gate the second Save writes the newer file here
        release.Set();
        await Task.WhenAll(first, second);
        string text = File.ReadAllText(Store);
        Assert.Contains("two.wav", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"Version\":1,\"Files\":null}")]
    [InlineData("{\"Version\":1,\"Files\":[null,{\"P\":null,\"H\":null},{\"P\":\"x\",\"H\":\"zz\",\"L\":1,\"T\":1}]}")]
    [InlineData("{\"Version\":9,\"Files\":[]}")]
    public void A_damaged_local_file_is_ignored(string text)
    {
        Write(1);
        Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
        File.WriteAllText(Store, text);
        using SampleFingerprints memory = Open(SampleCheckMode.SizeAndDate);
        Assert.Equal(64, memory.Identity(Wav).Length);
        Assert.Equal(1, memory.Hashed);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_sound_font_read_before_is_dropped_when_its_file_changes_and_the_plain_hash_follows()
    {
        Write(1);
        string plain = SampleFingerprints.Plain(Wav);
        Write(2);
        Assert.Equal(plain, SampleFingerprints.Plain(Wav));   // size and time: the old hash is remembered
        using SampleFingerprints memory = Open();
        memory.Identity(Wav);
        Write(3);
        string now = Until(() => memory.Identity(Wav), memory.Identity(Wav));
        Assert.Equal(now, SampleFingerprints.Plain(Wav));
    }

    [Fact]
    public void The_key_text_of_a_sampler_follows_the_bytes()
    {
        Write(1);
        AmpleDocument doc = EngineRig.Parse(P.Header() + "midi-clip c at 1 for 2 {\n  chords C F\n}\nsampler inst at 1 for 2 {\n  file samples/one.wav\n  from c.notes -> notes\n}\n");
        BlockNode block = doc.Blocks.First(b => b.Name == "inst");
        using SampleFingerprints memory = Open();
        string first = StreamingInstruments.SampleFilesIdentity(block, Project, f => memory.Identity(f));
        Assert.Equal(first, StreamingInstruments.SampleFilesIdentity(block, Project, f => memory.Identity(f)));
        Assert.Equal(1, memory.Hashed);
        Write(2);
        Assert.NotEqual(first, Until(() => StreamingInstruments.SampleFilesIdentity(block, Project, f => memory.Identity(f)), first));
        HashSet<string> files = new(StringComparer.OrdinalIgnoreCase);
        SampleFileList.Add(doc, EngineRig.Spec, Project, files);
        Assert.Equal(Wav, Assert.Single(files), ignoreCase: true);
    }

    [Fact]
    public void A_failed_save_is_tried_again_and_leaves_no_temp_file()
    {
        Write(1);
        Directory.CreateDirectory(Store);   // a folder where the file belongs: the move fails
        using SampleFingerprints memory = Open();
        memory.Identity(Wav);
        memory.Save();
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Store)!, "*.tmp"));
        Directory.Delete(Store);
        memory.Save();   // nothing changed since, yet the hashes were never written
        Assert.True(File.Exists(Store));
    }
}
