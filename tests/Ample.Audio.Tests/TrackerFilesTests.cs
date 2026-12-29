using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>Which files a tracker block reads, where it looks for them, and how the module is shared (TEST-MATRIX-product.md section 5).</summary>
[Collection("Tracker cache (process-wide)")]
public sealed class TrackerFilesTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-tracker-files-").FullName;

    public void Dispose() => Directory.Delete(root, true);

    private string At(params string[] parts) => Path.Combine([root, .. parts]);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllText(At(path), text);
    }

    private TrackerLoadResult Try(string path, TrackerLimits? limits = null) =>
        TrackerFiles.TryLoadFile(BuildFiles.Of(root, null), path, null, limits ?? TrackerLimits.Default, CancellationToken.None);

    private TrackerLoaded Load(string path) => Try(path) is { Loaded: { } loaded } ? loaded : throw new InvalidOperationException(Try(path).Message);

    private const string One = "tracker 1\nformat it\nchannel 1 pan 128\nsample 1 \"a\" file \"samples/a.wav\" rate 44100\npattern 0 rows 4 {\n  0  1 C-5 01\n}\nsequence 1 { 0 }\n";

    private void WriteWav(string path, short value, int frames = 100)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllBytes(At(path), Wav(value, frames));
    }

    private static short Heard(TrackerLoaded loaded) => loaded.Module.Samples[0].Data.Span[50];

    // a 16-bit mono WAV that holds one value
    private static byte[] Wav(short value, int frames = 100) => Ample.Audio.Engine.Wav.Encode(Enumerable.Repeat(value, frames).ToArray(), 44100);

    [Fact]
    [Trait("Tracker", "F-01")]
    public void The_files_are_the_text_and_its_samples_also_a_flac()
    {
        TrackerSongs.CopyTo(root, "tiny");
        File.Copy(Path.Combine(TrackerSongs.Folder, "samples", "tick.flac"), At("trackers", "samples", "tick.flac"), overwrite: true);
        Write("trackers/tiny.ampletracker", TrackerSongs.Text("tiny").Replace("samples/tick.wav", "samples/tick.flac", StringComparison.Ordinal));
        BlockNode block = TrackerSongs.Block(("file", "trackers/tiny.ampletracker"));
        string[] files = [.. TrackerFiles.Of(root, null, block).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))];
        Assert.Equal(["trackers/tiny.ampletracker", "trackers/samples/pluck.wav", "trackers/samples/saw.wav", "trackers/samples/tick.flac"], files);
        Assert.Equal(TrackerFiles.Of(root, null, block).Order(StringComparer.Ordinal), BlockFiles.Of(root, null, new AmpleDocument(), block));
    }

    [Theory]
    [Trait("Tracker", "F-02")]
    [InlineData(true, false, 1000)]
    [InlineData(false, true, 2000)]
    [InlineData(true, true, 1000)]
    public void A_sample_is_looked_for_next_to_the_text_and_then_in_the_project(bool near, bool far, int expected)
    {
        TrackerSongs.CopyTo(root, "tiny");
        File.Delete(At("trackers", "samples", "tick.wav"));
        if (near) File.WriteAllBytes(At("trackers", "samples", "tick.wav"), Wav(1000));
        Directory.CreateDirectory(At("samples"));
        if (far) File.WriteAllBytes(At("samples", "tick.wav"), Wav(2000));
        TrackerLoaded loaded = Load("trackers/tiny.ampletracker");
        Assert.Empty(loaded.Missing);
        Assert.Equal(expected, loaded.Module.Samples[2].Data.Span[50]);
    }

    [Fact]
    [Trait("Tracker", "F-07")]
    [Trait("Speed", "Slow")]
    public void Start_and_stop_play_four_rows_that_begin_with_the_note_of_row_8()
    {
        TrackerLoaded tiny = TrackerSongs.Load("tiny");
        TrackerPlayOptions options = TrackerSongs.Settings(tiny, TrackerSongs.Block(("start", "0:8"), ("stop", "0:12"), ("tail", "cut"))).Options;
        TrackerPlan plan = TrackerPlanCache.Get(tiny, options, TrackerLimits.Default, CancellationToken.None);
        Assert.Equal(4 * TrackerSongs.Row, plan.LengthFrames);
        float[] part = new float[2 * 2000];
        new TrackerPlayer(plan).Render(part, 2000);
        Assert.Contains(part, s => Math.Abs(s) > 0.01f);
    }

    [Fact]
    [Trait("Tracker", "F-09")]
    public void A_sample_outside_the_module_is_named_by_its_safe_name_and_plays_when_it_is_there()
    {
        TrackerSongs.CopyTo(root, "ext");
        File.Delete(At("trackers", "samples", "kick.wav"));
        TrackerLoaded without = Load("trackers/ext.ampletracker");
        TrackerMissingSample gone = Assert.Single(without.Missing);
        Assert.Equal(("kick.wav", 3, "AMP5811"), (gone.Name, gone.Sample, gone.Code));
        Assert.DoesNotContain("Users", gone.Sentence, StringComparison.Ordinal);

        Directory.CreateDirectory(At(gone.Folder.Split('/')));
        File.Copy(Path.Combine(TrackerSongs.Folder, "samples", "kick.wav"), Path.Combine(At(gone.Folder.Split('/')), "kick.wav"));
        TrackerLoaded with = Load("trackers/ext.ampletracker");
        Assert.Empty(with.Missing);
        Assert.NotEqual(without.Identity, with.Identity);
        Assert.True(with.Module.Samples[2].Frames > 1);
    }

    // a text whose samples all name one file outside it, and that file (100,000 frames, 200 KB) in the folder for them
    private string Named(int samples)
    {
        string lines = string.Concat(Enumerable.Range(1, samples).Select(n => $"sample {n} \"s\" external \"C:/x/a.wav\"\n"));
        Write("trackers/many.ampletracker", "tracker 1\nformat mptm\nchannel 1 pan 128\n" + lines + "pattern 0 rows 4 {\n  0 1 C-5 01 .. ...\n}\nsequence 1 { 0 } speed 6\n");
        string folder = Assert.Single(Load("trackers/many.ampletracker").Missing.Select(m => m.Folder).Distinct());
        Directory.CreateDirectory(At(folder.Split('/')));
        File.WriteAllBytes(Path.Combine(At(folder.Split('/')), "a.wav"), Wav(1000, 100_000));
        return "trackers/many.ampletracker";
    }

    [Fact]
    [Trait("Tracker", "F-09")]
    public void Samples_that_name_one_file_outside_share_its_sound()
    {
        TrackerLoaded loaded = Load(Named(30));
        Assert.Empty(loaded.Missing);
        Assert.All(loaded.Module.Samples, s => Assert.Equal(100_000, s.Frames));
        Assert.All(loaded.Module.Samples, s => Assert.True(s.Data.Equals(loaded.Module.Samples[0].Data)));   // the same memory, not a copy
    }

    [Fact]
    [Trait("Tracker", "F-09")]
    public void Samples_outside_the_module_count_for_its_limit_together()
    {
        // 30 samples of 200 KB, and room for five of them: the others are silent and say why (security finding 209)
        TrackerLoaded loaded = Try(Named(30), TrackerLimits.Default with { MaxSampleBytes = 1_000_000 }).Loaded!;
        Assert.Equal(5, loaded.Module.Samples.Count(s => s.Frames == 100_000));
        Assert.Equal(25, loaded.Missing.Count);
        Assert.All(loaded.Missing, m => Assert.Contains("bytes of samples are more than AMPLE reads: at most 1000000", m.Sentence, StringComparison.Ordinal));
        Assert.Equal(Enumerable.Range(6, 25), loaded.Missing.Select(m => m.Sample));
    }

    [Fact]
    [Trait("Tracker", "F-10")]
    public void A_sample_that_changes_while_it_is_read_is_read_again()
    {
        TrackerSongs.CopyTo(root, "tiny");
        string tick = At("trackers", "samples", "tick.wav");
        int changes = 0;
        TrackerFileReader.AfterRead.Value = full =>
        {
            if (!full.EndsWith("tick.wav", StringComparison.Ordinal) || changes++ > 0) return;
            File.WriteAllBytes(tick, Wav(3000, 77));   // another length, so the change shows whatever the clock of the disk
        };
        TrackerLoaded loaded;
        try
        {
            // the load runs on a thread of its own; the value of an AsyncLocal goes along with it
            loaded = Load("trackers/tiny.ampletracker");
        }
        finally
        {
            TrackerFileReader.AfterRead.Value = null;
        }

        Assert.Equal(2, changes);
        Assert.Equal(3000, loaded.Module.Samples[2].Data.Span[50]);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(tick))),
            loaded.Files.Single(f => f.Path.EndsWith("tick.wav", StringComparison.Ordinal)).Sha256);
    }

    [Fact]
    [Trait("Tracker", "F-11")]
    public async Task Two_loads_at_once_read_once_and_a_cancel_ends_only_its_own_wait()
    {
        TrackerSongs.CopyTo(root, "tiny");
        using ManualResetEventSlim reading = new(), go = new();
        TrackerFileReader.AfterRead.Value = full =>
        {
            if (!full.EndsWith("pluck.wav", StringComparison.Ordinal)) return;
            reading.Set();
            Assert.True(go.Wait(TimeSpan.FromSeconds(60)));
        };
        try
        {
            using CancellationTokenSource stop = new();
            BuildFiles files = BuildFiles.Of(root, null);
            Task<TrackerLoadResult> first = Start(stop.Token);
            Assert.True(reading.Wait(TimeSpan.FromSeconds(60)));
            Task<TrackerLoadResult> second = Start(CancellationToken.None);
            // the second waits for the load of the first, also when the first gives up
            await WaitForTwoAsync();
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            go.Set();
            TrackerLoadResult result = await second.WaitAsync(TimeSpan.FromSeconds(60));
            Assert.NotNull(result.Loaded);
            TrackerLoadResult again = await Start(CancellationToken.None);
            Assert.Same(result.Loaded, again.Loaded);   // from memory: the first load was the only one that made a module

            Task<TrackerLoadResult> Start(CancellationToken token) => Task.Factory.StartNew(
                () => TrackerFiles.TryLoadFile(files, "trackers/tiny.ampletracker", null, TrackerLimits.Default, token),
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        finally
        {
            go.Set();
            TrackerFileReader.AfterRead.Value = null;
        }

        static async Task WaitForTwoAsync()
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(60));
            while (TrackerModuleCache.MostWaiting < 2) await Task.Delay(5, limit.Token);
        }
    }

    [Fact]
    [Trait("Tracker", "F-12")]
    public void A_module_with_another_name_is_the_same_music()
    {
        TrackerSongs.CopyTo(root, "tiny");
        TrackerLoaded one = Load("trackers/tiny.ampletracker");
        File.Move(At("trackers", "tiny.ampletracker"), At("trackers", "other.ampletracker"));
        TrackerLoaded two = Load("trackers/other.ampletracker");
        Assert.Equal(one.Identity, two.Identity);
        TrackerPlayOptions options = TrackerSongs.Settings(one, TrackerSongs.Block()).Options;
        Assert.Equal(TrackerPlanCache.Key(one, options), TrackerPlanCache.Key(two, options));
    }

    [Fact]
    [Trait("Tracker", "F-13")]
    public void A_vorbis_sample_of_an_xm_sounds_and_one_over_the_limit_is_silent_while_the_rest_plays()
    {
        byte[] ogg = File.ReadAllBytes(Path.Combine(TrackerSongs.Folder, "samples", "sine.ogg"));
        File.WriteAllBytes(At("song.xm"), Xm(ogg));
        TrackerLoaded loaded = Load("song.xm");
        Assert.Equal(TrackerFormat.Xm, loaded.Module.Profile.Format);
        TrackerSample packed = loaded.Module.Samples[0], plain = loaded.Module.Samples[1];
        Assert.Equal(4410, packed.Frames);
        Assert.Contains(packed.Data.ToArray(), s => Math.Abs((int)s) > 5000);
        Assert.Equal(16, plain.Frames);

        // the same file where fewer than its 4,410 frames may be made (the packed bytes still fit): the packed sample is reported and silent, the other one is there
        TrackerLoadResult small = Try("song.xm", TrackerLimits.Default with { MaxSampleBytes = 8000 });
        Assert.Contains(small.Issues, i => i.Code == "AMP7052");
        Assert.NotNull(small.Loaded);
        Assert.Equal(16, small.Loaded.Module.Samples[1].Frames);
        Assert.DoesNotContain(small.Loaded.Module.Samples[0].Data.ToArray(), s => s != 0);
    }

    [Theory]
    [InlineData("../outside.xm", "AMP5201")]
    [InlineData(".ample/hidden.ampletracker", "AMP5202")]
    [InlineData("nothing.xm", "AMP5810")]
    [InlineData("song.txt", "AMP5810")]
    public void A_path_or_a_file_that_is_no_tracker_is_refused(string path, string code)
    {
        Write("song.txt", "these are words\n");
        Write(".ample/hidden.ampletracker", TrackerSongs.Text("tiny"));
        TrackerLoadResult result = Try(path);
        Assert.Null(result.Loaded);
        Assert.Equal(code, result.Code);
        Assert.Equal(code, Assert.Throws<AmpleException>(() => TrackerFiles.Load(root, null, TrackerSongs.Block(("file", path)), TrackerLimits.Default, CancellationToken.None)).DiagnosticCode);
    }

    /// <summary>The cases that the page reads too.</summary>
    public static TheoryData<string> Places
    {
        get
        {
            using JsonDocument all = JsonDocument.Parse(File.ReadAllText(PlacesFile));
            return [.. all.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];
        }
    }

    private static string PlacesFile => Path.Combine(TrackerSongs.Folder, "..", "sample-places.json");

    [Theory]
    [Trait("Tracker", "F-02")]
    [MemberData(nameof(Places))]
    public void What_is_kept_is_what_a_first_load_gives_while_the_files_change(string name)
    {
        using JsonDocument all = JsonDocument.Parse(File.ReadAllText(PlacesFile));
        Write("trackers/song.ampletracker", One);
        foreach (JsonElement step in all.RootElement.GetProperty("cases").EnumerateArray().First(c => c.GetProperty("name").GetString() == name).GetProperty("steps").EnumerateArray())
        {
            if (step.TryGetProperty("put", out JsonElement put)) foreach (JsonProperty p in put.EnumerateObject()) WriteWav(p.Name, p.Value.GetInt16());
            if (step.TryGetProperty("drop", out JsonElement drop)) foreach (JsonElement p in drop.EnumerateArray()) File.Delete(At(p.GetString()!));
            JsonElement hears = step.GetProperty("hears");
            TrackerLoaded loaded = Load("trackers/song.ampletracker");
            Assert.Equal(hears.ValueKind == JsonValueKind.Null, loaded.Missing.Count > 0);
            if (loaded.Missing.Count == 0) Assert.Equal(hears.GetInt16(), Heard(loaded));
            Assert.Same(loaded, Load("trackers/song.ampletracker"));   // nothing changed: from memory
        }
    }

    [Fact]
    public void A_sample_of_a_proposal_goes_before_the_one_of_the_project()
    {
        Write("trackers/song.ampletracker", One);
        WriteWav("samples/a.wav", 2000);
        Directory.CreateDirectory(At("proposal"));
        BuildFiles files = BuildFiles.Layered(At("proposal"), root, null);
        short Proposed() => Heard(TrackerFiles.TryLoadFile(files, "trackers/song.ampletracker", null, TrackerLimits.Default, CancellationToken.None).Loaded!);
        Assert.Equal(2000, Proposed());
        WriteWav("proposal/trackers/samples/a.wav", 1000);
        Assert.Equal(1000, Proposed());
        Assert.Equal(2000, Heard(Load("trackers/song.ampletracker")));   // the project itself has no such file
    }

    [Fact]
    public void A_sample_over_the_limit_is_looked_at_again_when_it_is_replaced()
    {
        TrackerLimits limits = new() { MaxFileBytes = 10_000 };
        Write("trackers/song.ampletracker", One);
        WriteWav("samples/a.wav", 2000);
        WriteWav("trackers/samples/a.wav", 1000, 20_000);
        TrackerLoaded far = Try("trackers/song.ampletracker", limits).Loaded!;
        Assert.Equal(2000, Heard(far));
        Assert.Same(far, Try("trackers/song.ampletracker", limits).Loaded);   // still too large: from memory
        WriteWav("trackers/samples/a.wav", 1000);
        Assert.Equal(1000, Heard(Try("trackers/song.ampletracker", limits).Loaded!));
    }

    [Fact]
    public void A_file_over_the_limit_is_refused_by_its_length()
    {
        Write("big.xm", new string('x', 5000));
        TrackerLoadResult result = Try("big.xm", TrackerLimits.Default with { MaxFileBytes = 4999 });
        Assert.Equal("AMP5810", result.Code);
        Assert.Contains("4999", result.Message, StringComparison.Ordinal);
    }

    // an XM of one channel and one pattern: instrument 1 has a sample packed as OggMod (the length, then the Ogg file) and a plain 8-bit one of 16 frames
    private static byte[] Xm(byte[] ogg)
    {
        MemoryStream xm = new();
        void Name(string text, int length) => xm.Write(Encoding.ASCII.GetBytes(text.PadRight(length)));
        void U8(params int[] values) => xm.Write([.. values.Select(v => (byte)v)]);
        void U16(params int[] values)
        {
            foreach (int v in values) xm.Write([(byte)v, (byte)(v >> 8)]);
        }

        void U32(int value)
        {
            byte[] four = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(four, value);
            xm.Write(four);
        }

        Name("Extended Module: ", 17);
        Name("Packed", 20);
        U8(0x1a);
        Name("FastTracker v2.00", 20);
        U16(0x0104);
        U32(276);                                 // the header, from here
        U16(1, 0, 1, 1, 1, 1, 6, 125);            // orders, restart, channels, patterns, instruments, linear slides, speed, tempo
        xm.Write(new byte[256]);                  // the orders
        U32(9);                                   // the pattern: a header, no packing, 1 row, the bytes of that row
        U8(0);
        U16(1, 5);
        U8(49, 1, 0, 0, 0);                       // C-4 with instrument 1
        U32(263);                                 // the instrument with its two samples
        Name("Both", 22);
        U8(0);
        U16(2);
        U32(40);
        xm.Write(new byte[263 - 33]);             // every key plays the first sample; no envelopes, no fade-out
        int packed = ogg.Length + 4;
        Sample(packed, 16, "Ogg");
        Sample(16, 0, "Plain");
        U32(2 * 4410);                            // what the sample is when it is unpacked, in bytes
        xm.Write(ogg);
        U8([.. Enumerable.Range(0, 16).Select(i => i % 2 == 0 ? 20 : 236)]);
        return xm.ToArray();

        void Sample(int length, int type, string name)
        {
            U32(length);
            U32(0);
            U32(0);
            U8(64, 0, type, 128, 0, 0);
            Name(name, 22);
        }
    }
}
