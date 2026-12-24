using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The sequencer of a sequence that is kept in the song (issue 36), in a window of its own. The text of the song stays the truth: every change is written into the block at once, as one
/// step of the Undo of the song, and a change in another place is shown here.
/// </summary>
internal sealed class KeptSequenceWindow : Window
{
    private readonly SongDocument song;
    private readonly string block;
    private readonly DispatcherTimer pause = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private string shown = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="KeptSequenceWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The sequencer block.</param>
    public KeptSequenceWindow(SongDocument song, string block)
    {
        this.song = song;
        this.block = block;
        View = new SequencerView(song.Session, () => song.KeptUser(block));
        Title = $"{block} - sequencer";
        Width = 1100;
        Height = 680;
        MinWidth = 560;
        MinHeight = 320;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        AutomationProperties.SetName(this, "Sequencer of " + block);
        Content = View;
        View.StatusChanged += song.Say;
        View.Edited += Write;
        View.LanesEdited += (_, _, value) =>
        {
            if (value.Length == 0) song.RemoveParameter(block, "lanes");
            else song.SetParameter(block, "lanes", value);
        };
        pause.Tick += (_, _) => Read();
        song.TextChanged += Changed;
        song.Closed += Close;
        Closed += (_, _) =>
        {
            pause.Stop();
            song.TextChanged -= Changed;
            song.Closed -= Close;
            View.StopPlaying();
        };
        Read();
    }

    /// <summary>Gets the sequencer.</summary>
    public SequencerView View { get; }

    private void Write(string next, string done)
    {
        if (song.WriteKeptSequence(block, shown, next, done)) shown = song.KeptSequence(block) ?? next;
        View.Show(song.KeptSequence(block) ?? shown);
    }

    // typing in the text, an Undo or Koda changed the song: the newest text is read a moment later
    private void Changed()
    {
        pause.Stop();
        pause.Start();
    }

    private void Read()
    {
        pause.Stop();
        if (song.KeptSequence(block) is not { } now)
        {
            if (IsLoaded) Close();   // the block is gone, or it reads a file now
            return;
        }

        if (now == shown) return;
        shown = now;
        View.Show(now);
    }
}
