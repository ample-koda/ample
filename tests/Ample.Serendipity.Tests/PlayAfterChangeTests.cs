namespace Ample.Serendipity.Tests;

/// <summary>
/// The Play button of the main window after the song changed: a paused sound, or one at its end, is played on only while it is the sound of the song as it is now. Nothing plays
/// here: the window is told that a sound was loaded, as a build tells it.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class PlayAfterChangeTests
{
    private static void WithPausedSong(Action<MainWindowRig> check) => MainWindowRig.Check(
        rig =>
        {
            rig.Window.SoundLoaded(rig.Song, rig.Song.Text, rig.Song.Revision);
            rig.Window.ShowPauseLabel(true);
            Assert.Equal("Pause", rig.Window.PlayLabel.Text);
            rig.Window.ShowPauseLabel(false);   // paused, and the same at the end of the song
            Assert.Equal("Play on", rig.Window.PlayLabel.Text);
            check(rig);
        },
        history: false);

    [Fact]
    public void A_change_makes_Play_build_again_and_an_undo_gives_play_on_back() => WithPausedSong(rig =>
    {
        rig.Song.RestoreText(MainWindowRig.Edited, "Edited");
        Assert.NotEqual("Play on", rig.Window.PlayLabel.Text);
        rig.Song.Undo();
        Assert.Equal("Play on", rig.Window.PlayLabel.Text);
    });

    [Fact]
    public void A_song_that_was_emptied_and_filled_again_does_not_play_the_sound_before() => WithPausedSong(rig =>
    {
        rig.Song.RestoreText(string.Empty, "Emptied");
        Assert.NotEqual("Play on", rig.Window.PlayLabel.Text);
        rig.Song.RestoreText(MainWindowRig.Edited, "Filled");
        Assert.NotEqual("Play on", rig.Window.PlayLabel.Text);
    });
}
