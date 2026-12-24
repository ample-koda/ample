using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes the plugin slots of a module and what names them.</summary>
internal static class PluginEdits
{
    private static bool IsSlot(EditState state, int slot)
    {
        if (slot >= 1 && slot <= ModelLimits.Plugins) return true;
        state.NotThere($"plugin slot {slot}: the slots are 1 to {ModelLimits.Plugins}");
        return false;
    }

    // A slot that has a plugin, or null and the command is refused.
    private static TrackerPlugin? At(EditState state, int slot)
    {
        TrackerPlugin? p = Statements.PluginAt(state.Now, slot);
        if (p is null) state.NotThere($"plugin in slot {slot}");
        return p;
    }

    // The slots with one of them set, or empty when the plugin is null, in the order of their numbers.
    private static void Put(EditState state, int slot, TrackerPlugin? plugin)
    {
        List<TrackerPlugin> all = [];
        bool put = plugin is null;
        foreach (TrackerPlugin p in state.Now.Plugins)
        {
            if (!put && p.Slot >= slot)
            {
                all.Add(plugin!);
                put = true;
            }

            if (p.Slot != slot) all.Add(p);
        }

        if (!put) all.Add(plugin!);
        state.Now = state.Now with { Plugins = [.. all] };
    }

    // The first number of the id of a plugin: 8 hex digits, or the 4 letters that stand in the file. -1 when it is neither.
    private static long Magic(string word)
    {
        if (word.Length == 8) return Num.Hex(word);
        if (word.Length != 4) return -1;
        double value = 0;
        for (int i = 3; i >= 0; i--)
        {
            if (word[i] < ' ' || word[i] > '~') return -1;
            value = value * 256 + word[i];
        }

        return (long)value;
    }

    private static TrackerPlugin? Named(EditState state, TrackerPlugin p, string id)
    {
        string[] words = id.Trim().Split(' ');
        long magic = words.Length == 2 ? Magic(words[0]) : -1, number = words.Length == 2 ? Num.Hex(words[1]) : -1;
        if (magic >= 0 && number >= 0) return p with { Magic = (uint)magic, Id = (uint)number };
        state.Bad("The id of a plugin is 4 letters or 8 hex digits, a space, and a number of up to 8 hex digits, such as PtsV 0A1B2C3D.");
        return null;
    }

    private static int RoutingOf(EditState state, string routing)
    {
        if (routing.Trim().Length == 0) return 0;
        SectionResult? r = EditRun.Parsed(state, "plugin", $"plugin 1 {{\nrouting {routing.Trim()}\n}}");
        return r is null ? 0 : r.Plugin!.Routing;
    }

    /// <summary>Sets a slot. What is null stays; an empty slot needs an id.</summary>
    internal static void Set(
        EditState state, int slot, string? id, string? name, string? library, int? mix, int? gain, double? dry, int? to, string? routing, int? program)
    {
        if (!IsSlot(state, slot)) return;
        TrackerPlugin? p = Statements.PluginAt(state.Now, slot);
        if (p is null && id is null)
        {
            state.NotThere($"plugin in slot {slot}; one with an id makes it");
            return;
        }

        p = p is null ? new TrackerPlugin(slot, 0, 0) : p;
        if (id is not null)
        {
            TrackerPlugin? other = Named(state, p, id);
            if (other is null) return;

            // The settings of one plugin mean nothing to another.
            TrackerPlugin bare = new TrackerPlugin(slot, other.Magic, other.Id) with { MixMode = p.MixMode, Gain = p.Gain, DryWet = p.DryWet, Output = p.Output, Routing = p.Routing };
            p = other.Magic == p.Magic && other.Id == p.Id ? p : bare;
        }

        if ((name is not null && !EditRun.IsLine(state, "A name", name)) || (library is not null && !EditRun.IsLine(state, "A library", library))) return;
        if (mix is not null && !state.Within("The mix mode", mix.Value, 0, 255)) return;
        if (gain is not null && !state.Within("The gain", gain.Value, 0, 255)) return;
        if (dry is not null && !state.Within("The dry part", dry.Value, 0, 1)) return;
        if (program is not null && !state.Within("The program", program.Value, 0, 999999999)) return;
        if (to is not null && to.Value != 0 && (to.Value <= slot || to.Value > ModelLimits.Plugins))
        {
            state.Bad($"Slot {slot} can go to the master (0) or to a slot behind it, up to {ModelLimits.Plugins}; not to {to.Value}.");
            return;
        }

        int bits = routing is null ? p.Routing : RoutingOf(state, routing);
        if (state.Refused) return;
        Put(state, slot, p with
        {
            Name = name ?? p.Name,
            Library = library ?? p.Library,
            MixMode = (byte)(mix ?? p.MixMode),
            Gain = (byte)(gain ?? p.Gain),
            DryWet = (float)(dry ?? p.DryWet),
            Output = to ?? p.Output,
            Routing = (byte)bits,
            Program = program ?? p.Program,
        });
    }

