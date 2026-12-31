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
    /// <summary>The effects the + of a lane offers at once: type and label. The list of all of them is <see cref="EffectPicker"/>.</summary>
    internal static IReadOnlyList<(string Type, string Label)> Choices => EffectList.Quick;

    // the sends a lane offers: the effect type, its short and its long label
    private static readonly IReadOnlyList<(string Kind, string Short, string Long)> SendKinds = [("reverb", "Rev", "Reverb"), ("delay", "Dly", "Delay")];

    private readonly MixerView mixer;
    /// <summary>Gets or sets the song, for MIDI Learn on the sends and the switches; null: they do not learn.</summary>
    internal SongDocument? Document { get; set; }

    private Func<AmpleDocument?> song = () => null;
    private SpecData? spec;

    /// <summary>Initializes a new instance of the <see cref="MixerFxRow"/> class.</summary>
    /// <param name="mixer">The mixer it sits under.</param>
    public MixerFxRow(MixerView mixer)
    {
        this.mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
        ClipToBounds = true;
        Background = new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E));
        AutomationProperties.SetName(this, "Mixer effects");
        mixer.ColumnsChanged += Rebuild;
    }

    /// <summary>A chip was used or a send knob was turned: the edit of the song it stands for (<see cref="ChainEdits"/>, <see cref="SendEdits"/>), and what it did in words.</summary>
    internal event Action<Func<string, SongEditContext, SongEditResult>, string>? SongEdited;

    /// <summary>Gets or sets what is asked before a send knob writes: a recording or a curve holds the turn back (the send block, the parameter and the value).</summary>
    internal Func<string, string, string, bool>? HoldsTurn { get; set; }

    /// <summary>Gets or sets the song, for the menu of the knobs.</summary>
    internal SongDocument? Song { get; set; }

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
            if (MixerLane.Of(doc, shape, column.Mixer, column.Index) is not { } lane) continue;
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
            for (int k = 0; k < lane.Effects.Count; k++)
            {
                box.Children.Add(Chip(
                    doc,
                    shape,
                    lane.Effects,
                    k,
                    (text, context, fx, by) => ChainEdits.Move(text, context, column.Mixer, column.Index, fx, by),
                    (text, context, fx) => ChainEdits.Remove(text, context, column.Mixer, column.Index, fx)));
            }

            Button add = Small("+", $"{column.Mixer} input {column.Index + 1} add effect", "Add an effect between the source and the mixer");
            add.HorizontalAlignment = HorizontalAlignment.Stretch;
            add.Click += (_, _) =>
            {
                ContextMenu menu = new() { PlacementTarget = add, Placement = PlacementMode.Bottom };
                foreach (Control item in EffectPicker.Lines(add, shape, type => SongEdited?.Invoke(
                    (text, context) => ChainEdits.Add(text, context, column.Mixer, column.Index, type),
                        $"Added {Grammar.A(type)} to input {column.Index + 1} of {column.Mixer}."))) menu.Items.Add(item);

                menu.IsOpen = true;
            };
            box.Children.Add(add);
            SetLeft(box, column.Left);
            SetTop(box, 2);
            made[place] = (key, box);
            shown.Add(box);
        }

        if (mixer.MasterColumn is { } end && (ActualWidth <= 0 || end.Left <= ActualWidth)) shown.Add(MasterBox(doc, shape, end.Left, end.Width));
        foreach ((string, int) gone in made.Keys.Where(k => !used.Contains(k)).ToList()) made.Remove(gone);
        Children.Clear();
        foreach (StackPanel box in shown) Children.Add(box);
    }

    // the effects on the whole song, under the strip of the master (issue 34): the line of effects in front of it. A few chips, made again at every rebuild
    private StackPanel MasterBox(AmpleDocument doc, SpecData shape, double left, double width)
    {
        StackPanel box = new() { Width = width };
        AutomationProperties.SetName(box, "Master effects");
        MasterChain? chain = MasterChain.Of(doc, shape);
        if (chain is not null)
        {
            List<string> line = [.. chain.From is { } from ? new[] { from } : [], .. chain.Effects];
            for (int k = 0; k < chain.Effects.Count; k++)
            {
                box.Children.Add(Chip(doc, shape, chain.Effects, k, (text, context, fx, by) => LineEdits.MoveEffect(text, context, line, fx, by),
                    (text, context, fx) => LineEdits.RemoveEffect(text, context, fx)));
            }
        }

        string? last = chain is null ? null : chain.Effects.Count > 0 ? chain.Effects[^1] : chain.From;
        Button add = Small("+", "master add effect", last is null ? "Nothing plays into the master yet" : "Add an effect on the whole song, right in front of the master");
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.IsEnabled = last is not null;
        add.Click += (_, _) =>
        {
            ContextMenu menu = new() { PlacementTarget = add, Placement = PlacementMode.Bottom };
            foreach (Control item in EffectPicker.Lines(add, shape, type => SongEdited?.Invoke((text, context) => ChainEdits.Append(text, context, last!, type),
                $"Added {Grammar.A(type)} in front of the master."))) menu.Items.Add(item);
            menu.IsOpen = true;
        };
        box.Children.Add(add);
        SetLeft(box, left);
        SetTop(box, 2);
        return box;
    }

    // what the chips of a column are made from: its width, the instrument behind the chain, the sends, and each effect with its type and whether it is switched on
    private static string ColumnKey(AmpleDocument doc, MixerLane lane, MixerLaneColumn column)
    {
        System.Text.StringBuilder key = new();
        key.Append(column.Width.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)).Append('|').Append(lane.Source).Append('|');
        bool sendable = doc.Blocks.FirstOrDefault(b => b.Name == column.Mixer)?.Type == "mixer" && doc.Blocks.FirstOrDefault(b => b.Name == lane.Source)?.Type != "bus";
        if (sendable)
        {
            foreach ((string kind, _, _) in SendKinds)
            {
                key.Append(kind).Append('=');
                if (SendEdits.Of(doc, lane, kind) is { } send) key.Append(send.Send).Append(SendEdits.LevelText(doc, send.Send)).Append(KnobTape.ValueOf(send.Send,
                    "level1") ?? CurveTurns.ValueOf(send.Send, "level1"));
                key.Append(';');
            }
        }

        foreach (string fx in lane.Effects)
        {
            BlockNode? node = doc.Blocks.FirstOrDefault(b => b.Name == fx);
            key.Append('|').Append(fx).Append(':').Append(node?.Type).Append(':').Append(node?.Parameters.LastOrDefault(p => p.Name == "enabled")?.Value.Trim().Trim('"'));
        }

        return key.ToString();
    }

    // as high as the highest column: the page of the mixer gives it at least that (a Canvas asks for nothing by itself)
    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        base.MeasureOverride(constraint);
        double high = 0;
        foreach (UIElement box in InternalChildren) high = Math.Max(high, box.DesiredSize.Height);
        return new Size(0, high + 4);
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
        UniformGrid row = new() { Rows = 1, Columns = SendKinds.Count, Margin = new Thickness(0, 0, 0, 2) };
        AutomationProperties.SetName(row, $"{column.Mixer} input {column.Index + 1} sends");
        foreach ((string kind, string label, string name) in SendKinds)
        {
            (string Send, double Level)? there = SendEdits.Of(doc, lane, kind);
            bool curve = there is { } moved && Ample.Audio.Engine.ChannelCurves.IsCurve(SendEdits.LevelText(doc, moved.Send));
            double level = there is { } held && CurveTargets.PlainNumber(KnobTape.ValueOf(held.Send, "level1") ?? CurveTurns.ValueOf(held.Send, "level1"),
                "dB") is { } turned ? turned : there?.Level ?? SendEdits.OffDb;
            Knob knob = new(label, level, SendEdits.OffDb, 0, "dB", 0) { Width = column.Width / SendKinds.Count, Height = Knob.DrawnHeight };
            knob.ToolTip = $"{name} send: how much of this input goes to the shared {name.ToLowerInvariant()} bus (-60 dB is off)" + (curve ? "; it follows a curve" : string.Empty);
            AutomationProperties.SetName(knob, $"{column.Mixer} input {column.Index + 1} {kind} send");
            knob.Committed += v =>
            {
                int db = (int)Math.Round(v);
                if (there is { } send && HoldsTurn?.Invoke(send.Send, "level1", SendText(db)) == true) return;
                SongEdited?.Invoke(
                    (text, context) => SendEdits.Level(text, context, column.Mixer, column.Index, kind, db), $"{kind} send of input {column.Index + 1} of {column.Mixer}: {db} dB");
            };
            SongLearn.For(Document, column.Mixer)?.Invoke(knob, MidiLive.SongValues.OfLane(kind + " send", column.Index));
            if (there is { } now)
            {
                knob.Previewed += v => FuseChainHost.Preview(now.Send, "level1", SendText((int)Math.Round(v)));   // heard while it turns, and kept by a recording
                knob.Cancelled += () => KnobTape.Back(now.Send, "level1");
                ControlMenu.Attach(knob, () => new ControlFacts($"{name} send of input {column.Index + 1}", () => curve ? "a curve" : knob.Text, () => curve ? null : knob.Value, knob.SetAndCommit)
                {
                    Unit = "dB",
                    Min = SendEdits.OffDb,
                    Max = 0,
                    Default = SendEdits.OffDb,
                    Song = Song,
                    Block = now.Send,
                    Parameter = "level1",
                });
            }

            row.Children.Add(knob);
        }

        return row;
    }

    private static string SendText(int db) => db.ToString(System.Globalization.CultureInfo.InvariantCulture) + " dB";

    private Border Chip(
        AmpleDocument doc, SpecData shape, IReadOnlyList<string> effects, int k, Func<string, SongEditContext, string, int, SongEditResult> move, Func<string,
            SongEditContext, string, SongEditResult> remove)
    {
        string fx = effects[k];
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
            if (StudioMaterials.On) bypass.Content = StudioMaterials.Lamp(!off);
            bypass.Click += (_, _) => SongEdited?.Invoke((text, context) => ChainEdits.Enable(text, context, fx, off), off ? $"{fx} on." : $"{fx} bypassed.");
            SongLearn.For(Document, fx)?.Invoke(bypass, "enabled");
            top.Children.Add(bypass);
        }

        Button name = Small(fx, fx, $"{node?.Type}: choose the block (its panel shows in Properties)");
        name.HorizontalContentAlignment = HorizontalAlignment.Left;
        name.Content = new TextBlock { Text = fx, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Click += (_, _) => BlockChosen?.Invoke(fx);
        Grid.SetColumn(name, 1);
        top.Children.Add(name);
        void Move(int by) => SongEdited?.Invoke(
            (text, context) => move(text, context, fx, by), $"Moved {fx} {(by < 0 ? "earlier" : "later")}.");
        UniformGrid tools = new() { Rows = 1, Columns = 3 };
        Button earlier = Small("‹", $"{fx} earlier", "Move earlier in the chain");
        earlier.IsEnabled = k > 0;
        earlier.Click += (_, _) => Move(-1);
        Button later = Small("›", $"{fx} later", "Move later in the chain");
        later.IsEnabled = k < effects.Count - 1;
        later.Click += (_, _) => Move(1);
        Button away = Small("×", $"{fx} remove", "Remove this effect from the chain");
        away.Click += (_, _) => SongEdited?.Invoke(
            (text, context) => remove(text, context, fx), $"Took {fx} out of the chain.");
        tools.Children.Add(earlier);
        tools.Children.Add(later);
        tools.Children.Add(away);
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
        ContextMenu menu = new();
        void Add(string header, Action run, bool enabled = true)
        {
            MenuItem item = new() { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }

        bool free = Song is { IsReadOnly: false };
        Add("Open", () => Song?.OpenBlock(fx), Song is not null);
        Add(off ? "Switch on" : "Bypass", () => SongEdited?.Invoke((text, context) => ChainEdits.Enable(text, context, fx, off), off ? $"{fx} on." : $"{fx} bypassed."), canBypass && free);
        menu.Items.Add(new Separator());
        Add("Earlier", () => Move(-1), k > 0 && free);
        Add("Later", () => Move(1), k < effects.Count - 1 && free);
        Add("Go to its line in Source", () => Song?.ShowBlockSource(fx), Song is not null);
        menu.Items.Add(new Separator());
        Add("Remove", () => SongEdited?.Invoke((text, context) => remove(text, context, fx), $"Took {fx} out of the chain."), free);
        if (Song is { } song)
        {
            Add("Play on its own", () => song.PlayAlone(fx));
            foreach ((string header, _, Action run) in song.ShowItems(fx, "Mixer").Where(i => i.Header == "Board")) Add(header, run);
        }

        ThingMenu.Keep(menu, "mixer-effect");
        chip.ContextMenu = menu;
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
