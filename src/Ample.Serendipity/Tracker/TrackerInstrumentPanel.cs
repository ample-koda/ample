using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Ample.Engine.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The instrument under the cursor: what every key plays, its values, and the bridges to blocks of the song.</summary>
public sealed class TrackerInstrumentPanel : TrackerPanel
{
    private readonly ComboBox which;
    private readonly TextBlock plain;
    private readonly Button turn;
    private readonly TrackerNoteMap map = new();
    private readonly TextBlock keys;
    private readonly TrackerFieldPanel fields;
    private readonly WrapPanel bridges;
    private readonly WrapPanel record;

    /// <summary>Initializes a new instance of the <see cref="TrackerInstrumentPanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerInstrumentPanel(TrackerView view)
        : base(view)
    {
        which = Choice("Instrument", number => Controller.Set(g => g with { Instrument = number }));
        Bar(Command("Add…", "instrument-add"), Command("Duplicate", "instrument-duplicate"), Command("Delete…", "instrument-delete"), More("Instrument"));
        plain = Line();
        turn = Command("Use instruments", "modulate-to-instruments");
        Bar(turn);
        record = Bar(TrackerView.Tool("Instrument from a block…", "Instrument from a block",
            "Records a synth or another instrument of a song note by note, and maps the samples to the keys", () => _ = View.InstrumentFromBlockAsync()));
        Children.Add(map);
        keys = Line();
        map.Chosen += () => keys.Text = map.Status;
        map.Asked += (from, to) => _ = View.AskAsync("map-set", new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["from"] = CellCodec.NoteName((byte)from),
            ["to"] = CellCodec.NoteName((byte)to),
            ["sample"] = Controller.Sample.ToString(CultureInfo.InvariantCulture),
        });
        fields = new TrackerFieldPanel(Controller, "instrument");
        Children.Add(fields);
        bridges = Bar(
            TrackerView.Tool("Play with an AMPLE block…", "Play with an AMPLE block", "The module is silent here and gives its notes to a synth or a sampler", () => _ = PlayWithAsync()),
            TrackerView.Tool("Use this instrument in the song", "Use this instrument in the song", "A second tracker block that plays the notes of a clip with this instrument",
                () => _ = UseAsync()),
            TrackerView.Tool("Make a sampler", "Make a sampler of this instrument", "A sampler block with the samples, keys and loops of this instrument", () => _ = SamplerAsync()));
    }

    private int Number => Math.Max(1, Controller.Grid.Instrument);

    /// <inheritdoc/>
    public override void Refresh()
    {
        if (Module is not { } module) return;
        bool instruments = module.ByInstruments;
        Fill(which, instruments ? [.. module.Instruments.Select((x, i) => (i + 1, x.Name))] : [.. module.Samples.Select((x, i) => (i + 1, x.Name))], Number);
        plain.Text = instruments ? string.Empty : "The cells of this module name samples, so there are no instruments. The Sample panel has their values.";
        plain.Visibility = turn.Visibility = instruments ? Visibility.Collapsed : Visibility.Visible;
        turn.IsEnabled = Controller.Editable;
        bool there = instruments && Number <= module.Instruments.Length;
        map.Visibility = keys.Visibility = fields.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
        map.Show(there ? module.Instruments[Number - 1] : null);
        keys.Text = map.Status;
        fields.Show(there ? Number : -1);
        record.Visibility = Controller.Host.Songs is null ? Visibility.Collapsed : Visibility.Visible;
        bridges.Visibility = Controller.Host.Song is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task PlayWithAsync()
    {
        int instrument = Number, answer = View.Ask("Play with an AMPLE block", $"What plays the notes of instrument {instrument.ToString(CultureInfo.InvariantCulture)}?", ["Synth",
            "Sampler", "Cancel"]);
        if (answer is < 0 or > 1 || Controller.Host is not { Song: { } song, Block: { } block }) return;
        await DoneAsync(await Controller.ChangeSong((text, _) => song.PlayWithBlock(text, block, instrument, answer == 0 ? "synth" : "sampler"),
            $"Instrument {instrument} is played by a {(answer == 0 ? "synth" : "sampler")}"));
    }

    private async Task UseAsync()
    {
        int instrument = Number;
        if (Controller.Host is not { Song: { } song, Block: { } block }) return;
        await DoneAsync(await Controller.ChangeSong((text, _) => song.UseInSong(text, block, instrument), $"Added a block that plays instrument {instrument}"));
    }

    private async Task SamplerAsync()
    {
        int instrument = Number;
        TrackerHost host = Controller.Host;
        if (host is not { Song: { } song, Block: { } block }) return;
        string folder = host.SampleFolder();
        await DoneAsync(await Controller.ChangeSong((text, module) => song.MakeSampler(text, block, module, instrument, folder, host.FreePath), $"Made a block of instrument {instrument}"));
    }

    private Task DoneAsync(TrackerSongAction? made)
    {
        if (made is { Lost.Count: > 0 }) View.Ask("What does not come along", string.Join("\n", made.Lost), ["OK"]);
        return Task.CompletedTask;
    }
}
