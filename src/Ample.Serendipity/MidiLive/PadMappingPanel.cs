using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Audio.Live;
using Ample.Language;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.MidiLive;

/// <summary>What became of a sound file for a pad.</summary>
/// <param name="Error">Why it did not work, or null.</param>
/// <param name="Name">The name of the sound.</param>
/// <param name="Pitch">The note that plays it.</param>
/// <param name="Kit">The name the pads of its kit are kept under.</param>
/// <param name="Seconds">How long it is.</param>
/// <param name="Undo">Takes the change of the song back; false when the song changed since.</param>
public sealed record PadSoundMade(string? Error, string Name, int Pitch, string Kit, double Seconds, Func<bool> Undo)
{
    /// <summary>It did not work.</summary>
    /// <param name="why">Why.</param>
    /// <returns>The answer.</returns>
    public static PadSoundMade Refused(string why) => new(why, string.Empty, 0, string.Empty, 0, () => false);
}

/// <summary>What the pad mapping needs of the Studio.</summary>
public sealed record PadMappingHost
{
    /// <summary>Gets the ports.</summary>
    public required MidiPorts Ports { get; init; }

    /// <summary>Gets the choices; the panel changes them and calls <see cref="Changed"/>.</summary>
    public required MidiSettings Settings { get; init; }

    /// <summary>Gets what saves the choices and uses them.</summary>
    public required Action Changed { get; init; }

    /// <summary>Gets the kit the pads play: its block (null for the General MIDI kit) and the name its pads are kept under.</summary>
    public required Func<(BlockNode? Block, string Key)> Kit { get; init; }

    /// <summary>Gets what gives the voice of every key of a drum-voice block, or null when it is not known.</summary>
    public Func<BlockNode, DrumKeys?> Keys { get; init; } = _ => null;

    /// <summary>Gets what plays a drum of the kit, by its note.</summary>
    public Action<int> Listen { get; init; } = _ => { };

    /// <summary>Gets what asks for a sound file, or null when the person chose none.</summary>
    public Func<string?> AskSound { get; init; } = () => null;

    /// <summary>Gets what brings a sound file into the project and the drums block of the song: the file, and the note of the sound that goes for it, or null. Null: no sound files.</summary>
    public Func<string, int?, Task<PadSoundMade>>? UseSound { get; init; }

    /// <summary>Gets whether the file of a sound is there; a pad whose file is gone says so.</summary>
    public Func<PadSound, bool> HasSound { get; init; } = _ => true;

    /// <summary>Gets what takes the sound of a note out of the song.</summary>
    public Func<int, PadSoundMade>? RemoveSound { get; init; }

    /// <summary>Gets what asks for a file to read, or null when the person chose none.</summary>
    public Func<string?> AskOpen { get; init; } = () => null;

    /// <summary>Gets what asks where a file is written, or null.</summary>
    public Func<string?> AskSave { get; init; } = () => null;

    /// <summary>Gets what asks a yes or no question.</summary>
    public Func<string, string, bool> Confirm { get; init; } = (_, _) => true;
}

