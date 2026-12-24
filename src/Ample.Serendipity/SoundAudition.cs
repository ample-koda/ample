using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The strip at the bottom of the Solution Explorer that lets a sound be heard before it is used (issue 63): a click on a sound file plays it here, a click on another one plays that
/// one instead, and no window opens. "Play on click" is the behaviour <c>sound.play</c>. It has a player of its own, so a song that plays goes on. The newest click wins: a sound
/// that is still being read never starts over a newer one.
/// </summary>
internal sealed class SoundAudition : Border
{
    private readonly TakePlayer player = new("sound of the project");
    private readonly FilePreviewWindow.PreviewWave wave = new() { Height = 34, Margin = new Thickness(6, 4, 6, 0), ToolTip = "Click to play from there" };
    private readonly Button play = new() { Content = "▶", Width = 28, Margin = new Thickness(6, 0, 6, 0), Focusable = false };
    private readonly TextBlock name = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private readonly CheckBox onClick = new() { Content = "Play on click", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0), Focusable = false };
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private CancellationTokenSource? reading;
    private string? full;
    private long turn;
    private bool showing;

    /// <summary>Initializes a new instance of the <see cref="SoundAudition"/> class.</summary>
    public SoundAudition()
    {
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(BorderBrushProperty, "Line");
        BorderThickness = new Thickness(0, 1, 0, 0);
        Visibility = Visibility.Collapsed;   // until a sound is clicked
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        time.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        onClick.SetResourceReference(Control.ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Listen to a sound");
        AutomationProperties.SetAutomationId(play, "SoundAuditionPlay");
        AutomationProperties.SetAutomationId(name, "SoundAuditionName");
        AutomationProperties.SetAutomationId(onClick, "SoundAuditionOnClick");
        AutomationProperties.SetName(wave, "Waveform of the sound");
        onClick.ToolTip = "Play a sound file as soon as it is clicked in the Solution Explorer";
        onClick.Click += (_, _) =>
        {
            if (showing) return;
            StudioBehaviour.Set("sound.play", onClick.IsChecked == true ? "on" : "off");
            ChoiceMade?.Invoke();
        };
        play.Click += (_, _) => Toggle();
        wave.SeekRequested += part => _ = PlayAsync(part);
        DockPanel row = new() { Margin = new Thickness(0, 3, 0, 4) };
        DockPanel.SetDock(play, Dock.Left);
        DockPanel.SetDock(onClick, Dock.Right);
        DockPanel.SetDock(time, Dock.Right);
        foreach (UIElement e in new UIElement[] { play, onClick, time, name }) row.Children.Add(e);
        StackPanel all = new();
        all.Children.Add(wave);
        all.Children.Add(row);
        Child = all;
        MouseMove += (_, e) =>
        {
            // the name is dragged as a file of the tree is: to the board, a line of the Playlist or a channel
            if (e.LeftButton == MouseButtonState.Pressed && full is { } file && name.IsMouseOver)
            {
                DragDrop.DoDragDrop(name, new DataObject(DataFormats.FileDrop, new[] { file }), DragDropEffects.Copy);
            }
        };
        tick.Tick += (_, _) => ShowPlace();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Raised when the person changed "Play on click": the window saves the settings.</summary>
    public event Action? ChoiceMade;

    /// <summary>Raised with why a sound cannot be played.</summary>
    public event Action<string>? Problem;

    /// <summary>Gets the file that is shown, or null.</summary>
    public string? File => full;

    /// <summary>Shows a sound file that was clicked, and plays it when the person wants that; a click on the one that plays stops it.</summary>
    /// <param name="path">The full path, already checked to be inside the project.</param>
    public void Choose(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        bool on = StudioBehaviour.Of("sound.play") == "on";
        showing = true;
        try { onClick.IsChecked = on; }
        finally { showing = false; }
        Visibility = Visibility.Visible;
        if (string.Equals(full, path, StringComparison.OrdinalIgnoreCase))
        {
            if (player.Playing) Stop();
            else if (on) _ = PlayAsync(0);
            return;
        }

        Stop();
        full = path;
        name.Text = Path.GetFileName(path);
        name.ToolTip = name.Text + ": drag it onto the board, the Playlist or a channel";
        AutomationProperties.SetName(play, "Play or stop " + name.Text);
        wave.Peaks = null;
        time.Text = string.Empty;
        // fire-and-forget-ok: both catch what reading and playing a file can throw; playing says why
        _ = ReadAsync(path);
        if (on) _ = PlayAsync(0);
    }

    /// <summary>Stops the sound (another one is opened, or the project closes).</summary>
    public void Stop()
    {
        turn++;
        tick.Stop();
        player.Stop();
        ShowPlace();
    }

    /// <summary>Takes the strip away: the project closes.</summary>
    public void Clear()
    {
        reading?.Cancel();
        Stop();
        full = null;
        Visibility = Visibility.Collapsed;
    }

    private void Toggle()
    {
        if (player.Playing) Stop();
        else _ = PlayAsync(0);
    }

    private async Task PlayAsync(double part)
    {
        if (full is not { } file) return;
        long mine = ++turn;
        try
        {
            NAudio.Wave.WaveStream sound = await Task.Run(() => SoundFiles.Open(file));
            if (mine != turn)
            {
                sound.Dispose();   // a newer click came while this one was being read
                return;
            }

            player.DeviceId = NotePreview.Shared.DeviceId;
            player.Play(sound, TimeSpan.FromSeconds(sound.TotalTime.TotalSeconds * Math.Clamp(part, 0, 1)));
            tick.Start();
            ShowPlace();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException or FormatException
            or Ample.Core.Abstractions.AmpleException or System.Runtime.InteropServices.COMException)
        {
            if (mine == turn) Problem?.Invoke($"{Path.GetFileName(file)} cannot be played: {ex.Message}");
        }
    }

    private async Task ReadAsync(string file)
    {
        reading?.Cancel();
        CancellationTokenSource mine = new();
        reading = mine;
        try
        {
            WavePeaks peaks = await Task.Run(
                () =>
                {
                    using NAudio.Wave.WaveStream sound = SoundFiles.Open(file);
                    return SoundFiles.Peaks(sound, 320, mine.Token);
                },
                mine.Token);
            if (!ReferenceEquals(reading, mine) || mine.IsCancellationRequested) return;
            wave.Peaks = peaks;
            ShowPlace();
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidDataException or IOException or UnauthorizedAccessException or FormatException
            or Ample.Core.Abstractions.AmpleException or System.Runtime.InteropServices.COMException)
        {
            // another sound was chosen, or this one cannot be drawn: playing it says why
        }
        finally
        {
            if (ReferenceEquals(reading, mine)) reading = null;
            mine.Dispose();
        }
    }

    private void ShowPlace()
    {
        bool playing = player.Playing;
        play.Content = playing ? "■" : "▶";
        double length = player.Loaded ? player.Length.TotalSeconds : wave.Peaks?.Seconds ?? 0, at = playing ? player.Position.TotalSeconds : 0;
        wave.SetPlayhead(playing && length > 0 ? at / length : null);
        time.Text = length > 0 ? FilePreviewWindow.Clock(playing ? at : length) : string.Empty;
        if (!playing) tick.Stop();
    }
}
