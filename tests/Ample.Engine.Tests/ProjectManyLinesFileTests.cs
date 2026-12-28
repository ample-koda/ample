using Ample.Storage.Projects;

namespace Ample.Core.Tests;

/// <summary>How the Playlist and the mixer show many lines is kept in project.json, written only when it is not the default.</summary>
public sealed class ProjectManyLinesFileTests
{
    [Fact]
    public void The_default_is_automatic_from_seventeen_and_is_not_written()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Assert.Equal((ProjectManyLines.Auto, 17), (plain.Settings.ManyLines, plain.Settings.ManyLinesFrom));
        string json = ProjectFile.Serialize(plain);
        Assert.DoesNotContain("manyLines", json, StringComparison.Ordinal);
        Assert.Equal(json, ProjectFile.Serialize(ProjectFile.Parse(json)));
    }

    [Fact]
    public void Another_choice_round_trips()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        ProjectManifest other = plain with { Settings = plain.Settings with { ManyLines = ProjectManyLines.Sounding, ManyLinesFrom = 40 } };
        ProjectSettings back = ProjectFile.Parse(ProjectFile.Serialize(other)).Settings;
        Assert.Equal((ProjectManyLines.Sounding, 40), (back.ManyLines, back.ManyLinesFrom));
    }

    [Theory]
    [InlineData("\"some\"", "17")]
    [InlineData("7", "\"many\"")]
    [InlineData("\"auto\"", "0")]
    [InlineData("\"auto\"", "9999")]
    public void A_value_that_nobody_knows_reads_as_the_default(string choice, string from)
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        ProjectManifest other = plain with { Settings = plain.Settings with { ManyLines = ProjectManyLines.Sounding, ManyLinesFrom = 40 } };
        string json = ProjectFile.Serialize(other).Replace("\"sounding\"", choice, StringComparison.Ordinal).Replace(": 40", ": " + from, StringComparison.Ordinal);
        ProjectSettings back = ProjectFile.Parse(json).Settings;
        Assert.Equal((ProjectManyLines.Auto, ProjectManyLines.DefaultFrom), (back.ManyLines, back.ManyLinesFrom));
    }

    [Theory]
    [InlineData("bars", ProjectBlockWaves.Bars)]
    [InlineData("a word of a newer version", ProjectBlockWaves.Head)]
    public void The_waveform_style_of_the_blocks_is_kept_and_an_unknown_word_is_the_default(string written, string read)
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Assert.DoesNotContain("blockWaves", ProjectFile.Serialize(plain), StringComparison.Ordinal);
        string text = ProjectFile.Serialize(plain with { Settings = plain.Settings with { BlockWaves = written } });
        Assert.Equal(read, ProjectFile.Parse(text).Settings.BlockWaves);
    }
}
