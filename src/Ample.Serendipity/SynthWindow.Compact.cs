using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>The window of a synth without sections: as small as its controls, in the colour of its block, with a few keys to try the sound.</summary>
public sealed partial class SynthWindow
{
    /// <summary>The width of what stands in the small window.</summary>
    internal const double CompactWidth = 664;

    private const double Between = 12, EnvelopeCard = 380, SoundCard = CompactWidth - Between - EnvelopeCard;
    private readonly KeysSurface keys = new() { Height = 64, Focusable = false };
    private readonly Border keysRow = new() { Padding = new Thickness(12, 8, 12, 10), BorderThickness = new Thickness(0, 1, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Border strip = new();
    private bool? compact;
    private int strikes;
    private int? sounding;
    private bool waited;   // the sound of the block did not come (the keys play a sound set): the next key does not wait for it
    private IDisposable? sound;   // the live sound of the chosen block, while the window is open

    /// <summary>Gets or sets what plays the keys; the router of the Studio, as the Keyboard panel (a test listens here).</summary>
    internal Action<LiveMidiMessage> Hear { get; set; } = message => LiveMidi.Router.Hear(message);

    /// <summary>Gets the keys (a test).</summary>
    internal KeysSurface Keys => keys;

    /// <summary>The colour of the block in the rack and on the board, else that of the theme.</summary>
    private Color Own => song.GroupColours.OfBlock(block) ?? Skin.ThemeAccent(this);

    private void MakeKeys()
    {
        keys.SetRange(48, 72);   // two octaves
        AutomationProperties.SetName(keys, "Keys of " + block);
        keys.Pressed += (pitch, fraction) => Press(pitch, VirtualKeys.VelocityAt(fraction));
        keys.Released += LetGo;
        keysRow.Child = keys;
        keysRow.SetResourceReference(Border.BorderBrushProperty, "Line");
        Loaded += (_, _) => sound ??= LiveMidi.Want();   // read before the first key, so that one sounds too
        Closed += (_, _) =>
        {
            keys.ReleaseHeld();
            sound?.Dispose();
        };
    }

    // small for a synth without sections; the size of before when it gets them
    private void UseSize(bool small)
    {
        if (compact == small) return;
        bool first = compact is null;
        compact = small;
        strip.Visibility = small ? Visibility.Collapsed : Visibility.Visible;   // its buttons are for sections
        keysRow.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
        body.Width = small ? CompactWidth : double.NaN;
        body.Margin = new Thickness(0, small ? 12 : 0, 0, 0);
        if (small)
        {
            MaxHeight = SystemParameters.WorkArea.Height;
            SizeToContent = SizeToContent.WidthAndHeight;
        }
        else if (!first)
        {
            SizeToContent = SizeToContent.Manual;
            MaxHeight = double.PositiveInfinity;
            Width = 1180;
            Height = 820;
        }
    }

    private void AddCompact(BlockNode node, IReadOnlyList<(string Group, IReadOnlyList<TemplateParameterSpec> Parameters)> groups, Func<string, string> current)
    {
        keys.Resources["Accent"] = StudioMaterials.Solid(Own);   // a key that is held lights in the colour of the block
        keys.InvalidateVisual();
        body.Children.Add(Head(current));
        Border line = new() { Height = 2, Background = StudioMaterials.Solid(Own), Margin = new Thickness(0, 0, 0, Between), CornerRadius = new CornerRadius(1) };
        body.Children.Add(line);
        WrapPanel Controls(string group)
        {
            WrapPanel row = new();
            foreach (TemplateParameterSpec p in groups.FirstOrDefault(g => g.Group == group).Parameters ?? []) row.Children.Add(PlainControl(node, p, current(p.Name)));
            return row;
        }

        Border sound = Card("Sound", SoundCard, Controls("sound")), envelope = Card("Envelope", EnvelopeCard, Envelope(current), Controls("envelope"));
        envelope.Margin = new Thickness(Between, 0, 0, 0);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, Between), Children = { sound, envelope } });

