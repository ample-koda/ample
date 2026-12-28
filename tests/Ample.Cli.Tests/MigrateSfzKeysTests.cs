namespace Ample.Cli.Tests;

/// <summary><c>ample migrate</c> on a block that plays an SFZ file: it asks only where the file moves its keys, and keeps the sound unless told otherwise.</summary>
public sealed class MigrateSfzKeysTests : IDisposable
{
    private const string Word = "  sfz-keys ample-legacy-v0.3.2\n";

    private readonly string folder = Directory.CreateTempSubdirectory("ample-migrate-sfz-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private (string Output, string Text) Migrate(string control, params string[] options)
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples"));
        File.WriteAllText(Path.Combine(folder, "samples", "low.sfz"), control + " <region> sample=a.wav key=36\n");
        string file = Path.Combine(folder, "song.amplet");
        File.WriteAllText(file, "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\nbass low at 1 for 1 {\n  set samples/low.sfz\n}\n\nmaster out {\n  from low.audio -> audio\n}\n");
        using StringWriter output = new();
        Assert.Equal(0, CliApplication.Run(["migrate", file, .. options], output));
        return (output.ToString(), File.ReadAllText(file));
    }

    [Theory]
    [InlineData("<control> note_offset=12", true)]
    [InlineData("<control> octave_offset=-1", true)]
    [InlineData("<control> note_offset=0", false)]
    [InlineData("", false)]
    public void It_asks_where_the_file_moves_its_keys(string control, bool asks)
    {
        string output = Migrate(control).Output, written = Migrate(control, "--write").Text, taken = Migrate(control, "--write", "--new-sound", "low").Text;
        Assert.Equal(asks, output.Contains("sound choice: low keeps its sound (--new-sound low takes the new one): The note_offset and octave_offset", StringComparison.Ordinal));
        Assert.Equal(asks, output.Contains("+ " + Word.TrimEnd('\n'), StringComparison.Ordinal));
        Assert.Equal(asks, written.Contains(Word, StringComparison.Ordinal));
        Assert.DoesNotContain("sfz-keys", taken, StringComparison.Ordinal);
        Assert.Contains("ample 4", taken, StringComparison.Ordinal);
    }
}
