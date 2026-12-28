using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Serendipity.Plugins;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>
/// The plugin slots of the module: what each wants, whether this computer has it and may run it, where its sound goes, and its own window. A module only gives the number of a
/// plugin; the program that runs is always one that is installed here and that its owner approved in the Plugins window.
/// </summary>
public sealed class TrackerPluginPanel : TrackerPanel
{
    private readonly ComboBox which;
    private readonly TextBlock none, state;
    private readonly TrackerFieldPanel fields;
    private readonly StackPanel inBlock = new();
    private readonly CheckBox enabled = new() { Content = "Plays", Margin = new Thickness(0, 0, 0, 6) };
    private readonly ComboBox mapped = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TrackerDial mix;
    private readonly Button open;
    private readonly Dictionary<int, PluginWindowSession> windows = [];
    private IReadOnlyList<TrackerPluginMatch> matches = [];
    private TrackerModule? matchedFor;
    private string matchedText = string.Empty;
    private int look;
    private bool filling;
    private int mixOf;   // the slot the mix belongs to for MIDI Learn

    /// <summary>Initializes a new instance of the <see cref="TrackerPluginPanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerPluginPanel(TrackerView view)
        : base(view)
    {
        which = Choice("Plugin slot", number =>
        {
            Controller.Slot = number;
            Refresh();
        });
        open = TrackerView.Tool("Open its window…", "Open the plugin's window", "The plugin's own window; what you change there is kept with the song", () => _ = OpenAsync());
        Bar(Command("Add or change…", "plugin-set"), open,
            TrackerView.Tool("Plugins of this computer…", "Plugins of this computer", "Which plugins are installed, and which may run", () =>
                new PluginManagerWindow { Owner = Window.GetWindow(View) }.Show()),
            More("Plugins"));
        none = Line();
        state = Line(false);
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        Children.Add(inBlock);
        AutomationProperties.SetName(enabled, "Plugin plays");
        enabled.Click += (_, _) => Set("enabled", enabled.IsChecked == true ? "on" : "off");
        AutomationProperties.SetName(mapped, "Plugin to use");
        mapped.SelectionChanged += (_, _) =>
        {
            if (!filling && mapped.SelectedItem is ComboBoxItem { Tag: string id }) Set("id", id);
        };
        mix = new TrackerDial("Plugin mix", 0, 100, v => Task.FromResult(Set("mix", $"{v} %")), unit: "%");
        inBlock.Children.Add(enabled);
        inBlock.Children.Add(new TextBlock { Text = "Plugin to use (this block only)" });
        inBlock.Children.Add(mapped);
        inBlock.Children.Add(new TextBlock { Text = "Mix" });
        inBlock.Children.Add(mix);
        fields = new TrackerFieldPanel(Controller, "plugin");
        Children.Add(fields);
        Unloaded += (_, _) => CloseWindows();
    }

    /// <inheritdoc/>
    public override void Refresh()
    {
        if (Module is not { } module) return;
        int slot = Controller.Slot;
        if (module.Plugins.Length > 0 && !module.Plugins.Any(p => p.Slot == slot)) slot = Controller.Slot = module.Plugins[0].Slot;
        Fill(which, [.. module.Plugins.Select(p => (p.Slot, p.Name.Length > 0 ? p.Name : p.Library))], slot);
        bool there = module.Plugins.Any(p => p.Slot == slot);
        none.Text = there ? string.Empty : "This module uses no plugins.";
        none.Visibility = there ? Visibility.Collapsed : Visibility.Visible;
        which.Visibility = state.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
        fields.Show(there ? slot : -1);
        inBlock.Visibility = there && Controller.Host.SetBlock is not null ? Visibility.Visible : Visibility.Collapsed;
        ShowMatch();
        string text = Controller.Document?.Host ?? string.Empty;
        if (there && (!ReferenceEquals(matchedFor, module) || matchedText != text)) _ = MatchAsync(module, text);
    }

    // the list of installed plugins and their files are read on another thread
    private async Task MatchAsync(TrackerModule module, string text)
    {
        (matchedFor, matchedText) = (module, text);
        int mine = ++look;
        string root = Controller.Host.ProjectRoot;
        IReadOnlyList<TrackerPluginLine> lines = Lines();
        try
        {
            IReadOnlyList<TrackerPluginMatch> found = await Task.Run(() => new TrackerPluginHosting(() => PluginCatalog.Plugins, (_, _, _) => throw new InvalidOperationException("Only looks."))
                .Match(new TrackerPluginRequest(root, module, TrackerDependencies.Plugins(module), lines, 44100, true)));
            if (mine != look) return;
            matches = found;
            ShowMatch();
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            if (mine == look) state.Text = ex.Message;
        }
    }

    private const string LiveNote = "In Fuse, Jam, dynamic and quick it plays live, approximate; exact and Build use the take.";

    private IReadOnlyList<TrackerPluginLine> Lines() => View.SettingsOfBlock?.Plugins ?? [];