        int written = (groups.FirstOrDefault(g => g.Group == "advanced").Parameters ?? []).Count(p => node.Parameters.Any(w => w.Name == p.Name));
        Expander advanced = new() { Header = written > 0 ? $"Advanced ({written} set)" : "Advanced", IsExpanded = advancedOpen, Content = Controls("advanced") };
        advanced.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(advanced, "Advanced");
        advanced.Expanded += (_, _) => advancedOpen = true;
        advanced.Collapsed += (_, _) => advancedOpen = false;
        DockPanel foot = new() { Margin = new Thickness(0, 0, 0, 4) };
        if (SynthSectionEdits.Can(node))
        {
            Button sections = Act("Add sections…", "Gives this synth more oscillators and filters. It keeps about the same sound", () => AskForSections(node));
            sections.Margin = default;
            sections.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(sections, Dock.Right);
            foot.Children.Add(sections);
        }

        foot.Children.Add(advanced);
        body.Children.Add(foot);
    }

    // the name in the colour of the block, the sounds, Play, and the rest in a menu
    private DockPanel Head(Func<string, string> current)
    {
        Ellipse dot = new() { Width = 10, Height = 10, Fill = StudioMaterials.Solid(Own), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        TextBlock name = new()
        {
            Text = block,
            ToolTip = block,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Button play = HearButton();
        play.Margin = new Thickness(0, 0, 6, 0);
        Button more = Act("⋯", "Undo and Redo", () => { });
        AutomationProperties.SetName(more, "More");
        more.Margin = default;
        more.Click += (_, _) =>
        {
            ContextMenu menu = new() { PlacementTarget = more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach ((string header, string command, Action run) in new (string, string, Action)[] { ("Undo", "undo", song.Undo), ("Redo", "redo", song.Redo) })
            {
                MenuItem item = new() { Header = header, InputGestureText = KeyMap.Now(command) ?? string.Empty };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        };
        StackPanel sounds = Sounds(current);
        sounds.Margin = new Thickness(12, 0, 0, 0);
        StackPanel right = new() { Orientation = Orientation.Horizontal, Children = { sounds, play, more } };
        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(right, Dock.Right);
        DockPanel.SetDock(dot, Dock.Left);
        head.Children.Add(right);
        head.Children.Add(dot);
        head.Children.Add(name);
        return head;
    }

    private static Border Card(string title, double width, params UIElement?[] parts)
    {
        TextBlock head = new() { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
        head.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        StackPanel inside = new() { Children = { head } };
        foreach (UIElement part in parts.OfType<UIElement>()) inside.Children.Add(part);
        Border card = new() { Width = width, Child = inside, Padding = new Thickness(11, 9, 11, 4), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetName(card, title);
        return card;
    }

    /// <summary>Plays a key, as a press on the keys does.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    internal void Press(int pitch, int velocity)
    {
        int strike = ++strikes;
        keys.Light(pitch, true);
        sound ??= LiveMidi.Want();   // with MIDI in off nobody had asked for a sound: the keys were silent
        if (song.ChosenBlock == block && (!LiveMidi.Answers || waited || LiveMidi.Router.MelodyBlock == block))
        {
            Sound(pitch, velocity);
            return;
        }

        // the keys play the chosen block: choose this one, and wait until its sound is the one that plays
        if (song.ChosenBlock != block) song.SelectBlock(block);
        int tries = 120;
        DispatcherTimer wait = UiTurn.Rest(TimeSpan.FromMilliseconds(25));
        wait.Tick += (_, _) =>
        {
            if (strike == strikes && LiveMidi.Router.MelodyBlock != block && --tries > 0) return;
            wait.Stop();
            waited |= tries <= 0;
            if (strike == strikes) Sound(pitch, velocity);
        };
        wait.Start();
    }

    private void Sound(int pitch, int velocity)
    {
        sounding = pitch;
        Hear(new LiveMidiMessage(LivePorts.Screen, LiveMidiKind.NoteOn, 1, pitch, velocity, Stopwatch.GetTimestamp()));
    }

    /// <summary>Lets go of a key.</summary>
    /// <param name="pitch">The pitch.</param>
    internal void LetGo(int pitch)
    {
        strikes++;   // one that still waits for its sound does not come any more
        keys.Light(pitch, false);
        if (sounding != pitch) return;
        sounding = null;
        Hear(new LiveMidiMessage(LivePorts.Screen, LiveMidiKind.NoteOff, 1, pitch, 0, Stopwatch.GetTimestamp()));
    }
}
