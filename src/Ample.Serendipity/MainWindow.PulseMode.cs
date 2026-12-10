using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The status bar shows the icon of the mode a Pulse play of the active song would use. Only that one: four in a 22 pixel bar, three of them dimmed, are hard to tell apart.
/// It is worked out again when the tab changes, when the project settings are saved and a second after typing stops; the song is read off the UI thread.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer pulseModeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Button? pulseModeButton;
    private SongDocument? pulseModeSong;
    private string? pulseModeShown;
    private int pulseModeAsked;

    private void ShowPulseModeSoon()
    {
        if (pulseModeButton is null)
        {
            pulseModeButton = PulseIcons.InfoButton("jam", "StatusText", 14);
            pulseModeButton.Resources["StatusText"] = System.Windows.Media.Brushes.White;   // the status bar is white on colour in both themes
            pulseModeButton.Visibility = Visibility.Collapsed;
            PulseModeBox.Child = pulseModeButton;
            pulseModeTimer.Tick += async (_, _) =>
            {
                pulseModeTimer.Stop();
                await ShowPulseModeAsync();
            };
        }

        SongDocument? song = ActiveSong ?? lastSong;
        if (!ReferenceEquals(song, pulseModeSong))
        {
            if (pulseModeSong is not null) pulseModeSong.TextChanged -= ShowPulseModeSoon;
            pulseModeSong = song;
            if (song is not null) song.TextChanged += ShowPulseModeSoon;
            pulseModeButton.Visibility = Visibility.Collapsed;   // never the mode of another song
            pulseModeShown = null;
        }

        pulseModeTimer.Stop();
        pulseModeTimer.Start();
    }

    private async Task ShowPulseModeAsync()
    {
        int asked = ++pulseModeAsked;
        if (pulseModeButton is not { } button || session is not { } current || pulseModeSong is not { } song) return;
        try
        {
            string text = song.Text;
            PulseOptions options = await Task.Run(() => current.PulseOptionsAsync(text));
            if (asked != pulseModeAsked || !ReferenceEquals(song, pulseModeSong)) return;
            string mode = options.Mode.ToString().ToLowerInvariant();
            if (mode != pulseModeShown) PulseIcons.SetMode(button, mode, "StatusText", 14);
            pulseModeShown = mode;
            button.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ObjectDisposedException or System.Text.Json.JsonException or Ample.Core.Abstractions.AmpleException)
        {
            button.Visibility = Visibility.Collapsed;   // not known: show nothing rather than a guess
        }
    }
}