    private void ShowMatch()
    {
        int slot = Controller.Slot;
        TrackerPluginMatch? m = matches.FirstOrDefault(x => x.Need.Slot == slot);
        TrackerPluginLine? line = Lines().LastOrDefault(l => l.Slot == slot);
        state.Text = m is null ? "Looking for the plugin…" : m.Need.Format is "dmo" or "builtin" && !m.Mapped ? "AMPLE plays this one itself."
            : m.Why.Length > 0 ? m.Why + " In this editor the slot is silent." : $"{m.Plugin!.Name} {m.Plugin.Version} plays this slot. {LiveNote}";
        open.IsEnabled = m is { Why.Length: 0, Plugin.Foreign.HasWindow: true } && (Controller.Editable || Controller.Host.SetBlock is not null);
        enabled.IsChecked = line?.Enabled ?? true;
        if (Controller.Host.SetBlock is not null && mixOf != slot)
        {
            mixOf = slot;
            mix.Learn(Controller.Host.LearnOf($"plugin{slot.ToString(CultureInfo.InvariantCulture)}.mix"), Controller.Host.Refused, v => Task.FromResult(Set(slot, "mix", $"{v} %")));
        }

        mix.Show((line?.Mix ?? 10000) / 100);
        filling = true;
        try
        {
            string id = line?.Id ?? string.Empty;
            List<(string Id, string Name)> choices = [(string.Empty, "What the module asks for"), .. PluginCatalog.Plugins.Where(p => p.Foreign is not null).Select(p => (p.Id,
                p.Name)).DistinctBy(p => p.Id)];
            if (id.Length > 0 && !choices.Any(c => c.Id == id)) choices.Add((id, id + " (not installed)"));
            if (mapped.Items.Count != choices.Count || !mapped.Items.OfType<ComboBoxItem>().Select(i => (string)i.Tag).SequenceEqual(choices.Select(c => c.Id)))
            {
                mapped.Items.Clear();
                foreach ((string i, string n) in choices) mapped.Items.Add(new ComboBoxItem { Content = n, Tag = i });
            }

            mapped.SelectedIndex = choices.FindIndex(c => c.Id == id);
        }
        finally
        {
            filling = false;
        }
    }

    private bool Set(string option, string value) => Set(Controller.Slot, option, value);

    private bool Set(int slot, string option, string value)
    {
        if (Controller.Host.SetBlock is not { } set) return false;
        set([($"plugin{slot.ToString(CultureInfo.InvariantCulture)}.{option}", value)], $"Plugin {slot}: {option}");
        return true;
    }

    private async Task OpenAsync()
    {
        int slot = Controller.Slot;
        if (windows.ContainsKey(slot) || Module is not { } module || matches.FirstOrDefault(m => m.Need.Slot == slot) is not { Plugin: { } plugin, Why.Length: 0 } match) return;
        string root = Controller.Host.ProjectRoot;
        try
        {
            byte[]? before = await Task.Run(() => TrackerPluginHosting.StateOf(root, module, match));
            double tempo = module.Sequences.Length > 0 ? module.Sequences[0].Tempo / 10000.0 : 125;
            PluginSetup setup = new(44100, TrackerPluginSlots.Quantum, tempo, 0UL, new Dictionary<string, double>(StringComparer.Ordinal), before) { Live = true };
            long owner = Window.GetWindow(View) is { } main ? new WindowInteropHelper(main).Handle.ToInt64() : 0;
            string title = $"{plugin.Name} · {Controller.Host.Name}, slot {slot}";
            PluginWindowSession session = await Task.Run(() => PluginWindowSession.OpenAsync(plugin, setup, title, owner, false, CancellationToken.None));
            windows[slot] = session;
            // what the hand does in the window is kept when it rests
            DispatcherTimer rest = UiTurn.Rest(TimeSpan.FromSeconds(1));
            rest.Tick += async (_, _) =>
            {
                rest.Stop();
                await KeepAsync(slot, plugin, session);
            };
            void Moved() => Dispatcher.BeginInvoke(() =>
            {
                rest.Stop();
                rest.Start();
            });
            session.StateChanged += Moved;
            session.Edited += (_, _, _) => Moved();
            session.Closed += () => Dispatcher.BeginInvoke(async () =>
            {
                bool waits = rest.IsEnabled;
                rest.Stop();
                if (waits) await KeepAsync(slot, plugin, session);
                windows.Remove(slot);
                session.Dispose();
            });
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            state.Text = "The plugin window did not open: " + ex.Message;
        }
    }

    // for a block the state is a file that its line names; for a module text it goes into the slot
    private async Task KeepAsync(int slot, InstalledPlugin plugin, PluginWindowSession session)
    {
        try
        {
            if (await session.GetStateAsync(CancellationToken.None) is not { Length: > 0 } bytes) return;
            string root = Controller.Host.ProjectRoot;
            if (Controller.Host.SetBlock is { } set)
            {
                string id = await Task.Run(() => TrackerPluginHosting.KeepState(root, plugin, bytes));
                set([($"plugin{slot.ToString(CultureInfo.InvariantCulture)}.state", id)], $"Kept the settings of {plugin.Name}");
            }
            else if (Module?.Plugins.FirstOrDefault(p => p.Slot == slot) is { } old && Controller.Editable)
            {
                TrackerPlugin next = TrackerPluginState.WithHostState(old, TrackerPluginHosting.BackendOf(plugin.Foreign!.Format), bytes);
                await Controller.Run(new TrackerEditCommand.PluginStateSet(slot, Convert.ToBase64String(next.Data.Span)), $"Kept the settings of {plugin.Name}");
            }
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            state.Text = "The settings of the plugin were not kept: " + ex.Message;
        }
    }

    private void CloseWindows()
    {
        // a tab that is only hidden is unloaded too: its windows stay while the workspace has a window
        if (Window.GetWindow(View) is not null) return;
        foreach (PluginWindowSession session in windows.Values.ToList()) session.Dispose();
        windows.Clear();
    }
}
