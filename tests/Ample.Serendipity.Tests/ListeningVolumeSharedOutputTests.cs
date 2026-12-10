using System.IO;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The listening volume setting reaches the player and the shared output that Fuse and Pulse play through.</summary>
[Collection(MeasuredAlone.Name)]
public sealed class ListeningVolumeSharedOutputTests
{
    [Fact]
    public void The_setting_sets_the_player_and_the_shared_output()
    {
        float before = StudioAudioOutput.Shared.Volume;
        using TakePlayer player = new();
        try
        {
            ListeningVolume.Apply(0.4, player);
            Assert.Equal(0.4f, StudioAudioOutput.Shared.Volume);
            Assert.Equal(0.4f, player.Volume);
            ListeningVolume.Apply(7, player);   // out of range: the output clamps
            Assert.Equal(1f, StudioAudioOutput.Shared.Volume);
        }
        finally
        {
            StudioAudioOutput.Shared.Volume = before;
        }
    }

    [Fact]
    public void The_window_applies_the_setting_at_start_and_on_every_change_through_that_one_function()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "src", "Ample.Serendipity", "MainWindow.Menu.cs"))) dir = Path.GetDirectoryName(dir)!;
        string root = Path.Combine(dir, "src", "Ample.Serendipity");
        Assert.Contains("ListeningVolume.Apply(e.NewValue", File.ReadAllText(Path.Combine(root, "MainWindow.Menu.cs")));
        Assert.Contains("ListeningVolume.Apply(settings.Playback.ListenVolume", File.ReadAllText(Path.Combine(root, "MainWindow.xaml.cs")));
    }
}
