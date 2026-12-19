using System.Globalization;
using System.Text;

namespace Ample.Cli.Tests;

/// <summary>A CLI build refuses before it writes when its temp store cannot fit next to the other running builds (AMP5497, plan/takebank step 2).</summary>
[Collection("Temp folder env")]
public sealed class BuildSpaceCheckTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-space-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
    }

    private static string[] SpecArgs => ["--spec", Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec"), "--docs",
        Path.Combine(global::Ample.Testing.RepoRoot.Folder, "docs")];

    // ten blocks of 64 bars at 60 bpm: about 450 MB of takes by the first estimate, well over the 50 MB that always fits
    private static string LongSong()
    {
        StringBuilder s = new("composition \"space\" { ample 2  tempo 60  master-seed 7 }\n");
        for (int i = 1; i <= 8; i++) s.Append(CultureInfo.InvariantCulture, $"drums d{i} at 1 for 64 {{\n  kit builtin\n  pattern beat-A\n}}\n");
        s.Append("mixer mix {\n");
        for (int i = 1; i <= 8; i++) s.Append(CultureInfo.InvariantCulture, $"  from d{i}.audio -> audio{i}\n");
        s.Append("}\nmaster out {\n  from mix.audio -> audio\n}\n");
        return s.ToString();
    }

    private (int Code, string Output) BuildWithTemp(string temp)
    {
        string? tmp = Environment.GetEnvironmentVariable("TMP"), tmpdir = Environment.GetEnvironmentVariable("TMPDIR");
        try
        {
            Environment.SetEnvironmentVariable("TMP", temp);
            Environment.SetEnvironmentVariable("TMPDIR", temp);
            string song = Path.Combine(folder, "song.amplet");
            File.WriteAllText(song, LongSong());
            using StringWriter output = new();
            int code = CliApplication.Run(["build", song, "--out", Path.Combine(folder, "o.wav"), .. SpecArgs], output);
            return (code, output.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", tmp);
            Environment.SetEnvironmentVariable("TMPDIR", tmpdir);
        }
    }

    [Fact]
    public void A_build_that_does_not_fit_next_to_a_running_one_is_refused_before_it_renders()
    {
        string temp = Path.Combine(folder, "temp");
        Directory.CreateDirectory(temp);
        string other = Path.Combine(temp, $"ample-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(other);
        using FileStream claim = TempStores.Claim(other);
        claim.Write(Encoding.ASCII.GetBytes((1L << 50).ToString(CultureInfo.InvariantCulture)));
        claim.Flush();

        (int code, string text) = BuildWithTemp(temp);

        Assert.True(code != 0, text);
        Assert.Contains("AMP5497", text, StringComparison.Ordinal);
        Assert.DoesNotContain("rendered", text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(folder, "o.wav")));
        // the build took its temp folders away again: only the other build's folder and claim are left (and the gate file)
        Assert.Equal([Path.GetFileName(other), Path.GetFileName(other) + ".lock", "ample-space.lock"],
            Directory.EnumerateFileSystemEntries(temp).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }
}
