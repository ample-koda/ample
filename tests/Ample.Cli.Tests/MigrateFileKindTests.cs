namespace Ample.Cli.Tests;

/// <summary><c>ample migrate</c> and the kind of file it gets: a module file is refused and stays whole, a file with Windows line ends keeps them.</summary>
public sealed class MigrateFileKindTests : IDisposable
{
    private const string Blocks = "\nmidi-clip c at 1 for 2 {\n  notes 1:0:4:60:100;tie=1 2:0:4:60:100;tie=1\n}\n\nsampler s at 1 for 2 {\n  file hits.wav\n  from c.notes -> notes\n}\n";

    private readonly string folder = Directory.CreateTempSubdirectory("ample-migrate-kind-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static (int Code, string Said) Migrate(string path, params string[] more)
    {
        using StringWriter output = new();
        return (CliApplication.Run(["migrate", path, .. more], output), output.ToString());
    }

    // it was taken for a song without a version: the steps of ample 1 were written into it, whatever version it says, so its sampler struck a tied note again
    [Theory]
    [InlineData("module part version 1.0\nample 1\n", "part.module")]
    [InlineData("module part version 1.0\nample 3\n", "part.module")]
    [InlineData("module part version 1.0\nample 4\n", "part.module")]
    [InlineData("module part version 1.0\n", "part.module")]
    [InlineData("# a part\nmodule \"a part\" version 2\nample 3\n", "part.txt")]
    [InlineData("module part\nample 3\n", "part.MODULE")]
    public void A_module_file_is_refused_and_stays_whole(string head, string name)
    {
        string path = Path.Combine(folder, name), text = head + "output audio s.audio\n" + Blocks;
        File.WriteAllText(path, text);
        foreach (string[] more in new string[][] { [], ["--write"], ["--write", "--new-sound"] })
        {
            (int code, string said) = Migrate(path, more);
            Assert.Equal(1, code);
            Assert.Contains("This is a module file and it is not migrated: it keeps its sound by its own \"ample N\" line", said, StringComparison.Ordinal);
            Assert.Single(said.Trim().Split('\n'));
            Assert.Equal(text, File.ReadAllText(path));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_with_windows_line_ends_keeps_them_and_its_mark(bool mark)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n" + Blocks.Replace("{\n  file", "{\n  # the hits\n  file", StringComparison.Ordinal)
            + "\nmidi-clip d at 1 for 2 {\n  bars 2\n  notes c.notes\n    |> strum(0.5beat)\n}\n";
        string path = Path.Combine(folder, "song.amplet");
        File.WriteAllText(path, song.Replace("\n", "\r\n", StringComparison.Ordinal), new System.Text.UTF8Encoding(mark));
        Assert.Equal(0, Migrate(path, "--write").Code);

        byte[] bytes = File.ReadAllBytes(path);
        string made = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.Equal(mark, bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.GetPreamble()));
        Assert.Contains("  ties restrike\r\n", made, StringComparison.Ordinal);
        Assert.Contains("    |> strum(0.5beat, ties=restrike)\r\n", made, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", made.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("\r", made.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
