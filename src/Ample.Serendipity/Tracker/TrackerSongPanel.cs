using System.Windows.Controls;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The song, the pattern and the order list that are open: names, tempo, speed, rows per beat, swing and the rules of the format.</summary>
public sealed class TrackerSongPanel : TrackerPanel
{
    private static readonly string[] First = ["title", "artist", "tempo", "speed", "volume", "rows-per-beat", "rows-per-measure", "swing"];
    private readonly TrackerFieldPanel song, rules, pattern, sequence;
    private readonly TextBlock counts;

    /// <summary>Initializes a new instance of the <see cref="TrackerSongPanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerSongPanel(TrackerView view)
        : base(view)
    {
        Bar(Command("Change the format…", "convert-format"), Command("Clean up…", "clean-up"), More("Song"));
        counts = Line();
        Children.Add(song = new TrackerFieldPanel(Controller, "song", First));
        Title("This pattern");
        Children.Add(pattern = new TrackerFieldPanel(Controller, "pattern"));
        Title("This order list");
        Children.Add(sequence = new TrackerFieldPanel(Controller, "sequence"));
        Children.Add(new Expander
        {
            Header = "How it plays",
            Content = rules = new TrackerFieldPanel(Controller, "song", TrackerCommandTable.Panel("song").Fields.Select(f => f.Name).Except(First)),
        });
    }

    /// <inheritdoc/>
    public override void Refresh()
    {
        if (Module is not { } module) return;
        TrackerSummary s = module.Summary;
        counts.Text = $"{TrackerCells.FormatNames[(int)module.Profile.Format]}: {s.Channels} channels, {s.Patterns} patterns, {s.Samples} samples, {s.Instruments} instruments.";
        song.Show(0);
        rules.Show(0);
        pattern.Show(Controller.Grid.Pattern);
        sequence.Show(Controller.Grid.Sequence);
    }
}
