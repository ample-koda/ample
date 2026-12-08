using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Performance;

/// <summary>The capture of a whole DJ set (PF14): Record set writes the master (both decks, the transitions, the scratches) to a wav file of the project; when it stops, a new song plays
/// that file, with the set list as comments.</summary>
public sealed partial class PerformanceWindow
{
    private readonly ToggleButton recordSet = new() { Content = "● Record set", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
    private DjSetLog? djLog;
    private MasterRecorder? djRecorder;
    private string? djRelative;
    private DateTime djStarted;

    /// <summary>Gets whether a DJ set is being recorded.</summary>
    public bool RecordingSet => djRecorder is not null;

    private void AddRecordSet(StackPanel top)
    {
        recordSet.Foreground = PerformancePalette.Pink;
        recordSet.Background = PerformancePalette.Chrome;
        recordSet.BorderBrush = PerformancePalette.Accent;
        Named(recordSet, "Record DJ set");
        recordSet.Click += (_, _) => RecordSetClicked();
        top.Children.Add(recordSet);
    }

    // a line of the set list, with the seconds into the recording (nothing when no recording runs)
    private void LogSet(string text)
    {
        if (djLog is null || djRecorder is null) return;
        djLog.Note((DateTime.UtcNow - djStarted).TotalSeconds, text);
    }

    private void RecordSetClicked()
    {
        if (recordSet.IsChecked == true) StartDjRecording();
        else FinishDjRecording();
    }

    private void StartDjRecording()
    {
        if (set is null)
        {
            recordSet.IsChecked = false;
            Say("Enter the set first: Record set records what it plays.");
            return;
        }

        if (host.DjSet is not { } djHost)
        {
            recordSet.IsChecked = false;
            Say("Recording a set needs the project.");
            return;
        }

        (string? full, string? relative, string? error) = djHost.Prepare();
        if (full is null || relative is null)
        {
            recordSet.IsChecked = false;
            Say(error ?? "The recording could not be prepared.");
            return;
        }

        StudioAudioOutput output = StudioAudioOutput.Shared;
        (int rate, int channels) = output.ProbeFormat();
        MasterRecorder? recorder = MasterRecorder.Start(full, rate > 0 ? rate : set.Rate, channels > 0 ? channels : 2);
        if (recorder is null)
        {
            recordSet.IsChecked = false;
            Say("The recording file could not be made.");
            return;
        }

        djLog = new DjSetLog();
        djRecorder = recorder;
        djRelative = relative;
        djStarted = DateTime.UtcNow;
        output.Tap = recorder;
        djLog.Note(0, "recording starts: " + host.SongName);
        Say("Recording the set to " + relative + ". Turn Record set off to keep it as a new song.");
    }

    private void FinishDjRecording()
    {
        if (djRecorder is null)
        {
            recordSet.IsChecked = false;
            return;
        }

        StopDjRecording(keep: true);
    }

    // stops the recording (also when the set is left or the window closes); with keep the song of the set is made
    private void StopDjRecording(bool keep = false)
    {
        if (djRecorder is not { } recorder) return;
        StudioAudioOutput.Shared.Tap = null;   // first: the audio thread stops copying
        double seconds = (DateTime.UtcNow - djStarted).TotalSeconds;
        (long frames, long dropped) = recorder.Stop();
        recordSet.IsChecked = false;
        DjSetLog? log = djLog;
        string? relative = djRelative;
        djRecorder = null;
        djLog = null;
        djRelative = null;
        if (!keep || log is null || relative is null || frames <= 0 || host.DjSet is not { } djHost)
        {
            Say(frames <= 0 ? "Nothing was recorded." : "The recording was kept as a file only (" + relative + ").");
            return;
        }

        double length = frames / (double)Math.Max(1, (StudioAudioOutput.Shared.ProbeFormat().Rate > 0 ? StudioAudioOutput.Shared.ProbeFormat().Rate : set?.Rate ?? 48000));
        log.Note(length, "recording ends" + (dropped > 0 ? " (" + dropped + " samples were dropped: the disk was slow)" : string.Empty));
        string title = "DJ set " + DateTime.Now.ToString("yyyy-MM-dd HH-mm", System.Globalization.CultureInfo.InvariantCulture);
        double beats = set?.Grid.BeatsPerBar ?? 4;
        djHost.Finish(log.SongText(title, host.Tempo, beats, relative, length), title);
        Say("The set is kept as a new song: " + title + ".");
    }
}
