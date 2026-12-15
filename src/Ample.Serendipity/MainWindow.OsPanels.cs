using System.IO;
using System.Windows;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>The side panels that follow the web (agent OS, 2026-11-27): the Templates panel follows the song that is shown, and its Listen builds a template as a draft.</summary>
public partial class MainWindow
{
    private KeyboardWindow? keyboardWindow;
    private int midiChannel;

    // a note of the MIDI input (its own thread): the on-screen keyboard lights it
    private void MidiNoteSeen(int pitch, int velocity) =>
        _ = Dispatcher.InvokeAsync(() => keyboardWindow?.MidiLight(pitch, velocity > 0));

    // a pitch wheel message of the MIDI input (its own thread): the live notes bend, and the screen's wheel shows it
    private void MidiWheelMoved(int channel, int wheel)
    {
        double range = keyboardWindow?.WheelRange ?? 2;
        double semitones = LiveBends.FromWheel(wheel, range);
        LiveBends.Set(channel, semitones);
        _ = Dispatcher.InvokeAsync(() => keyboardWindow?.ShowMidiWheel(semitones));
    }

    /// <summary>Opens the on-screen keyboard (todo K1), one for the window; a second request brings it to the front.</summary>
    private void ShowKeyboard()
    {
        if (keyboardWindow is { } open)
        {
            open.Activate();
            return;
        }

        keyboardWindow = new KeyboardWindow(() => ActiveSong ?? lastSong)
        {
            Owner = this,
            MidiIn = on =>
            {
                MidiInButton.IsChecked = on;   // the same switch as the MIDI in of the toolbar
                MidiInClick(this, new RoutedEventArgs());
                MidiHub.Shared.Channel = midiChannel;   // K2: the one channel filter is the hub's
                return MidiInButton.IsChecked == true;
            },
            MidiChannel = channel =>
            {
                midiChannel = channel;
                MidiHub.Shared.Channel = channel;   // K2: the one channel filter is the hub's
                settings.Midi.Channel = channel;
            },
        };
        keyboardWindow.Closed += (_, _) => keyboardWindow = null;
        keyboardWindow.Show();
    }

    private void ShowSongPanels(SongDocument? song)
    {
        TemplatesView.Listen ??= ListenToTemplateAsync;
        TemplatesView.Show(song);
        OutlineView.Restore ??= RestoreHistoryFileAsync;
        OutlineView.Show(song);
    }

    /// <summary>
    /// Listen on a project template card (the web's <c>listenTemplate</c>): the template's source with its settings at their defaults is built as a draft text (the song
    /// and its file are untouched) and one block of it plays in the preview window, the first 20 seconds repeated.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="block">The block to hear (its master, or the one picked with ‹ ›).</param>
    private async Task ListenToTemplateAsync(ProjectTemplate template, string block)
    {
        if (session is not { } current || TemplatesView.Song is not { } doc) return;
        string text = TemplateInsert.Fill(template.Source, template.Settings);
        Status.Text = $"Building {block} of the template {template.Name} to listen to it…";
        BuildRun run = BeginBuildLog(doc, block, "Listen to the template " + template.Name);
        (WaveSource? Sound, string Message) built;
        try
        {
            built = await Task.Run(() => current.BuildBlockAsync(doc.Path, text, block, CancellationToken.None, run));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            run.Fail("Not built: " + ex.Message);
            built = (null, "Not built: " + ex.Message);
        }

        if (!ReferenceEquals(session, current)) return;
        if (built.Sound is not { } sound)
        {
            Say($"{block} of the template {template.Name} did not make any sound. {built.Message}", ToastKind.Error);
            return;
        }

        PreviewSource source = new(
            "template\n" + template.Path + "\n" + block + "\n" + sound.DataId,
            template.Name + ": " + block,
            () => new NAudio.Wave.WaveFileReader(current.OpenBlockSound(sound, CancellationToken.None)),
            Repeat: true,
            LoopSeconds: 20,
            Note: "The template with its settings at their defaults; nothing was added to the song.");
        FilePreviewWindow.Open(this, source, () => StopAudio(keepPosition: true), autoPlay: !PictureRun);
        Status.Text = built.Message;
    }

    /// <summary>
    /// A file of a revision put back (the Outline's history view): the file is opened and gets the old text as one change that Undo takes back, as a restore from
    /// AMPLE Redux does. A path that leaves the project is refused.
    /// </summary>
    /// <param name="relative">The project path.</param>
    /// <param name="text">The text of the revision.</param>
    /// <param name="label">The revision.</param>
    private async Task RestoreHistoryFileAsync(string relative, string text, string label)
    {
        if (session is not { } current) return;
        string full;
        try
        {
            full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, relative);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or Ample.Core.Abstractions.AmpleException)
        {
            Status.Text = "This file cannot be restored: " + ex.Message;
            return;
        }

        IStudioDocument? doc = await OpenFileAsync(full);
        if (doc is null) return;
        doc.RestoreText(text, "Restored " + label + ".");
        Say("Restored " + Path.GetFileName(full) + " as it was at " + label + " (Undo takes it back).");
    }
}
