using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The UI tests of the source editor put the caret on "space" by line number in the starter song of a new project.</summary>
public sealed class StarterSongTests
{
    [Fact]
    public void The_starter_song_has_the_reverb_space_header_on_line_22()
    {
        string path = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet");
        string[] lines = File.ReadAllLines(path);
        Assert.Equal("reverb space {", lines[21]);   // SourceEditorAssistTests.CaretOnSpace goes down 21 lines
    }
}
