namespace Ample.Cli.Tests;

/// <summary><c>ample migrate</c> on a clip whose volume with decimals a gm skipped (issue 3136): it asks with both levels, and keeps the sound unless told otherwise.</summary>
public sealed class MigrateClipLevelTests : IDisposable
{
    private const string Song = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\nmidi-clip tune at 1 for 1 {\n  notes \"1:0:4:60:100\"\n  volume -3.5   # soft\n}\n\n"
        + "gm keys at 1 for 1 {\n  from tune.notes -> notes\n}\n\nmaster out {\n  from keys.audio -> audio\n}\n";

    private readonly string folder = Directory.CreateTempSubdirectory("ample-migrate-levels-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private (string Output, string Text) Migrate(params string[] options)
    {
        string file = Path.Combine(folder, "song.amplet");
        File.WriteAllText(file, Song);
        using StringWriter output = new();
        Assert.Equal(0, CliApplication.Run(["migrate", file, .. options], output));
        return (output.ToString(), File.ReadAllText(file));
    }

    [Fact]
    public void It_shows_the_question_with_both_levels_and_writes_nothing_by_itself()
    {
        (string output, string text) = Migrate();
        Assert.Contains("sound choice: tune keeps its sound (--new-sound tune takes the new one)", output, StringComparison.Ordinal);
        Assert.Contains("\"keys\" (gm) skipped volume -3.5 (line 5): 0 dB in ample 3, -3.5 dB as written, so 3.5 dB softer.", output, StringComparison.Ordinal);
        Assert.Contains("keep old sound:     5 +   volume 0   # soft", output, StringComparison.Ordinal);
        Assert.Equal(Song, text);
    }

    [Fact]
    public void Without_an_answer_it_keeps_the_sound()
    {
        (_, string text) = Migrate("--write");
        Assert.Contains("ample 4", text, StringComparison.Ordinal);
        Assert.Contains("  volume 0   # soft\n", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--new-sound")]
    [InlineData("--new-sound=tune")]
    public void With_the_new_sound_it_keeps_the_number(string option)
    {
        (_, string text) = Migrate("--write", option);
        Assert.Contains("ample 4", text, StringComparison.Ordinal);
        Assert.Contains("  volume -3.5   # soft\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("level-decimals", text, StringComparison.Ordinal);
    }
}
