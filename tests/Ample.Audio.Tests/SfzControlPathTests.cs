using System.Text.Json;
using Ample.Audio.Engine.Sfz;
using Ample.Core.Abstractions;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>The <c>default_path</c> of a <c>&lt;control&gt;</c>: the table that web/lib/test/sfz-control-path.test.mjs reads too.</summary>
[Trait("Category", "Sampler")]
public sealed class SfzControlPathTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("ample-sfz-control-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(dir, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private static JsonElement[] Table()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "sfz-paths", "control.json")));
        return [.. doc.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }

    public static TheoryData<string> Names() => [.. Table().Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Names))]
    public void The_samples_of_a_control_path_are_the_ones_of_the_table(string name)
    {
        JsonElement c = Table().Single(x => x.GetProperty("name").GetString() == name);
        string[] files = [.. c.GetProperty("files").EnumerateArray().Select(f => f.GetString()!)];
        string map = Path.Combine(dir, "prog", "kit.sfz");
        Directory.CreateDirectory(Path.GetDirectoryName(map)!);
        File.WriteAllText(map, c.GetProperty("sfz").GetString());
        for (int i = 0; i < files.Length; i++) WriteWav(Path.Combine(dir, files[i]), Value(i));
        foreach (bool drums in new[] { false, true })
        {
            if (c.TryGetProperty("refused", out _))
            {
                Assert.Equal("AMP5395", Assert.Throws<AmpleException>(() => SfzReader.Read(map, 44100, 0, drums, dir, projectJail: true)).DiagnosticCode);
                Assert.Equal("AMP5395", Assert.Throws<AmpleException>(() => SfzReader.UsedFiles(map, dir, drums, projectJail: true)).DiagnosticCode);
                continue;
            }

            string[] plays = [.. c.GetProperty("plays").EnumerateArray().Select(f => f.GetString()!)];
            SfzReader.Result read = SfzReader.Read(map, 44100, 0, drums, dir, projectJail: true);
            Assert.Equal(plays.Select(p => Value(Array.IndexOf(files, p))), read.Instrument.Regions.Select(r => r.Sample.Samples[0]));

            // what a take and a package keep is what plays
            string[] used = [.. SfzReader.UsedFiles(map, dir, drums, projectJail: true).Select(f => Path.GetFullPath(Path.Combine(dir, "prog", f.RelativePath)))];
            Assert.Equal(plays.Append("prog/kit.sfz").Select(p => Path.GetFullPath(Path.Combine(dir, p))).Order(), used.Order());
        }
    }

    [Fact]
    public void A_control_path_does_not_reach_the_private_folder()
    {
        Directory.CreateDirectory(Path.Combine(dir, "prog"));
        WriteWav(Path.Combine(dir, ".ample", "a.wav"), 100);
        string map = Path.Combine(dir, "prog", "kit.sfz");
        File.WriteAllText(map, "<control> default_path=../.ample/ <region> sample=a.wav key=60");
        Assert.Equal("AMP5395", Assert.Throws<AmpleException>(() => SfzReader.Read(map, 44100, jailRoot: dir, projectJail: true)).DiagnosticCode);
    }

    // a small file whose paths together are gigabytes: Read, UsedFiles and an import make one path at a time, and none is longer than the limit (security finding 271)
    [Theory]
    [InlineData("<control>", 200_000)]
    [InlineData("<global>", 200_000)]
    [InlineData("<control>", 4_000)]
    [InlineData("<global>", 4_000)]
    public void A_long_path_and_many_regions_do_not_fill_the_memory(string header, int length)
    {
        string map = Path.Combine(dir, "kit.sfz");
        File.WriteAllText(map, $"{header} default_path={string.Concat(Enumerable.Repeat("a/", length / 2))}\n" + string.Concat(Enumerable.Repeat("<region>sample=b.wav key=36\n", 30_000)));
        foreach (Action read in new Action[] { () => SfzReader.Read(map, 44100, jailRoot: dir, projectJail: true), () => SfzReader.UsedFiles(map, dir, projectJail: true) })
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal("AMP5395", Assert.Throws<AmpleException>(read).DiagnosticCode);
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 160_000_000);
        }
    }

    [Fact]
    public void A_path_up_to_the_limit_is_read_and_one_above_it_is_refused()
    {
        WriteWav(Path.Combine(dir, "a.wav"), 100);
        WriteWav(Path.Combine(dir, "aa.wav"), 100);
        string map = Path.Combine(dir, "prog", "kit.sfz");
        Directory.CreateDirectory(Path.Combine(dir, "prog"));
        static string Of(int length)
        {
            string folder = "../" + string.Concat(Enumerable.Repeat("./", (length - 8) / 2)), sample = length % 2 == 0 ? "a.wav" : "aa.wav";
            Assert.Equal(length, folder.Length + sample.Length);
            return $"<control> default_path={folder} <region> sample={sample} key=60";
        }

        File.WriteAllText(map, Of(4096));
        Assert.Single(SfzReader.Read(map, 44100, jailRoot: dir, projectJail: true).Instrument.Regions);
        File.WriteAllText(map, Of(4097));
        AmpleException ex = Assert.Throws<AmpleException>(() => SfzReader.Read(map, 44100, jailRoot: dir, projectJail: true));
        Assert.Contains("4096", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<control> note_offset=12 label_cc7=Volume hint_ram_based=1", "'note_offset' in <control> is not read yet: the regions keep the keys")]
    [InlineData("<control> octave_offset=-1", "'octave_offset' in <control>")]
    [InlineData("<control> set_cc7=100 set_cc10=64", "'set_ccN' in <control>")]
    [InlineData("<control> default_path=../prog/", null)]
    public void An_opcode_of_a_control_that_ample_3_does_not_read_is_said_once(string control, string? said)
    {
        WriteWav(Path.Combine(dir, "prog", "a.wav"), 100);
        string map = Path.Combine(dir, "prog", "kit.sfz");
        File.WriteAllText(map, control + " <region> sample=a.wav key=60 <region> sample=a.wav key=62");
        SfzReader.Result read = SfzReader.Read(map, 44100, jailRoot: dir, projectJail: true);
        string[] warned = [.. read.Warnings.Where(w => w.Contains("<control> is not read yet", StringComparison.Ordinal))];
        if (said is null) Assert.Empty(warned);
        else Assert.Contains(said, Assert.Single(warned), StringComparison.Ordinal);
        Assert.Equal([60, 62], read.Instrument.Regions.Select(r => r.Root));   // the keys as they are written
    }

    [Theory]
    [InlineData("prog/a.wav prog/wav/a.wav", true)]
    [InlineData("prog/a.wav", false)]
    [InlineData("prog/wav/a.wav", false)]
    public void Samples_in_both_places_are_said(string files, bool said)
    {
        foreach (string file in files.Split(' ')) WriteWav(Path.Combine(dir, file), 100);
        string map = Path.Combine(dir, "prog", "kit.sfz");
        File.WriteAllText(map, "<control> default_path=wav/ <region> sample=a.wav key=60");
        Assert.Equal(said, SfzReader.Read(map, 44100, jailRoot: dir, projectJail: true).Warnings.Any(w => w.Contains("'wav/a.wav' is there too", StringComparison.Ordinal)));
    }

    private static short Value(int index) => (short)((index + 1) * 100);

    private static void WriteWav(string path, short value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using BinaryWriter w = new(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(40);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(44100);
        w.Write(88200);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(4);
        w.Write(value);
        w.Write(value);
    }
}
