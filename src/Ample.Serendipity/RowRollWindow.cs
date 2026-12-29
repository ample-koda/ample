using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One note of a notes row of the Sequencer: bar from 1, beat and length in beats, pitch and velocity.</summary>
/// <param name="Bar">The bar, from 1.</param>
/// <param name="Beat">The beat in the bar.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The MIDI pitch.</param>
/// <param name="Velocity">The velocity.</param>
public readonly record struct RowNote(int Bar, double Beat, double Length, int Pitch, int Velocity);

/// <summary>What a notes row of the Sequencer holds (no window): for the small pictures of a pattern, and whether the piano roll can show it.</summary>
public static class RowRoll
{
    /// <summary>Reads the notes of a row (a formula or drum steps give none).</summary>
    /// <param name="row">The row text.</param>
    /// <returns>The notes in time order.</returns>
    public static List<RowNote> Read(string? row) =>
        [.. SequenceReads.NotesOf(row).Select(n => new RowNote(n.Bar, n.Beat, n.Length, n.Pitch, n.Velocity)).OrderBy(n => n.Bar).ThenBy(n => n.Beat).ThenBy(n => n.Pitch)];

    /// <summary>The start of a note in beats from the start of the pattern.</summary>
    /// <param name="note">The note.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The beats.</returns>
    public static double StartOf(RowNote note, double beatsPerBar) => ((note.Bar - 1) * beatsPerBar) + note.Beat;

    /// <summary>Why the notes of a channel cannot be drawn in the piano roll, or null when they can.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="row">Its row in the pattern.</param>
    /// <returns>The reason, a sentence for the person.</returns>
    public static string? WhyNot(SeqChannel channel, string row)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(row);
        if (channel.Type == "drum") return "A drum row is edited with its steps.";
        if (channel.Type is "loop" or "guitar") return $"{channel.Name} plays {(channel.Type == "loop" ? "a loop" : "a strum")}, not notes: edit its row as text.";
        if (row.TrimStart().StartsWith('=')) return "This row is a formula: edit it as text.";
        return CountsTicks(channel) ? $"The notes of {channel.Name} count in ticks (ppq {channel.Get("ppq")}), and the piano roll draws beats: edit the row as text." : null;
    }

    /// <summary>
    /// What is said when a note of a channel goes over a bar line, or null when nothing is. The language ties the pieces of such a note; in a sequencer only a General MIDI channel
    /// and the singing voice hold on over the line, any other channel strikes the note again there.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="before">The row before the change.</param>
    /// <param name="after">The row after it.</param>
    /// <returns>The line, or null.</returns>
    public static string? AboutTies(SeqChannel channel, string before, string after)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (channel.Type is "gm" or "llama" || Ties(after) <= Ties(before)) return null;
        return $"A note over a bar line is written as tied notes. {channel.Name} strikes it again at the bar line: only a General MIDI channel holds it.";
    }

    // a channel of an imported MIDI file can count in the ticks of that file
    private static bool CountsTicks(SeqChannel channel) => channel.Get("ppq") is { Length: > 0 } ppq && ppq.Trim() != "1000000";

    private static int Ties(string row) => row.Split(";tie=").Length - 1;
}

/// <summary>
/// The piano roll of a channel of the sequencer in a pattern (plan I1): the same <see cref="PianoRollView"/> as for a clip, over a row of the sequence. So the snap, notes over a
/// bar line, wiping, copying, the lanes of velocity, pan and bend and the notes of the other channels work here as they do there, and every change is one change of the sequence.
/// What a clip has and a row has not is not here: a scale of its own and a loop on the ruler.
/// </summary>
internal sealed class RowRollWindow : Window
{
    private const int Look = 40;          // how often the window looks at the sequence and at the play position, in milliseconds
    private const int WriteTime = 600;    // how long a change may take to come back from the editor of the file

