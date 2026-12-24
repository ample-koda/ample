using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>
/// The keys of the computer play notes in the whole window (the command <c>typing-keyboard</c>), with the layout of the behaviour <c>typing.layout</c>. They take the road of
/// a MIDI keyboard (<see cref="LiveAdapter.Keys"/>), so they are recorded too. Text stays text: nothing plays in the code, a text box, an open menu or a list that is searched by typing,
/// and nothing with Ctrl, Alt or Shift. While it is on, a letter that is a shortcut plays its note.
/// </summary>
public partial class MainWindow
{
    private const uint VirtualKeyToScan = 0, ScanToVirtualKey = 1, VirtualKeyToLetter = 2;

    private readonly Dictionary<int, int> typed = [];   // the scan code of a key that is down -> the pitch it plays
    private int typingFirst = 48;                       // the first pitch of the letters: C3 is Z
    private bool typingWired;

    // the keyboard on the screen says where the letters begin while it is open: the same letter plays the same note in the panel and beside it
    private int FirstTyped => keyboardPanel?.FirstPitch ?? typingFirst;

    /// <summary>Gets a value indicating whether the letters play in the whole window.</summary>
    public bool TypingKeysOn { get; private set; }

    /// <summary>Switches the letters of the computer keyboard on or off for the whole window.</summary>
    public void ToggleTypingKeys()
    {
        WireTypingKeys();
        TypingKeysOn = !TypingKeysOn;
        ReleaseTypedKeys();
        Status.Text = TypingKeysOn
            ? $"The keys {TypingLayout.RowsText(StudioBehaviour.Of("typing.layout"), LetterAt)} play notes now. Press {TypingLayout.OctaveKeysText(LetterAt)} to change the octave."
            : "The computer keyboard no longer plays notes.";
        keyboardPanel?.ShowLetters();
        LiveAdapter.Tell();
    }

    private void TypingKeysClick(object sender, RoutedEventArgs e) => ToggleTypingKeys();

    /// <summary>Plays a key that was pressed in a window of the Studio, when it is one of the piano.</summary>
    /// <param name="e">The key.</param>
    /// <returns>True when the key played (or is held already): no shortcut runs then.</returns>
    internal bool TypingKeyDown(KeyEventArgs e)
    {
        if (!TypingKeysOn || Keyboard.Modifiers != ModifierKeys.None || TypesText(Keyboard.FocusedElement)) return false;
        int scan = ScanOf(e);
        if (TypingLayout.OctaveStep(scan) is not 0 and var step)
        {
            ReleaseTypedKeys();
            if (keyboardPanel is { } shown) shown.Octave(step);
            else typingFirst = Math.Clamp(typingFirst + (12 * step), 0, 108);
            Status.Text = $"The first key plays {PitchNames.Shown(TypingLayout.FirstC(FirstTyped))}.";
            return true;
        }

        if (TypingLayout.Pitch(scan, StudioBehaviour.Of("typing.layout"), FirstTyped) is not { } pitch) return false;
        if (e.IsRepeat || !typed.TryAdd(scan, pitch)) return true;
        PlayTyped(pitch, 100);
        TellTyped();
        return true;
    }

    /// <summary>Lets go of a key that plays, wherever the focus is now.</summary>
    /// <param name="e">The key.</param>
    /// <returns>True when it was one of the piano.</returns>
    internal bool TypingKeyUp(KeyEventArgs e)
    {
        if (!typed.Remove(ScanOf(e), out int pitch)) return false;
        PlayTyped(pitch, 0);
        TellTyped();
        return true;
    }

    /// <summary>Ends every note the computer keyboard holds.</summary>
    internal void ReleaseTypedKeys()
    {
        foreach (int pitch in typed.Values.ToList()) PlayTyped(pitch, 0);
        typed.Clear();
        TellTyped();
    }

    // what the letters hold now, for a screen reader and for the UI tests ("Playing C3")
    private void TellTyped() => System.Windows.Automation.AutomationProperties.SetItemStatus(
        this, typed.Count == 0 ? string.Empty : "Playing " + string.Join(", ", typed.Values.Order().Select(PitchNames.Written)));

    /// <summary>
    /// Whether a letter is no note at a place: the code, a text or password box, the pattern of the tracker (it takes notes itself), an open menu (the letter is the one that
    /// is underlined in a line of it) and a list or a tree that finds a row by typing. The window hears a key before what has the keyboard does, so it has to ask this first.
    /// </summary>
    /// <param name="focused">What has the keyboard.</param>
    /// <returns>True when a letter must stay a letter.</returns>
    internal static bool TypesText(IInputElement? focused)
    {
        if (focused is TextBoxBase or PasswordBox or ICSharpCode.AvalonEdit.Editing.TextArea or Tracker.TrackerGrid or ComboBoxItem) return true;
        // the menu or the list around what has the keyboard: a line of a menu, a row, or something in a row
        for (DependencyObject? at = focused as DependencyObject; at is not null; at = Around(at))
        {
            if (at is MenuBase or MenuItem || at is ItemsControl { IsTextSearchEnabled: true }) return true;
        }

        return false;
    }

