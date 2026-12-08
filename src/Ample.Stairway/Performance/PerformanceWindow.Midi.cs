using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Stairway.Performance;

/// <summary>MIDI in with learn and the lights out (PF13) in the Perform window: any controller, the map kept in the project, the lights of the pads on the controller.</summary>
public sealed partial class PerformanceWindow
{
    private readonly MidiLearn learn = new();
    private readonly MidiLeds leds = new();
    private readonly Button midiButton = new() { Content = "MIDI", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
    private MidiMap midiMap = MidiMap.Empty;
    private ControllerDevice? controller;
    private Window? midiPanel;
    private ListBox? midiList;
    private TextBlock? midiStatus;
    private bool learnMode;

    /// <summary>Gets the map of the controller as it is now.</summary>
    public MidiMap Midi => midiMap;

    /// <summary>Gets whether a target waits for a control of the controller.</summary>
    public bool LearnWaiting => learn.Waiting;

    private void StartMidi()
    {
        if (host.ProjectRoot is { } root) midiMap = MidiMap.Parse(PerformanceStore.LoadKey(root, MidiMap.StoreKey)).Pruned(layout);
        HeaderButton(midiButton);
        Named(midiButton, "MIDI");
        midiButton.Click += (_, _) => OpenMidiPanel();
        Closed += (_, _) => CloseController();
    }

    private void AddMidiButton(StackPanel top) => top.Children.Add(midiButton);

    /// <summary>One message from the controller (called on the window's thread): it is learned, or it does what it is tied to.</summary>
    /// <param name="message">The message.</param>
    public void OnMidiMessage(MidiMessage message)
    {
        if (learn.TryLearn(message, out string learned))
        {
            midiMap = midiMap.Bind(message, learned);
            SaveMidi();
            Say($"Tied {ControlName(message)} to {TargetName(learned)}.");
            RefreshMidiList();
            return;
        }

        if (midiMap.Find(message) is not { } binding) return;
        string target = binding.Target;
        if (MidiTargets.PadOf(target) is { } pad)
        {
            if (message.Pressed && set is not null && layout.Lane(pad.Lane) is { } lane && lane.Clips.FirstOrDefault(c => c.Id == pad.Clip) is { } clip) LaunchPad(lane, clip);
        }
        else if (MidiTargets.SceneOf(target) is { } sceneId)
        {
            if (message.Pressed && layout.Scenes.FirstOrDefault(s => s.Id == sceneId) is { } scene) LaunchScene(scene);
        }
        else
        {
            switch (target)
            {
                case MidiTargets.StopAll when message.Pressed:
                    StopAll();
                    break;
                case MidiTargets.Quantize when message.Pressed:
                    launchOn.SelectedIndex = launchOn.SelectedIndex == 1 ? 0 : 1;
                    break;
                case MidiTargets.Crossfader when message.Kind == MidiKind.Cc:
                    crossfader.Value = message.Value / 127.0;
                    decks?.SetFader(crossfader.Value);
                    break;
                case MidiTargets.JogA when message.Kind == MidiKind.Cc:
                    decks?.WheelLeft.Nudge(JogController.TicksOf(message.Value));
                    break;
                case MidiTargets.JogB when message.Kind == MidiKind.Cc:
                    decks?.WheelRight.Nudge(JogController.TicksOf(message.Value));
                    break;
                case MidiTargets.Transition when message.Pressed:
                    decks?.RequestStart();
                    break;
            }
        }
    }

    /// <summary>In learn mode a pad or a scene that is clicked waits for a control instead of launching.</summary>
    /// <param name="target">The target that was clicked.</param>
    /// <returns>True when the click was used for learning.</returns>
    private bool LearnPick(string target)
    {
        if (!learnMode) return false;
        if (controller is null)
        {
            Say("Connect a controller first (MIDI).");
            return true;
        }

        learn.Arm(target);
        Say($"Press a key or turn a knob on the controller for {TargetName(target)}.");
        return true;
    }

    private string TargetName(string target)
    {
        if (MidiTargets.PadOf(target) is { } pad) return $"pad {pad.Lane}: {layout.Lane(pad.Lane)?.Clips.FirstOrDefault(c => c.Id == pad.Clip)?.Label ?? pad.Clip}";
        if (MidiTargets.SceneOf(target) is { } id) return "scene " + (layout.Scenes.FirstOrDefault(s => s.Id == id)?.Name ?? id);
        return target switch
        {
            MidiTargets.StopAll => "Stop all",
            MidiTargets.Quantize => "the quantize switch",
            MidiTargets.Crossfader => "the crossfader",
            MidiTargets.JogA => "the jog wheel of the left deck",
            MidiTargets.JogB => "the jog wheel of the right deck",
            MidiTargets.Transition => "Start transition",
            _ => target,
        };
    }

    private static string ControlName(MidiMessage m) =>
        (m.Kind == MidiKind.Note ? "note " : "controller ") + m.Number.ToString(CultureInfo.InvariantCulture) + " on channel " + (m.Channel + 1).ToString(CultureInfo.InvariantCulture);

    private void SaveMidi()
    {
        if (host.ProjectRoot is not { } root) return;
        string? why = PerformanceStore.SaveKey(root, MidiMap.StoreKey, midiMap.Bindings.Count == 0 ? null : midiMap.ToJson()).Error;
        if (why is not null) Say(why);
    }

    // after every Paint: the pads that are tied to a key light as they do on the screen (only what changed is sent)
    private void SendLeds(IEnumerable<(string Lane, string Clip, PadKind Kind)> pads)
    {
        if (controller is not { HasOutput: true } device) return;
        IEnumerable<(MidiBinding, PadKind)> lights = pads
            .Select(p => (Binding: midiMap.Bindings.FirstOrDefault(b => b.Target == MidiTargets.Pad(p.Lane, p.Clip)), p.Kind))
            .Where(x => x.Binding is not null).Select(x => (x.Binding!, x.Kind));
        foreach (MidiMessage message in leds.Diff(lights)) device.Send(message);
    }

    private void CloseController()
    {
        controller?.Dispose();
        controller = null;
    }

    private void OpenMidiPanel()
    {
        if (midiPanel is { IsVisible: true } open)
        {
            open.Activate();
            return;
        }

        ComboBox inputs = new() { Width = 240, Margin = new Thickness(0, 0, 0, 6) };
        ComboBox outputs = new() { Width = 240, Margin = new Thickness(0, 0, 0, 6) };
        inputs.Items.Add("(no input)");
        outputs.Items.Add("(no output: no lights)");
        foreach (string name in ControllerDevice.Inputs) inputs.Items.Add(name);
        foreach (string name in ControllerDevice.Outputs) outputs.Items.Add(name);
        inputs.SelectedIndex = inputs.Items.Count > 1 ? 1 : 0;
        outputs.SelectedIndex = 0;
        Named(inputs, "MIDI input");
        Named(outputs, "MIDI output");
        midiStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6), Foreground = PerformancePalette.Muted };
        AutomationProperties.SetAutomationId(midiStatus, "MidiStatus");
        ToggleButton connect = new() { Content = "Connect", Padding = new Thickness(10, 3, 10, 3), IsChecked = controller is not null };
        Named(connect, "Connect controller");
        connect.Click += (_, _) =>
        {
            CloseController();
            if (connect.IsChecked == true)
            {
                int input = inputs.SelectedIndex - 1, output = outputs.SelectedIndex - 1;
                controller = ControllerDevice.Open(input, output, m => Dispatcher.BeginInvoke(() => OnMidiMessage(m)));
                leds.Reset();
                if (controller is null) connect.IsChecked = false;
                midiStatus.Text = controller is null ? "The controller could not be opened (another program may use it)."
                    : "Connected. Turn Learn on, click a pad or a scene, then press a key on the controller.";
            }
            else
            {
                midiStatus.Text = "Disconnected.";
            }
        };
        ToggleButton learning = new() { Content = "Learn", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0), IsChecked = learnMode };
        Named(learning, "Learn");
        learning.Click += (_, _) =>
        {
            learnMode = learning.IsChecked == true;
            if (!learnMode) learn.Cancel();
            midiStatus.Text = learnMode ? "Learn is on: click a pad or a scene, or one of the buttons below, then press a key or turn a knob." : "Learn is off.";
        };
        WrapPanel targets = new();
        foreach ((string text, string target) in new[] { ("Stop all", MidiTargets.StopAll), ("Quantize", MidiTargets.Quantize), ("Crossfader", MidiTargets.Crossfader), ("Jog A",
            MidiTargets.JogA), ("Jog B", MidiTargets.JogB), ("Transition", MidiTargets.Transition) })
        {
            string t = target;
            Button b = new() { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 4) };
            Named(b, "Learn " + text);
            b.Click += (_, _) =>
            {
                if (controller is null)
                {
                    midiStatus.Text = "Connect a controller first.";
                    return;
                }

                learnMode = true;
                learning.IsChecked = true;
                learn.Arm(t);
                midiStatus.Text = $"Press a key or turn a knob for {TargetName(t)}.";
            };
            targets.Children.Add(b);
        }

        midiList = new ListBox { Height = 160, Margin = new Thickness(0, 6, 0, 6) };
        Named(midiList, "MIDI bindings");
        Button remove = new() { Content = "Remove selected", Padding = new Thickness(8, 2, 8, 2) };
        Button clear = new() { Content = "Clear all", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
        Named(remove, "Remove binding");
        Named(clear, "Clear bindings");
        remove.Click += (_, _) =>
        {
            if (midiList.SelectedItem is ListBoxItem { Tag: string target })
            {
                midiMap = midiMap.Unbind(target);
                SaveMidi();
                RefreshMidiList();
            }
        };
        clear.Click += (_, _) =>
        {
            midiMap = MidiMap.Empty;
            SaveMidi();
            RefreshMidiList();
        };
        StackPanel body = new() { Margin = new Thickness(14) };
        body.Children.Add(new TextBlock { Text = "Controller in", Foreground = PerformancePalette.Muted });
        body.Children.Add(inputs);
        body.Children.Add(new TextBlock { Text = "Controller out (lights)", Foreground = PerformancePalette.Muted });
        body.Children.Add(outputs);
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        row.Children.Add(connect);
        row.Children.Add(learning);
        body.Children.Add(row);
        body.Children.Add(midiStatus);
        body.Children.Add(targets);
        body.Children.Add(midiList);
        StackPanel actions = new() { Orientation = Orientation.Horizontal };
        actions.Children.Add(remove);
        actions.Children.Add(clear);
        body.Children.Add(actions);
        midiPanel = new Window
        {
            Title = "MIDI controller",
            Width = 400,
            SizeToContent = SizeToContent.Height,
            Owner = this,
            Background = PerformancePalette.Back,
            Foreground = PerformancePalette.Text,
            ShowInTaskbar = false,
            Content = body,
        };
        midiPanel.Closed += (_, _) =>
        {
            learnMode = false;
            learn.Cancel();
        };
        RefreshMidiList();
        midiPanel.Show();
    }

    private void RefreshMidiList()
    {
        if (midiList is null) return;
        midiList.Items.Clear();
        foreach (MidiBinding b in midiMap.Bindings)
        {
            midiList.Items.Add(new ListBoxItem { Content = $"{TargetName(b.Target)}  ←  {ControlName(new MidiMessage(b.Kind, b.Channel, b.Number, 127))}", Tag = b.Target });
        }
    }
}
