using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// One value of a block stands up to four times in the panel: the turned knob on the plate, the number in the list, the knob of the effect panel and its curve. Whichever
/// one is turned, the others show it at once. Only the one that is turned is heard and writes. The refresh of the panel itself waits while a control is held
/// (<see cref="Defer"/>), so it cannot do this.
/// </summary>
public sealed partial class PropertiesPanel
{
    private readonly Dictionary<string, (Slider Slider, bool Follows)> rowSliders = new(StringComparer.Ordinal);
    private readonly List<Knob> panelKnobs = [];
    private bool fromPanel;

    private void ForgetTwins()
    {
        rowSliders.Clear();
        panelKnobs.Clear();
    }

    // a slider of the list (or the knob on the plate that stands for it) moved: the effect panel follows
    private void RowTurned(string name, Slider slider)
    {
        if (fromPanel || !rowSliders.TryGetValue(name, out var row) || !ReferenceEquals(row.Slider, slider)) return;   // a slider of a panel that was made again is no longer there
        PanelFollows(name, slider.Value, null);
    }

    // a knob or a handle of the effect panel moved: the list, the plate and the other knobs of the panel follow
    private void PanelTurned(IReadOnlyList<(string Name, string Value)> values, Knob? by)
    {
        if (by is not null && !panelKnobs.Contains(by)) return;
        foreach ((string name, string text) in values)
        {
            if (template?.ParameterSpecs.GetValueOrDefault(name) is not { } spec || OptionValues.Judge(OptionLimits.Of(blockType, spec), text).Number is not { } value) continue;
            PanelFollows(name, value, by);
            if (!rowSliders.TryGetValue(name, out var row) || !row.Follows) continue;
            fromPanel = true;
            try
            {
                row.Slider.Value = value;
            }
            finally
            {
                fromPanel = false;
            }
        }
    }

    private void PanelFollows(string name, double value, Knob? by)
    {
        foreach (Knob knob in panelKnobs)
        {
            if (knob.Learn?.Name == name && !ReferenceEquals(knob, by)) knob.Follow(value);
        }
    }
}
