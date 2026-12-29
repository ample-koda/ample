using System.Windows;

namespace Ample.Serendipity;

/// <summary>File > Import > MIDI… (owner, 2026-11-27): a MIDI file from anywhere becomes the midi blocks of the active song, after a preview of its tracks.</summary>
public partial class MainWindow
{
    private async void ImportMidiClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current || ActiveSong is not { } song)
        {
            Say("Open a song to import a MIDI file into.", ToastKind.Error);
            return;
        }

        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = "Import a MIDI file into " + System.IO.Path.GetFileName(song.Path),
            Filter = "MIDI files (*.mid;*.midi)|*.mid;*.midi",
            InitialDirectory = current.ProjectRoot,
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true) return;
        await song.ImportMidiAsync(dialog.FileName, new Point(420, 330));
    }
}