/// <summary>
/// View > MIDI panels > Pad Mapping (the design contract of M25, section 8): the pads as they lie on the device, and the drums of the kit. A pad has a place, a drum, and, for the
/// chosen one, a note.
/// </summary>
public sealed class PadMappingPanel : UserControl, IStudioPanel
{
    /// <summary>What the line says before a pad was chosen or hit.</summary>
    internal const string Hint = "Click a pad, then a drum.";

    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);
    private static readonly PadLayout[] Layouts = [PadLayout.LaunchkeyMini37, PadLayout.Generic];
    private readonly PadMappingHost host;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TextBlock kitName = NeonParts.Label(string.Empty, "Text", 12, bold: true);
    private readonly ComboBox layouts = new() { MinWidth = 150, MinHeight = 22, Margin = new Thickness(12, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl place = new() { Focusable = false };
    private readonly ComboBox families = new() { MinWidth = 110, MinHeight = 22, Margin = new Thickness(0, 0, 8, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly WrapPanel drums = new();
    private readonly WrapPanel others = new();
    private readonly SectionHead othersHead;
    private readonly Controls.PathTextBlock line = NeonParts.PathLabel(string.Empty, "Muted", 11);
    private readonly InlineMessage message = new();
    private readonly List<ToggleButton> chips = [];
    private readonly int[] down = new int[128];   // how hard each note is down now; written on the threads of the drivers
    private readonly int[] seen = new int[128];   // a stroke that was shorter than a look
    private readonly HashSet<int> other = [];     // notes that were hit and are on no pad
    private PadGrid pads;
    private KitVoice? waiting;     // a drum that waits for a pad
    private int learning = -1;     // a pad that waits for the note of a hit
    private int last = -1;         // the pad that was hit last: only shown, the choice is a click
    private int elsewhere;         // the channel of a note that was no drum pad; written on the threads of the drivers
    private volatile bool letGo;   // a device went away: nothing is down any more
    private readonly TextBlock noPads = NeonParts.Label("No pads connected", "Muted", 11);
    private readonly TextBlock noKey = NeonParts.Label(string.Empty, "Warning", 12);   // the voices that no key plays
    private (BlockNode Block, DrumKeys? Keys, VoiceLooks? Looks)? known;   // of the block that is shown: a song that changed has other blocks
    private bool used;             // a pad was chosen or hit: the hint is not needed any more
    private bool filling;
    private bool adding;           // a sound file is on its way into the project
    private bool listening;

    /// <summary>Initializes a new instance of the <see cref="PadMappingPanel"/> class.</summary>
    /// <param name="host">The Studio.</param>
    public PadMappingPanel(PadMappingHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        PanelLook.Of(this, "Pad Mapping");
        (MinWidth, MinHeight) = (320, 140);
        AutomationProperties.SetName(layouts, "Pads");
        foreach (PadLayout l in Layouts) layouts.Items.Add(l.Name);
        layouts.SelectedIndex = host.Ports.InputNames.Any(n => LaunchkeyProtocol.PortOf(n) is not null) ? 0 : 1;
        layouts.SelectionChanged += (_, _) => MakeGrid();
        AutomationProperties.SetName(families, "Family");
        families.SelectionChanged += (_, _) =>
        {
            if (!filling) FillDrums();
        };
        Button presets = NeonParts.Small("Presets ▾", "Presets", "Save the pads of this kit, or load them");
        presets.Click += (_, _) => Menu(presets, ("Save preset…", Save), ("Load preset…", Load));
        Button reset = NeonParts.Small("Reset pads", "Reset pads", "Every pad plays the drum of its own note");
        reset.Click += (_, _) => ResetAll();
        othersHead = new SectionHead("Other pads", others) { Visibility = Visibility.Collapsed };

        // beside the kit, so they are on the screen however wide the panel is; under it when there is no room
        WrapPanel bar = new() { Margin = new Thickness(0, 4, 0, 0) };
        StackPanel acts = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 4) };
        acts.Children.Add(presets);
        acts.Children.Add(reset);
        kitName.Margin = new Thickness(0, 0, 0, 4);
        bar.Children.Add(kitName);
        bar.Children.Add(layouts);
        (noPads.Margin, noPads.VerticalAlignment) = (new Thickness(12, 0, 0, 4), VerticalAlignment.Center);
        bar.Children.Add(noPads);
        bar.Children.Add(acts);
        StackPanel body = new() { Margin = new Thickness(8, 0, 8, 8) };
        DockPanel choice = new() { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(families, Dock.Left);
        choice.Children.Add(families);
        choice.Children.Add(drums);
        (line.TextWrapping, line.TextTrimming, line.MinHeight) = (TextWrapping.Wrap, TextTrimming.None, 16);
        (noKey.TextWrapping, noKey.TextTrimming, noKey.Visibility) = (TextWrapping.Wrap, TextTrimming.None, Visibility.Collapsed);
        AutomationProperties.SetName(noKey, "Voices without a key");
        AutomationProperties.SetAutomationId(line, "PadMappingLine");
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        // what is said comes under everything that is clicked: a message above it moved the drums away under the mouse, when it came and when it went
        foreach (UIElement part in new UIElement[] { bar, noKey, place, line, choice, othersHead, message }) body.Children.Add(part);
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        PreviewKeyDown += Keyed;
        timer.Tick += (_, _) => ShowHits();
        pads = new PadGrid(Layouts[0]);
        MakeGrid();
    }

    /// <summary>Gets the pads as they are shown.</summary>
    public PadGrid Pads => pads;

    /// <summary>Gets the line under the pads.</summary>
    public string Line => line.Text;

    /// <summary>Gets what was said last (the message with Undo).</summary>
    public string Said => message.Text;

    /// <inheritdoc/>
    public void Opened()
    {
        if (listening) return;
        listening = true;
        host.Ports.Received += Heard;
        host.Ports.Closed += PortGone;
        host.Ports.Changed += PortsChanged;
        Build();
        timer.Start();
    }

    /// <inheritdoc/>
    public void Closed()
    {
        if (!listening) return;
        listening = false;
        timer.Stop();
        host.Ports.Received -= Heard;
        host.Ports.Closed -= PortGone;
        host.Ports.Changed -= PortsChanged;
        learning = -1;
        Wait(null);
    }

    /// <summary>Draws the panel again (another kit, another song).</summary>
    public void Build()
    {
        (BlockNode? block, _) = host.Kit();
        bool beside = PadSoundEdits.IsOwnOnly(block);
        kitName.Text = beside ? "General MIDI kit + " + block!.Name : block?.Name ?? "General MIDI kit";
        kitName.ToolTip = block is null ? "No drums in this song. The pads play the General MIDI kit." : $"{block.Name} ({block.Type})";
        known = null;   // a kit can take its voices from another block, which changed
        noKey.Text = DrumWords.NoKey(KeysOf(block));
        noKey.Visibility = noKey.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        filling = true;
        try
        {
            string? was = families.SelectedItem as string;
            families.Items.Clear();
            foreach (string family in KitPads.Of(block, KeysOf(block)).Select(v => KitPads.FamilyOf(v.Pitch)).Distinct().OrderBy(f => Array.IndexOf(KitPads.Families, f))) families.Items.Add(family);
            families.SelectedItem = was is not null && families.Items.Contains(was) ? was : families.Items[0];
            // the eleven voices of a kit are read at once; the 47 drums of General MIDI are not
            families.Visibility = KitPads.Of(block, KeysOf(block)).Count > 16 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            filling = false;
        }

        FillDrums();
        ShowFaces();
        ShowPorts();
    }

    private DrumKeys? KeysOf(BlockNode? block) => KnownOf(block).Keys;

    private (DrumKeys? Keys, VoiceLooks? Looks) KnownOf(BlockNode? block)
    {
        if (block?.Type != "drum-voice") return (null, null);
        if (known is not { } had || !ReferenceEquals(had.Block, block))
        {
            DrumKeys? keys = host.Keys(block);
            known = had = (block, keys, keys is null ? null : new VoiceLooks(keys));
        }

        return (had.Keys, had.Looks);
    }

    // not on a driver's thread, but not on the window's either
    private void PortGone(string port) => letGo = true;

    private void PortsChanged() => Dispatcher.BeginInvoke(ShowPorts);

    private void ShowPorts() =>
        noPads.Visibility = host.Ports.Ports.Any(p => p.Role == MidiPortRole.Keyboard && host.Ports.IsOpen(p.Name)) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>What a hit does, on the window's thread: it lights, and a drum or a pad that waits takes it.</summary>
    /// <param name="note">The note.</param>
    /// <param name="velocity">1 to 127.</param>
    internal void Hit(int note, int velocity)
    {
        int pad = pads.Layout.PadOf(note);
        used = true;
        if (learning >= 0)
        {
            Learn(learning, note);
            return;
        }

        if (pad < 0)
        {
            if (other.Count < 32 && other.Add(note)) ShowOthers();
        }

        last = pad;
        if (waiting is { } voice)
        {
            Wait(null);
            Give(note, voice.Pitch, voice.Name);
            return;
        }

        Say(note, velocity);   // the choice stays: who plays while mapping gives no drum to the pad that was hit last
    }

    private static void Menu(FrameworkElement at, params (string Text, Action Act)[] acts)
    {
        ContextMenu menu = new() { PlacementTarget = at, Placement = PlacementMode.Bottom };
        foreach ((string text, Action act) in acts)
        {
            MenuItem item = new() { Header = text };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }

        ThingMenu.Open(menu, "plain");
    }

    private static string NoteName(int note) => $"{VirtualKeys.PitchName(note)} ({note.ToString(CultureInfo.InvariantCulture)})";

    // on the thread of a driver: nothing but a number is written
    private void Heard(LiveMidiMessage m)
    {
        if (m.Number is < 0 or > 127) return;
        if (m.Channel != InputRouter.PadChannel)
        {
            if (m is { Kind: LiveMidiKind.NoteOn, Channel: > 0 }) Volatile.Write(ref elsewhere, m.Channel);
            return;
        }

        switch (m.Kind)
        {
            case LiveMidiKind.NoteOn:
                Volatile.Write(ref down[m.Number], m.Value);
                Volatile.Write(ref seen[m.Number], m.Value);
                break;
            case LiveMidiKind.PolyPressure:
                if (Volatile.Read(ref down[m.Number]) > 0) Volatile.Write(ref down[m.Number], Math.Max(1, m.Value));
                break;
            case LiveMidiKind.NoteOff:
                Volatile.Write(ref down[m.Number], 0);
                break;
        }
    }

    private void ShowHits()
    {
        if (letGo)
        {
            letGo = false;
            Array.Clear(down);
            Array.Clear(seen);
        }

        if (Interlocked.Exchange(ref elsewhere, 0) is > 0 and var channel && (waiting is not null || learning >= 0))
        {
            line.Text = $"This pad sends on channel {channel.ToString(CultureInfo.InvariantCulture)}. Drum pads are channel 10; change it on the device.";
        }

        for (int note = 0; note < 128; note++)
        {
            int hit = Interlocked.Exchange(ref seen[note], 0), now = Volatile.Read(ref down[note]);
            int pad = pads.Layout.PadOf(note);
            if (hit > 0)
            {
                Hit(note, hit);
                if (pads.Layout.PadOf(note) is >= 0 and var place) pads.Hit(place, hit);   // asked again: the hit can have moved the pad
            }
            else if (pad >= 0 && pads.LitOf(pad) != now)
            {
                if (now == 0) pads.Release(pad);
                else pads.Press(pad, now);
                if (now > 0 && last == pad) line.Text = $"Pad {pad + 1}: pressure {now}";
            }
        }
    }

    private void MakeGrid()
    {
        PadLayout layout = Layouts[Math.Max(0, layouts.SelectedIndex)];
        if (host.Settings.PadNotes.GetValueOrDefault(layout.Id) is { Count: 16 } own) layout = layout with { Notes = own };
        pads = new PadGrid(layout) { HorizontalAlignment = HorizontalAlignment.Left, Grows = true };
        pads.Picked += Picked;
        pads.Walked += pad =>
        {
            used = true;
            if (waiting is null && learning < 0) Say(pads.Layout.Notes[pad], null);
        };
        pads.Dropped += (pad, what) =>
        {
            if (int.TryParse(what, NumberStyles.None, CultureInfo.InvariantCulture, out int pitch) && pitch <= 127) Give(pads.Layout.Notes[pad], pitch, NameOf(pitch));
        };
        pads.MenuFor = MenuOf;
        if (host.UseSound is not null) pads.FileDropped = FilesDropped;
        place.Content = pads;
        learning = -1;
        if (waiting is null) line.Text = Rest;
        Build();
    }

    private string Rest => used ? string.Empty : Hint;

    private string NameOf(int pitch)
    {
        BlockNode? block = host.Kit().Block;
        return PadSoundEdits.Of(block).FirstOrDefault(s => s.Pitch == pitch) is { } own && !host.HasSound(own) ? KitPads.Missing : KitPads.NameOf(block, pitch, KeysOf(block));
    }

    private int DrumOf(int note) => host.Settings.PadsOf(host.Kit().Key).GetValueOrDefault(note, note);

    private void ShowFaces()
    {
        IReadOnlyDictionary<int, int> given = host.Settings.PadsOf(host.Kit().Key);
        IReadOnlyDictionary<int, PadColour> colours = host.Settings.ColoursOf(host.Kit().Key);
        VoiceLooks? looks = KnownOf(host.Kit().Block).Looks;   // the colours of the pads of the device
        HashSet<string> names = [.. KitPads.Of(host.Kit().Block, KeysOf(host.Kit().Block)).Select(v => v.Name)];
        for (int pad = 0; pad < pads.Layout.Notes.Count; pad++)
        {
            int note = pads.Layout.Notes[pad];
            string drum = NameOf(given.GetValueOrDefault(note, note));
            PadFaceState state = pad == learning ? PadFaceState.Waiting : names.Contains(drum) ? PadFaceState.Assigned : PadFaceState.Silent;
            pads.SetFace(pad, new PadFace(
                pad == learning ? "Hit a pad" : drum,
                state,
                colours.GetValueOrDefault(note)?.Rgb ?? looks?.Of(given.GetValueOrDefault(note, note)).Rgb ?? KitPads.ColourOf(given.GetValueOrDefault(note, note)),
                given.ContainsKey(note),
                $"Pad {pad + 1}: {drum}, note {NoteName(note)}"));
        }

        ShowOthers();
    }

    private void ShowOthers()
    {
        others.Children.Clear();
        foreach (int note in other.Where(n => pads.Layout.PadOf(n) < 0).Order())
        {
            Button pad = NeonParts.Small($"{NoteName(note)}: {NameOf(DrumOf(note))}", "Other pad " + NoteName(note), "A pad that is not in this layout");
            pad.Click += (_, _) => Hit(note, 100);
            others.Children.Add(pad);
        }

        othersHead.Visibility = others.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FillDrums()
    {
        drums.Children.Clear();
        chips.Clear();
        IReadOnlyList<KitVoice> all = KitPads.Of(host.Kit().Block, KeysOf(host.Kit().Block));
        bool byFamily = families.Visibility == Visibility.Visible;
        foreach (KitVoice voice in all.Where(v => !byFamily || KitPads.FamilyOf(v.Pitch) == families.SelectedItem as string))
        {
            ToggleButton chip = new() { Content = voice.Name, Tag = voice, Padding = new Thickness(7, 1, 7, 1), MinHeight = 22, Margin = new Thickness(0, 0, 4, 4) };
            chip.ToolTip = "Click it, then a pad; or drag it on a pad";
            AutomationProperties.SetName(chip, "Drum " + voice.Name);
            chip.Click += (_, _) => DrumClicked(chip, voice);
            chip.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || !chip.IsMouseCaptured || !IsDrag(chip.RenderSize, e.GetPosition(chip))) return;
                Wait(null);
                DataObject drum = new(PadGrid.DropFormat, voice.Pitch.ToString(CultureInfo.InvariantCulture));
                if (DragDrop.DoDragDrop(chip, drum, DragDropEffects.Copy) == DragDropEffects.None) line.Text = $"{voice.Name} was not dropped on a pad.";
            };
            chips.Add(chip);
            drums.Children.Add(chip);
        }
    }

    /// <summary>Whether a drum that is held is dragged: only once the mouse left it. A hand moves a little in a click, and that stays a click.</summary>
    /// <param name="chip">The size of the drum on the screen.</param>
    /// <param name="at">Where the mouse is, from its corner.</param>
    /// <returns>True for a drag.</returns>
    internal static bool IsDrag(Size chip, Point at)
    {
        double x = SystemParameters.MinimumHorizontalDragDistance, y = SystemParameters.MinimumVerticalDragDistance;
        return at.X < -x || at.Y < -y || at.X > chip.Width + x || at.Y > chip.Height + y;
    }

    // the pad that was clicked takes the drum; without one the drum waits for a pad that is hit or clicked
    private void DrumClicked(ToggleButton chip, KitVoice voice)
    {
        StopLearning();
        if (chip.IsChecked != true)
        {
            Wait(null);
            line.Text = Hint;   // nothing is chosen: from the start again
        }
        else if (pads.Selected >= 0)
        {
            chip.IsChecked = false;
            Give(pads.Layout.Notes[pads.Selected], voice.Pitch, voice.Name);
        }
        else
        {
            Wait(voice);
        }
    }

    private void Wait(KitVoice? voice)
    {
        waiting = voice;
        foreach (ToggleButton chip in chips) chip.IsChecked = voice is not null && Equals(chip.Tag, voice);
        line.Text = voice is null ? Rest : $"Hit or click a pad for {voice.Name}. Esc cancels.";
    }

    // a click is something else than the hit that a place waited for
    private void StopLearning()
    {
        if (learning < 0) return;
        learning = -1;
        ShowFaces();
    }

    private void Picked(int pad)
    {
        int note = pads.Layout.Notes[pad];
        used = true;
        StopLearning();
        if (waiting is { } voice)
        {
            Wait(null);
            Give(note, voice.Pitch, voice.Name);
            return;
        }

        Say(note, null);
    }

    private void Say(int note, int? velocity)
    {
        int pad = pads.Layout.PadOf(note);
        string where = pad >= 0 ? $"Pad {pad + 1}" : "Other pad";
        line.Text = $"{where} plays {NameOf(DrumOf(note))}. Note {NoteName(note)}.{(velocity is { } v ? $" Velocity {v}." : string.Empty)}";
    }

    private void Give(int note, int drum, string name)
    {
        (_, string kit) = host.Kit();
        Change(() => host.Settings.GivePad(kit, note, drum), pads.Layout.PadOf(note) is >= 0 and var pad ? $"Pad {pad + 1} plays {name}." : $"{NoteName(note)} plays {name}.");
        Say(note, null);   // under the pads it still said the drum of before
    }

    private void ResetPad(int pad)
    {
        (_, string kit) = host.Kit();
        int note = pads.Layout.Notes[pad];
        if (host.Settings.PadsOf(kit).ContainsKey(note)) Change(() => host.Settings.GivePad(kit, note, note), $"Pad {pad + 1} plays the drum of its own note.");
    }

    private void ResetAll()
    {
        (_, string kit) = host.Kit();
        int count = host.Settings.PadsOf(kit).Count;
        if (count == 0)
        {
            message.Show(MessageKind.Info, "Every pad plays the drum of its own note.", until: UndoTime);
            return;
        }

        string question = $"Reset {count} {(count == 1 ? "pad" : "pads")} of {kitName.Text}?";
        if (host.Confirm("Reset pads", question)) Change(() => host.Settings.SetPads(kit, new Dictionary<int, int>()), "Every pad plays the drum of its own note.");
    }

    // every change of the pads can be taken back, with the kit it was made for
    private void Change(Action change, string said)
    {
        (_, string kit) = host.Kit();
        IReadOnlyDictionary<int, int> before = host.Settings.PadsOf(kit);
        change();
        host.Changed();
        ShowFaces();
        ShowLine();
        message.Show(MessageKind.Done, said, "Undo", () =>
        {
            host.Settings.SetPads(kit, before);
            host.Changed();
            ShowFaces();
            ShowLine();
        }, UndoTime);
    }

    // the drum of the chosen pad as it is now; what waits for a pad or a hit stays said
    private void ShowLine()
    {
        if (waiting is not null || learning >= 0) return;
        if (pads.Selected >= 0) Say(pads.Layout.Notes[pads.Selected], null);
        else line.Text = Rest;
    }

    private ContextMenu MenuOf(int pad)
    {
        ContextMenu menu = new();
        void Add(string text, Action act, bool can = true)
        {
            MenuItem item = new() { Header = text, IsEnabled = can };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }

        int note = pads.Layout.Notes[pad];
        Add("Listen", () => host.Listen(DrumOf(note)));
        if (host.UseSound is not null)
        {
            Add("Choose sound…", () =>
            {
                // fire-and-forget-ok: it shows its own failure on the panel
                if (host.AskSound() is { } path) _ = UseSoundAsync(pad, path);
            });
            Add("Remove own sound", () => RemoveSound(pad), OwnPitch(note) is not null);
        }

        menu.Items.Add(ColourMenu(note));
        menu.Items.Add(new Separator());
        Add("Set the place: hit the pad", () =>
        {
            learning = pad;
            line.Text = $"Hit the pad that lies on place {pad + 1}. Esc cancels.";
            ShowFaces();
        });
        Add("Reset this pad", () => ResetPad(pad), host.Settings.PadsOf(host.Kit().Key).ContainsKey(note));
        Add("Places of the device", ResetPlaces, host.Settings.PadNotes.ContainsKey(pads.Layout.Id));
        return menu;
    }

    // the note of the pad's own sound, or null when it plays a drum of the kit
    private int? OwnPitch(int note) => PadSoundEdits.Of(host.Kit().Block).FirstOrDefault(s => s.Pitch == DrumOf(note))?.Pitch;

    private void FilesDropped(int pad, IReadOnlyList<string> files)
    {
        if (files.Count > 1)
        {
            message.Show(MessageKind.Info, "A pad takes one file.", until: UndoTime);
            return;
        }

        // fire-and-forget-ok: it shows its own failure on the panel
        _ = UseSoundAsync(pad, files[0]);
    }

    /// <summary>Gives a pad a sound file: it is copied into the project and becomes a sound of the kit.</summary>
    /// <param name="pad">The pad, from 0.</param>
    /// <param name="path">The file.</param>
    /// <returns>When the pad plays it, or the message says why not.</returns>
    internal async Task UseSoundAsync(int pad, string path)
    {
        if (host.UseSound is not { } use || adding) return;
        int note = pads.Layout.Notes[pad];
        // the sound of this pad alone makes room for the new one; one that another pad or the pattern of the song plays too stays
        int? takes = OwnPitch(note) is { } own && host.Settings.PadsOf(host.Kit().Key).Count(p => p.Value == own) == 1 && !PadSoundEdits.IsPlayed(host.Kit().Block, own) ? own : null;
        StopLearning();
        Wait(null);
        used = adding = true;
        pads.Selected = pad;
        line.Text = $"Adding {Path.GetFileName(path)}…";
        try
        {
            PadSoundMade made = await use(path, takes);
            if (made.Error is { } why)
            {
                ShowLine();
                message.Show(MessageKind.Error, why);
                return;
            }

            WithSong(made, $"Pad {pad + 1} plays {made.Name}.", () => host.Settings.GivePad(made.Kit, note, made.Pitch));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            ShowLine();
            message.Show(MessageKind.Error, $"{Path.GetFileName(path)} was not added: {ex.Message}");
        }
        finally
        {
            adding = false;
        }
    }

    private void RemoveSound(int pad)
    {
        if (host.RemoveSound is not { } remove || OwnPitch(pads.Layout.Notes[pad]) is not { } pitch) return;
        PadSoundMade made = remove(pitch);
        if (made.Error is { } why)
        {
            message.Show(MessageKind.Error, why);
            return;
        }

        WithSong(made, $"{made.Name} is removed. Its file stays in the project.", () =>
        {
            // every pad that played it has the drum of its own note again
            foreach (int note in host.Settings.PadsOf(made.Kit).Where(p => p.Value == pitch).Select(p => p.Key).ToList()) host.Settings.GivePad(made.Kit, note, note);
        });
    }

    // a change of the song and of the pads together: one Undo for both
    private void WithSong(PadSoundMade made, string said, Action change)
    {
        IReadOnlyDictionary<int, int> before = host.Settings.PadsOf(made.Kit);
        change();
        host.Changed();
        Build();
        ShowLine();
        message.Show(MessageKind.Done, said, "Undo", () =>
        {
            if (!made.Undo()) return;
            host.Settings.SetPads(made.Kit, before);
            host.Changed();
            Build();
            ShowLine();
        }, UndoTime);
    }

    private MenuItem ColourMenu(int note)
    {
        (_, string kit) = host.Kit();
        PadColour? now = host.Settings.ColoursOf(kit).GetValueOrDefault(note);
        MenuItem colours = new() { Header = "Colour" };
        void Add(string name, PadColour? colour)
        {
            MenuItem item = new() { Header = name, IsCheckable = true, IsChecked = colour == now };
            if (colour is { Rgb: var rgb })
            {
                item.Icon = new Border { Width = 12, Height = 12, Background = ControlPaint.Solid(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)) };
            }

            item.Click += (_, _) =>
            {
                host.Settings.ColourPad(kit, note, colour);
                host.Changed();
                ShowFaces();
            };
            colours.Items.Add(item);
        }

        Add("By kind of drum", null);
        colours.Items.Add(new Separator());
        foreach (PadColour colour in PadColour.All) Add(colour.Name, colour);
        return colours;
    }

    // the pad that was hit lies on this place: the two places change their notes, so no note is on two pads
    private void Learn(int place, int note)
    {
        List<int> notes = [.. pads.Layout.Notes];
        int was = notes.IndexOf(note);
        if (was >= 0) notes[was] = notes[place];
        notes[place] = note;
        string id = pads.Layout.Id;
        host.Settings.PadNotes.TryGetValue(id, out List<int>? before);
        host.Settings.PadNotes[id] = notes;
        host.Settings.DropUsualPlaces();   // a pad that was hit on its own place is no choice
        host.Changed();
        MakeGrid();
        pads.Selected = place;
        message.Show(MessageKind.Done, $"Place {place + 1} is the pad with note {NoteName(note)}.", "Undo", () =>
        {
            if (before is null) host.Settings.PadNotes.Remove(id);
            else host.Settings.PadNotes[id] = before;
            host.Changed();
            MakeGrid();
        }, UndoTime);
    }

    private void ResetPlaces()
    {
        host.Settings.PadNotes.Remove(pads.Layout.Id);
        host.Changed();
        MakeGrid();
    }

    private void Keyed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (waiting is not null || learning >= 0))
        {
            learning = -1;
            Wait(null);
            ShowFaces();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && pads.IsKeyboardFocusWithin && pads.Selected >= 0)
        {
            ResetPad(pads.Selected);
            e.Handled = true;
        }
    }

    private void Save()
    {
        if (host.AskSave() is not { } path) return;
        (BlockNode? block, string kit) = host.Kit();
        PadPreset preset = MidiPresets.OfKit(Path.GetFileNameWithoutExtension(path), pads.Layout.Id, block, host.Settings.PadsOf(kit), KeysOf(block));
        try
        {
            File.WriteAllText(path, MidiPresets.Write(preset));
            message.Show(MessageKind.Done, $"{preset.Pads.Count} pads saved.", until: UndoTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message.Show(MessageKind.Error, "The preset was not saved: " + ex.Message);
        }
    }

    private void Load()
    {
        if (host.AskOpen() is not { } path) return;
        try
        {
            if (new FileInfo(path).Length > MidiPresets.MaxBytes)
            {
                message.Show(MessageKind.Error, "The preset is larger than 64 KB.");
                return;
            }

            LoadText(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message.Show(MessageKind.Error, "The preset could not be read: " + ex.Message);
        }
    }

    /// <summary>Uses the text of a preset on the kit of now.</summary>
    /// <param name="text">The text.</param>
    internal void LoadText(string text)
    {
        (PadPreset? preset, string? error) = MidiPresets.ReadPads(text);
        if (preset is null)
        {
            message.Show(MessageKind.Error, error ?? "This is no pad preset of AMPLE.");
            return;
        }

        (BlockNode? block, string kit) = host.Kit();
        (IReadOnlyDictionary<int, int> given, int missing) = MidiPresets.OnKit(preset, block, KeysOf(block));
        string said = MidiPresets.Said(given.Count, preset.Skipped, "pads") + (missing > 0 ? $" {missing} without a drum in {kitName.Text}." : string.Empty);
        Change(() => host.Settings.SetPads(kit, given), said);
    }
}
