using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Audio.Engine;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>The words of a recording, one place for the panel and its tests.</summary>
internal static class TakeWords
{
    /// <summary>What the Record button says.</summary>
    /// <param name="now">Where the recording is.</param>
    /// <returns>The word, and whether the button is lit.</returns>
    public static (string Text, bool Lit) Button(TakeNow now) => now.State switch
    {
        TakeState.Off => ("Record", false),
        TakeState.CountIn => ("Cancel", false),
        TakeState.Waiting => ("Cancel", false),
        _ => ("Stop", true),
    };

    /// <summary>What the strip says beside the button.</summary>
    /// <param name="now">Where the recording is.</param>
    /// <param name="forSong">Whether it waits for the song, not for a note.</param>
    /// <returns>The line, or an empty text when nothing is recorded.</returns>
    public static string Line(TakeNow now, bool forSong) => now.State switch
    {
        TakeState.CountIn => $"Count-in  {now.CountLeft}",
        TakeState.Waiting => forSong ? "Waiting for the song" : "Waiting for your first note",
        TakeState.Recording => string.Create(
            CultureInfo.InvariantCulture, $"Recording  {Time(now.Seconds)}   bar {now.Bar}.{now.Beat}{(now.Lap > 0 ? "   layer " + now.Lap : string.Empty)}"),
        _ => string.Empty,
    };

    /// <summary>Minutes and seconds: 0:07.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <returns>The text.</returns>
    public static string Time(double seconds) => string.Create(CultureInfo.InvariantCulture, $"{(int)seconds / 60}:{(int)seconds % 60:00}");

    /// <summary>What Keep says.</summary>
    /// <param name="places">The clip of every part, or null for a new one.</param>
    /// <param name="song">The song it goes into, when that is not the one it was played for.</param>
    /// <returns>The words.</returns>
    public static string Keep(IReadOnlyList<string?> places, string? song = null)
    {
        List<string> clips = [.. places.OfType<string>().Distinct()];
        string into = song is null ? string.Empty : " (" + song + ")";
        if (clips.Count == 0) return (places.Count > 1 ? "Keep as new clips" : "Keep as new clip") + into;
        return "Keep in " + string.Join(" and ", clips) + (places.Contains(null) ? " and a new clip" : string.Empty) + into;
    }

    /// <summary>Gets the choices for what Keep writes.</summary>
    public static IReadOnlyList<string> Ways { get; } = ["With its sound", "Clip only"];

    /// <summary>What Keep asks when a person wants to be asked.</summary>
    public const string Ask = "Keep this take:";

    /// <summary>What Keep does for a take with its sound.</summary>
    /// <param name="plans">The clip of every part (null for a new one) and its plan.</param>
    /// <returns>One line.</returns>
    public static string WithSound(IReadOnlyList<(string? Clip, Ample.Language.TakePlan Plan)> plans) => string.Join("; ", plans.Select(p =>
    {
        string clip = p.Clip is null ? "New clip" : "Into " + p.Clip;
        return p.Plan.Way switch
        {
            Ample.Language.TakeWay.Plays => "Into " + p.Plan.Words,
            Ample.Language.TakeWay.Connect => clip + " > " + p.Plan.Words,
            Ample.Language.TakeWay.Merge => "Into " + p.Plan.Words,
            _ => clip + " + " + p.Plan.Words,
        };
    }));

    /// <summary>The knobs of a take: "Curve: cutoff of lead", or how many when there are more than three.</summary>
    /// <param name="knobs">The knobs in words.</param>
    /// <returns>The words.</returns>
    public static string Curves(IReadOnlyList<string> knobs) => knobs.Count switch
    {
        1 => "Curve: " + knobs[0],
        <= 3 => "Curves: " + string.Join(", ", knobs),
        _ => $"Curves: {string.Join(", ", knobs.Take(2))} and {(knobs.Count - 2).ToString(CultureInfo.InvariantCulture)} more",
    };

    /// <summary>What Keep says for a take with only knobs.</summary>
    /// <param name="knobs">How many.</param>
    /// <param name="song">The song, when that is not the one it was played for.</param>
    /// <returns>The words.</returns>
    public static string KeepCurves(int knobs, string? song = null) => (knobs == 1 ? "Keep as curve" : "Keep as curves") + (song is null ? string.Empty : " (" + song + ")");

    /// <summary>What is in a take: "4 notes, 1 knob".</summary>
    /// <param name="take">The take.</param>
    /// <returns>The words.</returns>
    public static string Content(Take take)
    {
        string N(int n, string one) => n.ToString(CultureInfo.InvariantCulture) + " " + one + (n == 1 ? string.Empty : "s");
        return take.Knobs.Count == 0 ? N(take.NoteCount, "note") : take.NoteCount == 0 ? N(take.Knobs.Count, "knob") : N(take.NoteCount, "note") + ", " + N(take.Knobs.Count, "knob");
    }

    /// <summary>What a take was played on: "Played on strings and General MIDI kit".</summary>
    /// <param name="parts">The parts.</param>
    /// <returns>One line, or an empty text.</returns>
    public static string PlayedOn(IReadOnlyList<KeptPart> parts)
    {
        string[] names = [.. parts.Select(p => p.PlayedOn).OfType<string>().Distinct()];
        return names.Length == 0 ? string.Empty : "Played on " + (names.Length == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1]);
    }

    /// <summary>What Keep does for a take without its sound.</summary>
    /// <param name="places">The clip of every part, or null for a new one.</param>
    /// <returns>One line.</returns>
    public static string ClipOnly(IReadOnlyList<string?> places) => string.Join("; ", places.Select(p => p is null ? "New clip, not connected" : "Into " + p));

    /// <summary>When a take was recorded: 14:32, with the date for another day.</summary>
    /// <param name="made">The moment, or null.</param>
    /// <param name="now">The moment it is read.</param>
    /// <returns>The time and two spaces, or an empty text.</returns>
    public static string When(DateTimeOffset? made, DateTimeOffset now)
    {
        if (made is not { } at) return string.Empty;
        DateTimeOffset here = at.ToOffset(now.Offset);
        return here.ToString(here.Date == now.Date ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture) + "  ";
    }
}