    private readonly SequencerView owner;
    private readonly string channel, pattern;
    private readonly RollPrompt prompt = new();
    private readonly TextBlock line = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 0, 0) };
    private readonly Button play = new() { Margin = new Thickness(8, 3, 8, 3), Padding = new Thickness(10, 1, 10, 1), Focusable = false };
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(Look) };
    private string shown = string.Empty;
    private (string Before, long Until)? writing;
    private string? before;   // the row before the last change here
    private (SequenceFile Sequence, double Beats)? drawn;
    private bool ghosts = true;   // the other channels always stood behind the notes here

    /// <summary>Initializes a new instance of the <see cref="RowRollWindow"/> class.</summary>
    /// <param name="owner">The sequencer.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="pattern">The pattern.</param>
    internal RowRollWindow(SequencerView owner, string channel, string pattern)
    {
        this.owner = owner;
        this.channel = channel;
        this.pattern = pattern;
        Title = $"Piano roll · {channel} in {pattern}";
        Width = 900;
        Height = 520;
        MinWidth = 420;
        MinHeight = 240;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        AutomationProperties.SetName(this, $"Piano roll of {channel} in {pattern}");
        line.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        play.ToolTip = "Play the pattern in a loop (Space)";
        AutomationProperties.SetName(play, "Play the pattern");
        play.Click += (_, _) => owner.TogglePattern(pattern);

        View = new PianoRollView { FullGestures = StudioBehaviour.Of("roll.gestures") == "full" };
        View.UseSnap(PianoRollView.SnapDefault);
        View.NotesChanged += Write;
        View.NotePreviewRequested += pitch => _ = owner.HearChannelAsync(channel, pitch);
        View.ClipEndReached += OfferLonger;
        View.GhostsToggled += () =>
        {
            ghosts = !ghosts;
            ShowOthers();
        };
        View.GhostOpened += OpenOther;

        StackPanel bar = new() { Orientation = Orientation.Horizontal, Children = { play, RollSnapButton.Make(PianoRollView.ChooseSnap), line } };
        DockPanel.SetDock(bar, Dock.Top);
        Content = new DockPanel { Children = { bar, new Grid { Children = { RowScrollBar.Beside(View), prompt } } } };
        RollKeys.Wire(this, () => owner.SoundsOrBuilds, () => owner.TogglePattern(pattern), owner.StopPlaying);
        watch.Tick += (_, _) => Follow();
        PianoRollView.SnapChosen += View.UseSnap;
        StudioBehaviour.Changed += Choices;
        Loaded += (_, _) =>
        {
            Follow();
            watch.Start();
            View.Focus();
        };
        Closed += (_, _) =>
        {
            watch.Stop();
            PianoRollView.SnapChosen -= View.UseSnap;
            StudioBehaviour.Changed -= Choices;
        };
        Follow();
    }

    /// <summary>Gets the piano roll.</summary>
    internal PianoRollView View { get; }

    /// <summary>Gets what the line beside the buttons says.</summary>
    internal string Line => line.Text;

    /// <summary>Whether a row holds notes (a formula does not).</summary>
    /// <param name="row">The row.</param>
    /// <returns>True when it does.</returns>
    internal static bool Playable(string row) => !row.TrimStart().StartsWith('=');

    private SeqChannel? Channel => owner.Sequence?.Channels.FirstOrDefault(c => c.Name == channel);

    private int Bars => owner.Sequence?.Patterns.FirstOrDefault(p => p.Name == pattern)?.Bars ?? 1;

    // an Undo, the text or another window can change the row: the roll follows it, and never in the middle of a drag of its own
    internal void Follow()
    {
        play.Content = owner.SoundsOrBuilds ? "■ Stop" : "▶ Play";
        View.SetPlayBar(owner.PatternPlace(pattern) is { } place ? place + 1 : null);
        if (View.InGesture || owner.Sequence is not { } seq) return;   // a text with a mistake: what was there stays until it reads again
        if (Channel is not { } own || seq.Patterns.All(p => p.Name != pattern))
        {
            if (IsLoaded) Close();   // the channel or the pattern is gone, or has another name
            return;
        }

        if (drawn is { } last && ReferenceEquals(last.Sequence, seq) && last.Beats.Equals(owner.BeatsPerBar) && writing is null) return;
        string now = owner.RowOf(channel, pattern);
        if (writing is { } wait)
        {
            if (now == wait.Before && now != shown && Environment.TickCount64 < wait.Until) return;   // the change is on its way
            writing = null;
        }

        if (RowRoll.WhyNot(own, now) is { } why)
        {
            owner.Say(why);
            if (IsLoaded) Close();
            return;
        }

        drawn = (seq, owner.BeatsPerBar);
        shown = now;
        View.Show(now, owner.BeatsPerBar, Bars);
        ShowOthers();
    }

    private void Write(string text)
    {
        if (Channel is not { } own) return;
        before = owner.RowOf(channel, pattern);
        shown = text;
        writing = (before, Environment.TickCount64 + WriteTime);
        line.Text = RowRoll.AboutTies(own, before, text) ?? string.Empty;
        owner.Edit(s => SequenceEdits.SetRow(s, pattern, channel, text), $"Changed the notes of {channel} in {pattern}.");
    }

    private void OfferLonger()
    {
        if (!prompt.IsOpen) prompt.Show("The pattern ends here.", [new PromptChoice("Make it longer", () => owner.ChangeBarsOf(pattern, 1))]);
    }

    // the notes of the other channels in this pattern, grey behind these
    private void ShowOthers() => View.Ghosts = ghosts && owner.Sequence is { } seq
        ? RollGhosts.OfTexts(
            seq.Channels.Where(c => c.Name != channel).Select(c => (c.Name, Row: owner.RowOf(c.Name, pattern), Channel: c))
                .Where(c => c.Row.Length > 0 && RowRoll.WhyNot(c.Channel, c.Row) is null).Select(c => (c.Name, c.Row)),
            owner.BeatsPerBar)
        : [];

    private void OpenOther(string other, bool takeBack)
    {
        if (takeBack && before is { } row)
        {
            // the first click of the two drew a note over the grey one
            owner.Edit(s => SequenceEdits.SetRow(s, pattern, channel, row), $"Took back the note that a double click drew in {channel}.");
        }

        owner.OpenRoll(other, pattern);
    }

    private void Choices() => View.FullGestures = StudioBehaviour.Of("roll.gestures") == "full";
}
