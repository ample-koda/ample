using Ample.Language;

namespace Ample.Server.Tests;

/// <summary>The assistant's task text says when a song is of an older version and which forms read differently there (review of #2021).</summary>
public sealed class AiVersionNoteTests
{
    private static string Task(string songText) =>
        AiService.TaskText(new AiTask { Request = new AiTaskRequest("edit", "song", "Add a drum fill", "song.amplet", "song.amplet", null, null, null, null) },
            new Dictionary<string, string> { ["song.amplet"] = songText });

    [Fact]
    public void An_ample_1_song_gets_the_forms_that_differ_and_the_way_to_migrate()
    {
        string text = Task("# a riff\ncomposition \"s\" { ample 1  tempo 100  master-seed 1 }\n");
        Assert.Contains($"The song is ample 1; the current version is {AmpleVersions.Current}.", text, StringComparison.Ordinal);
        Assert.Contains("x7 becomes xx7", text, StringComparison.Ordinal);   // drum grids
        Assert.Contains("c4:1/8", text, StringComparison.Ordinal);   // melody fractions
        Assert.Contains("A drums block without kit", text, StringComparison.Ordinal);
        Assert.Contains("ample migrate <file> --write", text, StringComparison.Ordinal);
        Assert.Equal(AmpleVersions.Steps.Count, text.Split('\n').Count(l => AmpleVersions.Steps.Any(s => l == "- " + s.Title)));
    }

    // review 3 of the ample 2 stack: the text readings of #2024 (}, quotes, ;, default) differ too, and are no block steps
    [Fact]
    public void An_ample_1_song_also_gets_the_text_readings_that_differ()
    {
        string text = Task("composition \"s\" { ample 1  tempo 100  master-seed 1 }\n");
        Assert.Contains("A } that closes a section ends the statement", text, StringComparison.Ordinal);
        Assert.Contains("Quotes around a value only group it", text, StringComparison.Ordinal);
        Assert.Contains("ends at a ; outside quotes", text, StringComparison.Ordinal);
        Assert.Contains("name default is the template's default value", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_song_without_a_version_is_ample_1_and_a_song_of_the_current_version_gets_no_note()
    {
        Assert.Contains("The song is ample 1", Task("composition \"s\" { tempo 100  master-seed 1 }\n"), StringComparison.Ordinal);
        string current = $"composition \"s\" {{ {AmpleVersions.Stated}  tempo 100  master-seed 1 }}\n";
        Assert.DoesNotContain("The song is ample", Task(current), StringComparison.Ordinal);
        Assert.Null(AmpleVersions.WritingNote(current));
    }
}
