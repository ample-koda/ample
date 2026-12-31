using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The menus of the mixer (issues 1, 77): that of a fader, a pan or a fader knob, and that of a strip with its name, its colour and its effects.</summary>
public sealed partial class MixerView
{
    private string? wantedIn;   // the mixer that the input is of, or null for the first one
    private string? wanted;   // a strip that was asked for before the song was shown here

    /// <summary>Gets or sets the song the mixer writes.</summary>
    internal SongDocument? Song { get; set; }

    /// <summary>Gets or sets what adds to the menu of a control: MIDI Learn puts its lines behind them. It gets the menu, the block and what is turned ("gain 2", "pan 1", "fader").</summary>
    internal Action<ContextMenu, string, string>? MenuExtras { get; set; }

    /// <summary>Chooses the strip of a block and brings it into view: its own, or the input it plays into.</summary>
    /// <param name="name">The block.</param>
    /// <param name="into">The mixer whose input it is, or null for its own strip or the first input it plays into.</param>
    public void ShowStrip(string name, string? into = null)
    {
        wanted = name;
        wantedIn = into;
        FindWanted();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => Focus()));
    }

    /// <summary>Reads the strips from the song again: a recording ended, and what it held back is not in the song yet.</summary>
    /// <param name="doc">The song.</param>
    internal void ShowAgain(Ample.Language.AmpleDocument? doc)
    {
        showKey = string.Empty;
        Show(doc);
    }

    private void FindWanted()
    {
        if (wanted is not { } name) return;
        Strip? strip = wantedIn is { } into ? every.Find(s => s.Kind == StripKind.Lane && s.Title == name && s.Block == into)
            : every.Find(s => s.Kind is StripKind.Bus or StripKind.Mixer && s.Block == name) ?? every.Find(s => s.Kind == StripKind.Lane && s.Title == name);
        if (strip is not null && !strips.Contains(strip)) OpenMixer(strip.Block);   // it is in a mixer that is not in view
        int at = strip is null ? -1 : strips.IndexOf(strip);
        if (at < 0 && Song?.Parsed?.Blocks.Any(b => b.Name == name && b.Type == "master") == true) at = strips.FindIndex(s => s.Kind == StripKind.Master);
        if (at < 0) return;
        wanted = null;
        keyboardUsed = true;
        Choose(at);
    }

    /// <inheritdoc/>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseRightButtonUp(e);
        if (!e.Handled && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) e.Handled = RightClick(e.GetPosition(this));   // with Shift it is MIDI Learn's
    }

    /// <summary>A right click at a place: this strip alone on M where the person works that way, else the menu of the control or of the strip.</summary>
    /// <param name="at">The place.</param>
    /// <returns>True when something took it.</returns>
    internal bool RightClick(Point at)
    {
        if (drag != Drag.None) return false;
        if (StripAt(at) is not { } hit)
        {
            OpenBlocksMenu();
            return true;
        }

        (Strip s, double left) = hit;
        Choose(strips.IndexOf(s));
        if (HasLevel(s) && MuteRect(left).Contains(at) && StudioBehaviour.Of("mixer.mute-right") == "solo")
        {
            SoloOnly(s);
            return true;
        }

        OpenMenu(s, PartAt(s, left, at), PlacementMode.MousePoint, null, !HasLevel(s) ? null : MuteRect(left).Contains(at) ? "mute" : SoloRect(left).Contains(at) ? "solo" : null);
        return true;
    }

    /// <summary>Whether a key moves the chosen strip here, before it goes back or forward in the window.</summary>
    /// <param name="key">The key.</param>
    /// <param name="mods">What is held.</param>
    /// <returns>True when it does.</returns>
    internal bool Owns(Key key, ModifierKeys mods) =>
        mods == ModifierKeys.Alt && (key is Key.Left or Key.Right) && StudioBehaviour.Is(WorkflowRules.Keys, Workflow.Nectar)
        && chosen >= 0 && chosen < strips.Count && strips[chosen].Kind == StripKind.Lane;

    // the strip changes places with the one beside it, in the same mixer
    private void MoveStrip(Strip s, int by)
    {
        int at = strips.IndexOf(s) + by;
        if (at < 0 || at >= strips.Count || strips[at] is not { Kind: StripKind.Lane } other || other.Block != s.Block) return;
        FlushWheel();
        wanted = s.Title.Length > 0 ? s.Title : null;
        wantedIn = s.Block;
        Song?.MoveStrip(s.Block, s.Index, other.Index, s.Title);
    }

    /// <summary>Opens the menu of the chosen strip from the keyboard.</summary>
    /// <returns>True when a strip is chosen.</returns>
    internal bool KeyMenu()
    {
        if (chosen < 0 || chosen >= strips.Count) return false;
        OpenMenu(strips[chosen], null, PlacementMode.Bottom, new Rect(StripLeft(chosen), 0, StripWidth, NameHeight));
        return true;
    }

    private void TurnGain(Strip s, int delta, bool fine)
    {
        if ((wheelStrip is not null && wheelStrip != s) || wheelWhat != "gain") FlushWheel();
        double next = MixerLevels.Step(s.Gain, Math.Sign(delta) * (fine ? 0.1 : 0.5));
        if (next == s.Gain) return;
        s.Gain = next;
        InvalidateVisual();
        Wait(s, "gain");
        previewing = true;
        try
        {
            Commit(s, "gain");   // heard at once
        }
        finally
        {
            previewing = false;
        }
    }

    private List<(string Block, string Name, string Value)>? gathered;   // writes that go into the song together

    // only this strip is heard; again: everything is
    private void SoloOnly(Strip s)
    {
        bool alone = s.Solo && every.Count(x => x.Solo) == 1;
        Together(
            () =>
            {
                foreach (Strip other in every.Where(x => HasLevel(x) && x.Solo != (!alone && x == s)).ToList())
                {
                    other.Solo = !other.Solo;
                    Commit(other, "solo");
                }
            },
            alone ? "Every input is heard again" : $"Only {(s.Title.Length > 0 ? s.Title : s.Block)} is heard");
        if (Narrowed) ShowStrips();
    }

    // the writes of a change to many strips, in one step of Undo
    private void Together(Action change, string said)
    {
        List<(string Block, string Name, string Value)> writes = gathered = [];
        try
        {
            change();
        }
        finally
        {
            gathered = null;
        }

        InvalidateVisual();
        if (writes.Count == 0) return;
        if (Song is not { } song)
        {
            foreach ((string block, string name, string value) in writes) ParameterChanged?.Invoke(block, name, value);
            return;
        }

        // the solos of every mixer and bus in one step of Undo
        song.EditSong(
            (text, context) =>
            {
                foreach (IGrouping<string, (string Block, string Name, string Value)> own in writes.GroupBy(w => w.Block))
                {
                    (string? next, string? error) = Edits.WithParameters(context.Parse(text), text, own.Key,
                        [.. own.GroupBy(w => w.Name).Select(n => (n.Key, n.Last().Value))], context.Parse, context.Spec);
                    if (next is null) return SongEditResult.Refuse(error ?? "The mutes and solos could not be written.");
                    text = next;
                }

                return SongEditResult.Of(text);
            },
            said);
    }

    private string? PartAt(Strip s, double left, Point at) =>
        s.HasFader && PanRect(left).Contains(at) ? "fader"
        : !HasLevel(s) ? null
        : s.Kind == StripKind.Lane && PanRect(left).Contains(at) ? "pan"
        : FaderRect(left).Contains(at) ? "gain" : null;

    // beside the strips: only the blocks that were copied
    private void OpenBlocksMenu()
    {
        ContextMenu menu = new() { PlacementTarget = this, Placement = PlacementMode.MousePoint };
        foreach (MenuItem item in BlockItems(string.Empty, -1).Skip(1)) menu.Items.Add(item);
        ThingMenu.Open(menu, "plain");
    }

    // the switch: M or S under the pointer, which has the menu of the strip and can be learned
    private void OpenMenu(Strip s, string? part, PlacementMode placement, Rect? place, string? onSwitch = null)
    {
        string Written(string what) => s.Kind == StripKind.Lane ? MidiLive.SongValues.OfLane(what, s.Index) : what;
        ContextMenu menu = new() { PlacementTarget = this, Placement = placement };
        if (place is { } rect) menu.PlacementRectangle = rect;
        double left = StripLeft(strips.IndexOf(s));
        if (part is not null)
        {
            ControlMenu.Into(menu, () => FactsOf(s, part), this, () => part == "gain" ? FaderRect(left) : PanRect(left));
            MenuExtras?.Invoke(menu, s.Block, Written(part));
        }
        else
        {
            foreach (Control item in StripItems(s, left)) menu.Items.Add(item);
            if (onSwitch is not null) MenuExtras?.Invoke(menu, s.Block, Written(onSwitch));
            ThingMenu.Open(menu, "mixer-strip");
            return;
        }

        menu.IsOpen = true;
    }

    /// <summary>What a control of a strip is, for its menu.</summary>
    private ControlFacts FactsOf(Strip s, string part)
    {
        bool lane = s.Kind == StripKind.Lane;
        void Write(string what, int value)
        {
            if (Change(s, what, value)) Commit(s, what);
        }

        return part switch
        {
            "fader" => new ControlFacts(s.Block + " fader", () => MixerFaderKnob.Text(s.Fader), () => s.FaderMoving is null ? s.Fader / 100.0 : null, v =>
            {
                if (ChangeFader(s, (int)Math.Round(v * 100))) Commit(s, "fader");
            })
            { Unit = "%", Min = 0, Max = 100, Default = 100, Song = Song, Block = s.Block, Parameter = "fader" },
            "pan" => new ControlFacts("Pan of " + s.Title, () => s.PanSteered ? "a control" : s.PanMoving ? "a curve" : PanLabel(s.Pan), () => s.PanMoving
                || s.PanSteered ? null : s.Pan, v => Write("pan", (int)Math.Round(v)))
            { Min = -32, Max = 32, Default = 0, Song = Song, Block = s.Block, Parameter = MixChannels.Name("pan", s.Index + 1) },
            _ => new ControlFacts("Volume of " + s.Title, () => s.GainSteered ? "a control" : s.GainMoving ? "a curve" : ControlMenu.CopiedText(s.Gain, "dB"),
                () => s.GainMoving || s.GainSteered ? null : s.Gain, v =>
            {
                double next = MixerLevels.Clamp(v);
                if (s.Gain == next) return;
                s.Gain = next;
                InvalidateVisual();
                Commit(s, "gain");
            })
            { Unit = "dB", Min = MixerLevels.Min, Max = MixerLevels.Max, Default = 0, Song = Song, Block = s.Block, Parameter = lane ? MixChannels.Name("gain", s.Index + 1) : "gain" },
        };
    }

    // why a reset of a control of a strip writes nothing (SongDocument.WhyNoReset), or null
    private string? WhyKept(Strip s, string part) =>
        FactsOf(s, part) is { Song: { } song, Block: { } block, Parameter: { } name, Label: var label } ? song.WhyNoReset(block, name, label) : null;

    // a reset of such a control: true when it writes nothing, and the status line says why
    private bool Refuses(Strip s, string part) =>
        FactsOf(s, part) is { Song: { } song, Block: { } block, Parameter: { } name, Label: var label } && song.RefusesReset(block, name, label);

    // the block a strip stands for: the source of an input, the bus, the mixer or the master
    private string? BlockOf(Strip s) => s.Kind switch
    {
        StripKind.Lane => s.Title.Length > 0 ? s.Title : null,
        StripKind.Master => Song?.Parsed?.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped)?.Name,
        _ => s.Block,
    };

    private IEnumerable<Control> StripItems(Strip s, double left)
    {
        bool off = Song is null || Song.IsReadOnly;
        List<ControlMenuLine> lines = [];
        string? block = BlockOf(s);
        if (block is not null && Song is { } song)
        {
            foreach (Control item in ControlMenu.Items([new("Rename…", () => Rename(s), !off, "F2")])) yield return item;
            if (song.ColourItem(block) is { } colour) yield return colour;
            if (s.Kind == StripKind.Lane) foreach (Control item in ControlMenu.Items([new("Play on its own", () => song.PlayAlone(block))])) yield return item;
            if (s.Kind is StripKind.Lane or StripKind.Master && (song.Parsed?.Spec ?? Spec) is { } spec)
            {
                MenuItem add = new() { Header = "Add effect", IsEnabled = !off };
                foreach (Control item in EffectPicker.Lines(this, spec, type => AddEffect(s, type))) add.Items.Add(item);
                yield return add;
            }
        }

        if (HasLevel(s))
        {
            if (block is not null) lines.Add(new(null));
            lines.Add(new(s.Mute ? "Unmute" : "Mute", () => Flip(s, "mute", !s.Mute), !off, "M"));
            lines.Add(new(s.Solo ? "End solo" : "Solo", () => Flip(s, "solo", !s.Solo), !off, "S"));
            string? kept = WhyKept(s, "gain");
            lines.Add(new("Fader back to 0 dB", () => FactsOf(s, "gain").Set(0), !off && kept is null && !s.GainMoving && !s.GainSteered && s.Gain != 0, string.Empty, kept));
        }

        if (block is not null && Song is { } owner)
        {
            if (s.Kind == StripKind.Lane && owner.RoutingOf(block) is { Count: > 0 } routes)
            {
                foreach (Control item in ControlMenu.Items(lines)) yield return item;
                lines.Clear();
                yield return new Separator();
                foreach (MenuItem item in routes)
                {
                    item.IsEnabled &= !off;
                    yield return item;
                }
            }

            lines.Add(new(null));
            if (Opens(s) is { } behind) lines.Add(new("Open this mixer", () => OpenMixer(behind)));
            lines.Add(new("Open the block", () => owner.OpenBlock(block)));
            foreach ((string header, _, Action run) in owner.ShowItems(block, "Mixer").Where(i => s.Kind == StripKind.Lane || i.Header == "Board"))
            {
                lines.Add(new(header == "Rack" ? "Show in the rack" : header, run));
            }

            lines.Add(new("Go to its line in Source", () => owner.ShowBlockSource(block)));
        }

        foreach (Control item in ControlMenu.Items(lines)) yield return item;
        yield return new Separator();
        foreach (MenuItem item in BlockItems(s.Block, s is { Kind: StripKind.Lane, Index: >= 0 } ? s.Index : -1))
        {
            item.IsEnabled &= !off || Equals(item.Header, "Copy the blocks of this input");
            yield return item;
        }
    }

    private void Flip(Strip s, string what, bool on)
    {
        if (Change(s, what, on ? 1 : 0)) Commit(s, what);
    }

    private void AddEffect(Strip s, string type)
    {
        if (s.Kind == StripKind.Lane) Song?.AddLaneEffect(s.Block, s.Index, type);
        else Song?.AddMasterEffect(type);
    }

    /// <summary>Opens a field over the name of the chosen strip; Enter gives its block the new name everywhere in the song.</summary>
    /// <returns>True when a strip with a block is chosen.</returns>
    internal bool RenameChosen()
    {
        if (chosen < 0 || chosen >= strips.Count) return false;
        Rename(strips[chosen]);
        return true;
    }

    private void Rename(Strip s)
    {
        if (Song is not { IsReadOnly: false } song || BlockOf(s) is not { } block) return;
        TextBox box = new() { Text = block, MinWidth = 140, MaxLength = 60, Padding = new Thickness(4, 2, 4, 2) };
        System.Windows.Automation.AutomationProperties.SetName(box, "New name of " + block);
        ControlMenu.Ask(box, this, new Rect(StripLeft(strips.IndexOf(s)), 0, StripWidth, NameHeight - 12), typed =>
        {
            string next = typed.Trim();
            if (next == block) return null;
            if (next.Length == 0) return "Type a name.";
            wantedIn = null;
            wanted = next;   // the strip stays chosen under its new name
            string? refused = song.RenameBlock(block, next);
            if (refused is not null) wanted = null;
            return refused;
        });
    }
}
