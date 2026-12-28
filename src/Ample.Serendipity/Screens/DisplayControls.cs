using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Screens;

/// <summary>The controls of the display for the details of a device in MIDI Devices. Each follows its choice while it is on the screen.</summary>
public static class DisplayControls
{
    private static readonly DisplayMode[] Modes = [DisplayMode.Graphics, DisplayMode.Text, DisplayMode.Mixed];

    /// <summary>Display: Graphics, Text or Mixed.</summary>
    /// <param name="host">The displays.</param>
    /// <returns>The control.</returns>
    public static ComboBox Display(DisplayHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        const string Tip = "Graphics: AMPLE draws. Text: the letters of the device. Mixed: text at rest, drawings for what changes.";
        ComboBox box = Choice("Display", Tip, [.. Modes.Select(m => m.ToString())]);
        Follow(host, box, () => Array.IndexOf(Modes, host.Mode), i => host.Mode = Modes[i]);
        return box;
    }

    /// <summary>Splash: which one the display shows when the device is connected.</summary>
    /// <param name="host">The displays.</param>
    /// <returns>The control.</returns>
    public static ComboBox Splash(DisplayHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        List<(string Id, string Name)> choices = [.. SplashLooks.Choices.Select(look => (SplashLooks.IdOf(look), SplashLooks.NameOf(look))), (SplashLooks.Random, "Random")];
        ComboBox box = Choice("Splash", "What the display shows when the device is connected", [.. choices.Select(c => c.Name)]);
        Follow(host, box, () => choices.FindIndex(c => c.Id == host.SplashChoice), i => host.SplashChoice = choices[i].Id);
        return box;
    }

    /// <summary>Easter eggs: on or off.</summary>
    /// <param name="host">The displays.</param>
    /// <returns>The control.</returns>
    public static CheckBox EasterEggs(DisplayHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        CheckBox box = new() { Content = "Easter eggs", VerticalAlignment = VerticalAlignment.Center };
        void Show() => box.IsChecked = host.EasterEggs;
        Show();
        box.Click += (_, _) => host.EasterEggs = box.IsChecked == true;
        box.Loaded += (_, _) =>
        {
            host.Changed -= Show;
            host.Changed += Show;
            Show();
        };
        box.Unloaded += (_, _) => host.Changed -= Show;
        return box;
    }

    /// <summary>Profile: which device this is. Automatic says behind it what the name was recognised as.</summary>
    /// <param name="host">The displays.</param>
    /// <param name="port">The name of a port of the device.</param>
    /// <returns>The control.</returns>
    public static ComboBox Profile(DisplayHost host, string port)
    {
        ArgumentNullException.ThrowIfNull(host);
        List<(string Id, string Name)> choices = [.. LaunchkeyProfiles.Choices];
        string[] names = [.. choices.Select(c => c.Id == LaunchkeyProfiles.Automatic ? $"{c.Name} ({LaunchkeyProfiles.Recognised(port)})" : c.Name)];
        ComboBox box = Choice("Profile", "Which device this is, when its name is not recognised", names);
        Follow(host, box, () => choices.FindIndex(c => c.Id == host.ProfileOf(port)), i => host.ChooseProfile(port, choices[i].Id));
        return box;
    }

    /// <summary>Opens or closes the simulator.</summary>
    /// <param name="host">The displays.</param>
    /// <returns>The button.</returns>
    public static ToggleButton Simulator(DisplayHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        ToggleButton button = new() { Content = "Simulator", ToolTip = "The display in a window", Padding = new Thickness(8, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center };
        void Show() => button.IsChecked = host.SimulatorOpen;
        Show();
        button.Click += (_, _) => host.ShowSimulator(button.IsChecked == true);
        button.Loaded += (_, _) =>
        {
            host.Changed -= Show;
            host.Changed += Show;
            Show();
        };
        button.Unloaded += (_, _) => host.Changed -= Show;
        return button;
    }

    private static ComboBox Choice(string name, string tip, string[] items)
    {
        ComboBox box = new() { ItemsSource = items, MinWidth = 120, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static void Follow(DisplayHost host, ComboBox box, Func<int> now, Action<int> choose)
    {
        bool showing = false;
        void Show()
        {
            showing = true;
            try
            {
                box.SelectedIndex = now();
            }
            finally
            {
                showing = false;
            }
        }

        Show();
        box.SelectionChanged += (_, _) =>
        {
            if (!showing && box.SelectedIndex >= 0) choose(box.SelectedIndex);
        };
        box.Loaded += (_, _) =>
        {
            host.Changed -= Show;
            host.Changed += Show;
            Show();
        };
        box.Unloaded += (_, _) => host.Changed -= Show;
    }
}
