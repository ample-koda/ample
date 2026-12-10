using Ample.Audio.Engine.Sfz;
using Ample.Core.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The identity of an SFZ set (the files it uses and their hashes) is read without decoding the samples, and gives the list a full read gives;
/// a load is kept only while every file it read is unchanged.
/// </summary>
[Trait("Category", "Sampler")]
public sealed class SfzIdentityTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("ample-sfz-id-").FullName;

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

    private static string RepoRoot()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (Directory.Exists(Path.Combine(d.FullName, "tools", "dsp-fixtures"))) return d.FullName;
        }

        throw new InvalidOperationException("the repository root was not found");
    }

    private static byte[] Wav(short value, int count = 64) => Ample.Audio.Engine.Wav.Encode(Enumerable.Repeat(value, count).ToArray(), 44100);

    [Fact]
    public void UsedFiles_lists_what_a_full_read_used_for_every_sfz_of_the_tree()
    {
        string root = RepoRoot();
        string[] files = [.. Directory.EnumerateFiles(Path.Combine(root, "tools", "dsp-fixtures"), "*.sfz", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "examples"), "*.sfz", SearchOption.AllDirectories))];
        // the samples of the example sets are not in git (a clean checkout refuses them): a set made here is always compared
        Directory.CreateDirectory(Path.Combine(dir, "kit", "inc"));
        File.WriteAllBytes(Path.Combine(dir, "kit", "a.wav"), Wav(500));
        File.WriteAllBytes(Path.Combine(dir, "kit", "b.wav"), Wav(700));
        File.WriteAllText(Path.Combine(dir, "kit", "inc", "more.sfz"), "<region> sample=b.wav key=62\n");
        File.WriteAllText(Path.Combine(dir, "kit", "set.sfz"), "<control> default_path=./\n<region> sample=a.wav key=60\n#include \"inc/more.sfz\"\n");
        files = [Path.Combine(dir, "kit", "set.sfz"), .. files];
        int compared = 0;
        foreach (string sfz in files)
        {
            foreach (string? jail in new[] { null, root })
            {
                SfzReader.Result full;
                try
                {
                    full = SfzReader.Read(sfz, 44100, 0, false, jail);
                }
                catch (AmpleException)
                {
                    continue;   // a set this reader refuses has no take to name
                }

                Assert.Equal(full.UsedFiles, SfzReader.UsedFiles(sfz, jail));
                compared++;
            }
        }

        Assert.True(compared >= 1, $"none of {files.Length} sets could be read");
    }

    [Fact]
    public void A_load_is_kept_until_a_file_it_read_changes()
    {
        File.WriteAllBytes(Path.Combine(dir, "a.wav"), Wav(1000));
        File.WriteAllText(Path.Combine(dir, "set.sfz"), "<region> sample=a.wav key=60\n");
        string sfz = Path.Combine(dir, "set.sfz");
        SfzReader.Result first = SfzReader.Read(sfz, 44100), second = SfzReader.Read(sfz, 44100);
        Assert.Same(first, second);
        Assert.NotSame(first, SfzReader.Read(sfz, 22050));   // another rate is another load

        File.WriteAllBytes(Path.Combine(dir, "a.wav"), Wav(-2000));
        File.SetLastWriteTimeUtc(Path.Combine(dir, "a.wav"), DateTime.UtcNow.AddMinutes(1));
        SfzReader.Result third = SfzReader.Read(sfz, 44100);
        Assert.NotSame(first, third);
        Assert.Equal(-2000, third.Instrument.Regions[0].Sample.Samples[0]);
        Assert.NotEqual(first.UsedFiles, third.UsedFiles);
        Assert.Equal(third.UsedFiles, SfzReader.UsedFiles(sfz));
    }

    [Fact]
    public void A_changed_include_is_a_new_load()
    {
        File.WriteAllBytes(Path.Combine(dir, "a.wav"), Wav(1000));
        File.WriteAllBytes(Path.Combine(dir, "b.wav"), Wav(3000));
        File.WriteAllText(Path.Combine(dir, "inc.sfz"), "<region> sample=a.wav key=60\n");
        File.WriteAllText(Path.Combine(dir, "set.sfz"), "#include \"inc.sfz\"\n");
        string sfz = Path.Combine(dir, "set.sfz");
        SfzReader.Result first = SfzReader.Read(sfz, 44100);
        File.WriteAllText(Path.Combine(dir, "inc.sfz"), "<region> sample=b.wav key=60\n");
        File.SetLastWriteTimeUtc(Path.Combine(dir, "inc.sfz"), DateTime.UtcNow.AddMinutes(1));
        SfzReader.Result second = SfzReader.Read(sfz, 44100);
        Assert.Equal(3000, second.Instrument.Regions[0].Sample.Samples[0]);
        Assert.Contains(second.UsedFiles, f => f.RelativePath == "b.wav");
        Assert.DoesNotContain(second.UsedFiles, f => f.RelativePath == "a.wav");
        Assert.NotEqual(first.UsedFiles, second.UsedFiles);
    }

    [Theory]
    [InlineData("<region> sample=gone.wav key=60\n")]
    [InlineData("<region> sample=../outside.wav key=60\n")]
    [InlineData("<region> sample=a.wav\n")]
    [InlineData("<control>\n")]
    public void UsedFiles_refuses_what_a_full_read_refuses_with_the_same_message(string text)
    {
        File.WriteAllBytes(Path.Combine(dir, "a.wav"), Wav(1000));
        string sfz = Path.Combine(dir, "set.sfz");
        File.WriteAllText(sfz, text);
        AmpleException read = Assert.Throws<AmpleException>(() => SfzReader.Read(sfz, 44100));
        AmpleException used = Assert.Throws<AmpleException>(() => SfzReader.UsedFiles(sfz));
        Assert.Equal(read.Message, used.Message);
    }
}
