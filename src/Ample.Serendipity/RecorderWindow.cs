using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Audio.IO;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// K4, "Record audio here…" (the web's recorder of the project panel): a small window with Record, Stop, Save and Cancel, the time and a level meter. Save puts
/// the WAV into the folder it was opened on, under the name typed (a taken name asks Overwrite / Keep both / Cancel, as an upload); every place goes through
/// <see cref="FilePickerCopy"/>, so nothing lands outside the project or in its private folder.
/// </summary>
public sealed class RecorderWindow : Window
{
    private readonly AudioRecorder recorder = new();
    private readonly string root;
    private readonly string folder;
    private readonly Button record = new() { Content = "● Record", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button stop = new() { Content = "■ Stop", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    private readonly Button save = new() { Content = "Save in this folder", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    private readonly TextBox name = new() { Width = 220, Text = "recording" };
    private readonly TextBlock time = new() { Margin = new Thickness(0, 8, 0, 0), Text = "0:00" };
    private readonly ProgressBar meter = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0) };
    private readonly DispatcherTimer tick;
    private readonly CheckBox along = new() { Content = "Play the song", IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
    private readonly RecordAlong? song;

    /// <summary>Initializes a new instance of the <see cref="RecorderWindow"/> class.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="folderRelative">The project path of the folder the recording goes into ("" for the project folder).</param>
    /// <param name="with">The song that can play while it records, or null; its window puts the recording into the song.</param>
    /// <param name="title">The title, or null for the folder.</param>
    public RecorderWindow(string projectRoot, string folderRelative, RecordAlong? with = null, string? title = null)
    {
        root = projectRoot;
        folder = folderRelative;
        song = with;
        Title = title ?? "Record into " + (folder.Length == 0 ? "the project" : folder);
        if (song is not null) save.Content = "Add to the song";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        name.Text = "recording-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        System.Windows.Automation.AutomationProperties.SetName(name, "Name of the recording");
        System.Windows.Automation.AutomationProperties.SetName(meter, "Input level");
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        buttons.Children.Add(record);
        buttons.Children.Add(stop);
        buttons.Children.Add(save);
        Button cancel = new() { Content = "Cancel", Padding = new Thickness(12, 4, 12, 4) };
        buttons.Children.Add(cancel);
        StackPanel nameRow = new() { Orientation = Orientation.Horizontal, };
        nameRow.Children.Add(new TextBlock { Text = "Name: ", VerticalAlignment = VerticalAlignment.Center });
        nameRow.Children.Add(name);
        nameRow.Children.Add(new TextBlock { Text = " .wav", VerticalAlignment = VerticalAlignment.Center });
        StackPanel body = new() { Margin = new Thickness(14) };
        body.Children.Add(nameRow);
        if (song is not null) body.Children.Add(along);
        body.Children.Add(time);
        body.Children.Add(meter);
        buttons.Margin = new Thickness(0, 14, 0, 0);
        body.Children.Add(buttons);
        Content = body;
        tick = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => ShowTime(), Dispatcher);
        tick.Stop();   // a timer made with its handler runs at once
        record.Click += (_, _) => Record();
        stop.Click += (_, _) => StopRecording();
        save.Click += async (_, _) => await SaveAsync();
        cancel.Click += (_, _) => Close();
        recorder.StoppedByItself += () => Dispatcher.BeginInvoke(StopRecording);
        Closed += (_, _) =>
        {
            if (recorder.Recording) StopRecording();   // the song that plays along stops too
            tick.Stop();
            recorder.Dispose();   // the temporary file goes too
        };
    }

    /// <summary>Gets the project path of the saved recording, or null.</summary>
    public string? Saved { get; private set; }

    private void Record()
    {
        if (!recorder.Start())
        {
            StudioMessage.Tell(this, Title, recorder.Problem ?? "No microphone could be opened.");
            return;
        }

        record.IsEnabled = false;
        save.IsEnabled = false;
        stop.IsEnabled = true;
        along.IsEnabled = false;
        song?.Clear();
        tick.Start();
        if (along.IsChecked == true) song?.Play();   // after the device: nothing of the first note is lost
    }

    private void StopRecording()
    {
        bool played = !along.IsEnabled && along.IsChecked == true;
        recorder.Stop();
        if (played) song?.Stop();
        along.IsEnabled = true;
        tick.Stop();
        ShowTime();
        meter.Value = 0;
        record.IsEnabled = true;
        stop.IsEnabled = false;
        save.IsEnabled = recorder.TempFile is not null && recorder.Seconds > 0;
    }

    private void ShowTime()
    {
        double s = recorder.Seconds;
        if (recorder.Recording && along.IsChecked == true) song?.Read(s);
        time.Text = $"{(int)(s / 60)}:{(int)(s % 60):00}" + (recorder.Recording ? "  recording…" : string.Empty);
        meter.Value = recorder.Level;
    }

    private async Task SaveAsync()
    {
        if (recorder.TempFile is not { } temp) return;
        PhysicalFileSystem fs = new();
        string typed = FileKinds.SafeStem(name.Text.Trim());
        if (FilePickerCopy.PlanIn(fs, root, folder, typed + ".wav") is not { } plan)
        {
            StudioMessage.Tell(this, Title, "That is not a place in the project.");
            return;
        }

        CopyChoice choice = plan.Taken
            ? FilePickerCopy.ChoiceOf(ChoiceDialog.Ask(this, "File already exists", FilePickerCopy.Question(plan, new FileInfo(plan.Full).Length, new FileInfo(temp).Length), FilePickerCopy.Answers))
            : CopyChoice.KeepBoth;
        if (choice == CopyChoice.Cancel || FilePickerCopy.Destination(fs, root, plan, choice, DateTime.UtcNow) is not { } target) return;
        try
        {
            bool overwrite = choice == CopyChoice.Overwrite;
            Saved = await Task.Run(() => FilePickerCopy.Copy(fs, root, temp, target, overwrite));
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StudioMessage.Tell(this, Title, "Not saved: " + ex.Message, StudioMessageKind.Warning);
        }
    }
}
