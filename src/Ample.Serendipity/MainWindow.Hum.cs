using System.Windows;

namespace Ample.Serendipity;

/// <summary>K5: Tools > Hum to notes… records a hummed line, finds its melody at the active song's tempo and adds it as a midi-clip.</summary>
public partial class MainWindow
{
    private void HumClick(object sender, RoutedEventArgs e)
    {
        if ((ActiveSong ?? lastSong) is not { } song)
        {
            Status.Text = "Open a song to hum notes into it.";
            return;
        }

        HumWindow window = new(song.Parsed?.Project?.Tempo ?? 120) { Owner = this };
        if (window.ShowDialog() != true || window.Found is not { } found) return;
        song.AddHummedClip(found.NotesText, HumWindow.BarsOf(found.Seconds, song.Parsed?.Project?.Tempo ?? 120));
        if (ItemOf(song) is { } item) item.IsActive = true;
        Say($"Added {found.Notes.Count} hummed notes as a midi-clip: listen and correct them.");
    }
}