    private static DependencyObject? Around(DependencyObject at) =>
        (at is Visual ? VisualTreeHelper.GetParent(at) : null) ?? LogicalTreeHelper.GetParent(at);

    // called by the constructor, before the shortcuts of the window: a letter that plays is no shortcut
    private void WireTypingKeys()
    {
        if (typingWired) return;
        typingWired = true;
        PitchNames.Style = () => StudioBehaviour.Of("notes.names");
        StudioBehaviour.Changed += TypingChoicesChanged;
        LiveAdapter.Said += ShowLiveLine;
        PianoRollView.SnapChosen += KeepSnap;
        Action record = () => liveTransport?.ToggleRecord();
        Func<LiveRecord> recording = () => takes.State switch { TakeState.Off => LiveRecord.Off, TakeState.Recording => LiveRecord.Recording, _ => LiveRecord.Armed };
        Action<int, int> play = HearTyped;
        LiveAdapter.Record ??= record;
        LiveAdapter.Recording ??= recording;
        LiveAdapter.Keys ??= play;
        // these outlive the window: a closed one must not be told, or asked to record
        Closed += (_, _) =>
        {
            ReleaseTypedKeys();
            StudioBehaviour.Changed -= TypingChoicesChanged;
            LiveAdapter.Said -= ShowLiveLine;
            PianoRollView.SnapChosen -= KeepSnap;
            if (LiveAdapter.Record == record) LiveAdapter.Record = null;
            if (LiveAdapter.Recording == recording) LiveAdapter.Recording = null;
            if (LiveAdapter.Keys == play) LiveAdapter.Keys = null;
        };
        PreviewKeyDown += (_, e) => e.Handled = e.Handled || TypingKeyDown(e);
        PreviewKeyUp += (_, e) => e.Handled = TypingKeyUp(e) || e.Handled;
        Deactivated += (_, _) => ReleaseTypedKeys();   // the key that is let go in another window would sound on
    }

    private void TypingChoicesChanged()
    {
        ReleaseTypedKeys();   // another layout: the same key can be another note
        keyboardPanel?.ShowLetters();
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.RollChoicesChanged();
    }

    private void ShowLiveLine(string line) => Status.Text = line;

    private void KeepSnap(string snap)
    {
        settings.Roll.Snap = snap;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private static void PlayTyped(int pitch, int velocity) => LiveAdapter.Keys?.Invoke(pitch, velocity);

    // the road of a MIDI keyboard: the router plays it, and a take hears it
    private void HearTyped(int pitch, int velocity)
    {
        HearKeyboard(new LiveMidiMessage(LivePorts.Computer, velocity > 0 ? LiveMidiKind.NoteOn : LiveMidiKind.NoteOff, 1, pitch, velocity, System.Diagnostics.Stopwatch.GetTimestamp()));
        MidiNoteSeen(pitch, velocity);   // the keyboard on the screen lights it
    }

    private static int ScanOf(KeyEventArgs e) => ScanOf(KeyOf(e));

    /// <summary>The place of a key on the board, whatever letter the layout of Windows puts there.</summary>
    /// <param name="key">The key.</param>
    /// <returns>Its scan code.</returns>
    internal static int ScanOf(Key key) => (int)MapVirtualKeyW((uint)KeyInterop.VirtualKeyFromKey(key), VirtualKeyToScan);

    /// <summary>The letter that stands on a key of this keyboard (Z is W on an azerty one).</summary>
    /// <param name="scan">The scan code.</param>
    /// <param name="qwerty">The letter of a qwerty keyboard, for a key without one.</param>
    /// <returns>The letter, as a capital.</returns>
    internal static char LetterAt(int scan, char qwerty)
    {
        uint letter = MapVirtualKeyW(MapVirtualKeyW((uint)scan, ScanToVirtualKey), VirtualKeyToLetter) & 0x7FFF;   // the highest bit says that it is a dead key
        return letter > ' ' ? char.ToUpperInvariant((char)letter) : qwerty;
    }

    /// <summary>The key of an event, also when Alt, an input method or a dead key has it.</summary>
    /// <param name="e">The event.</param>
    /// <returns>The key.</returns>
    internal static Key KeyOf(KeyEventArgs e) =>
        e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint MapVirtualKeyW(uint code, uint mapType);
}
