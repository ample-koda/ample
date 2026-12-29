using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The row "Mixer track" of a sound (issues 5 and 17): the strip it lands on, the first 16, the others that are used, the next free one, or none. Twin of web/app/mixer-track.js. @ample:route</summary>
public sealed partial class PropertiesPanel
{
    private const int ShownTracks = MixChannels.Listed;   // the strips that are always offered; beyond them only those that are used and the next free one (a mixer has up to 512)
    private const string NoTrack = "not connected", ToMaster = "straight to the master", NewTrack = "new: the first free one";

    // only for a sound of its own, and where new sounds are connected by themselves
    private static bool HasTrack(TemplateSpec? kind) => StudioBehaviour.Of("sound.connect") == "on" && RouteEdits.IsSound(kind);

    // what the row shows, for the key of a panel that is kept
    private static string TrackKey(AmpleDocument song, SpecData spec, string name) => RouteEdits.TrackOf(song, spec, name) is { } at
        ? string.Create(CultureInfo.InvariantCulture, $"{at.Mixer}:{at.Lane}:{string.Join(',', Taken(song, at.Mixer).Select(t => t.Key + "=" + t.Value))}")
        : RouteEdits.GoesToMaster(song, spec, name) ? ToMaster : string.Empty;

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
        bool straight = RouteEdits.GoesToMaster(model, model.Spec ?? specData!, name);   // heard, but on no strip
        SortedDictionary<int, string> taken = now is { } at ? Taken(model, at.Mixer) : [];
        List<string> choices = [straight ? ToMaster : NoTrack];
        // never 512 rows: the first 16, the strips that are used, this sound's own and the next free one
        SortedSet<int> shown = [.. Enumerable.Range(0, ShownTracks), .. taken.Keys];
        if (now is { } here) shown.Add(here.Lane);
        int next = 0;
        while (taken.ContainsKey(next)) next++;
        if (now is not null) shown.Add(next);
        List<int> lanes = [.. shown.Where(i => i < MixChannels.Most)];
        foreach (int i in lanes)
        {
            string number = (i + 1).ToString(CultureInfo.InvariantCulture);
            choices.Add(i != now?.Lane && taken.TryGetValue(i, out string? other) ? $"{number}: changes places with {other}" : number);
        }

        choices.Add(NewTrack);
        int chosen = now is { } lane ? lanes.IndexOf(lane.Lane) + 1 : 0;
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
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => target.SetTrack(name, to == 0 ? null : to == choices.Count - 1 ? -1 : lanes[to - 1])));
        };
        string tip = now is { } on ? $"The strip of {on.Mixer} this sound plays on. A strip that is taken changes places with it."
            : straight ? "This sound goes straight to the master: it is heard, and it has no strip in the mixer." : "This sound has no strip in the mixer.";
        AddPlainRow(table, row, "mixer track", tip, now is null, choice);
    }
}