    /// <summary>Sets a parameter of a slot whose state is a list of values, from 0.</summary>
    internal static void Parameter(EditState state, int slot, int index, double value)
    {
        TrackerPlugin? p = At(state, slot);
        if (p is null) return;
        byte[] data = p.Data.ToArray();
        bool listed = p.Magic == TrackerPlugin.Dmo && data.Length % 4 == 0 && (data.Length == 0 || (data.Length >= 4 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 0));
        if (!listed)
        {
            state.Bad($"The state of the plugin in slot {slot} is its own data, not a list of values.");
            return;
        }

        if (!state.Within("The number of a parameter", index, 0, 255) || !state.Within("The value", value, -1000000, 1000000)) return;
        byte[] made = new byte[Math.Max(data.Length, 8 + index * 4)];
        for (int i = 0; i < data.Length; i++) made[i] = data[i];
        int bits = BitConverter.SingleToInt32Bits((float)value);
        for (int i = 0; i < 4; i++) made[4 + index * 4 + i] = (byte)(bits >> (i * 8));
        Put(state, slot, p with { Data = made });
    }

    /// <summary>Sets the own data of a plugin.</summary>
    internal static void SetState(EditState state, int slot, string base64)
    {
        TrackerPlugin? p = At(state, slot);
        if (p is null) return;
        byte[]? data = Base64Text.Read(base64);
        if (data is null) state.Bad("The state is no base64 text.");
        else Put(state, slot, p with { Data = data });
    }

    // Changes every number of a slot in the channels, instruments, other slots and MIDI mappings: to[old] is the new one, 0 is none.
    private static void Renamed(EditState state, int[] to)
    {
        List<TrackerChannel> channels = [];
        foreach (TrackerChannel c in state.Now.Channels) channels.Add(to[c.Plugin] == c.Plugin ? c : c with { Plugin = to[c.Plugin] });
        List<TrackerPlugin> plugins = [];
        foreach (TrackerPlugin p in state.Now.Plugins) plugins.Add(to[p.Output] == p.Output ? p : p with { Output = to[p.Output] });
        state.Now = state.Now with { Channels = [.. channels], Plugins = [.. plugins], MidiMappings = Mapped(state.Now.MidiMappings.ToArray(), to) };
        for (int n = 1; n <= state.Now.Instruments.Length; n++)
        {
            TrackerInstrument i = state.Now.Instruments[n - 1];
            if (to[i.Plugin] != i.Plugin) state.SetInstrument(n, i with { Plugin = to[i.Plugin] });
        }
    }

    // The MIDI mappings with other slots. One is a byte of flags (its highest two bits say how long the number of the parameter is),
    // two bytes of the event, the slot, and the number of the parameter. A mapping of a slot that went goes too.
    private static byte[] Mapped(byte[] old, int[] to)
    {
        List<byte> made = [];
        for (int at = 0; at < old.Length;)
        {
            int size = 4 + (1 << (old[at] >> 6)), end = Math.Min(at + size, old.Length);
            int slot = at + 3 < end ? old[at + 3] : 0, now = slot < to.Length ? to[slot] : slot;
            for (int i = at; i < end && (slot == 0 || now != 0); i++) made.Add(i == at + 3 ? (byte)now : old[i]);
            at = end;
        }

        return made.ToArray();
    }

    // Whether a channel, an instrument or another slot names a slot.
    private static int Uses(TrackerModule m, int slot)
    {
        int uses = 0;
        foreach (TrackerChannel c in m.Channels) uses += c.Plugin == slot ? 1 : 0;
        foreach (TrackerInstrument i in m.Instruments) uses += i.Plugin == slot ? 1 : 0;
        foreach (TrackerPlugin p in m.Plugins) uses += p.Output == slot ? 1 : 0;
        return uses;
    }

    private static int[] Same()
    {
        int[] to = new int[256];
        for (int i = 0; i < to.Length; i++) to[i] = i;
        return to;
    }

    /// <summary>Empties a slot. Channels, instruments and slots that name it let go.</summary>
    internal static void Delete(EditState state, int slot)
    {
        TrackerPlugin? p = At(state, slot);
        if (p is null) return;
        int uses = Uses(state.Now, slot);
        if (uses > 0) state.StillUsed($"{uses} {(uses == 1 ? "place" : "places")} of the module named slot {slot} and {(uses == 1 ? "lets" : "let")} go of it.");
        Put(state, slot, null);
        int[] to = Same();
        to[slot] = 0;
        Renamed(state, to);
    }

    /// <summary>Swaps two slots, and every number that names them. A slot may then go to one in front of it: that one is told.</summary>
    internal static void Move(EditState state, int slot, int to)
    {
        if (!IsSlot(state, slot) || !IsSlot(state, to)) return;
        TrackerPlugin? a = Statements.PluginAt(state.Now, slot), b = Statements.PluginAt(state.Now, to);
        if (a is null && b is null) state.NotThere($"plugin in slot {slot} or {to}");
        if (state.Refused || slot == to) return;
        Put(state, slot, b is null ? null : b with { Slot = slot });
        Put(state, to, a is null ? null : a with { Slot = to });
        int[] all = Same();
        all[slot] = to;
        all[to] = slot;
        state.Move("plugin", all);
        Renamed(state, all);
        foreach (TrackerPlugin p in state.Now.Plugins)
        {
            if (p.Output == 0 || p.Output > p.Slot) continue;
            string what = $"Slot {p.Slot} goes to slot {p.Output} in front of it now: it cannot be heard there. Give it another way.";
            state.Issues.Add(new TrackerIssue("AMP7094", TrackerSeverity.Warning, what, TrackerPlace.None));
        }
    }
}
