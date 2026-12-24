using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Ample.Tracker.Formats;

namespace Ample.Tracker.Tests;

/// <summary>Files, texts and songs that mean harm, or that are only broken: nothing throws, nothing goes on for ever, nothing leaves the
/// module.</summary>
public class HostileTests
{
    private static readonly string[] OnePerFormat = ["mod-sample", "s3m-instruments", "xm-104", "it-214", "mptm-everything"];

    public static TheoryData<string> Files => [.. TrackerFixtures.Names];

    public static TheoryData<string> Formats => [.. OnePerFormat];

    private static TrackerReadResult Read(byte[] bytes, TrackerLimits? limits = null) => TrackerFormats.Read(bytes, limits ?? TrackerLimits.Default, CancellationToken.None);

    private static void IsAnAnswer(TrackerReadResult read, string where) =>
        Assert.True(read.Module is not null || read.Issues.Any(i => i.Severity == TrackerSeverity.Error), $"{where}: no module and no reason");

    [Theory]
    [MemberData(nameof(Files))]
    [Trait("Matrix", "KS-01")]
    [Trait("Speed", "Slow")]
    public void A_file_that_is_cut_anywhere_gives_a_module_or_a_reason(string name)
    {
        byte[] whole = TrackerFixtures.Bytes(name);
        int step = Math.Max(1, whole.Length / 4096);
        for (int length = 0; length < whole.Length; length += step) IsAnAnswer(Read(whole[..length]), $"{name}, {length} bytes");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    [Trait("Matrix", "KS-02")]
    [Trait("Speed", "Slow")]
    public void A_file_with_wrong_bytes_can_still_be_planned(string name)
    {
        byte[] whole = TrackerFixtures.Bytes(name);
        TrackerLimits limits = TrackerLimits.Default with { MaxSampleBytes = 16 << 20, MaxTicks = 20_000 };
        for (int seed = 1; seed <= 20_000; seed++)
        {
            byte[] wrong = [.. whole];
            uint random = (uint)seed * 2654435761;
            for (int n = 0; n <= seed % 4; n++)
            {
                random = unchecked((random * 1664525) + 1013904223);
                wrong[random % (uint)wrong.Length] = (byte)(random >> 24);
            }

            TrackerReadResult read = Read(wrong, limits);
            IsAnAnswer(read, $"{name}, seed {seed}");
            if (read.Module is null || seed % 10 != 0) continue;
            TrackerPlan plan = TrackerPlayer.Prepare(read.Module, new TrackerPlayOptions { SampleRate = 8000, TailSeconds = 0 }, limits, CancellationToken.None);
            float[] sound = Songs.Next(new TrackerPlayer(plan), 2000);
            // one text for all frames: a text per frame took more time than the reading and the playing
            Assert.True(Array.TrueForAll(sound, float.IsFinite), $"{name}, seed {seed}");
        }
    }

    [Fact]
    [Trait("Matrix", "KS-03")]
    public void A_head_that_promises_too_much_takes_no_memory()
    {
        byte[] small = TrackerFixtures.Bytes("it-214")[..300];
        BinaryPrimitives.WriteUInt16LittleEndian(small.AsSpan(0x24), 65535);
        Read(small);
        long before = GC.GetAllocatedBytesForCurrentThread();
        TrackerReadResult read = Read(small);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
        Assert.Null(read.Module);
        Assert.Contains(read.Issues, i => i.Code is "AMP7041" or "AMP7047");
    }

    [Theory]
    [Trait("Matrix", "KS-03")]
    [InlineData(3, 3)]
    [InlineData(4000, -1)]
    [InlineData(-1, -1)]
    public void More_orders_than_a_sequence_has_are_kept_after_an_end_mark_or_refused(int end, int left)
    {
        byte[] file = new byte[0xC0 + 4500];
        "IMPM"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x20), 4500);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x28), 0x02140214);
        file[0x32] = 6;
        file[0x33] = 125;
        if (end >= 0) file[0xC0 + end] = 255;
        TrackerReadResult read = Read(file);
        if (left < 0)
        {
            Assert.Null(read.Module);
            Assert.Contains(read.Issues, i => i.Code == "AMP7047");
            return;
        }

        Assert.Contains(read.Issues, i => i.Code == "AMP7048" && i.Place.Order == end);
        Assert.Equal(left, read.Module!.Sequences[0].Orders.Length);
        TrackerExtra kept = Assert.Single(read.Module.Extras);
        Assert.Equal(ExtraPlace.Orders, kept.Place);
        Assert.Equal(4500 - end, kept.Data.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Matrix", "KS-05")]
    public void A_packed_block_with_an_impossible_width_ends(bool wide)
    {
        // the widest width, and then a number that asks for a width that is not there, or nothing but ones
        foreach (byte fill in new byte[] { 0x00, 0xFF, 0x80, 0x01 })
        {
            byte[] block = new byte[66];
            BinaryPrimitives.WriteUInt16LittleEndian(block, 64);
            block.AsSpan(2).Fill(fill);
            DecodedSample made = ItCompression.Unpack(new Bytes(block, block.Length), 0, 1_000_000, 1, wide, true);
            Assert.True(made.Cut);
            Assert.InRange(made.Data.Length, 0, block.Length * 8);
        }

        byte[] empty = new byte[64];
        Assert.True(ItCompression.Unpack(new Bytes(empty, empty.Length), 0, 400, 1, wide, false).Cut);
    }

    [Fact]
    [Trait("Matrix", "KS-06")]
    public void A_container_that_points_at_itself_or_counts_to_a_billion_ends()
    {
        foreach (ulong count in new[] { 3UL, 1UL << 31, ulong.MaxValue / 4 })
        {
            // "228", a name, ids of 1 byte with places and sizes, a count, a map right behind it whose parts lie on the whole container
            List<byte> bytes = [.. Encoding.ASCII.GetBytes("228"), 4, .. Encoding.ASCII.GetBytes("mptm"), 1 | 4 | 8, 0];
            bytes.AddRange(Number(count));
            bytes.AddRange(Number(60));
            while (bytes.Count < 60) bytes.Add(0);
            for (int i = 0; i < 50; i++)
            {
                bytes.Add((byte)'x');
                bytes.AddRange(Number(1));
                bytes.AddRange(Number(1UL << 40));
            }

            byte[] file = [.. bytes];
            Box? box = Box.Open(new Bytes(file, file.Length), 0, file.Length, "mptm");
            Assert.NotNull(box);
            Assert.Empty(box.Entries);
        }

        static byte[] Number(ulong value)
        {
            // the widest form: three bits of the first byte say 8 bytes
            byte[] made = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(made, (value << 2) | 3);
            return made;
        }
    }

    [Fact]
    [Trait("Matrix", "KS-07")]
    public void The_core_knows_no_files_no_network_and_no_programs()
    {
        using FileStream stream = File.OpenRead(typeof(TrackerPlayer).Assembly.Location);
        using PEReader file = new(stream);
        MetadataReader reader = file.GetMetadataReader();
        List<string> used = [.. reader.TypeReferences.Select(reader.GetTypeReference).Select(t => $"{reader.GetString(t.Namespace)}.{reader.GetString(t.Name)}")];
        Assert.NotEmpty(used);
        Assert.DoesNotContain(used, t => t.StartsWith("System.Net", StringComparison.Ordinal) || t.StartsWith("System.Diagnostics.Process", StringComparison.Ordinal)
            || t is "System.IO.File" or "System.IO.FileStream" or "System.IO.FileInfo" or "System.IO.Directory" or "System.IO.DirectoryInfo" or "System.Environment"
                or "Microsoft.Win32.Registry" or "System.Runtime.InteropServices.NativeLibrary" or "System.Reflection.Assembly" or "System.Activator");
    }

    [Theory]
    [InlineData(@"\\host\share\x.wav")]
    [InlineData("../../x.wav")]
    [InlineData(@"C:\x.wav")]
    [Trait("Matrix", "KS-07")]
    public void A_path_outside_is_told_and_never_opened(string path)
    {
        List<string> asked = [];
        TrackerParse read = TrackerText.Parse($"tracker 1\nformat it\nsample 1 \"x\" external \"{path.Replace(@"\", @"\\", StringComparison.Ordinal)}\"\n", p =>
        {
            asked.Add(p);
            return null;
        }, TrackerLimits.Default, CancellationToken.None);
        Assert.Empty(asked);
        TrackerExternalSample sample = Assert.Single(TrackerDependencies.Samples(read.Module!));
        Assert.Equal(path, sample.Path);
        Assert.DoesNotContain(sample.SafeName, c => c is '/' or '\\' or ':');
        Assert.DoesNotContain("..", sample.SafeName, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0 1 ... .. ... SB0 | 2 ... .. ... SB0\n  1 1 ... .. ... SB3 | 2 ... .. ... SB2\n  2 1 ... .. ... SB1", "")]
    [InlineData("0 1 ... .. ... B00", "")]
    [InlineData("0 1 ... .. ... C00 | 2 ... .. ... B00", "")]
    [InlineData("0 1 ... .. ... SEF | 2 ... .. ... S6F\n  1 1 ... .. ... SEF", "speed 255\ntempo 1")]
    [Trait("Matrix", "KS-08")]
    public void A_song_that_goes_round_in_itself_ends(string rows, string head)
    {
        string tempo = head.Contains("tempo 1", StringComparison.Ordinal) ? "tempo 1\n" : "";
        string text = $"tracker 1\nformat it\n{tempo}channel 1 pan 128\nchannel 2 pan 128\nsample 1 empty\npattern 0 rows 4 {{\n  {rows}\n}}\n"
            + $"sequence 1 {{ 0 }} speed {(head.Length > 0 ? 255 : 6)}\n";
        TrackerLimits limits = TrackerLimits.Default with { MaxTicks = 1_000_000 };
        TrackerPlan plan = TrackerPlayer.Prepare(CaseFiles.Module(text, rows), new TrackerPlayOptions { Tail = TrackerTail.Cut }, limits, CancellationToken.None);
        Assert.InRange(plan.LengthFrames, 1, 1L << 28);
        Assert.Contains(plan.End, new[] { TrackerEnd.LoopsBack, TrackerEnd.LimitReached, TrackerEnd.Finished });
    }

    [Fact]
    [Trait("Matrix", "KS-09")]
    public void Every_long_method_stops_when_it_is_told_to()
    {
        CancellationToken stop = new(true);
        TrackerModule module = Songs.Module("it");
        TrackerPlan plan = Songs.Plan("it");
        string text = TrackerText.Format(module, new TrackerTextOptions());
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerPlayer.Prepare(module, Songs.Options(), TrackerLimits.Default, stop));
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerText.Parse(text, CaseFiles.Sounds, TrackerLimits.Default, stop));
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerTimeline.Rows(plan, stop));
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerNotes.Project(plan, new TrackerNoteOptions(), stop));
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerNotes.Controls(plan, new TrackerControlSource(TrackerControlKind.Row), stop));
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerFormats.PlanWrite(module, new TrackerWriteOptions(TrackerFormat.It), stop));
    }

    [Fact]
    [Trait("Matrix", "KS-10")]
    public void A_text_that_is_absurd_gives_errors_and_no_harm()
    {
        TrackerLimits limits = TrackerLimits.Default with { MaxFileBytes = 4 << 20 };
        Assert.Contains("AMP7003", Codes("tracker 1\nformat it\ntempo 1234567890123456789012345678901234567890\n"));
        Assert.NotEmpty(Codes("tracker 1\n" + string.Concat(Enumerable.Repeat("instrument 1 {\n", 100_000))));
        Assert.NotEmpty(Codes("tracker 1\n" + new string('{', 100_000)));
        Assert.Contains("AMP7030", Codes("tracker 1\ntitle \"" + new string('x', 10 << 20) + "\"\n"));
        Assert.Contains("AMP7026", Codes("tracker 1\nformat it\nplugin 1 \"x\" {\n  id 44584D4F EF3E932C\n  data { ?not-base64? }\n}\n"));

        string[] Codes(string text)
        {
            TrackerParse read = TrackerText.Parse(text, _ => null, limits, CancellationToken.None);
            Assert.InRange(read.Issues.Count, 0, limits.MaxIssues + 1);
            return [.. read.Issues.Where(i => i.Severity == TrackerSeverity.Error).Select(i => i.Code)];
        }
    }

    [Fact]
    [Trait("Matrix", "KS-11")]
    public void A_sample_that_is_too_long_to_turn_round_stays_as_it_is()
    {
        TrackerModule module = CaseFiles.Module(
            "tracker 1\nformat mod\nprofile protracker-2.3\nchannel 1\nsample 1 file \"s/long.wav\" bits 8 rate 8363 volume 64 loop 0..64\n"
            + "pattern 0 rows 4 {\n  0 1 C-5 01 ... EFF\n}\nsequence 1 { 0 } speed 6\n", "turn");
        TrackerPlayOptions cut = new() { Tail = TrackerTail.Cut };
        TrackerPlan turned = Songs.Plan(module, cut), plain = TrackerPlayer.Prepare(module, cut, TrackerLimits.Default with { MaxMutatedBytes = 1000 }, CancellationToken.None);
        Assert.DoesNotContain(turned.Issues, i => i.Code == "AMP5800");
        Assert.Contains(plain.Issues, i => i.Code == "AMP5800");
        Assert.Equal(turned.LengthFrames, plain.LengthFrames);
        Assert.Contains(Songs.Whole(plain), x => x != 0);
        Assert.False(Songs.Whole(turned).AsSpan().SequenceEqual(Songs.Whole(plain)));
    }

    [Theory]
    [InlineData(0xEFE6629C)]
    [InlineData(0xEF011F79)]
    [InlineData(0xEF3E932C)]
    [InlineData(0xDAFD8210)]
    [InlineData(0xEF985E71)]
    [InlineData(0x87FC0268)]
    [InlineData(0x120CED89)]
    [Trait("Matrix", "KS-12")]
    public void Numbers_that_are_no_numbers_never_reach_the_sound(uint id)
    {
        TrackerModule module = CaseFiles.Module(
            "tracker 1\nformat it\nchannel 1 pan 60 plugin 1\nsample 1 file \"s/loop.wav\" rate 8363 volume 64 loop 0..64\nplugin 1 \"x\" {\n  id 44584D4F EF3E932C\n}\n"
            + "pattern 0 rows 8 {\n  0 1 C-5 01\n}\nsequence 1 { 0 } speed 6\n", "numbers");
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e38f, -5f })
        {
            byte[] data = new byte[4 + (14 * 4)];
            for (int i = 0; i < 14; i++) BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(4 + (i * 4)), bad);
            TrackerPlugin plugin = module.Plugins[0] with { DryWet = float.IsFinite(bad) ? 0.5f : bad, Data = data };
            TrackerModule wrong = module with { Plugins = [new TrackerPlugin(1, plugin.Magic, id) { Data = plugin.Data, DryWet = plugin.DryWet }] };
            Assert.All(Songs.Whole(Songs.Plan(wrong, new TrackerPlayOptions { Tail = TrackerTail.Cut })), x => Assert.True(float.IsFinite(x)));
        }
    }
}
