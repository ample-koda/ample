namespace Ample.Serendipity.UiTests;

/// <summary>With no block selected the Properties panel tells about the song itself (gap F3).</summary>
[StudioCloses]
public sealed class SongPropertiesUiTests
{
    [UiFact]
    public void The_properties_panel_shows_the_song_while_no_block_is_selected()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.WaitFor("Tempo");
        studio.WaitFor("Master seed");
        studio.WaitFor("Blocks");
        studio.Need(studio.FindAnywhere("No block selected"));
    }
}
