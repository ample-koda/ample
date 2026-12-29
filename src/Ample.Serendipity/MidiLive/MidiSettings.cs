using System.Globalization;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>What the person chose for one MIDI port. A song or a project never names a port: this is kept in the Studio's own settings.</summary>
public sealed class MidiPortSettings
{
    /// <summary>Gets or sets the role: <c>keyboard</c>, <c>control</c> or <c>off</c>; empty for what the device says.</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>Gets or sets whether channel 10 (the pads) plays the drums; off, it plays the chosen block.</summary>
    public bool Channel10IsDrums { get; set; } = true;

    /// <summary>Gets or sets whether the clock, start, stop and the song position are sent to this port.</summary>
    public bool ClockOut { get; set; }

    /// <summary>Gets or sets how much later (milliseconds; negative is earlier) the clock and the notes are sent to this port.</summary>
    public int DelayMs { get; set; }

    /// <summary>Gets or sets the channel that is listened to: 0 for all, 1 to 16 for one; null for the channel of all devices.</summary>
    public int? Channel { get; set; }

    /// <summary>Gets or sets how hard a key of this device sounds (<see cref="VelocityCurves.Names"/>), or null for the choice of all devices.</summary>
    public string? KeysVelocity { get; set; }

    /// <summary>Gets or sets how hard a pad of this device sounds, or null for the choice of all devices.</summary>
    public string? PadsVelocity { get; set; }

    /// <summary>Gets or sets whether start, stop, continue and the song position of this device control the song, or null for the choice of all devices.</summary>
    public bool? TransportIn { get; set; }

    /// <summary>The role as chosen, or null.</summary>
    /// <returns>The role.</returns>
    public MidiPortRole? ChosenRole() => Role switch
    {
        "keyboard" => MidiPortRole.Keyboard,
        "control" => MidiPortRole.Control,
        "off" => MidiPortRole.Off,
        _ => null,
    };
}

/// <summary>Where the notes of a clip are sent (kept in the Studio's settings, per project and clip).</summary>
public sealed class MidiOutSetting
{
    /// <summary>Gets or sets the name of the port.</summary>
    public string Port { get; set; } = string.Empty;

    /// <summary>Gets or sets the channel, 1 to 16.</summary>
    public int Channel { get; set; } = 1;
}

/// <summary>What the person chose for MIDI (kept in the Studio's own settings).</summary>
public sealed class MidiSettings
{
    /// <summary>The most ports, and the most clips of a project, that are kept.</summary>
    public const int MostPorts = 64;

    /// <summary>The most kits whose pads are kept.</summary>
    public const int MostKits = 256;

    /// <summary>Gets or sets whether MIDI in is on (it comes back on at the next start).</summary>
    public bool On { get; set; }

    /// <summary>Gets or sets the channel that is listened to: 0 for all, 1 to 16 for one.</summary>
    public int Channel { get; set; }

