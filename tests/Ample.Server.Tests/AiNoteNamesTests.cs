using Ample.Language;

namespace Ample.Server.Tests;

/// <summary>The assistant knows how the person names the notes: with C5 for middle C on the screen a "C5" is another note than in the song text.</summary>
public sealed class AiNoteNamesTests
{
    private static string Task(string style) => AiService.TaskText(
        new AiTask { Request = new AiTaskRequest("koda", "file", "Play a C5", "song.amplet", "song.amplet", null, null, null, null) { NoteNames = style } },
        new Dictionary<string, string> { ["song.amplet"] = $"composition \"s\" {{ {AmpleVersions.Stated}  tempo 100  master-seed 1 }}\n" });

    [Fact]
    public void With_C5_for_middle_C_the_task_says_what_a_name_of_the_person_is_in_the_song()
    {
        string text = Task(SpokenNoteNames.C5);
        Assert.Contains("calls middle C (MIDI 60) C5", text, StringComparison.Ordinal);
        Assert.Contains("their C5 is c4, their A3 is a2", text, StringComparison.Ordinal);
        Assert.Contains("When you name a note to the person, use their names", text, StringComparison.Ordinal);
    }

    [Fact]
    public void With_the_names_of_the_song_the_task_is_what_it_was() => Assert.DoesNotContain("Note names:", Task(SpokenNoteNames.C4), StringComparison.Ordinal);

    [Theory]
    [InlineData("c5", null, true)]
    [InlineData("c5", "c5", false)]
    [InlineData("c4", "c5", true)]
    [InlineData("c4", null, false)]
    [InlineData("something else", null, false)]
    public void It_is_said_when_it_is_new(string style, string? told, bool said) => Assert.Equal(said, SpokenNoteNames.Note(style, told).Length > 0);
}