/// <summary>
/// The recording half of the Keyboard panel. One row has three faces that are never shown together: the strip (Record, Capture, metronome, count-in), the state of a
/// recording that runs, and the review of the take that was just made.
/// </summary>
public sealed partial class KeyboardPanel
{
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);

    private readonly StateButton record = new("Record", StateGlyph.Record) { IsPrimary = true, ToolTip = "Record what you play" };
    private readonly StateButton capture = new("Capture", StateGlyph.Capture);
    private static readonly int[] CountIns = [0, 1, 2, 4];

    private readonly CheckBox metronome = new() { Content = "Metronome", ToolTip = "A click on every beat of a take" };
    private readonly ComboBox countIn = new() { MinWidth = 70, ToolTip = "Bars that are counted before a take" };
    private readonly StackPanel countInGroup;
    private readonly StackPanel options = new() { MinWidth = 320 };
    private readonly StackPanel takeList = new() { MinWidth = 260 };
    private readonly Flyout optionsButton;
    private readonly Flyout takesButton;
    private readonly WrapPanel strip = new();
    private readonly TextBlock running = NeonParts.Label(string.Empty, "Text", 13, bold: true);
    private readonly Border runningLine = new() { BorderThickness = new Thickness(0, 0, 0, 2), Padding = new Thickness(0, 0, 0, 3) };
    private readonly DockPanel firstRow = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly StackPanel reviewRow = new() { Visibility = Visibility.Collapsed };
    private readonly WrapPanel choices = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly Grid answers = new() { Margin = new Thickness(0, 4, 16, 4) };   // Play take, Keep, Discard take
    private readonly TakeStrip review = new();
    private readonly TextBlock chosenBars = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly ComboBox quantize = new() { MinWidth = 64, ToolTip = "The grid the notes go to; Off is as played" };
    private readonly UnitField strength = new("Strength", new UnitRange(0, 100, "%", Step: 5), 100);
    private readonly UnitField swing = new("Swing", new UnitRange(0, 60, "%", Step: 5), 0);
    private readonly StackPanel grid = new() { Orientation = Orientation.Horizontal };
    private readonly ComboBox layer = new() { MinWidth = 90, ToolTip = "The laps of the loop: all of them, or one" };
    private readonly ComboBox sound = new() { MinWidth = 110, ToolTip = "With its sound: the clip plays what the keys played. Clip only: the notes" };
    private readonly WrapPanel askRow = new() { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Flyout moreButton;
    private string? connect;   // what was chosen for the take in the review; null: the setting decides, or asks
    private readonly TextBlock playedOn = NeonParts.Label(string.Empty, "Muted", 11);
    private readonly TextBlock willDo = NeonParts.Label(string.Empty, "Text", 12);
    private readonly TextBlock differs = NeonParts.Label(string.Empty, "Warning", 11);
    private readonly StateButton listenButton = new("Play take", StateGlyph.Play) { ToolTip = "Listen to the chosen bars" };
    private readonly StateButton keep = new("Keep as new clip", StateGlyph.Keep) { ToolTip = "Write the chosen bars into the song; Undo takes it back" };
    private readonly StateButton discard = new("Discard take", StateGlyph.Discard) { ToolTip = "Throw the take away" };
    private readonly InlineMessage message = new();
    private readonly DispatcherTimer listenTimer = new(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(5) };
    private TakeListen listen = new((_, _, _) => { });
    private readonly HeardInputs heardInputs = new();
    private long listenFrom;
    private TakeSession takes = new();
    private bool ownTakes = true;   // the recorder of this panel alone: it stops with the panel
    private bool hooked;
    private TakeState saidState;   // what a screen reader was told last
    private bool filling;   // the choices are being filled: they do not answer

    /// <summary>Gets the recorder: the one of the Studio, which hears every key and lives as long as the Studio, or an own one for the keys of this panel.</summary>
    public TakeSession Takes => takes;

    /// <summary>Gets what was said last about recording.</summary>
    public string NoteText => message.Text;

    /// <summary>Gets a value indicating whether a take waits for a choice.</summary>
    public bool IsReviewing => reviewRow.Visibility == Visibility.Visible;

    /// <summary>Gets a value indicating whether the take in the review plays.</summary>
    public bool IsPlayingTake => listen.IsOn;

    /// <summary>Gets how many bars of the take are chosen in the review.</summary>
    public int ChosenBars => review.To - review.From;

    /// <summary>Gets what the state of the recording says, or an empty text.</summary>
    public string StateText => runningLine.Visibility == Visibility.Visible ? running.Text : string.Empty;

    /// <summary>Gets the words on Keep.</summary>
    internal string KeepText => keep.Text;

    /// <summary>Gets the words on Play take.</summary>
    internal string PlayTakeText => listenButton.Text;

    /// <summary>Gets what the review says the take was played on.</summary>
    internal string PlayedOnText => playedOn.Text;

    /// <summary>Gets what the review says Keep will do, and what will sound different.</summary>
    internal (string Does, string Differs) KeepLines => (willDo.Text, differs.Text);

    /// <summary>Gets the tips of those lines: their whole text, where they are one row each.</summary>
    internal string KeepTips => $"{willDo.ToolTip}{Environment.NewLine}{differs.ToolTip}";

    /// <summary>Chooses what Keep writes, as the list beside it does.</summary>
    /// <param name="only">True for the clip only.</param>
    internal void ChooseClipOnly(bool only) => sound.SelectedIndex = only ? 1 : 0;

    /// <summary>Gets what the panel says now.</summary>
    internal string Said => message.Text;

    /// <summary>Gets a value indicating whether Keep asked what to write and has no answer yet.</summary>
    internal bool IsAsking => askRow.Visibility == Visibility.Visible;

    private string Connecting(bool atOnce = false) => TakeSettings.ConnectOf(takes.Settings.Connect, connect, atOnce || takes.IsCaptured);

    // the answer to Keep's question: it is for this take, and it keeps it
    internal void Answer(bool clipOnly)
    {
        ChooseClipOnly(clipOnly);
        KeepReviewed();
    }

    /// <summary>Gets the words on Capture.</summary>
    internal string CaptureText => capture.Text;

    /// <summary>Starts or ends a take, as Record does.</summary>
    public void ToggleRecord()
    {
        listen.Stop();
        takes.Toggle();
    }

    /// <summary>Plays the chosen bars of the take in the review, or stops them, as Play take does.</summary>
    /// <returns>False when no take is reviewed or nothing was played in the chosen bars.</returns>
    public bool TogglePlayTake()
    {
        if (!listen.IsOn && (!IsReviewing || takes.IsOn || takes.Pending is null || !listenButton.IsEnabled)) return false;
        ToggleListening();
        return true;
    }

    /// <summary>Capture: makes a take of what was played without recording.</summary>
    /// <returns>True when something was played.</returns>
    public bool KeepPlayed()
    {
        if (takes.IsOn) return false;
        if (takes.KeepPlayed()) return true;
        Say(MessageKind.Info, "Nothing was played in the last 2 minutes.");
        return false;
    }

    /// <summary>Opens the last kept take again with the timing it was played with; Keep then replaces what it wrote.</summary>
    /// <returns>True when there was one.</returns>
    public bool ReopenTake() => takes.Kept.Count > 0 && OpenTake(takes.Kept[^1].Take);

    /// <summary>Keeps the chosen bars of the take in the song: one change.</summary>
    /// <returns>The first clip it went into (for a take with only knobs the first block), or empty when nothing was kept.</returns>
    public string KeepReviewed() => KeepReviewed(byItself: false);

    // byItself: nobody pressed Keep (Keep at once). The button says the song it writes into; by itself nothing goes into another song than the one it was played for
    private string KeepReviewed(bool byItself)
    {
        if (takes.Pending is not { } take) return string.Empty;
        IReadOnlyList<KeptPart> parts = TakeEdit.Keep(take, Choice(whole: false));
        IReadOnlyList<KnobLane> knobs = TakeEdit.KeepKnobs(take, Choice(whole: false));
        if (host.Song() is not { } doc)
        {
            Say(MessageKind.Warning, "No song is open, so the take has no place. It is still here.", "Copy as clip", () => Copy(take, parts));
            return string.Empty;
        }

        if (parts.Count == 0 && knobs.Count == 0)
        {
            Say(MessageKind.Info, "Nothing was played in the chosen bars.");
            return string.Empty;
        }

        if (parts.Count > 0 && Connecting() == TakeSettings.ConnectAsk)
        {
            askRow.Visibility = Visibility.Visible;
            askRow.Children.OfType<Button>().First().Focus();
            return string.Empty;
        }

        if (byItself && takes.OtherSong(doc) is { } own)
        {
            string shown = System.IO.Path.GetFileName(doc.Path);
            Say(MessageKind.Warning, $"This take was played for {own}. {shown} is shown.", "Keep in " + shown, () => KeepReviewed());
            return string.Empty;
        }

        TakeSounds? sounds = takes.SoundsFor(Connecting(), doc);
        if (sounds is not null && doc.StuckOnTake(parts, takes.WrittenBefore(take, doc), sounds) is { } stuck)
        {
            Say(MessageKind.Warning, stuck, "Clip only", () => Answer(clipOnly: true));
            return string.Empty;
        }

        KeepAsk ask = new(take, doc, doc.Text, parts, knobs, sounds, takes.Settings.Replace, WheelRange, doc.ChosenBlock);
        if (sounds is not null && doc.FilesOfTake(parts, takes.WrittenBefore(take, doc), sounds) is { } files && (files.Copies.Count > 0 || files.Uses.Count > 0))
        {
            // fire-and-forget-ok: it says every failure itself
            if (!copying) _ = CopyThenKeepAsync(ask, files.Copies, files.Uses);
            return string.Empty;
        }

        return Commit(ask);
    }

    // what Keep was asked to do. The files of another project take a while, and the panel stays usable: what is written is what stood there when Keep was pressed, not what is chosen since
    private sealed record KeepAsk(
        Take Take, SongDocument Doc, string Text, IReadOnlyList<KeptPart> Parts, IReadOnlyList<KnobLane> Knobs, TakeSounds? Sounds, bool Replace, double WheelRange, string? Chosen)
    {
        public bool Looked { get; init; }   // its files were written and looked at a moment ago
    }

    private string Commit(KeepAsk ask)
    {
        (Take take, SongDocument doc, IReadOnlyList<KeptPart> parts) = (ask.Take, ask.Doc, ask.Parts);
        KeptKnobs turned = new(ask.Knobs, takes.CurvesBefore(take, doc)) { Elsewhere = takes.OtherSong(doc) is not null };
        TakeWritten written = doc.KeepTake(parts, ask.Replace, ask.WheelRange, takes.WrittenBefore(take, doc), ask.Sounds, turned, ask.Chosen, looked: ask.Looked);
        if (written.Text is null)
        {
            Say(MessageKind.Error, "The take was not kept: " + (written.Error ?? "the song did not take it.").TrimEnd('.') + ". It is still here.");
            return string.Empty;
        }

        takes.Keep(take, written.Clips, doc, written.Brought, written.Curves, written.Origins);
        CloseReview();
        string clips = string.Join(" and ", written.Clips.Select(c => c.Clip));
        int notes = parts.Sum(p => p.Notes.Count);
        List<string> said = [];
        if (notes > 0) said.Add($"{notes} note{(notes == 1 ? string.Empty : "s")} in {clips}.");
        if (written.Knobs.Count > 0) said.Add(TakeWords.Curves(written.Knobs) + ".");
        string text = string.Join(" ", said.Concat(written.Remarks));
        string after = doc.Text;
        void TakeBack()
        {
            if (doc.Text == after) doc.Undo();
            else Say(MessageKind.Info, "The song changed since. Undo in the editor goes back step by step.");
        }

        Say(written.Remarks.Count > 0 ? MessageKind.Warning : MessageKind.Done, text, "Undo", TakeBack, written.Remarks.Count > 0 ? null : UndoTime);
        return written.Clips.Count > 0 ? written.Clips[0].Clip : written.Curves[0].Block;
    }

    private bool copying;

    /// <summary>Gets the work of a Keep that waits for the files of another project (for a test).</summary>
    internal Task Copying { get; private set; } = Task.CompletedTask;

    /// <summary>Gets or sets what runs after the files were written and looked at, before the song is (for a test).</summary>
    internal Action? AfterCopy { get; set; }

    // the files of an instrument of another project, beside the window; then Keep as it was asked
    private Task CopyThenKeepAsync(KeepAsk ask, IReadOnlyList<BlockFileCopy> copies, IReadOnlyList<BlockFileUse> uses) => Copying = CopyThenCommitAsync(ask, copies, uses);

    private async Task CopyThenCommitAsync(KeepAsk ask, IReadOnlyList<BlockFileCopy> copies, IReadOnlyList<BlockFileUse> uses)
    {
        copying = true;
        IReadOnlyList<string> made = [];
        bool kept = false;
        try
        {
            if (copies.Count > 0) Say(MessageKind.Info, $"Copying {BlockFileScan.Count(copies)}…");
            string root = ask.Doc.ProjectRoot;
            (made, string? error) = await Task.Run(() => TakeFiles.Write(copies, uses, root)).ConfigureAwait(true);
            AfterCopy?.Invoke();
            if (error is not null)
            {
                Say(MessageKind.Error, $"The take was not kept: {error.TrimEnd('.')}. It is still here.");
                return;
            }

            if (!ReferenceEquals(takes.Pending, ask.Take)) return;   // thrown away, or another take is reviewed
            if (!ReferenceEquals(host.Song(), ask.Doc) || ask.Doc.Text != ask.Text)
            {
                string why = ReferenceEquals(host.Song(), ask.Doc) ? "the song changed" : "another song was opened";
                Say(MessageKind.Warning, $"The take was not kept: {why} while its files were read. It is still here.");
                return;
            }

            takes.Files.Wrote(copies);
            kept = Commit(ask with { Looked = true }).Length > 0;
            if (kept && copies.Count > 0) ask.Doc.FilesCame(copies);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or Ample.Core.Abstractions.AmpleException)
        {
            Say(MessageKind.Error, $"The take was not kept: {ex.Message.TrimEnd('.')}. It is still here.");
        }
        finally
        {
            if (!kept)
            {
                BlockFileScan.TakeBack(made);
                takes.Files.Forget();   // the disk is read again for the next Keep
            }

            copying = false;
        }
    }

    /// <summary>Throws the take away; for a while, and from the list of takes, it can be taken back.</summary>
    public void DiscardReviewed()
    {
        if (takes.Pending is not { } take) return;
        takes.Discard();
        CloseReview();
        if (takes.Discarded.Contains(take)) Say(MessageKind.Info, "Take discarded.", "Undo", () => OpenTake(take), UndoTime);
        else message.Clear();   // it was in the song already: only closed
    }

    /// <summary>Chooses bars of the take in the review, as a drag over them does.</summary>
    /// <param name="from">The first bar, from 0.</param>
    /// <param name="to">The bar after the last one.</param>
    internal void ChooseBars(int from, int to) => review.Choose(from, to);

    private static CheckBox Check(string text, string tip, bool on, Action<bool> chosen)
    {
        CheckBox box = new() { Content = text, ToolTip = tip, IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(box, text);
        box.Click += (_, _) => chosen(box.IsChecked == true);
        return box;
    }

    private static string Bars(int n) => n == 0 ? "Off" : n == 1 ? "1 bar" : n.ToString(CultureInfo.InvariantCulture) + " bars";

    private static ComboBox Pick(ComboBox box, IReadOnlyList<int> values, Func<int, string> text, int current, Action<int> chosen)
    {
        IReadOnlyList<int> shown = values.Contains(current) ? values : [.. values, current];   // a value of the settings file that is not in the list stays
        foreach (int value in shown) box.Items.Add(text(value));
        box.SelectedIndex = shown.ToList().IndexOf(current);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) chosen(shown[box.SelectedIndex]);
        };
        return box;
    }

    // the three faces of the second row
    private Grid BuildRecording()
    {
        if (host.Takes is { } shared) (takes, ownTakes) = (shared, false);
        takes.ShownSong ??= host.Song;
        listen = new TakeListen((target, pitch, velocity) =>
        {
            if (host.Audition is { } play) play(target, pitch, velocity);
            else Sound(pitch, velocity);
        }, HearKnob);
        takes.Sounds ??= () => new TakeSounds(OwnProgram) { Effects = host.EffectsReport };
        listen.Changed += ShowListening;
        listenTimer.Tick += (_, _) => StepListening();
        record.Click += (_, _) => ToggleRecord();
        capture.Click += (_, _) => KeepPlayed();
        metronome.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(metronome, "Metronome");
        AutomationProperties.SetName(countIn, "Count-in");
        metronome.Click += (_, _) =>
        {
            if (metronome.IsChecked != takes.Settings.Metronome) takes.ToggleMetronome();
            host.SettingsChanged?.Invoke();
        };
        Pick(countIn, CountIns, Bars, takes.Settings.CountInBars, n => Chosen(x => x.CountInBars = n));
        optionsButton.Opening += FillOptions;
        takesButton.Opening += FillTakes;
        notHeardButton.Opening += FillNotHeard;
        strip.Children.Add(Group(capture));
        strip.Children.Add(Group(metronome));
        strip.Children.Add(countInGroup);
        strip.Children.Add(Group(optionsButton, takesButton));

        AutomationProperties.SetLiveSetting(running, AutomationLiveSetting.Assertive);
        running.Margin = new Thickness(8, 0, 0, 0);
        runningLine.Child = running;
        runningLine.SetResourceReference(Border.BorderBrushProperty, "Error");
        record.Margin = new Thickness(0, 0, 8, 4);
        record.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(record, Dock.Left);
        firstRow.Children.Add(record);
        Grid beside = new();
        beside.Children.Add(strip);
        beside.Children.Add(runningLine);
        firstRow.Children.Add(beside);

        BuildReview();
        Grid rows = new();
        rows.Children.Add(firstRow);
        rows.Children.Add(reviewRow);
        return rows;
    }

    private void BuildReview()
    {
        review.SelectionChanged += () =>
        {
            if (!filling) ShowChoice();
        };
        AutomationProperties.SetName(quantize, "Quantize");
        AutomationProperties.SetName(layer, "Layer");
        foreach ((string name, _) in VirtualKeys.Grids) quantize.Items.Add(name);
        quantize.SelectionChanged += (_, _) =>
        {
            if (!filling && quantize.SelectedIndex >= 0) Chosen(x => x.Grid = VirtualKeys.Grids[quantize.SelectedIndex].Beats);
        };
        strength.Changed += value => Chosen(x => x.StrengthPercent = (int)value);
        swing.Changed += value => Chosen(x => x.SwingPercent = (int)value);
        strength.ToolTip = "How far a note goes to the grid: 100 % is on it, 50 % is half way";
        swing.ToolTip = "How much later every second step of the grid comes, in percent of a step";
        layer.SelectionChanged += (_, _) =>
        {
            if (!filling && takes.Pending is { } take) Draw(take, keepBars: true);
        };
        AutomationProperties.SetName(sound, "What Keep writes");
        foreach (string way in TakeWords.Ways) sound.Items.Add(way);
        sound.SelectionChanged += (_, _) =>
        {
            if (filling || sound.SelectedIndex < 0) return;
            connect = sound.SelectedIndex == 1 ? TakeSettings.ConnectOff : TakeSettings.ConnectAuto;
            if (takes.Settings.Connect != TakeSettings.ConnectAsk) Chosen(x => x.Connect = connect);   // who is asked each time chooses for this take
            askRow.Visibility = Visibility.Collapsed;
            ShowPlace();
        };
        foreach (TextBlock line in (ReadOnlySpan<TextBlock>)[playedOn, willDo, differs])
        {
            (line.TextWrapping, line.Margin, line.Visibility) = (TextWrapping.Wrap, new Thickness(0, 4, 0, 0), Visibility.Collapsed);
        }

        AutomationProperties.SetLiveSetting(willDo, AutomationLiveSetting.Polite);
        keep.IsPrimary = true;
        keep.Click += (_, _) => KeepReviewed();
        discard.Click += (_, _) => DiscardReviewed();
        listenButton.Click += (_, _) => ToggleListening();
        grid.Children.Add(Group(NeonParts.Label("Strength", "Muted", 11), strength));
        grid.Children.Add(Group(NeonParts.Label("Swing", "Muted", 11), swing));

        chosenBars.MinWidth = 96;
        choices.Children.Add(Group(chosenBars, layer));
        choices.Children.Add(Group(NeonParts.Label("Quantize", "Muted", 11), quantize));
        choices.Children.Add(grid);
        choices.Children.Add(Group(sound));
        // always the four of them on one line: Keep, with the name of a song in it, takes what is left
        foreach ((Control button, GridLength wide) in new (Control, GridLength)[]
            { (listenButton, GridLength.Auto), (keep, new GridLength(1, GridUnitType.Star)), (moreButton, GridLength.Auto), (discard, GridLength.Auto) })
        {
            button.Margin = new Thickness(0, 0, 4, 0);
            Grid.SetColumn(button, answers.ColumnDefinitions.Count);
            answers.ColumnDefinitions.Add(new ColumnDefinition { Width = wide });
            answers.Children.Add(button);
        }

        reviewRow.Margin = new Thickness(0, 4, 0, 0);
        askRow.Children.Add(NeonParts.Label(TakeWords.Ask, "Text", 12));
        foreach (string way in TakeWords.Ways)
        {
            Button answer = NeonParts.Small(way, way, "For this take");
            answer.Margin = new Thickness(8, 0, 0, 0);
            answer.Click += (_, _) => Answer(way == TakeWords.Ways[1]);
            askRow.Children.Add(answer);
        }

        // what Keep will do stands right under Keep: it is read before the choices, which may need scrolling
        foreach (UIElement part in new UIElement[] { review, answers, askRow, willDo, differs, choices, playedOn }) reviewRow.Children.Add(part);
    }

    // where room is short each line of the plan is one row, with the whole text in its tip
    private void PlanLines(bool one)
    {
        foreach (TextBlock line in (ReadOnlySpan<TextBlock>)[willDo, differs])
        {
            line.TextWrapping = one ? TextWrapping.NoWrap : TextWrapping.Wrap;
            line.TextTrimming = one ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            line.ToolTip = one && line.Text.Length > 0 ? line.Text : null;
        }
    }

    // the notes, the row with Keep and the lines that say what Keep does
    private double LeastReview()
    {
        if (!IsReviewing || top.Content is not FrameworkElement content) return 0;
        FrameworkElement last = new FrameworkElement[] { differs, willDo, askRow }.FirstOrDefault(p => p.Visibility == Visibility.Visible) ?? answers;
        return last.TranslatePoint(new Point(0, last.ActualHeight), content).Y;
    }

    /// <summary>Gets a value indicating whether what Keep will do, and what will sound different, is on the screen without scrolling.</summary>
    internal bool PlanIsInView => IsReviewing && LeastReview() <= top.VerticalOffset + top.ViewportHeight + 0.5;

    private void Hook()
    {
        if (hooked) return;
        hooked = true;
        takes.Meter ??= () => SongTime.Here(host.Song()?.Parsed, host.Song()?.ChosenBlock) is { } here ? (here.Tempo, here.BeatsPerBar) : (120, 4);
        takes.Changed += ShowTakeState;
        takes.Finished += ShowFinished;
        ShowTakeState();
        if (takes.Pending is { } waits) ShowReview(waits);   // recorded while this panel was closed
    }

    private void Unhook()
    {
        if (!hooked) return;
        hooked = false;
        takes.Changed -= ShowTakeState;
        takes.Finished -= ShowFinished;
    }

    // a choice of the person: into the settings, and the review follows it
    private void Chosen(Action<TakeSettings> change)
    {
        change(takes.Settings);
        takes.Settings.Normalize();
        host.SettingsChanged?.Invoke();
        if (IsReviewing && takes.Pending is { } take) Draw(take, keepBars: true);
    }

    // twice a second, and ten times while a take runs
    private void ShowNow()
    {
        ShowTarget();
        ShowTakeState();
        int played = takes.IsOn ? 0 : takes.PlayedSeconds;
        capture.IsEnabled = played > 0;
        int known = takes.Kept.Count + takes.Discarded.Count;
        string list = known > 0 ? $"Takes ({known})" : "Takes";
        if (takesButton.Label != list) takesButton.Label = list;
        string words = played > 0 ? $"Capture {played} s" : "Capture";
        if (capture.Text != words) capture.Text = words;
        capture.ToolTip = played > 0 ? "Make a take of what you just played" : "Play something first";
        ToolTipService.SetShowOnDisabled(capture, true);
        if (played > 0 && !takes.Settings.CaptureExplained && !IsReviewing && message.Text.Length == 0)
        {
            Say(MessageKind.Info, "What you just played is remembered for 2 minutes. Capture makes a take of it.", "OK", () => { });
            takes.Settings.CaptureExplained = true;
            host.SettingsChanged?.Invoke();
        }

        if (IsReviewing) ShowPlace();   // another block was chosen meanwhile
    }

    private void ShowTakeState()
    {
        TakeNow now = takes.Progress;
        (string text, bool lit) = TakeWords.Button(now);
        if (record.Text != text) record.Text = text;
        if (record.IsLit != lit) record.IsLit = lit;
        StateGlyph glyph = takes.IsOn ? StateGlyph.Stop : StateGlyph.Record;
        if (record.Glyph != glyph) record.Glyph = glyph;
        metronome.IsChecked = takes.Settings.Metronome;
        int bars = Array.IndexOf(CountIns, takes.Settings.CountInBars);
        if (countIn.SelectedIndex != bars) countIn.SelectedIndex = bars;   // Ctrl+P switches it too
        string line = TakeWords.Line(now, takes.Settings.PlaySong && takes.Transport is not null);
        if (running.Text != line)
        {
            running.Text = line;
            AutomationProperties.SetName(running, line);
        }

        runningLine.Visibility = takes.IsOn ? Visibility.Visible : Visibility.Collapsed;
        strip.Visibility = takes.IsOn ? Visibility.Collapsed : Visibility.Visible;
        TimeSpan pace = TimeSpan.FromMilliseconds(takes.IsOn ? 100 : 500);
        if (refresh.Interval != pace) refresh.Interval = pace;
        if (saidState != now.State)
        {
            saidState = now.State;
            UIElementAutomationPeer.CreatePeerForElement(running)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);   // once per state, not per tick of the time
        }

        if (!takes.IsOn && IsReviewing && takes.Pending is null) CloseReview();   // it was put aside: its song or project closed
        if (!takes.IsOn) return;
        listen.Stop();   // Record of the toolbar or of a device: the take before it stops, whoever started it
        reviewRow.Visibility = Visibility.Collapsed;
        firstRow.Visibility = Visibility.Visible;
        Fit();
        message.Clear();
    }

    private void ShowFinished(Take? take)
    {
        if (take is null)
        {
            Say(MessageKind.Info, takes.Lost > 0 ? "Nothing was recorded: the Studio could not keep up." : "Nothing was played.", until: UndoTime);
            return;
        }

        ShowReview(take);
        message.Clear();
        takes.IsNew = false;
        if (takes.Settings.KeepAtOnce) KeepAtOnce();
    }

    // nobody is asked: with its sound, unless the person wants the clip only
    private void KeepAtOnce()
    {
        connect = Connecting(atOnce: true);
        KeepReviewed(byItself: true);
    }

    private bool OpenTake(Take take)
    {
        if (!takes.Open(take)) return false;
        takesButton.Shut();
        ShowReview(take);
        bool kept = takes.Kept.Any(k => ReferenceEquals(k.Take, take) && k.IsWritten);
        if (kept) Say(MessageKind.Info, "Keep replaces what this take wrote before.");
        else message.Clear();
        return true;
    }

    private void ShowReview(Take take)
    {
        TakeSettings s = takes.Settings;
        s.Normalize();
        filling = true;
        try
        {
            layer.Items.Clear();
            layer.Items.Add("All layers");
            for (int lap = 1; lap <= take.Laps; lap++) layer.Items.Add("Layer " + lap.ToString(CultureInfo.InvariantCulture));
            layer.SelectedIndex = 0;
            layer.Visibility = take.Laps > 1 ? Visibility.Visible : Visibility.Collapsed;
            quantize.SelectedIndex = Math.Max(0, VirtualKeys.Grids.ToList().FindIndex(g => g.Beats == s.Grid));
            (strength.Value, swing.Value) = (s.StrengthPercent, s.SwingPercent);
            connect = null;
            askRow.Visibility = Visibility.Collapsed;
            sound.SelectedIndex = Connecting() switch { TakeSettings.ConnectOff => 1, TakeSettings.ConnectAsk => -1, _ => 0 };
        }
        finally
        {
            filling = false;
        }

        reviewRow.Visibility = Visibility.Visible;
        firstRow.Visibility = Visibility.Collapsed;
        Draw(take, keepBars: false);
        Fit();
    }

    private void CloseReview()
    {
        listen.Stop();
        reviewRow.Visibility = Visibility.Collapsed;
        firstRow.Visibility = Visibility.Visible;
        Fit();
    }

    private void Draw(Take take, bool keepBars)
    {
        (int from, int to) = (review.From, review.To);
        double shift = take.InSong ? take.FirstBar * take.BeatsPerBar : 0;
        List<ToolNote> notes = [.. TakeEdit.Keep(take, Choice(whole: true)).SelectMany(p => p.Notes).Select(n => n.Drawn with { Start = n.Start - shift })];
        filling = true;
        try
        {
            double lastKnob = take.Knobs.SelectMany(k => k.Points).Select(p => p.Beat - shift).DefaultIfEmpty(0).Max();
            review.Show(notes, take.BeatsPerBar, take.InSong ? take.FirstBar + 1 : 1, (int)Math.Floor((lastKnob / take.BeatsPerBar) + 1e-9) + 1);
            if (keepBars) review.Choose(from, to);
        }
        finally
        {
            filling = false;
        }

        ShowChoice();
    }

    // what the chosen bars are, and where they would go
    private void ShowChoice()
    {
        listen.Stop();
        chosenBars.Text = review.Chosen;
        grid.Visibility = takes.Settings.Grid > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPlace();
    }

    private void ShowPlace()
    {
        if (takes.Pending is not { } take) return;
        SongDocument? doc = host.Song();
        IReadOnlyList<KeptPart> parts = TakeEdit.Keep(take, Choice(whole: false));
        if (doc is not null) parts = doc.PartsOfTake(parts, takes.SoundsFor(Connecting()));
        IReadOnlyList<WrittenClip>? before = doc is null ? null : takes.WrittenBefore(take, doc);
        string song = doc is null ? "the song" : System.IO.Path.GetFileName(doc.Path);
        bool other = doc is not null && takes.OtherSong(doc) is not null;
        IReadOnlyList<KnobLane> knobs = TakeEdit.KeepKnobs(take, Choice(whole: false));
        string words = parts.Count == 0 && knobs.Count > 0
            ? TakeWords.KeepCurves(knobs.Count, other ? song : null)
            : TakeWords.Keep([.. parts.Select(p => doc?.PlaceOfTake(p, before, takes.SoundsFor(Connecting(), doc)))], other ? song : null);
        if (keep.Text != words) keep.Text = words;
        keep.IsEnabled = listenButton.IsEnabled = parts.Count + knobs.Count > 0;
        moreButton.IsEnabled = parts.Count > 0;
        keep.ToolTip = parts.Count + knobs.Count > 0 ? $"{words}{Environment.NewLine}Write the chosen bars into {song}; Undo takes it back" : "Nothing was played in the chosen bars";
        ToolTipService.SetShowOnDisabled(keep, true);
        ShowPlan(doc, parts, before, knobs);
    }

    // what Keep will do, and what will not sound as it was heard: read before it writes
    private void ShowPlan(SongDocument? doc, IReadOnlyList<KeptPart> parts, IReadOnlyList<WrittenClip>? before, IReadOnlyList<KnobLane> knobs)
    {
        TakeSounds? heard = takes.SoundsFor(Connecting(), doc);
        string? stuck = heard is null ? null : doc?.StuckOnTake(parts, before, heard);
        IReadOnlyList<(string? Clip, Ample.Language.TakePlan Plan)> plans = stuck is null && heard is { } sounds ? doc?.PlansOfTake(parts, before, sounds) ?? [] : [];
        string text = doc is null || parts.Count == 0 ? string.Empty
            : heard is null ? TakeWords.ClipOnly([.. parts.Select(p => doc.PlaceOfTake(p, before, null))]) : TakeWords.WithSound(plans);
        // in another song only the knobs of a block that comes along have a place
        bool elsewhere = doc is not null && takes.OtherSong(doc) is not null;
        List<KnobLane> away = [.. knobs.Where(k => elsewhere && (heard is null || parts.All(p => p.Sound?.Block != k.Block)))];
        Ample.Language.AmpleDocument? turnedIn = elsewhere ? heard?.Origin?.Document : doc?.Parsed;
        List<KnobLane> plain = [.. knobs.Except(away).Where(k => turnedIn is not null && !CanCurve(turnedIn, doc!.Spec, k))];
        List<string> turned = [.. knobs.Except(plain).Except(away).Select(k => $"{k.Parameter} of {k.Block}")];
        if (doc is not null && turned.Count > 0) text += (text.Length > 0 ? "; " : string.Empty) + TakeWords.Curves(turned);
        if (plain.Count > 0) text += (text.Length > 0 ? "; " : string.Empty) + "Last value: " + string.Join(", ", plain.Select(k => $"{k.Parameter} of {k.Block}"));
        playedOn.Text = TakeWords.PlayedOn(parts);
        playedOn.Visibility = playedOn.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (away.Count > 0) text += (text.Length > 0 ? "; " : string.Empty) + "Not kept: " + string.Join(", ", away.Select(k => $"{k.Parameter} of {k.Block}"));
        if (willDo.Text != text) willDo.Text = text;
        IEnumerable<string> lost = stuck is not null ? [stuck] : doc?.Parsed is { } song && heard is not null
            ? [.. parts.Select(p => heard.Lost(song, p)).OfType<string>(), .. heard.LeftOut(parts) is { } left ? [left] : Array.Empty<string>()] : [];
        differs.Text = string.Join(" ", plans.Select(p => p.Plan.Differs).OfType<string>().Concat(lost).Distinct());
        willDo.Visibility = willDo.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        differs.Visibility = differs.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Fit();
    }

    private static bool CanCurve(Ample.Language.AmpleDocument song, Ample.Language.SpecData spec, KnobLane knob) =>
        song.Blocks.FirstOrDefault(b => b.Name == knob.Block) is not { } node
        || Ample.Language.CurveTargets.Find(Ample.Language.BlockTemplates.Of(song, node, spec), knob.Parameter) is not null;

    private TakeChoice Choice(bool whole)
    {
        TakeSettings s = takes.Settings;
        return new TakeChoice
        {
            Lap = layer.SelectedIndex > 0 ? layer.SelectedIndex - 1 : null,
            FromBar = whole ? 0 : review.From,
            ToBar = whole || (review.From == 0 && review.To == review.Bars) ? int.MaxValue : review.To,
            Grid = s.Grid,
            Strength = s.StrengthPercent / 100.0,
            Swing = s.SwingPercent,
        };
    }

    private void ToggleListening()
    {
        if (listen.IsOn)
        {
            listen.Stop();
            return;
        }

        if (takes.Pending is not { } take) return;
        TakeChoice choice = Choice(whole: false);
        double from = (take.FirstBar + choice.FromBar) * take.BeatsPerBar;
        listen.Stop();
        heardInputs.Clear();
        listen.Start(TakeEdit.Keep(take, choice), SongTime.Here(host.Song()?.Parsed, host.Song()?.ChosenBlock)?.Tempo ?? 120, TakeEdit.KeepKnobs(take, choice), from);
        listenFrom = Stopwatch.GetTimestamp();
        StepListening();
    }

    // a knob of a take that is listened to: heard where the block plays live, never written; at the end the value of the song again
    private void HearKnob(string block, string parameter, double? value)
    {
        if (FuseChainHost.Shared is not { } chain || host.Song() is not { Parsed: { } doc } song || doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        Ample.Language.TemplateSpec? template = Ample.Language.BlockTemplates.Of(doc, node, song.Spec);
        if (KnobValues.ListedInput(node, parameter) is { } input)
        {
            (string list, string? turnedTo) = heardInputs.Hear(node, input, value);
            string? all = turnedTo ?? Ample.Language.CurveTargets.Written(node, list) ?? template?.ParameterSpecs.GetValueOrDefault(list)?.Default;
            if (all is { Length: > 0 }) chain.PreviewValue(block, list, all);
            return;
        }

        string unit = Ample.Language.CurveTargets.Find(template, parameter)?.Unit ?? string.Empty;
        string? text = value is { } turned ? (turned.ToString("0.####", CultureInfo.InvariantCulture) + " " + unit).TrimEnd()
            : Ample.Language.CurveTargets.Written(node, parameter) ?? template?.ParameterSpecs.GetValueOrDefault(parameter)?.Default;
        if (text is { Length: > 0 }) chain.PreviewValue(block, parameter, text);
    }

    private void StepListening() => listen.Step(Stopwatch.GetElapsedTime(listenFrom).TotalSeconds);

    // the take plays or not, whoever started or ended it: the button, a device, its last note, a new recording, Keep or Discard
    private void ShowListening()
    {
        listenTimer.IsEnabled = listen.IsOn;
        (listenButton.Text, listenButton.Glyph, listenButton.IsLit) = listen.IsOn ? ("Stop take", StateGlyph.Stop, false) : ("Play take", StateGlyph.Play, false);
    }

    private void FillOptions()
    {
        TakeSettings s = takes.Settings;
        s.Normalize();
        options.Children.Clear();
        if (countInGroup.Visibility != Visibility.Visible)
        {
            ComboBox bars = Pick(new ComboBox { MinWidth = 90 }, [0, 1, 2, 4], Bars, s.CountInBars, n => Chosen(x => x.CountInBars = n));
            bars.SelectionChanged += (_, _) => countIn.SelectedItem = bars.SelectedItem;   // the strip shows the same when it is wide again
            options.Children.Add(new FieldRow("Count-in", bars, "Bars that are counted before a take"));
        }

        options.Children.Add(new FieldRow("With the song", Check("Start the song", "Record starts the song at the playhead, after the count-in", s.PlaySong, on => Chosen(x => x.PlaySong = on))));
        options.Children.Add(new FieldRow("Knobs", Check("Record knob moves", KnobMovesTip, s.KnobMoves, on => Chosen(x => x.KnobMoves = on))));
        options.Children.Add(new FieldRow("Loop length", Pick(new ComboBox { MinWidth = 90 }, [0, 1, 2, 4, 8, 16], Bars, s.LoopBars, n => Chosen(x => x.LoopBars = n)),
            "A take without the song goes round in these bars, a layer for each lap"));
        TextBlock wrong = NeonParts.Label(string.Empty, "Warning", 11);
        (wrong.Margin, wrong.Visibility) = (new Thickness(FieldRow.LabelWidth + 8, 0, 0, 0), Visibility.Collapsed);
        options.Children.Add(PunchRow(isOut: false, wrong));
        options.Children.Add(PunchRow(isOut: true, wrong));
        options.Children.Add(wrong);
        SegmentedChoice write = new("Write", [new("Add", "The notes of the clip stay"), new("Replace", "The notes in the bars of the take go")], s.Replace ? 1 : 0);
        write.Chosen += i => Chosen(x => x.Replace = i == 1);
        options.Children.Add(new FieldRow("Write", write));
        string[] values = [TakeSettings.ConnectAuto, TakeSettings.ConnectAsk, TakeSettings.ConnectOff];
        SegmentedChoice what = new(
            "Keep writes",
            [new(TakeWords.Ways[0], "The clip plays what the keys played"), new("Ask", "Keep asks for each take"), new(TakeWords.Ways[1], "The notes")],
            Array.IndexOf(values, s.Connect));
        what.Chosen += i => Chosen(x => x.Connect = values[i]);
        options.Children.Add(new FieldRow("Keep writes", what));
        options.Children.Add(new FieldRow("Keep", Check("Keep at once", "A take goes into the song when it ends, without a question", s.KeepAtOnce, on => Chosen(x => x.KeepAtOnce = on))));
        UnitField latency = new("Latency correction", new UnitRange(-500, 500, "ms"), s.LatencyOffsetMs);
        latency.Changed += ms => Chosen(x => x.LatencyOffsetMs = ms);
        options.Children.Add(new FieldRow("Latency correction", latency, "Added to the output latency. More puts the notes of a take earlier"));
        TextBlock known = NeonParts.Label(Latency(host.OutputLatency?.Invoke()), "Muted", 11);
        known.Margin = new Thickness(FieldRow.LabelWidth + 8, 0, 0, 0);
        options.Children.Add(known);
    }

    // off, or a bar of the song; an out that is not after the in is refused with the reason
    private FieldRow PunchRow(bool isOut, TextBlock wrong)
    {
        TakeSettings s = takes.Settings;
        string name = isOut ? "Punch out" : "Punch in";
        string tip = isOut ? "With the song: recording stops at the start of this bar" : "With the song: the first bar that is recorded";
        int Now() => isOut ? s.PunchOutBar : s.PunchInBar;
        int Free() => isOut ? Math.Max(1, s.PunchInBar) + 1 : 1;
        UnitField field = new(name, new UnitRange(1, 9999, "bar"), Now() > 0 ? Now() : Free()) { IsEnabled = Now() > 0 };
        void Put(int bar)
        {
            (int from, int to) = isOut ? (s.PunchInBar, bar) : (bar, s.PunchOutBar);
            bool fits = TakeSettings.PunchFits(from, to);
            (wrong.Text, wrong.Visibility) = fits ? (string.Empty, Visibility.Collapsed) : ("Punch out has to be after punch in.", Visibility.Visible);
            if (fits) Chosen(x => (x.PunchInBar, x.PunchOutBar) = (from, to));
            else field.Value = Now() > 0 ? Now() : Free();
        }

        field.Changed += bar => Put((int)bar);
        CheckBox at = Check("At bar", tip, Now() > 0, on =>
        {
            if (on && !TakeSettings.PunchFits(isOut ? s.PunchInBar : (int)field.Value, isOut ? (int)field.Value : s.PunchOutBar)) field.Value = Free();
            field.IsEnabled = on;
            Put(on ? (int)field.Value : 0);
        });
        AutomationProperties.SetName(at, name + " at a bar");
        at.Margin = new Thickness(0, 0, 8, 0);
        StackPanel both = new() { Orientation = Orientation.Horizontal };
        both.Children.Add(at);
        both.Children.Add(field);
        return new FieldRow(name, both, tip);
    }

    internal const string KnobMovesTip = "With the song: a knob that is turned during a take, or before Capture, becomes a curve";

    private static string Latency((double Ms, bool Measured)? known) => known is { } l
        ? string.Create(CultureInfo.InvariantCulture, $"Output latency {l.Ms:0.#} ms ({(l.Measured ? "measured" : "estimated")})") : "Output latency not known";

    private void FillTakes()
    {
        takeList.Children.Clear();
        foreach (KeptTake kept in takes.Kept.Reverse())
        {
            IEnumerable<string> places = kept.Clips.Count > 0 ? kept.Clips.Select(c => c.Clip) : kept.Curves.Select(c => c.Block).Distinct();
            string where = !kept.IsWritten ? NotKept(kept.Path) : "Kept in " + string.Join(" and ", places);
            takeList.Children.Add(TakeButton(kept.Take, where));
        }

        foreach (Take take in takes.Discarded.Reverse()) takeList.Children.Add(TakeButton(take, "Discarded"));
        if (takeList.Children.Count == 0) takeList.Children.Add(NeonParts.Label("No takes", "Muted", 12));
    }

    private static string NotKept(string? song) => song is null or TakeStore.NoSong ? "Not in a song yet" : $"Not in a song yet ({System.IO.Path.GetFileName(song)})";

    private Button TakeButton(Take take, string where)
    {
        string bars = Bars(take.Bars), notes = TakeWords.Content(take);
        string when = TakeWords.When(take.Made, DateTimeOffset.Now);
        Button button = NeonParts.Small($"{when}{where}: {bars}, {notes}", $"{when}{where}, {bars}, {notes}", "Open the take with the timing as it was played");
        (button.HorizontalContentAlignment, button.Margin) = (HorizontalAlignment.Left, new Thickness(0, 0, 0, 4));
        button.Click += (_, _) => OpenTake(take);
        return button;
    }

    // what else can be done with the chosen bars than Keep
    private StackPanel MakeMore()
    {
        StackPanel more = new();
        void Way(string name, string tip, Action<Take, IReadOnlyList<KeptPart>> run)
        {
            Button way = NeonParts.Small(name, name.TrimEnd('…'), tip);
            (way.HorizontalContentAlignment, way.Margin) = (HorizontalAlignment.Left, new Thickness(0, 0, 0, 4));
            way.Click += (_, _) =>
            {
                moreButton.Shut();
                if (takes.Pending is { } take) run(take, TakeEdit.Keep(take, Choice(whole: false)));
            };
            more.Children.Add(way);
        }

        if (host.AskMidiFile is not null) Way("Export to MIDI…", "Writes the chosen bars in a MIDI file; the take stays here", ExportMidi);
        Way("Copy as clip", "Puts the chosen bars on the clipboard as a midi-clip; the take stays here", Copy);
        return more;
    }

    /// <summary>Writes the chosen bars of the take in the review in a MIDI file.</summary>
    internal void ExportMidi()
    {
        if (takes.Pending is { } take) ExportMidi(take, TakeEdit.Keep(take, Choice(whole: false)));
    }

    private void ExportMidi(Take take, IReadOnlyList<KeptPart> parts)
    {
        if (parts.Count == 0 || host.AskMidiFile?.Invoke("take.mid") is not { } file) return;
        Ample.Language.ProjectInfo? line = host.Song()?.Parsed?.Project;
        if (take.InSong && line is not null) line = Ample.Language.SongPlaces.From(line, take.FirstBar + Choice(whole: false).FromBar + 1);
        try
        {
            Ample.Audio.IO.AtomicFile.WriteNew(file, MidiExport.Write(MidiExport.Tracks(parts), line, WheelRange), overwrite: true);
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or Ample.Audio.Midi.SmfFormatException)
        {
            Say(MessageKind.Error, "Not exported: " + exception.Message.TrimEnd('.') + ". The take is still here.");
            return;
        }

        bool pressed = parts.Any(p => p.Notes.Any(n => n.Marks.Length > 0));
        string left = pressed ? " The pressure is not in the file." : string.Empty;
        Say(MessageKind.Done, $"{parts.Sum(p => p.Notes.Count)} notes in {System.IO.Path.GetFileName(file)}.{left}", until: UndoTime);
    }

    // the notes of a take as a clip, for a song that is not open
    private void Copy(Take take, IReadOnlyList<KeptPart> parts)
    {
        try
        {
            Clipboard.SetText(TakeClosing.AsClip(take, parts));
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Say(MessageKind.Error, "Not copied: another program uses the clipboard. The take is still here.", "Copy as clip", () => Copy(take, parts));
            return;
        }

        Say(MessageKind.Done, "The notes are on the clipboard as a clip. The take is still here.", until: UndoTime);
    }

    private void Say(MessageKind kind, string text, string? action = null, Action? act = null, TimeSpan? until = null) => message.Show(kind, text, action, act, until);
}
