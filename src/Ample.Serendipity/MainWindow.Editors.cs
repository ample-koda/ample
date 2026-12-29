using System.Windows;

namespace Ample.Serendipity;

/// <summary>
/// The windows of agent FI that belong to the song and not to one block (plan/native-studio-gaps.md I10, I11), such as Tools > Choose a sample.
/// </summary>
public partial class MainWindow
{
    private void SamplesClick(object sender, RoutedEventArgs e) => OpenForSong(song => new SamplesWindow(song));

    // a window that belongs to the song that is shown
    private void OpenForSong(Func<SongDocument, Window> make)
    {
        if (ActiveSong is not { } song)
        {
            Status.Text = "This belongs to a song: open or choose a song first.";
            return;
        }

        Window window = make(song);
        window.Owner = this;
        window.Show();
    }
}
