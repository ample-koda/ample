using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The effect chips under the faders of the mixer (plan/native-studio-gaps.md E3, the web's <c>fxBox</c> in <c>web/app/mixer-view.js</c>, spec <c>gui-4-mixer-fx</c>):
/// under every lane strip the effects between its source and the mixer, each with a bypass switch, its name (a click chooses the block, so Properties shows its
/// panel), earlier, later and remove; a + adds an EQ, compressor, reverb or delay just before the mixer. Every action is one change of the song. The row is built
/// again when the song changes and moved when the strips move (scroll, size); it never redraws per frame.
/// </summary>
public sealed class MixerFxRow : Canvas
{
    private readonly MixerView mixer;
    private Func<AmpleDocument?> song = () => null;
    private SpecData? spec;

    /// <summary>Initializes a new instance of the <see cref="MixerFxRow"/> class.</summary>
    /// <param name="mixer">The mixer it sits under.</param>
    public MixerFxRow(MixerView mixer)
    {
        this.mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
        Height = 184;
        ClipToBounds = true;
        Background = new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E));
        AutomationProperties.SetName(this, "Mixer effects");
        mixer.ColumnsChanged += Rebuild;
    }

    /// <summary>A chip action: the mixer, the lane, what to do, the effect type or block, and the step (move -1/+1, bypass 0 off / 1 on).</summary>
    public event Action<string, int, ChainAction, string, int>? ChainEdited;

    /// <summary>A send knob of a lane was turned (E4): the mixer, the lane, the kind (reverb, delay) and the level in dB (-60 is off).</summary>
    public event Action<string, int, string, int>? SendChanged;

    /// <summary>A chip's name was clicked: the block to choose.</summary>
    public event Action<string>? BlockChosen;

    /// <summary>Shows the chains of a song.</summary>
    /// <param name="current">Gives the song as it is now.</param>
    /// <param name="specData">The spec.</param>
    public void Show(Func<AmpleDocument?> current, SpecData specData)
    {
        song = current ?? (() => null);
        spec = specData;
        Rebuild();
    }

    // the chips of a column that were made, with what they were made from: a column whose song did not change keeps them (Z125: a big song took 136 ms to make them all again at every check)
    private readonly Dictionary<(string Mixer, int Index), (string Key, StackPanel Box)> made = [];

    /// <summary>Builds the chips again from the song and puts them under their strips; a column that did not change keeps its chips.</summary>
    public void Rebuild()
    {
        if (song() is not { } doc || (doc.Spec ?? spec) is not { } shape)
        {
            Children.Clear();
            made.Clear();
            return;
        }

        List<StackPanel> shown = [];
        HashSet<(string, int)> used = [];
        foreach (MixerLaneColumn column in mixer.LaneColumns)
        {
            if (ActualWidth > 0 && (column.Left + column.Width < 0 || column.Left > ActualWidth + column.Width)) continue;   // off screen (once laid out)
            if (EffectChain.LaneOf(doc, shape, column.Mixer, column.Index) is not { } lane) continue;
            if (doc.Blocks.FirstOrDefault(b => b.Name == lane.Source)?.Type == "send") continue;   // the input of a send bus: its chain is the send itself
            (string Mixer, int Index) place = (column.Mixer, column.Index);
            string key = ColumnKey(doc, lane, column);
            used.Add(place);
            if (made.TryGetValue(place, out (string Key, StackPanel Box) known) && known.Key == key)
            {
                SetLeft(known.Box, column.Left);
                shown.Add(known.Box);
                continue;
            }

            StackPanel box = new() { Width = column.Width };
            AutomationProperties.SetName(box, $"{column.Mixer} input {column.Index + 1} effects");
            bool sendable = doc.Blocks.FirstOrDefault(b => b.Name == column.Mixer)?.Type == "mixer" && doc.Blocks.FirstOrDefault(b => b.Name == lane.Source)?.Type != "bus";
            if (sendable) box.Children.Add(Sends(doc, lane, column));   // no sends on a bus or on a return (no loops)
            for (int k = 0; k < lane.Effects.Count; k++) box.Children.Add(Chip(doc, shape, lane, column, k));
            Button add = Small("+", $"{column.Mixer} input {column.Index + 1} add effect", "Add an effect between the source and the mixer");
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            add.Click += (_, _) =>
            {
                ContextMenu menu = new() { PlacementTarget = add, Placement = PlacementMode.Bottom };
                foreach ((string type, string label) in EffectChain.Choices.Where(c => shape.Templates.ContainsKey(c.Type)))
                {
                    MenuItem item = new() { Header = label };
                    item.Click += (_, _) => ChainEdited?.Invoke(column.Mixer, column.Index, ChainAction.Add, type, 0);
                    menu.Items.Add(item);
                }

                menu.IsOpen = true;
            };
            box.Children.Add(add);
            SetLeft(box, column.Left);
            SetTop(box, 2);
            made[place] = (key, box);
            shown.Add(box);
        }

        foreach ((string, int) gone in made.Keys.Where(k => !used.Contains(k)).ToList()) made.Remove(gone);
        Children.Clear();
        foreach (StackPanel box in shown) Children.Add(box);
    }

    // what the chips of a column are made from: its width, the instrument behind the chain, the sends, and each effect with its type and whether it is switched on
    private static string ColumnKey(AmpleDocument doc, MixerLane lane, MixerLaneColumn column)
    {
        System.Text.StringBuilder key = new();
        key.Append(column.Width.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).Append('|').Append(lane.Source).Append('|');
        bool sendable = doc.Blocks.FirstOrDefault(b => b.Name == column.Mixer)?.Type == "mixer" && doc.Blocks.FirstOrDefault(b => b.Name == lane.Source)?.Type != "bus";
        if (sendable)
        {
            foreach ((string kind, _, _) in MixerSends.Kinds) key.Append(kind).Append('=').Append(MixerSends.SendOf(doc, lane, kind)?.Level ?? MixerSends.OffDb).Append(';');
        }

        foreach (string fx in lane.Effects)
        {
            BlockNode? node = doc.Blocks.FirstOrDefault(b => b.Name == fx);
            key.Append('|').Append(fx).Append(':').Append(node?.Type).Append(':').Append(node?.Parameters.LastOrDefault(p => p.Name == "enabled")?.Value.Trim().Trim('"'));
        }

        return key.ToString();
    }

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (sizeInfo is { WidthChanged: true }) Rebuild();
    }

    // the send knobs of a lane (E4): how much of its sound goes to the shared reverb or delay bus; -60 dB is off
    private UniformGrid Sends(AmpleDocument doc, MixerLane lane, MixerLaneColumn column)
    {
        UniformGrid row = new() { Rows = 1, Columns = MixerSends.Kinds.Count, Margin = new Thickness(0, 0, 0, 2) };
        AutomationProperties.SetName(row, $"{column.Mixer} input {column.Index + 1} sends");
        foreach ((string kind, string label, string name) in MixerSends.Kinds)
        {
            int level = MixerSends.SendOf(doc, lane, kind)?.Level ?? MixerSends.OffDb;
            Knob knob = new(label, level, MixerSends.OffDb, 0, "dB", 0) { Width = column.Width / MixerSends.Kinds.Count, Height = Knob.DrawnHeight };
            knob.ToolTip = $"{name} send: how much of this input goes to the shared {name.ToLowerInvariant()} bus (-60 dB is off)";
            AutomationProperties.SetName(knob, $"{column.Mixer} input {column.Index + 1} {kind} send");
            knob.Committed += v => SendChanged?.Invoke(column.Mixer, column.Index, kind, (int)Math.Round(v));
            row.Children.Add(knob);
        }

        return row;
    }

    private Border Chip(AmpleDocument doc, SpecData shape, MixerLane lane, MixerLaneColumn column, int k)
    {
        string fx = lane.Effects[k];
        BlockNode? node = doc.Blocks.FirstOrDefault(b => b.Name == fx);
        bool off = node?.Parameters.LastOrDefault(p => p.Name == "enabled")?.Value.Trim().Trim('"') == "off";
        bool canBypass = node is not null && ComponentTemplates.For(doc, node, shape)?.ParameterSpecs.ContainsKey("enabled") == true;
        Grid top = new();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (canBypass)
        {
            Button bypass = Small(off ? "○" : "●", $"{fx} {(off ? "switch on" : "bypass")}", off ? "Bypassed: click to switch the effect on" : "On: click to bypass it (enabled off)");
            bypass.Foreground = off ? EffectPlot.Paint(0x9D, 0x9D, 0x9D) : EffectPlot.Paint(0x00, 0x7A, 0xCC);
            bypass.Click += (_, _) => ChainEdited?.Invoke(column.Mixer, column.Index, ChainAction.Bypass, fx, off ? 1 : 0);
            top.Children.Add(bypass);
        }

        Button name = Small(fx, fx, $"{node?.Type}: choose the block (its panel shows in Properties)");
        name.HorizontalContentAlignment = HorizontalAlignment.Left;
        name.Content = new TextBlock { Text = fx, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Click += (_, _) => BlockChosen?.Invoke(fx);
        Grid.SetColumn(name, 1);
        top.Children.Add(name);
        UniformGrid tools = new() { Rows = 1, Columns = 3 };
        Button earlier = Small("‹", $"{fx} earlier", "Move earlier in the chain");
        earlier.IsEnabled = k > 0;
        earlier.Click += (_, _) => ChainEdited?.Invoke(column.Mixer, column.Index, ChainAction.Move, fx, -1);
        Button later = Small("›", $"{fx} later", "Move later in the chain");
        later.IsEnabled = k < lane.Effects.Count - 1;
        later.Click += (_, _) => ChainEdited?.Invoke(column.Mixer, column.Index, ChainAction.Move, fx, 1);
        Button remove = Small("×", $"{fx} remove", "Remove this effect from the chain");
        remove.Click += (_, _) => ChainEdited?.Invoke(column.Mixer, column.Index, ChainAction.Remove, fx, 0);
        tools.Children.Add(earlier);
        tools.Children.Add(later);
        tools.Children.Add(remove);
        StackPanel inside = new();
        inside.Children.Add(top);
        inside.Children.Add(tools);
        Border chip = new()
        {
            Child = inside,
            Margin = new Thickness(0, 0, 0, 2),
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            BorderBrush = EffectPlot.Paint(0x3F, 0x3F, 0x46),
            Background = EffectPlot.Paint(0x25, 0x25, 0x26),
            Opacity = off ? 0.6 : 1,
        };
        AutomationProperties.SetName(chip, fx);
        AutomationProperties.SetItemStatus(chip, off ? "bypassed" : "on");
        return chip;
    }

    private static Button Small(string text, string name, string tip)
    {
        Button button = new() { Content = text, ToolTip = tip, Padding = new Thickness(2, 0, 2, 0), MinWidth = 16, FontSize = 11 };
        AutomationProperties.SetName(button, name);
        return button;
    }
}
