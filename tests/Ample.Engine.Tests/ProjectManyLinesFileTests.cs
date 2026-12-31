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

    // what live play does when a part is not ready: a project without the field has the default, a default is not written, an unknown word is the default
    [Theory]
    [InlineData("wait", ProjectLiveNotReady.Wait)]
    [InlineData("inexact", ProjectLiveNotReady.Inexact)]
    [InlineData("dry", ProjectLiveNotReady.Dry)]
    [InlineData("a word of a newer version", ProjectLiveNotReady.Dry)]
    public void What_live_does_when_a_part_is_not_ready_is_kept_and_a_default_is_not_written(string written, string read)
    {
        ProjectManifest plain = ProjectFile.Parse(ProjectFile.Serialize(ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1)));
        Assert.Equal(ProjectLiveNotReady.Dry, plain.Settings.LiveNotReady);
        Assert.DoesNotContain("liveNotReady", ProjectFile.Serialize(plain), StringComparison.Ordinal);
        string text = ProjectFile.Serialize(plain with { Settings = plain.Settings with { LiveNotReady = written } });
        Assert.Equal(read, ProjectFile.Parse(text).Settings.LiveNotReady);
        Assert.Equal(read != ProjectLiveNotReady.Dry, ProjectFile.Serialize(ProjectFile.Parse(text)).Contains("liveNotReady", StringComparison.Ordinal));
    }

    // the audio layer has its own words for the same values (it does not know the project file): they are the same words, and it holds an unknown one to dry
    [Fact]
    public void The_audio_layer_reads_the_words_of_the_project()
    {
        Assert.Equal(ProjectLiveNotReady.All, Ample.Audio.Streaming.LiveNotReady.All);
        Assert.Equal(ProjectLiveNotReady.Choices.Select(c => c.Value), ProjectLiveNotReady.All);
        // every value of the project goes through the host to the effect as itself, and back
        foreach (string value in ProjectLiveNotReady.All)
        {
            Func<string, string> given = Ample.Audio.Streaming.LiveNotReady.With(_ => string.Empty, () => ProjectLiveNotReady.Known(value));
            Assert.Equal(value, Ample.Audio.Streaming.LiveNotReady.Of(given));
            Assert.Equal(value, ProjectLiveNotReady.Known(Ample.Audio.Streaming.LiveNotReady.Of(given)));
        }

        // the two defaults differ on purpose: a project without the field is dry, a maker that says nothing (a build in segments, a tool) is exact
        Assert.Equal(ProjectLiveNotReady.Dry, Ample.Audio.Streaming.LiveNotReady.Of(Ample.Audio.Streaming.LiveNotReady.With(_ => string.Empty, () => ProjectLiveNotReady.Known(null))));
        Assert.Equal(ProjectLiveNotReady.Wait, Ample.Audio.Streaming.LiveNotReady.Of(_ => string.Empty));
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
