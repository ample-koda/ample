using System.Windows;
using System.Windows.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>
/// The panel under the open files in AMPLE Metal that holds the mixer of the song in front. The mixer stays the one of its song: this panel only gives it a place, beside the Error List and the logs.
/// </summary>
internal sealed class MixerPanel : UserControl, IStudioPanel
{
    private readonly TextBlock none = new() { Text = "Open a song to see its mixer.", Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };

    /// <summary>Initializes a new instance of the <see cref="MixerPanel"/> class.</summary>
    public MixerPanel()
    {
        none.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        SetResourceReference(BackgroundProperty, "Back");
        Content = none;
        System.Windows.Automation.AutomationProperties.SetName(this, "Mixer panel");
    }

    /// <summary>Raised when the panel opens (true) or closes.</summary>
    public event Action<bool>? Shown;

    /// <summary>Gets the song whose mixer stands here.</summary>
    public SongDocument? Song { get; private set; }

    /// <summary>Gives the mixer of a song its place here; without a song the panel says how to get one.</summary>
    /// <param name="song">The song, or null.</param>
    public void Hold(SongDocument? song)
    {
        if (song is not null && ReferenceEquals(song, Song)) return;
        UIElement? mixer = song?.LendMixer();
        Song = mixer is null ? null : song;
        Content = mixer ?? none;
    }

    /// <inheritdoc/>
    void IStudioPanel.Opened() => Shown?.Invoke(true);

    /// <inheritdoc/>
    void IStudioPanel.Closed() => Shown?.Invoke(false);
}
