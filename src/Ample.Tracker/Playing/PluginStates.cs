namespace Ample.Tracker.Playing;

/// <summary>What a slot gives the host: the bytes, or why there are none.</summary>
internal sealed record HostState(byte[]? Bytes, TrackerIssue? Why);

/// <summary>The states of VST2 plugins, as a module keeps them and as the host of AMPLE takes them. A module has either four zero bytes and
/// the values of all parameters as floats, or the word fEvN and a chunk that only the plugin understands. The program number says which
/// chunk: below 0 it is one program, else the whole bank.</summary>
internal static class PluginStates
{
    private const int Chunk = 0x4E764566;
    private const int Wrapped = 0x43636E4B;
    private const int ProgramChunk = 0x46504368;
    private const int BankChunk = 0x46424368;
    private const int ProgramValues = 0x4678436B;
    private const int BankValues = 0x4678426B;

    /// <summary>The state of a slot for the host.</summary>
    internal static HostState Of(TrackerPlugin plugin, string backend)
    {
        if (plugin.Magic != TrackerPlugin.Vst2) return Without(plugin, "is no VST2 plugin, so it has no state for a plugin host");
        if (backend != "vst2") return Without(plugin, "has the settings of a VST2 plugin; another kind of plugin cannot read them");
        byte[] data = plugin.Data.ToArray();
        if (data.Length < 4) return new HostState(null, null);
        int kind = DataWords.Int(data, 0);
        if (kind == 0) return new HostState(Values(plugin.Program, data, 4, (data.Length - 4) / 4, false), null);
        if (kind != Chunk && DataWords.Big(data, 0) != Wrapped) return Without(plugin, "has settings in a form that AMPLE does not know");
        int at = kind == Chunk ? 4 : 0;
        if (data.Length < at + 28 || DataWords.Big(data, at) != Wrapped) return new HostState(Tagged(plugin.Program < 0 ? 3 : 1, data, at, data.Length - at), null);
        return Unwrap(plugin, data, at);
    }

    /// <summary>Opens a program or a bank that is stored as a preset file: a head of 28 bytes, high bytes first, then what it holds.</summary>
    private static HostState Unwrap(TrackerPlugin plugin, byte[] data, int at)
    {
        int form = DataWords.Big(data, at + 8), count = DataWords.Big(data, at + 24);
        if (form == ProgramChunk || form == BankChunk)
        {
            int size = at + 28 + (form == ProgramChunk ? 28 : 128);
            if (size + 4 > data.Length) return Without(plugin, "has a preset that is cut off");
            int length = DataWords.Big(data, size);
            if (length < 0 || length > data.Length - size - 4) return Without(plugin, "has a preset that is cut off");
            return new HostState(Tagged(form == ProgramChunk ? 3 : 1, data, size + 4, length), null);
        }

        if (form == ProgramValues)
        {
            if (count < 0 || count > (data.Length - at - 56) / 4) return Without(plugin, "has a preset that is cut off");
            return new HostState(Values(plugin.Program, data, at + 56, count, true), null);
        }

        if (form != BankValues || count <= 0) return Without(plugin, "has a preset in a form that AMPLE does not know");
        int first = at + 156;
        if (first + 28 > data.Length) return Without(plugin, "has a preset that is cut off");
        int values = DataWords.Big(data, first + 24);
        if (values < 0 || values > data.Length / 4) return Without(plugin, "has a preset that is cut off");
        long place = first + (long)Math.Clamp(plugin.Program, 0, count - 1) * (56 + values * 4) + 56;
        if (place + values * 4 > data.Length) return Without(plugin, "has a preset that is cut off");
        return new HostState(Values(plugin.Program, data, (int)place, values, true), null);
    }

    private static HostState Without(TrackerPlugin plugin, string why) =>
        new(null, new TrackerIssue("AMP7051", TrackerSeverity.Warning, $"Plugin {plugin.Slot} ({NameOf(plugin)}) {why}.", TrackerPlace.None));

    private static string NameOf(TrackerPlugin plugin) => plugin.Name.Length > 0 ? plugin.Name : plugin.Library.Length > 0 ? plugin.Library : "without a name";

    private static byte[] Tagged(int tag, byte[] data, int from, int length)
    {
        byte[] state = new byte[length + 1];
        state[0] = (byte)tag;
        for (int i = 0; i < length; i++) state[i + 1] = data[from + i];
        return state;
    }

    /// <summary>The number of the program and the values as floats, low byte first.</summary>
    private static byte[] Values(int program, byte[] data, int from, int count, bool highFirst)
    {
        byte[] state = new byte[5 + count * 4];
        state[0] = 2;
        DataWords.Put(state, 1, Math.Max(0, program));
        for (int i = 0; i < count; i++) DataWords.Put(state, 5 + i * 4, highFirst ? DataWords.Big(data, from + i * 4) : DataWords.Int(data, from + i * 4));
        return state;
    }

    /// <summary>The slot with a state of the host.</summary>
    internal static TrackerPlugin With(TrackerPlugin plugin, string backend, byte[] state)
    {
        if (plugin.Magic != TrackerPlugin.Vst2 || backend != "vst2") throw new ArgumentException("Only a VST2 plugin can put its settings into a module.");
        int tag = state.Length > 0 ? state[0] : 0;
        bool good = tag == 1 || tag == 3 || (tag == 2 && state.Length >= 5 && state.Length % 4 == 1);
        if (!good) throw new ArgumentException("The state of the plugin has another form.");
        int skip = tag == 2 ? 5 : 1;
        byte[] data = new byte[4 + state.Length - skip];
        DataWords.Put(data, 0, tag == 2 ? 0 : Chunk);
        for (int i = skip; i < state.Length; i++) data[4 + i - skip] = state[i];
        int program = tag == 3 ? -1 : tag == 2 ? DataWords.Int(state, 1) : Math.Max(0, plugin.Program);
        return plugin with { Data = data, Program = program };
    }
}
