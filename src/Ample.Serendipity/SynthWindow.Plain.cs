using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Ample.Language;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity;

/// <summary>The window of an instrument without sections (issues 8, 79): its own few controls in groups, a drawing of the envelope and, for a synth, sounds to start from.</summary>
public sealed partial class SynthWindow
{
    private readonly List<UIElement> sectionPresets = [];
    private bool advancedOpen;

    // false when the template names no groups: then there is nothing to show and the window says what it always said
    private bool AddPlainPanel(BlockNode node)
    {
        if (!song.Spec.Templates.TryGetValue(type, out TemplateSpec? template) || InstrumentPanel.Of(template) is not { Count: > 0 } groups) return false;
        string Current(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value
            ?? (template.ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? p) ? p.Default : string.Empty);
        if (type == "synth")
        {
            AddCompact(node, groups, Current);
            return true;
        }

        foreach ((string group, IReadOnlyList<TemplateParameterSpec> parameters) in groups)
        {
            WrapPanel row = new() { Margin = new Thickness(0, 4, 0, 8) };
            foreach (TemplateParameterSpec p in parameters) row.Children.Add(PlainControl(node, p, Current(p.Name)));
            StackPanel inner = new() { Children = { row } };
            if (group == "envelope" && Envelope(Current) is { } drawing) inner.Children.Insert(0, drawing);
            string title = InstrumentPanel.Groups.First(g => g.Group == group).Title;
            int written = parameters.Count(p => node.Parameters.Any(w => w.Name == p.Name));
            Expander part = new()
            {
                Header = group == "advanced" && written > 0 ? $"{title} ({written} set)" : title,
                IsExpanded = group != "advanced" || advancedOpen,
                Content = inner,
                Margin = new Thickness(0, 0, 0, 8),
            };
            part.SetResourceReference(ForegroundProperty, "Text");
            AutomationProperties.SetName(part, title);
            if (group == "advanced")
            {
                part.Expanded += (_, _) => advancedOpen = true;
                part.Collapsed += (_, _) => advancedOpen = false;
            }

            body.Children.Add(part);
        }

        if (type != "sampler") body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { HearButton() } });   // a sampler has it in its bar
        return true;
    }

    /// <summary>What is said before a plain synth becomes one with sections; the web says the same (<c>web/lib/synth-sections.mjs</c>).</summary>
    /// <param name="node">The synth.</param>
    /// <returns>The text.</returns>
    internal static string SectionsQuestion(BlockNode node) => string.Join("\n\n", SynthSectionEdits.Question(node));

    private void AskForSections(BlockNode node)
    {
        if (!StudioMessage.Confirm(this, "Make it a synth with sections", SectionsQuestion(node), "Make it", "Cancel")) return;
        if (song.EditSong((text, context) => SynthSectionEdits.Make(text, context, block), $"{block} has sections now. Undo brings the plain synth back.") is not null) Refresh();
    }

    // ‹ sound › and the list: every step writes its values as one change
    private StackPanel Sounds(Func<string, string> current)
    {
        IReadOnlyList<InstrumentSound> sounds = InstrumentPanel.AllSounds();
        string? now = InstrumentPanel.SoundOf(sounds, current);
        void Use(InstrumentSound? sound)
        {
            if (sound is not null && sound.Name != now) song.SetParameters(block, sound.Values);
        }

        ComboBox list = new()
        {
            MinWidth = 150,
            ItemsSource = sounds.Select(s => s.Name).ToList(),
            SelectedItem = now,
            ToolTip = now is null ? "The values are none of the sounds of the list" : null,
        };
        AutomationProperties.SetName(list, "Sound");
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is string name) Dispatcher.BeginInvoke(new Action(() => Use(sounds.First(s => s.Name == name))));   // the window is drawn again by the change
        };
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        row.Children.Add(Act("‹", "Previous sound", () => Use(InstrumentPanel.Next(sounds, now, -1))));
        Grid shown = new() { Margin = new Thickness(0, 0, 6, 0), Children = { list } };
        if (now is null)
        {
            // a list that is not typed in shows no text of its own, so the words lie over it
            TextBlock own = new() { Text = "Own sound", Margin = new Thickness(9, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            own.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            shown.Children.Add(own);
        }

        row.Children.Add(shown);
        row.Children.Add(Act("›", "Next sound", () => Use(InstrumentPanel.Next(sounds, now, 1))));
        Button keep = Act("Save as…", "Keeps these values as a sound of your own, on this computer and not in the song", () => { });
        keep.Click += (_, _) =>
        {
            TextBox name = new() { Text = now is null ? "My sound" : now + " 2", MinWidth = 160, MaxLength = InstrumentPanel.LongestName, Padding = new Thickness(4, 2, 4, 2) };
            AutomationProperties.SetName(name, "Name of the sound");
            ControlMenu.Ask(name, keep, null, typed =>
            {
                if (InstrumentPanel.Keep(typed, current) is { } why) return why;
                Dispatcher.BeginInvoke(new Action(Refresh));
                return null;
            });
        };
        row.Children.Add(keep);
        foreach (Button b in row.Children.OfType<Button>()) b.Margin = new Thickness(0, 0, 6, 0);   // as high as the list between them
        return row;
    }

    private FrameworkElement PlainControl(BlockNode node, TemplateParameterSpec p, string value)
    {
        string name = p.Name, label = p.Label.Length > 0 ? p.Label : name;
        bool curve = AutomationModel.IsAutomation(CurveCalls.Canonical(value));
        if (!curve && p.Min is { } min && p.Max is { } max && max > min && CurveTargets.PlainNumber(value, p.Unit) is { } number)
        {
            string unit = p.Unit ?? string.Empty;
            int decimals = EffectPanels.Decimals(type, name, unit, min, p.Step);
            OptionLimits limits = OptionLimits.Of(type, p);
            Knob knob = new(label, Math.Clamp(number, min, max), min, max, unit, decimals, min > 0 && max / min >= 50) { ToolTip = p.Documentation, Tint = song.GroupColours.OfBlock(block) };
            AutomationProperties.SetName(knob, label);
            knob.Previewed += v => FuseChainHost.Preview(block, name, EffectPanels.ValidWritten(limits, v, decimals));
            knob.Committed += v => song.SetParameter(block, name, EffectPanels.ValidWritten(limits, v, decimals));
            knob.Cancelled += () => KnobTape.Cancel(block, name);
            double? standard = CurveTargets.PlainNumber(p.Default, p.Unit);
            ControlMenu.Attach(knob, () => new ControlFacts(label, () => knob.Text, () => knob.Value, v => song.SetParameter(block, name, EffectPanels.ValidWritten(limits, v, decimals)))
            {
                Unit = unit,
                Min = min,
                Max = max,
                Default = standard,
                Song = song,
                Block = block,
                Parameter = name,
            });
            SongLearn.For(song, block)?.Invoke(knob, name);
            return knob;
        }

        StackPanel cell = new() { Margin = new Thickness(6, 0, 12, 8), MinWidth = 90 };
        TextBlock text = new() { Text = label, FontSize = 11, Margin = new Thickness(0, 0, 0, 2) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        cell.Children.Add(text);
        if (curve)
        {
            Button edit = Act("Edit curve…", label + " follows a curve", () => song.EditAutomation(block, name));
            cell.Children.Add(edit);
            return cell;
        }

        string plain = value.Trim().Trim('"');
        if (p.Options is { Count: > 1 } options)
        {
            if (name == "wave" && Shapes(options) is { } shapes)
            {
                int at = options.ToList().IndexOf(plain);
                WaveSelectControl wave = new() { Shapes = shapes, Index = Math.Max(0, at), Accent = Own, ToolTip = p.Documentation, Opacity = at < 0 ? 0.45 : 1 };
                AutomationProperties.SetName(wave, label);
                wave.Changed += i => Dispatcher.BeginInvoke(new Action(() => song.SetParameter(block, name, options[i])));
                SongLearn.For(song, block)?.Invoke(wave, name, (_, text) => wave.Index = Math.Max(0, options.ToList().IndexOf(text)));
                cell.Children.Add(wave);
                return cell;
            }

            ComboBox choice = new() { ItemsSource = options, SelectedItem = plain, ToolTip = p.Documentation };
            AutomationProperties.SetName(choice, label);
            choice.SelectionChanged += (_, _) =>
            {
                if (choice.SelectedItem is string next && next != plain) Dispatcher.BeginInvoke(new Action(() => song.SetParameter(block, name, next)));
            };
            cell.Children.Add(choice);
            return cell;
        }

        if (p.Kind == "file")
        {
            // the file of a sampler: its name, and a button that opens the choice of a file
            TextBlock shownName = new()
            {
                Text = plain.Length > 0 ? plain : "No file yet",
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 260,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = plain
            };
            shownName.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            cell.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { shownName, Act("Choose…", "Choose the sound that it plays",
                () => _ = song.BrowseFileAsync(block, name, p.Accept, this)) }
            });
            return cell;
        }

        TextBox box = new() { Text = value, ToolTip = p.Documentation };
        AutomationProperties.SetName(box, label);
        bool sent = false;
        void Commit()
        {
            string next = box.Text.Trim();
            if (sent || next == value.Trim()) return;
            sent = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (next.Length > 0) song.SetParameter(block, name, next);
                else song.RemoveParameter(block, name);
            }));
        }

        box.LostKeyboardFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            Commit();
            e.Handled = true;
        };
        cell.Children.Add(box);
        return cell;
    }

    /// <summary>How wide a time is in the drawing of the envelope: 1 ms to 10 s on a log scale, as the faders.</summary>
    /// <param name="ms">The time.</param>
    /// <returns>The width.</returns>
    internal static double EnvelopeWidth(double ms) => 4 + (80 * Math.Clamp(Math.Log10(Math.Max(ms, 1)) / 4, 0, 1));

    /// <summary>The time of a width in that drawing, in whole milliseconds: the other way round of <see cref="EnvelopeWidth"/>.</summary>
    /// <param name="width">The width.</param>
    /// <returns>The time.</returns>
    internal static double EnvelopeTime(double width) => Math.Round(Math.Pow(10, Math.Clamp((width - 4) / 80, 0, 1) * 4));

    // attack, decay, sustain and release as a line with three points to drag; null when one of them is no plain number
    private Border? Envelope(Func<string, string> current)
    {
        double? Of(string name, string unit) => CurveTargets.PlainNumber(current(name), unit);
        if (Of("attack", "ms") is not { } attack || Of("decay", "ms") is not { } decay || Of("sustain", string.Empty) is not { } sustain || Of("release", "ms") is not { } release) return null;
        const double width = 330, height = 110, hold = 60;
        Color own = Own;
        Polyline line = new() { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, Stroke = StudioMaterials.Solid(own) };
        Polygon under = new() { Fill = StudioMaterials.Solid(Color.FromArgb(0x30, own.R, own.G, own.B)), IsHitTestVisible = false };
        Canvas canvas = new() { Width = width, Height = height };
        Brush grid = StudioMaterials.Solid(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
        for (int i = 0; i <= 4; i++)
        {
            double y = 4 + (i * (height - 8) / 4);
            canvas.Children.Add(new Line { X1 = 0, X2 = width, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 1, SnapsToDevicePixels = true, IsHitTestVisible = false });
        }

        canvas.Children.Add(under);
        canvas.Children.Add(line);
        AutomationProperties.SetName(canvas, "Envelope");
        double a = 0, d = 0, s = 0;
        List<(Ellipse Dot, Func<Point> Place)> dots = [];
        void Draw()
        {
            double level = height - 4 - (Math.Clamp(sustain, 0, 100) / 100 * (height - 8));
            a = EnvelopeWidth(attack);
            d = a + EnvelopeWidth(decay);
            s = d + hold;
            line.Points = [new Point(0, height - 4), new Point(a, 4), new Point(d, level), new Point(s, level), new Point(s + EnvelopeWidth(release), height - 4)];
            under.Points = line.Points.Clone();
            foreach ((Ellipse dot, Func<Point> place) in dots)
            {
                Point at = place();
                Canvas.SetLeft(dot, at.X - 5);
                Canvas.SetTop(dot, at.Y - 5);
            }
        }

        void Handle(string tip, int index, Action<Point> move, Func<IReadOnlyList<(string Name, string Value)>> values)
        {
            Ellipse dot = new() { Width = 10, Height = 10, Cursor = System.Windows.Input.Cursors.SizeAll, ToolTip = tip };
            dot.Fill = StudioMaterials.Solid(own);
            bool moved = false;
            dot.MouseLeftButtonDown += (_, e) =>
            {
                if (song.IsReadOnly) return;
                moved = false;
                dot.CaptureMouse();
                e.Handled = true;
            };
            dot.MouseMove += (_, e) =>
            {
                if (!dot.IsMouseCaptured) return;
                moved = true;
                move(e.GetPosition(canvas));
                Draw();
                foreach ((string name, string value) in values()) FuseChainHost.Preview(block, name, value);
            };
            dot.MouseLeftButtonUp += (_, e) =>
            {
                if (!dot.IsMouseCaptured) return;
                dot.ReleaseMouseCapture();
                e.Handled = true;
                if (moved) song.SetParameters(block, values());   // one step of Undo for a drag; the window is drawn again from the song
            };
            dots.Add((dot, () => line.Points[index]));
            canvas.Children.Add(dot);
        }

        static string Ms(double v) => v.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms";
        double Within(string name, double v) =>
            song.Spec.Templates[type].ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? p) ? Math.Clamp(v, p.Min ?? double.MinValue, p.Max ?? double.MaxValue) : v;
        Handle("Attack", 1, at => attack = Within("attack", EnvelopeTime(at.X)), () => [("attack", Ms(attack))]);
        Handle(
            "Decay and sustain",
            2,
            at =>
            {
                decay = Within("decay", EnvelopeTime(at.X - a));
                sustain = Within("sustain", Math.Round(Math.Clamp((height - 4 - at.Y) / (height - 8), 0, 1) * 100));
            },
            () => [("decay", Ms(decay)), ("sustain", sustain.ToString("0", System.Globalization.CultureInfo.InvariantCulture))]);
        Handle("Release", 4, at => release = Within("release", EnvelopeTime(at.X - s)), () => [("release", Ms(release))]);
        Draw();
        return new Border
        {
            Child = canvas,
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x10)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }
}
