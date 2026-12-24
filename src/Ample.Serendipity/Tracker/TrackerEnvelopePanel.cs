using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The three envelopes of the instrument under the cursor.</summary>
public sealed class TrackerEnvelopePanel : TrackerPanel
{
    private readonly ComboBox which = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock none;
    private readonly TrackerEnvelopeEditor editor = new();
    private readonly TextBlock point;
    private readonly CheckBox on, carry, filter;
    private readonly WrapPanel marks;
    private int number;
    private double ticks, struck = -1;            // ticks of the song, and those at the last note of this instrument
    private TrackerRowTime? row;

    /// <summary>Initializes a new instance of the <see cref="TrackerEnvelopePanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerEnvelopePanel(TrackerView view)
        : base(view)
    {
        AutomationProperties.SetName(which, "Envelope of");
        foreach (string name in new[] { "Volume", "Pan", "Pitch or filter" }) which.Items.Add(name);
        which.SelectedIndex = 0;
        which.SelectionChanged += (_, _) => Refresh();
        Children.Add(which);
        none = Line();
        on = Check("On", "The envelope works", e => e with { On = !e.On });
        carry = Check("Carry", "The next note goes on where the one before it was", e => e with { Carry = !e.Carry });
        filter = Check("Moves the filter", "The envelope moves the filter instead of the pitch", e => e with { IsFilter = !e.IsFilter });
        Bar(on, carry, filter);
        Children.Add(editor);
        point = Line();
        marks = Bar(
            Mark("Loop from here", "The loop starts at the chosen point", (e, p) => e with { Loop = new EnvelopeRange(p, Math.Max(p, e.Loop?.End ?? p)) }),
            Mark("Loop to here", "The loop ends at the chosen point", (e, p) => e with { Loop = new EnvelopeRange(Math.Min(p, e.Loop?.Start ?? p), p) }),
            Mark("No loop", "Takes the loop away", (e, _) => e with { Loop = null }),
            Mark("Hold from here", "The part that repeats while the key is down starts here", (e, p) => e with { Sustain = new EnvelopeRange(p, Math.Max(p, e.Sustain?.End ?? p)) }),
            Mark("Hold to here", "The part that repeats while the key is down ends here", (e, p) => e with { Sustain = new EnvelopeRange(Math.Min(p, e.Sustain?.Start ?? p), p) }),
            Mark("No hold", "Takes the sustain part away", (e, _) => e with { Sustain = null }),
            Mark("Release here", "The point where the envelope goes on when the key goes up; again takes it away", (e, p) => e with { ReleaseNode = e.ReleaseNode == p ? null : p }),
            More("Envelope"));
        editor.Chosen += ShowPoint;
        editor.Edited += (action, at, tick, value) =>
        {
            int target = number;
            string word = Word;
            if (View.Allowed()) _ = Controller.Run(new TrackerEditCommand.EnvelopePointEdit(target, word, action, at, tick, value), action switch
            {
                "add" => "Added a point",
                "delete" => "Deleted a point",
                _ => "Moved a point"
            });
        };
    }

    private string Word => which.SelectedIndex switch { 0 => "volume", 1 => "pan", _ => Now is { IsFilter: true } ? "filter" : "pitch" };

    private TrackerEnvelope? Now => Module is { } m && m.ByInstruments && number >= 1 && number <= m.Instruments.Length ? which.SelectedIndex switch
    {
        0 => m.Instruments[number - 1].VolumeEnvelope,
        1 => m.Instruments[number - 1].PanEnvelope,
        _ => m.Instruments[number - 1].PitchEnvelope,
    } : null;

