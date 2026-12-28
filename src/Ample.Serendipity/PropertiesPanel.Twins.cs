namespace Ample.Serendipity;

/// <summary>How the control of an option in a card tells the other controls of the same option, and hears from them.</summary>
/// <param name="Add">Adds a control: the path of the option, the control, and what shows a value (the number and its text).</param>
/// <param name="Turned">The control moved: the path, the control, the value and the text of it.</param>
public sealed record OptionTwins(Action<string, object, Action<double, string>> Add, Action<string, object, double, string> Turned);

/// <summary>
/// One value of a block stands up to four times in the panel: the turned knob on the plate (or in a card), the number in the list, the knob of the effect
/// panel and its curve. Whichever one is turned, the others show it at once. Only the one that is turned is heard and writes. The refresh of the panel itself waits while a
/// control is held (<see cref="Defer"/>), so it cannot do this.
/// </summary>
public sealed partial class PropertiesPanel
{
    private readonly Dictionary<string, (object Control, Action<double, string> Show)> rowTwins = new(StringComparer.Ordinal);
    private readonly List<Knob> panelKnobs = [];
    private Action<string, string>? panelShow;
    private bool fromPanel;

    private void ForgetTwins()
    {
        rowTwins.Clear();
        panelKnobs.Clear();
        panelShow = null;
    }

    private void AddTwin(string name, object control, Action<double, string> show) => rowTwins[name] = (control, show);

    // a control of the list, the plate or a card moved: the effect panel follows
    private void RowTurned(string name, object control, double value, string text)
    {
        if (fromPanel || !rowTwins.TryGetValue(name, out var row) || !ReferenceEquals(row.Control, control)) return;   // a control of a panel that was made again is no longer there
        if (!PanelFollows(name, value, null)) panelShow?.Invoke(name, text);
    }

    // a knob or a handle of the effect panel moved: the list, the plate, the card and the other knobs of the panel follow
    private void PanelTurned(IReadOnlyList<(string Name, string Value)> values, Knob? by)
    {
        if (by is not null && !panelKnobs.Contains(by)) return;
        foreach ((string name, string text) in values)
        {
            double value = EffectMath.Number(new Dictionary<string, string> { [name] = text }, name, double.NaN);   // the panel writes a number in the unit of the option
            if (double.IsNaN(value)) continue;
            PanelFollows(name, value, by);
            if (!rowTwins.TryGetValue(name, out var row) && !rowTwins.TryGetValue(InBand(name), out row)) continue;
            fromPanel = true;
            try
            {
                row.Show(value, text);
            }
            finally
            {
                fromPanel = false;
            }
        }
    }

    // the card of a peq band without a section shows its flat option (band2_hz) in the row of the band (band2.hz)
    private static string InBand(string name) =>
        name.Length > 6 && name.StartsWith("band", StringComparison.Ordinal) && char.IsAsciiDigit(name[4]) && name[5] == '_' ? name[..5] + "." + name[6..] : name;

    // whether a knob of the panel shows the value
    private bool PanelFollows(string name, double value, Knob? by)
    {
        bool any = false;
        foreach (Knob knob in panelKnobs)
        {
            if (knob.Learn?.Name != name) continue;
            any = true;
            if (!ReferenceEquals(knob, by)) knob.Follow(value);
        }

        return any;
    }
}
