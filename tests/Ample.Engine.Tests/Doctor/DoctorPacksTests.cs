using System.Buffers.Binary;
using Ample.Engine.Doctor;
using Ample.Storage.Takes;

namespace Ample.Engine.Tests.Doctor;

/// <summary>M9 and M1: the SoundFont and pack checks and the storage line of the Doctor.</summary>
public sealed class DoctorPacksTests
{
    private static byte[] Head(string riff, uint size, string form)
    {
        byte[] b = new byte[12];
        System.Text.Encoding.ASCII.GetBytes(riff).CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), size);
        System.Text.Encoding.ASCII.GetBytes(form).CopyTo(b, 8);
        return b;
    }

    [Fact]
    public void A_whole_soundfont_passes_and_a_cut_short_or_foreign_file_is_named()
    {
        Assert.Null(DoctorPacks.SoundFontProblem(Head("RIFF", 992, "sfbk"), 1000));
        Assert.Contains("cut off", DoctorPacks.SoundFontProblem(Head("RIFF", 5000, "sfbk"), 1000));
        Assert.Contains("not a SoundFont", DoctorPacks.SoundFontProblem(Head("RIFF", 992, "WAVE"), 1000));
        Assert.Contains("not a SoundFont", DoctorPacks.SoundFontProblem(Head("<htm", 992, "l>..")!, 1000));
        Assert.Contains("too short", DoctorPacks.SoundFontProblem([], 0));
        Assert.Contains("cut off", DoctorPacks.SoundFontProblem(Head("RIFF", uint.MaxValue, "sfbk"), 1000));
    }

    [Fact]
    public void A_found_soundfont_with_a_problem_becomes_missing_and_one_without_stays()
    {
        DoctorCheck found = new("SoundFont (General MIDI)", DoctorState.Ok, "C:/packs/gm.sf2", string.Empty);
        Assert.Equal(found, DoctorPacks.SoundFont(found, null));
        DoctorCheck bad = DoctorPacks.SoundFont(found, "the file is cut off");
        Assert.Equal(DoctorState.Missing, bad.State);
        Assert.Contains(PackReport.InstallCommand, bad.Hint);
        DoctorCheck absent = found with { State = DoctorState.Warn };
        Assert.Equal(absent, DoctorPacks.SoundFont(absent, "ignored"));
    }

    [Fact]
    public void The_pack_scan_names_damaged_soundfonts_and_stops_at_its_limit()
    {
        string root = Directory.CreateTempSubdirectory("ample-packs-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(root, "good.sf2"), [.. Head("RIFF", 4, "sfbk")]);
            Directory.CreateDirectory(Path.Combine(root, "a"));
            File.WriteAllBytes(Path.Combine(root, "a", "bad.SF2"), [1, 2, 3]);
            IReadOnlyList<DoctorCheck> checks = DoctorPacks.Scan([root, Path.Combine(root, "missing")], DoctorPacks.SoundFontProblem);
            DoctorCheck bad = Assert.Single(checks);
            Assert.Contains("bad.SF2", bad.Detail);
            Assert.Equal(DoctorState.Warn, bad.State);

            int asked = 0;
            for (int i = 0; i < DoctorPacks.MaxFiles + 5; i++) File.WriteAllBytes(Path.Combine(root, $"f{i}.sf2"), []);
            IReadOnlyList<DoctorCheck> capped = DoctorPacks.Scan([root], _ => { asked++; return null; });
            Assert.Equal(DoctorPacks.MaxFiles, asked);
            Assert.Contains(capped, c => c.Detail.Contains("only the first", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void The_pack_scan_stops_when_asked_also_where_no_soundfont_is()
    {
        string root = Directory.CreateTempSubdirectory("ample-packs-").FullName;
        try
        {
            for (int i = 0; i < 20; i++) File.WriteAllBytes(Path.Combine(root, $"f{i}.wav"), []);
            using CancellationTokenSource stop = new();
            Assert.Equal(DoctorState.Ok, Assert.Single(DoctorPacks.Scan([root], DoctorPacks.SoundFontProblem, null, stop.Token)).State);
            stop.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => DoctorPacks.Scan([root], DoctorPacks.SoundFontProblem, null, stop.Token));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void The_storage_line_warns_over_the_limit_and_fails_on_a_full_disk()
    {
        StorageOverview o = new(5_000_000, 12, 0, 0, 0, 0, 0, 10_000_000_000, 100_000_000_000, 1.5, false, false, [], [], 0, "data");
        Assert.Equal(DoctorState.Ok, DoctorPacks.Storage(o).State);
        Assert.Equal(DoctorState.Warn, DoctorPacks.Storage(o with { OverLimit = true }).State);
        Assert.Equal(DoctorState.Missing, DoctorPacks.Storage(o with { OverLimit = true, LowDisk = true }).State);
    }
}
