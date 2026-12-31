using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Core.Abstractions;
using Ample.Engine.Hum;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// K5, hum to notes (the web's hum review): record a hummed or sung line, find its melody at the song's tempo (<see cref="HumTranscriber"/>, the same code as
/// the server's /api/hum/transcribe), look at the notes and the key, and add them to the song as a midi-clip. It is an attempt: listen and correct it.
/// </summary>
public sealed class HumWindow : Window
{
    private const long MaxWavBytes = 40_000_000;   // the server's limit for a hum
    private readonly AudioRecorder recorder = new();
    private readonly double tempo;
    private readonly Button record = new() { Content = "● Record", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button stop = new() { Content = "■ Stop", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    private readonly Button add = new() { Content = "Add to the song", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    private readonly ComboBox grid = new() { Width = 110, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox key = new() { Width = 130 };
    private readonly Controls.PathTextBlock status = new()
    {
        Text = "No notes",
        Margin = new Thickness(0, 8, 0, 0),
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 460,
        HorizontalAlignment = HorizontalAlignment.Left,
    };
    private readonly TextBox notes = new()
    {
        Height = 90,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        IsReadOnly = true,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 6, 0, 0),
        FontFamily = new System.Windows.Media.FontFamily("Consolas"),
    };
    private readonly DispatcherTimer tick;
    private HumResult? found;

    /// <summary>Initializes a new instance of the <see cref="HumWindow"/> class.</summary>
    /// <param name="songTempo">The tempo of the song the notes are for.</param>
    public HumWindow(double songTempo)
    {
        tempo = double.IsFinite(songTempo) && songTempo > 0 ? songTempo : 120;
        Title = "Hum to notes";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        foreach (string g in new[] { "sixteenths", "eighths", "beats", "as sung" }) grid.Items.Add(g);
        grid.SelectedIndex = 0;
        foreach (string k in new[] { "as sung", "auto key", "C major", "G major", "D major", "A minor", "E minor", "D minor" }) key.Items.Add(k);
        key.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(grid, "Snap in time");
        System.Windows.Automation.AutomationProperties.SetName(key, "Snap to a key");
        System.Windows.Automation.AutomationProperties.SetName(notes, "Notes found");
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(record);
        buttons.Children.Add(stop);
        buttons.Children.Add(add);
        Button close = new() { Content = "Close", Padding = new Thickness(12, 4, 12, 4) };
        buttons.Children.Add(close);
        StackPanel options = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        options.Children.Add(grid);
        options.Children.Add(key);
        StackPanel body = new() { Margin = new Thickness(14) };
        body.Children.Add(new TextBlock { Text = string.Create(CultureInfo.InvariantCulture, $"One hummed or sung line at {tempo:0.#} BPM, from bar 1") });
        body.Children.Add(options);
        body.Children.Add(status);
        body.Children.Add(notes);
        body.Children.Add(buttons);
        Content = body;
        tick = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => ShowTime(), Dispatcher);
        tick.Stop();   // a timer made with its handler runs at once
        record.Click += (_, _) => Record();
        stop.Click += async (_, _) => await StopAsync();
        add.Click += (_, _) => DialogResult = found is not null;
        close.Click += (_, _) => Close();
        recorder.StoppedByItself += () => Dispatcher.BeginInvoke(async () => await StopAsync());
        Closed += (_, _) =>
        {
            tick.Stop();
            recorder.Dispose();
        };
    }

    /// <summary>Gets what was found, when the person chose Add to the song.</summary>
    public HumResult? Found => DialogResult == true ? found : null;

    /// <summary>The bars a result lasts at a tempo (at least 1): its seconds in beats of the song, rounded up to whole 4/4 bars.</summary>
    /// <param name="seconds">The seconds of the recording.</param>
    /// <param name="songTempo">The tempo.</param>
    /// <returns>The bars.</returns>
    public static int BarsOf(double seconds, double songTempo) =>
        Math.Max(1, (int)Math.Ceiling(Math.Max(0, seconds) * Math.Max(1, songTempo) / 60 / 4));

    private HumOptions Options() => new(
        tempo,
        grid.SelectedIndex switch { 1 => 0.5, 2 => 1, 3 => 0, _ => 0.25 },
        key.SelectedIndex switch { 0 => string.Empty, 1 => "auto", _ => key.SelectedItem as string ?? string.Empty },
        1);

    private void ShowTime() => status.Text = string.Create(CultureInfo.InvariantCulture, $"Recording… {recorder.Seconds:0.0} s");

    private void Record()
    {
        found = null;
        add.IsEnabled = false;
        notes.Text = string.Empty;
        if (!recorder.Start())
        {
            status.Text = recorder.Problem ?? "No microphone could be opened.";
            return;
        }

        record.IsEnabled = false;
        stop.IsEnabled = true;
        tick.Start();
    }

    private async Task StopAsync()
    {
        if (!stop.IsEnabled) return;
        recorder.Stop();
        tick.Stop();
        stop.IsEnabled = false;
        record.IsEnabled = true;
        if (recorder.TempFile is not { } temp || !File.Exists(temp)) return;
        if (new FileInfo(temp).Length > MaxWavBytes)
        {
            status.Text = "That recording is too long to look for a melody in; hum a shorter line.";
            return;
        }

        status.Text = "Looking for the melody…";
        HumOptions options = Options();
        try
        {
            HumResult result = await Task.Run(() => HumTranscriber.Transcribe(File.ReadAllBytes(temp), options));
            found = result;
            notes.Text = result.NotesText;
            status.Text = result.Notes.Count == 0
                ? "No clear notes were found; hum louder or closer, one note at a time."
                : $"{result.Notes.Count} notes, key {(result.Key.Length > 0 ? result.Key : "unknown")}, {result.Quality}.";
            add.IsEnabled = result.Notes.Count > 0;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            status.Text = "No melody found: " + ex.Message;
        }
    }
}
