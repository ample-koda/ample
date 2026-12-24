using System.Windows.Threading;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>The volumes of the Studio (<see cref="StudioLevel"/>): kept in the settings, never in a song; the listening volume can be learned on its slider.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer levelSave = new() { Interval = TimeSpan.FromMilliseconds(500) };   // a knob sends a hundred values a second

    private void WireLevels()
    {
        settings.Playback.Normalize();
        StudioLevel.Keys.Set(settings.Playback.KeysVolumeDb);
        StudioLevel.Studio.Set(settings.Playback.ListenVolume);
        KnobLearn.Attach(ListenVolume, LearnTarget.OfLevel(StudioLevel.Studio.Key)!, new LearnValue(() => StudioLevel.Studio.Place, StudioLevel.Studio.SetPlace, () => { })
        {
            Text = () => StudioLevel.Studio.Text,
        });
        StudioLevel.Keys.Changed += LevelChanged;
        StudioLevel.Studio.Changed += LevelChanged;
        levelSave.Tick += (_, _) => SaveLevels();
        Closed += (_, _) =>
        {
            StudioLevel.Keys.Changed -= LevelChanged;
            StudioLevel.Studio.Changed -= LevelChanged;
            if (levelSave.IsEnabled) SaveLevels();
        };
    }

    private void LevelChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(LevelChanged);
            return;
        }

        ListenVolume.Value = StudioLevel.Studio.Value;   // and with it the player and the output
        settings.Playback.ListenVolume = StudioLevel.Studio.Value;
        settings.Playback.KeysVolumeDb = StudioLevel.Keys.Value;
        levelSave.Stop();
        levelSave.Start();
    }

    private void SaveLevels()
    {
        levelSave.Stop();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }
}
