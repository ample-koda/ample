using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// K2: MIDI in through the one <see cref="MidiHub"/>: every input of the machine, a channel (Play > MIDI channel), the sustain pedal, remembered over a restart.
/// The notes play the live instruments of the Fuse chain and an open Delay Llama and light the on-screen keyboard, the wheel bends them through
/// <c>LiveBends</c> (both agent OS), the controllers go to MIDI learn (K3).
/// </summary>
public partial class MainWindow
{
    private bool midiHubWired;

    /// <summary>Switches MIDI in on or off and remembers it.</summary>
    /// <param name="on">On.</param>
    private void SetMidiIn(bool on)
    {
        MidiHub hub = MidiHub.Shared;
        if (!midiHubWired)
        {
            midiHubWired = true;
            hub.Received += OnMidi;
            hub.StateChanged += (running, names) => Dispatcher.BeginInvoke(() => ShowMidiState(running, names));
        }

        settings.Midi.On = on;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        if (!on)
        {
            hub.Stop();
            return;
        }

        hub.Channel = settings.Midi.Channel;
        midiChannel = settings.Midi.Channel;   // the on-screen keyboard shows the same channel
        if (!hub.Start())
        {
            Say("No MIDI input device was found (or they are in use). MIDI in stays on and starts when a device is plugged in.");
        }
    }

    // on the thread of the device: the live instruments take notes from any thread (they queue them for the audio thread)
    private void OnMidi(MidiInEvent message)
    {
        switch (message.Kind)
        {
            case MidiInKind.NoteOn:
            case MidiInKind.NoteOff:
                int velocity = message.Kind == MidiInKind.NoteOn ? message.Value : 0;
                FuseChainHost.Shared?.PlayNote(message.Number, velocity);
                Ample.Serendipity.Playback.RealtimeInstruments.Play(message.Number, velocity);
                MidiNoteSeen(message.Number, velocity);   // the on-screen keyboard lights it (agent OS)
                break;
            case MidiInKind.Bend:
                MidiWheelMoved(message.Channel, message.Value);   // one path for the wheel: LiveBends (agent OS)
                break;
            case MidiInKind.Control:
                MidiControlReceived?.Invoke(message);
                Dispatcher.BeginInvoke(() => KnobLearn.Controller(message.Channel, message.Number, message.Value));   // K3: on the window's thread
                break;
        }
    }

    private bool midiLearnWired;

    // K3: the MIDI-learn bindings of the project that opens (each project has its own), saved in the Studio's settings
    private void UseMidiLearn(string projectRoot)
    {
        if (!midiLearnWired)
        {
            midiLearnWired = true;
            KnobLearn.Said += line => Status.Text = line;
            KnobLearn.EnsureMidiOn = () =>
            {
                if (!settings.Midi.On) SetMidiIn(true);
            };
        }

        KnobLearn.Use(settings.Midi.Learn.GetValueOrDefault(projectRoot));
        KnobLearn.Save = text =>
        {
            settings.Midi.Learn[projectRoot] = text;
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
    }

    /// <summary>Raised on the device's thread for every controller that is not the sustain pedal (MIDI learn listens).</summary>
    internal event Action<MidiInEvent>? MidiControlReceived;

    private void ShowMidiState(bool running, IReadOnlyList<string> names)
    {
        MidiInButton.IsChecked = running;
        if (running) Status.Text = names.Count == 0 ? "MIDI in is on; no device is plugged in yet." : "MIDI in: " + string.Join(", ", names) + ChannelText(settings.Midi.Channel) + ".";
    }

    private static string ChannelText(int channel) => channel == 0 ? " (all channels)" : " (channel " + channel.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>The submenu Play > MIDI channel: All, or one of 1 to 16 (the choice is kept).</summary>
    /// <returns>The menu item.</returns>
    private MenuItem MidiChannelMenu()
    {
        MenuItem menu = new() { Header = "MIDI _channel" };
        for (int channel = 0; channel <= 16; channel++)
        {
            int chosen = channel;
            MenuItem item = new() { Header = channel == 0 ? "_All channels" : channel.ToString(CultureInfo.InvariantCulture), IsCheckable = true };
            item.Click += (_, _) =>
            {
                settings.Midi.Channel = chosen;
                MidiHub.Shared.Channel = chosen;
                midiChannel = chosen;
                if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
                foreach (MenuItem other in menu.Items.OfType<MenuItem>()) other.IsChecked = ReferenceEquals(other, item);
                Status.Text = chosen == 0 ? "MIDI in listens to all channels." : "MIDI in listens to channel " + chosen.ToString(CultureInfo.InvariantCulture) + ".";
            };
            menu.Items.Add(item);
        }

        menu.SubmenuOpened += (_, _) =>
        {
            int i = 0;
            foreach (MenuItem item in menu.Items.OfType<MenuItem>()) item.IsChecked = i++ == settings.Midi.Channel;
        };
        return menu;
    }

    // at the start: the channel submenu next to MIDI in, and MIDI in back on when it was on
    private void RestoreMidiIn()
    {
        if (PlayMidiInItem.Parent is ItemsControl play) play.Items.Insert(play.Items.IndexOf(PlayMidiInItem) + 1, MidiChannelMenu());
        if (settings.Midi.On && !PictureRun)
        {
            MidiInButton.IsChecked = true;
            SetMidiIn(true);
        }
    }
}
