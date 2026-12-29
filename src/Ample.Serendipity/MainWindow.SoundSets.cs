using System.IO;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>Sound sets in the main window: any song as a set of instruments for the keys (plan/sound-sets/PLAN.md).</summary>
public partial class MainWindow
{
    private SoundSetState? soundSets;
    private System.Windows.Threading.DispatcherTimer setSaving = new();
    private bool setEditRunning, setEditAgain;

    /// <summary>Gets what the keys play from a set, and the favourites; made when it is first asked for.</summary>
    internal SoundSetState SoundSets => soundSets ??= MakeSoundSets();

    private SoundSetState MakeSoundSets()
    {
        // a press of a button of a device changes the choice at once; the file is written once the presses stop
        setSaving = UiTurn.Rest(TimeSpan.FromSeconds(1));
        setSaving.Tick += (_, _) =>
        {
            setSaving.Stop();
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        SoundSetState state = new(settings.Midi.SoundSets, () =>
        {
            setSaving.Stop();
            setSaving.Start();
        });
        // a choice, or the end of one: the keys, the buttons of a device and the panel follow it
        state.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            RefreshLiveSounds();
            keyboardPanel?.ShowTarget();
        });
        // a knob changes a value of the sound: the song of the set is read again off the window's thread, one at a time, and the turns that came meanwhile make one more
        state.Edited += () =>
        {
            if (setEditRunning)
            {
                setEditAgain = true;
                return;
            }

            setEditRunning = true;
            _ = MakeSetSoundAsync(state);   // fire-and-forget-ok: it ends in its own finally and PrepareAsync never throws
        };
        return state;
    }

    private async Task MakeSetSoundAsync(SoundSetState state)
    {
        try
        {
            do
            {
                setEditAgain = false;
                await state.PrepareAsync(RefreshLiveSounds);   // while the hand goes on turning, each result is heard
                RefreshLiveSounds();
            }
            while (setEditAgain);
        }
        finally
        {
            setEditRunning = false;
        }
    }

    private SoundSetHost SoundSetHostOf() => new()
    {
        State = SoundSets,
        Own = () =>
        {
            SongDocument? song = ActiveSong ?? lastSong;
            return new SetOwn(song is null ? null : song.Path, song?.ChosenBlock, song?.ProjectRoot ?? string.Empty, song?.ParseText);
        },
        OpenSongs = () => [.. OpenDocuments().OfType<SongDocument>().Select(d => (Path.GetFullPath(d.Path), d.Text))],
    };
}