    /// <inheritdoc/>
    public override void Refresh()
    {
        if (number != Controller.Grid.Instrument) struck = -1;
        number = Math.Max(1, Controller.Grid.Instrument);
        TrackerEnvelope? now = Now;
        none.Text = now is not null ? $"Instrument {number.ToString(CultureInfo.InvariantCulture)} {Module!.Instruments[number - 1].Name}"
            : "Only instruments have envelopes. \"Use instruments\" in the Instrument panel makes them.";
        editor.Visibility = marks.Visibility = point.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
        on.IsEnabled = carry.IsEnabled = filter.IsEnabled = now is not null && Controller.Editable;
        filter.Visibility = which.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (now is null) return;
        (on.IsChecked, carry.IsChecked, filter.IsChecked) = (now.On, now.Carry, now.IsFilter);
        editor.Show(now, which.SelectedIndex == 0 ? 0 : -32, which.SelectedIndex == 0 ? 64 : 32);
        ShowPoint();
    }

    /// <summary>Follows the music: the last note of this instrument is where the envelope is.</summary>
    /// <param name="next">The row that sounds, or null when it stops.</param>
    /// <param name="frames">The frames since it began.</param>
    /// <param name="rate">The frames per second.</param>
    internal void Playing(TrackerRowTime? next, long frames, int rate)
    {
        if (next is not { } r || Module is not { } module)
        {
            (row, struck, ticks) = (null, -1, 0);
            editor.Play(-1);
            return;
        }

        if (row is not { } was || was.Frame != r.Frame)
        {
            if (row is { } before)
            {
                if (r.Frame < before.Frame) struck = -1;   // it jumped back
                ticks += Math.Max(1, before.Speed);
            }

            row = r;
            if (r.Pattern < module.Patterns.Length && r.Row < module.Patterns[r.Pattern].Rows)
            {
                for (int c = 1; c <= module.Patterns[r.Pattern].Channels; c++)
                {
                    TrackerCell cell = TrackerCells.At(module, r.Pattern, r.Row, c);
                    if (cell.Instrument == number && cell.Note is >= TrackerNote.Min and <= TrackerNote.Max) struck = ticks;
                }
            }
        }

        if (struck < 0 || Now is not { } envelope || !IsVisible) return;
        double perTick = rate * 2.5 / Math.Max(1, r.TempoTenThousandths / 10000.0);
        editor.Play(TrackerEnvelopeEditor.PlaceAt(envelope, ticks - struck + Math.Min(Math.Max(1, r.Speed), frames / perTick)));
    }

    private void ShowPoint()
    {
        TrackerEnvelope? now = Now;
        bool there = now is not null && editor.Current >= 0 && editor.Current < now.Points.Length;
        point.Text = there ? AutomationProperties.GetItemStatus(editor) : "Click a point to choose it; a double click adds one.";
        foreach (Button b in marks.Children.OfType<Button>()) if (b.Tag is "point") b.IsEnabled = there && Controller.Editable;
    }

    private CheckBox Check(string title, string tip, Func<TrackerEnvelope, TrackerEnvelope> change)
    {
        CheckBox box = new() { Content = title, ToolTip = tip, Margin = new Thickness(0, 0, 10, 4) };
        AutomationProperties.SetName(box, title);
        box.Click += async (_, _) =>
        {
            if (!await WriteAsync((e, _) => change(e), title)) Refresh();
        };
        return box;
    }

    private Button Mark(string title, string tip, Func<TrackerEnvelope, int, TrackerEnvelope> change)
    {
        Button button = TrackerView.Tool(title, title, tip, () => _ = WriteAsync(change, title));
        if (!title.StartsWith("No ", StringComparison.Ordinal)) button.Tag = "point";
        return button;
    }

    private async Task<bool> WriteAsync(Func<TrackerEnvelope, int, TrackerEnvelope> change, string done)
    {
        if (!View.Allowed() || Now is not { } now) return false;
        int target = number, at = Math.Max(0, editor.Current);
        TrackerEnvelope next = change(now, at);
        string word = which.SelectedIndex switch { 0 => "volume", 1 => "pan", _ => next.IsFilter ? "filter" : "pitch" };
        return await Controller.Run(new TrackerEditCommand.EnvelopeSet(target, word, TrackerTake.EnvelopeText(next)), "Envelope: " + done.ToLowerInvariant());
    }
}
