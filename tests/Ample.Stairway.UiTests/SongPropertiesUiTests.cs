namespace Ample.Stairway.UiTests;

/// <summary>With no block selected the Properties panel tells about the song itself (gap F3).</summary>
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
        Assert.NotNull(studio.FindAnywhere("Choose a block on the board to see its parameters."));
    }
}
