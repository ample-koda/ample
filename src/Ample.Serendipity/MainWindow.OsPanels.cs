using System.IO;
using System.Windows;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>The side panels that follow the web (agent OS, 2026-11-27): the Templates panel follows the song that is shown, and its Listen builds a template as a draft.</summary>
public partial class MainWindow
{
    private volatile KeyboardPanel? keyboardPanel;   // while it is open; read on the threads of the devices

    // a note of the MIDI input (its own thread): the on-screen keyboard lights it
    private void MidiNoteSeen(int pitch, int velocity)
    {
        if (keyboardPanel is not null) Dispatcher.BeginInvoke(() => keyboardPanel?.MidiLight(pitch, velocity > 0));
    }

    /// <summary>Whether a key plays a note, or moves the octave, while the Keyboard panel has the keyboard: a key of <see cref="TypingLayout"/>, without Ctrl, Alt or Shift.</summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">What is held with it.</param>
    /// <returns>True when no shortcut takes it.</returns>
    internal static bool OwnsKey(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers) =>
        modifiers == System.Windows.Input.ModifierKeys.None && ScanOf(key) is var scan
        && (TypingLayout.OctaveStep(scan) != 0 || TypingLayout.Pitch(scan, StudioBehaviour.Of("typing.layout"), 0) is not null);

    /// <summary>Shows the Keyboard panel (todo K1).</summary>
    private void ShowKeyboard()
    {
        ShowPanel("keyboard");
        SyncPanels();
    }

    private KeyboardPanel MakeKeyboard() => new(new KeyboardHost(() => ActiveSong ?? lastSong)
    {
        MidiIn = on =>
        {
            SetMidiIn(on);
            return settings.Midi.On;
        },
        MidiIsOn = () => settings.Midi.On,
        Router = HearKeyboard,
        LettersPlay = () => TypingKeysOn,
        Audition = (target, pitch, velocity) => LiveMidi.Router.Audition(target, pitch, velocity),   // the router of now: the panel can be made before it
        LiveSound = () => (LiveInstruments.Shared.SoundOf(LiveTarget.Melody), LiveInstruments.Shared.InsteadOf(LiveTarget.Melody)),
        AllNotesOff = () => LiveMidi.Router.AllSoundOff(),
        Takes = takes,
        AskMidiFile = name => AskSaveFile("Export to MIDI", MidiExport.Filter, name),
        Sets = SoundSetHostOf(),
        SettingsChanged = () => SaveMidiChoices(),
        OwnProgramChanged = UseOwnProgram,
        Open = id =>
        {
            if (id == "audio-setup") AudioLatencyClick(this, new RoutedEventArgs());
            else ShowPanel(id);
        },
        Effects = () => settings.Playback.LiveEffects,
        SetEffects = value =>
        {
            settings.Playback.LiveEffects = LiveEffectChoices.Known(value);
            UsePlayback();
        },
        Says = () => LiveInstruments.Shared.SaysOf(LiveTarget.Melody),
        EffectsReport = () => LiveInstruments.Shared.EffectsOf(LiveTarget.Melody),
        OutputLatency = () => (LiveOutputLatency() * 1000, false),
        PlaysPlugin = () => LiveInstruments.Shared.PlaysPlugin(LiveTarget.Melody),
        PluginKeys = () => session is { } open ? PluginKeysChoice.Of(open.ProjectRoot) : PluginKeysChoice.Labels[0].Value,
        SetPluginKeys = value => PluginKeysChoice.Set(value),
        PluginShareTold = () => settings.Playback.PluginShareTold,
        RememberPluginShare = () =>
        {
            settings.Playback.PluginShareTold = true;
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        },
    })
    { OwnProgram = settings.Midi.OwnProgram };

    // a choice of the playback that was made in a panel: used and saved
    private void UsePlayback()
    {
        ApplyAudioDevice();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void ShowSongPanels(SongDocument? song)
    {
        TemplatesView.Listen ??= ListenToTemplateAsync;
        TemplatesView.Show(song);
        OutlineView.Host ??= HistoryHostNow();
        OutlineView.Show(song);
        SoundsView.Show(session?.ProjectRoot);
    }

    /// <summary>
    /// Listen on a project template card (the web's <c>listenTemplate</c>): the template's source with its settings at their defaults is built as a draft text (the song
    /// and its file are untouched) and one block of it plays in the preview window, the first 20 seconds repeated.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="block">The block to hear (its master, or the one picked with ‹ ›).</param>
    private async Task ListenToTemplateAsync(ProjectTemplate template, string block)
    {
        if (RefusedInLook("Listen to a template")) return;
        if (session is not { } current || TemplatesView.Song is not { } doc) return;
        if (TemplateEdits.Listen(doc.Text, template.Source, template.Settings) is not { } text)
        {
            Say($"The template {template.Name} is too long to listen to.", ToastKind.Error);
            return;
        }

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