    /// <summary>Gets or sets the MIDI-learn bindings of each project (K3): the project folder and the bindings as JSON text (<see cref="KnobLearnState.Serialize"/>).</summary>
    public Dictionary<string, string> Learn { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The most characters of the mappings of the person.</summary>
    public const int MostGlobal = 256_000;

    /// <summary>Gets or sets the mappings that hold in every project, as JSON text, or null.</summary>
    public string? GlobalMappings { get; set; }

    /// <summary>Gets or sets the choices per port, by its name.</summary>
    public Dictionary<string, MidiPortSettings> Ports { get; set; } = [];

    /// <summary>Gets or sets how hard a key sounds (<see cref="VelocityCurves.Names"/>).</summary>
    public string KeysVelocity { get; set; } = VelocityCurves.Linear;

    /// <summary>Gets or sets how hard a pad sounds.</summary>
    public string PadsVelocity { get; set; } = VelocityCurves.Linear;

    /// <summary>
    /// Gets or sets the pads of each kit (<see cref="KitPads.KeyOf"/>) that play another drum than their own note: the note of the pad and the note of the drum.
    /// </summary>
    public Dictionary<string, Dictionary<string, int>> PadMaps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the notes of the 16 pads of a layout (<see cref="Controls.PadLayout.Id"/>) that lie elsewhere on the person's device.</summary>
    public Dictionary<string, List<int>> PadNotes { get; set; } = [];

    /// <summary>Gets or sets the own sound of the keyboard that was chosen last (a General MIDI program, 0 to 127).</summary>
    public int OwnProgram { get; set; }

    /// <summary>Gets or sets what was kept of sound sets: the favourite songs (in every project) and what was used last.</summary>
    public SoundSetSettings SoundSets { get; set; } = new();

    /// <summary>Gets or sets the choices for recording.</summary>
    public TakeSettings Take { get; set; } = new();

    /// <summary>Gets or sets whether a Launchkey is more than a keyboard: its buttons, lights and screen.</summary>
    public bool LaunchkeyIntegration { get; set; } = true;

    /// <summary>Gets or sets whether start, stop, continue and the song position of a device control the playback.</summary>
    public bool TransportIn { get; set; } = true;

    /// <summary>Gets or sets the port whose clock leads, or empty for the Studio's own.</summary>
    public string ClockInPort { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the tempo of <see cref="ClockInPort"/> is followed; off, only its start, stop and position are.</summary>
    public bool FollowClock { get; set; }

    /// <summary>Gets or sets whether the song goes on when the clock that is followed is lost.</summary>
    public bool ClockRunsOn { get; set; }

    /// <summary>Gets or sets the choices for the display of a device, its simulator and the profile per device.</summary>
    public Screens.DisplaySettings Display { get; set; } = new();

    /// <summary>Gets or sets the clips that are sent to a port: the project folder, the clip and where it goes.</summary>
    public Dictionary<string, Dictionary<string, MidiOutSetting>> Outputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The choices of a port, made when there are none yet.</summary>
    /// <param name="name">The name of the port.</param>
    /// <returns>The choices.</returns>
    public MidiPortSettings PortOf(string name)
    {
        if (!Ports.TryGetValue(name, out MidiPortSettings? port)) Ports[name] = port = new MidiPortSettings();
        return port;
    }

    /// <summary>Remembers the devices that were used, so they stay in the list when they are unplugged.</summary>
    /// <param name="names">The ports that are open.</param>
    /// <returns>True when one was new.</returns>
    public bool Remember(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        int before = Ports.Count;
        foreach (string name in names) if (Ports.Count < MostPorts && name.Length is > 0 and <= 200) PortOf(name);
        return Ports.Count != before;
    }

    /// <summary>Gets or sets the colours that were chosen for pads (<see cref="PadColour"/>), by the kit and the note of the pad.</summary>
    public Dictionary<string, Dictionary<string, string>> PadColours { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The colours that were chosen for the pads of a kit.</summary>
    /// <param name="kit">The kit.</param>
    /// <returns>The colours by the note of the pad; a pad without one has the colour of its drum.</returns>
    public IReadOnlyDictionary<int, PadColour> ColoursOf(string kit)
    {
        Dictionary<int, PadColour> colours = [];
        foreach ((string pad, string id) in Of(PadColours, kit) ?? []) if (NoteOf(pad) is { } note && PadColour.Of(id) is { } colour) colours[note] = colour;
        return colours;
    }

    /// <summary>Gives a pad of a kit a colour, or that of its drum.</summary>
    /// <param name="kit">The kit.</param>
    /// <param name="pad">The note of the pad.</param>
    /// <param name="colour">The colour, or null for the one of its drum.</param>
    public void ColourPad(string kit, int pad, PadColour? colour)
    {
        Dictionary<string, string> map = Own(PadColours, kit);
        string key = pad.ToString(CultureInfo.InvariantCulture);
        if (colour is null) map.Remove(key);
        else map[key] = colour.Id;
        Drop(PadColours, kit);
    }

    /// <summary>Another kit gets the pads and the colours of a kit, when it has none of its own.</summary>
    /// <param name="from">The kit that keeps them too.</param>
    /// <param name="to">The other one.</param>
    public void CopyKit(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return;
        if (Of(PadMaps, to) is null) foreach ((int pad, int drum) in PadsOf(from)) GivePad(to, pad, drum);
        if (Of(PadColours, to) is null) foreach ((int pad, PadColour colour) in ColoursOf(from)) ColourPad(to, pad, colour);
    }

    /// <summary>The pads of a kit as note numbers.</summary>
    /// <param name="kit">The kit.</param>
    /// <returns>The pads that have another drum.</returns>
    public IReadOnlyDictionary<int, int> PadsOf(string kit)
    {
        Dictionary<int, int> pads = [];
        foreach ((string pad, int drum) in Of(PadMaps, kit) ?? []) if (NoteOf(pad) is { } note) pads[note] = drum;
        return pads;
    }

    /// <summary>Gives a pad of a kit a drum; its own note is no choice and is not kept.</summary>
    /// <param name="kit">The kit.</param>
    /// <param name="pad">The note of the pad.</param>
    /// <param name="drum">The note of the drum.</param>
    public void GivePad(string kit, int pad, int drum)
    {
        Dictionary<string, int> map = Own(PadMaps, kit);
        string key = pad.ToString(CultureInfo.InvariantCulture);
        if (pad == drum) map.Remove(key);
        else map[key] = drum;
        Drop(PadMaps, kit);
    }

    /// <summary>Gives a kit these pads and no others.</summary>
    /// <param name="kit">The kit.</param>
    /// <param name="pads">The note of each pad and the note of its drum.</param>
    public void SetPads(string kit, IReadOnlyDictionary<int, int> pads)
    {
        ArgumentNullException.ThrowIfNull(pads);
        Own(PadMaps, kit).Clear();
        foreach ((int pad, int drum) in pads) GivePad(kit, pad, drum);
        Drop(PadMaps, kit);
    }

    // the choices of a kit: its own, else those an older version kept for every song of the project
    private static Dictionary<string, T>? Of<T>(Dictionary<string, Dictionary<string, T>> all, string kit) =>
        all.TryGetValue(kit, out Dictionary<string, T>? own) ? own : KitPads.OlderKey(kit) is { } older ? all.GetValueOrDefault(older) : null;

    // the choices of a kit to change: a song that goes by the older ones gets a copy
    private static Dictionary<string, T> Own<T>(Dictionary<string, Dictionary<string, T>> all, string kit)
    {
        if (all.TryGetValue(kit, out Dictionary<string, T>? own)) return own;
        own = Of(all, kit) is { } older ? new Dictionary<string, T>(older) : [];
        while (all.Count >= MostKits) all.Remove(all.Keys.First());
        return all[kit] = own;
    }

    // no choices are not kept, but where the older ones would count again
    private static void Drop<T>(Dictionary<string, Dictionary<string, T>> all, string kit)
    {
        if (all.TryGetValue(kit, out Dictionary<string, T>? own) && own.Count == 0 && !(KitPads.OlderKey(kit) is { } older && all.ContainsKey(older))) all.Remove(kit);
    }

    private static bool Rename<T>(Dictionary<string, Dictionary<string, T>> all, string from, string to)
    {
        if (Of(all, from) is not { } choices) return false;
        all.Remove(from);   // what an older version kept stays for the other songs
        all[to] = new Dictionary<string, T>(choices);
        return choices.Count > 0;
    }

    /// <summary>Forgets the places of a layout that are those it has by itself: only what lies elsewhere is a choice.</summary>
    public void DropUsualPlaces()
    {
        foreach (Controls.PadLayout layout in new[] { Controls.PadLayout.LaunchkeyMini37, Controls.PadLayout.Generic })
        {
            if (PadNotes.GetValueOrDefault(layout.Id) is { } notes && notes.SequenceEqual(layout.Notes)) PadNotes.Remove(layout.Id);
        }
    }

    /// <summary>A kit has another name: its pads go along. A map that name had already belonged to a block that is gone.</summary>
    /// <param name="from">The kit as it was called.</param>
    /// <param name="to">The kit as it is called now.</param>
    /// <returns>True when there were pads to take along.</returns>
    public bool RenameKit(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return false;
        bool colours = Rename(PadColours, from, to), drums = Rename(PadMaps, from, to);
        return colours || drums;
    }

    /// <summary>Whether start, stop, continue and the song position of a device control the song.</summary>
    /// <param name="port">The port.</param>
    /// <returns>The choice of the device, else the one for every device.</returns>
    public bool TransportOf(string port) => Ports.GetValueOrDefault(port)?.TransportIn ?? TransportIn;

    /// <summary>Gets or sets the output for the lights of the mappings of Perform that name no device, or empty.</summary>
    public string PerformLights { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the controller strip of Perform is folded.</summary>
    public bool PerformStripFolded { get; set; }

    /// <summary>Holds the values to their ranges (the file is text from disk).</summary>
    public void Normalize()
    {
        Channel = Math.Clamp(Channel, 0, 16);
        Learn ??= new(StringComparer.OrdinalIgnoreCase);
        if (Learn.Comparer != StringComparer.OrdinalIgnoreCase) Learn = new Dictionary<string, string>(Learn, StringComparer.OrdinalIgnoreCase);
        foreach (string key in Learn.Where(p => p.Value is null || p.Value.Length > 64_000).Select(p => p.Key).ToList()) Learn.Remove(key);   // a text from disk: bounded
        while (Learn.Count > 64) Learn.Remove(Learn.Keys.First());

        if (GlobalMappings is { Length: > MostGlobal }) GlobalMappings = null;
        Ports = (Ports ?? []).Where(p => p.Value is not null && p.Key.Length is > 0 and <= 200).Take(MostPorts).ToDictionary(p => p.Key, p => p.Value);
        foreach (MidiPortSettings port in Ports.Values)
        {
            if (port.ChosenRole() is null) port.Role = string.Empty;
            port.DelayMs = Math.Clamp(port.DelayMs, -500, 500);
            port.Channel = port.Channel is { } channel ? Math.Clamp(channel, 0, 16) : null;
            port.KeysVelocity = port.KeysVelocity is null ? null : VelocityCurves.Known(port.KeysVelocity);
            port.PadsVelocity = port.PadsVelocity is null ? null : VelocityCurves.Known(port.PadsVelocity);
        }

        KeysVelocity = VelocityCurves.Known(KeysVelocity);
        PadsVelocity = VelocityCurves.Known(PadsVelocity);
        Dictionary<string, Dictionary<string, int>> kits = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string kit, Dictionary<string, int>? map) in PadMaps ?? [])
        {
            if (map is null || kit.Length > 1000 || kits.Count >= MostKits) continue;
            Dictionary<string, int> pads = map.Where(p => NoteOf(p.Key) is not null && p.Value is >= 0 and <= 127).Take(128).ToDictionary(p => p.Key, p => p.Value);
            if (pads.Count > 0 || (map.Count == 0 && KitPads.OlderKey(kit) is not null)) kits[kit] = pads;   // none, where the older ones would count
        }

        PadMaps = kits;
        Dictionary<string, Dictionary<string, string>> coloured = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string kit, Dictionary<string, string>? map) in PadColours ?? [])
        {
            if (map is null || kit.Length > 1000 || coloured.Count >= MostKits) continue;
            Dictionary<string, string> pads = map.Where(p => NoteOf(p.Key) is not null && PadColour.Of(p.Value) is not null).Take(128).ToDictionary(p => p.Key, p => p.Value);
            if (pads.Count > 0 || (map.Count == 0 && KitPads.OlderKey(kit) is not null)) coloured[kit] = pads;
        }

        PadColours = coloured;
        PadNotes = (PadNotes ?? [])
            .Where(p => p.Key.Length is > 0 and <= 80 && p.Value is { Count: 16 } notes && notes.All(n => n is >= 0 and <= 127) && notes.Distinct().Count() == 16)
            .Take(MostKits).ToDictionary(p => p.Key, p => p.Value);
        DropUsualPlaces();
        OwnProgram = Math.Clamp(OwnProgram, 0, 127);
        SoundSets ??= new SoundSetSettings();
        SoundSets.Normalize();
        Take ??= new TakeSettings();
        Take.Normalize();
        ClockInPort = ClockInPort is { Length: <= 200 } ? ClockInPort : string.Empty;
        PerformLights = PerformLights is { Length: <= 200 } ? PerformLights : string.Empty;
        Display ??= new Screens.DisplaySettings();
        Display.Normalize();
        FollowClock &= ClockInPort.Length > 0;
        ClockChoice.Settle(this);   // a device that leads gets no clock, whatever the file says
        Dictionary<string, Dictionary<string, MidiOutSetting>> outputs = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string project, Dictionary<string, MidiOutSetting>? clips) in Outputs ?? [])
        {
            if (clips is null || outputs.Count >= 64) continue;
            outputs[project] = clips.Where(c => c.Key.Length is > 0 and <= 200 && c.Value is { Port.Length: > 0 and <= 200 })
                .Take(MostPorts).ToDictionary(c => c.Key, c => c.Value);
            foreach (MidiOutSetting to in outputs[project].Values) to.Channel = Math.Clamp(to.Channel, 1, 16);
        }

        Outputs = outputs;
    }

    private static int? NoteOf(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int note) && note <= 127 ? note : null;
}
