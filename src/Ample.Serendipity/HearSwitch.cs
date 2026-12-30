using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>The button that plays one block live on its own, the same one in Properties and in the editor windows.</summary>
internal sealed class HearSwitch
{
    private readonly bool words;
    private SongDocument? song;
    private string block = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="HearSwitch"/> class.</summary>
    /// <param name="words">Whether the button has a word beside its sign.</param>
    public HearSwitch(bool words)
    {
        this.words = words;
        Button.Click += (_, _) => song?.RequestHear(block);
        Sync();
    }

    /// <summary>Gets the button.</summary>
    public Button Button { get; } = new() { MinWidth = 28 };

    /// <summary>Gives the button its block.</summary>
    /// <param name="of">The song, or null to hide the button.</param>
    /// <param name="name">The block.</param>
    public void Show(SongDocument? of, string name)
    {
        if (!ReferenceEquals(song, of))
        {
            // weak: a panel or a window that is gone does not hold on to the song, nor the song to it
            if (song is not null) WeakEventManager<SongDocument, EventArgs>.RemoveHandler(song, nameof(SongDocument.HeardAloneChanged), Changed);
            if (of is not null) WeakEventManager<SongDocument, EventArgs>.AddHandler(of, nameof(SongDocument.HeardAloneChanged), Changed);
        }

        (song, block) = (of, name);
        Button.Visibility = of is not null && of.CanHearAlone(name) ? Visibility.Visible : Visibility.Collapsed;
        Sync();
    }

    private void Changed(object? sender, EventArgs e) => Sync();

    private void Sync()
    {
        bool on = song is not null && song.HeardAlone == block;
        Button.Content = (on ? "■" : "▶") + (words ? on ? " Stop" : " Hear" : string.Empty);
        Button.ToolTip = on ? "Stop hearing only this block" : "Hear only this block, live";
        AutomationProperties.SetName(Button, on ? "Stop hearing this block" : "Hear this block");
    }
}
