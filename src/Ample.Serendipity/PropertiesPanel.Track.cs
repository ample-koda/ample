using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The row "Mixer track" of a sound (issues 5 and 17): the strip it lands on, 1 to 16, the next free one, or none. Twin of web/app/mixer-track.js. @ample:route</summary>
public sealed partial class PropertiesPanel
{
    private const int MostTracks = 16;   // the inputs a mixer has at most
    private const string NoTrack = "not connected", NewTrack = "new: the first free one";

    // only for a sound of its own, and where new sounds are connected by themselves
    private static bool HasTrack(TemplateSpec? kind) => StudioBehaviour.Of("sound.connect") == "on" && RouteEdits.IsSound(kind);

    // what the row shows, for the key of a panel that is kept
    private static string TrackKey(AmpleDocument song, SpecData spec, string name) => RouteEdits.TrackOf(song, spec, name) is { } at
        ? string.Create(CultureInfo.InvariantCulture, $"{at.Mixer}:{at.Lane}:{string.Join(',', Taken(song, at.Mixer).Select(t => t.Key + "=" + t.Value))}")
        : string.Empty;

    private static SortedDictionary<int, string> Taken(AmpleDocument song, string mixer)
    {
        SortedDictionary<int, string> taken = [];
        foreach (FromLine from in song.Blocks.First(b => b.Name == mixer).Froms.Where(f => !f.Disabled))
        {
            if (PortNames.LaneOf(from.Input) is >= 0 and int lane) taken[lane] = from.Block;
        }

        return taken;
    }

    private void AddTrackRow(Grid table, int row)
    {
        SongDocument target = owner!;
        AmpleDocument model = target.Parsed!;
        string name = block!;
        (string Mixer, int Lane)? now = RouteEdits.TrackOf(model, model.Spec ?? specData!, name);
        SortedDictionary<int, string> taken = now is { } at ? Taken(model, at.Mixer) : [];
        List<string> choices = [NoTrack];
        for (int i = 0; i < MostTracks; i++)
        {
            string number = (i + 1).ToString(CultureInfo.InvariantCulture);
            choices.Add(i != now?.Lane && taken.TryGetValue(i, out string? other) ? $"{number}: changes places with {other}" : number);
        }

        choices.Add(NewTrack);
        int chosen = now is { } lane ? lane.Lane + 1 : 0;
        ComboBox choice = new()
        {
            ItemsSource = choices,
            SelectedIndex = chosen,
            Background = Back,
            Foreground = TextBrush,
            BorderThickness = new Thickness(0),
            FontWeight = now is null ? FontWeights.Bold : FontWeights.Normal,
            MinHeight = RowHeight - 1,
            VerticalContentAlignment = VerticalAlignment.Center,
            ItemContainerStyle = itemStyle,
        };
        if (ComboTemplate is not null) choice.Template = ComboTemplate;
        System.Windows.Automation.AutomationProperties.SetName(choice, "Mixer track");
        choice.SelectionChanged += (_, _) =>
        {
            int to = choice.SelectedIndex;
            if (to < 0 || to == chosen) return;
            // the panel is made again by the change
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => target.SetTrack(name, to == 0 ? null : to == choices.Count - 1 ? -1 : to - 1)));
        };
        string tip = now is { } on ? $"The strip of {on.Mixer} this sound plays on. A strip that is taken changes places with it." : "This sound has no strip in the mixer.";
        AddPlainRow(table, row, "mixer track", tip, now is null, choice);
    }
}
