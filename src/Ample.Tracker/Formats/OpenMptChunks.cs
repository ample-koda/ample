// After OpenMPT soundlib/Load_it.cpp and plugins/PlugInterface.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>The parts that ModPlug and OpenMPT put in XM and IT files: a message, macros, names, plugins.</summary>
internal static class OpenMptChunks
{
    /// <summary>The bytes of the block of macros: 153 texts of 32.</summary>
    internal const int MacroBytes = 4896;

    /// <summary>Reads the parts from where the reader is, until something else comes.</summary>
    internal static void Read(ReadContext r, ModuleDraft d, CodePage page)
    {
        Bytes b = r.File;
        while (true)
        {
            long at = r.End, size = b.U32(at + 4);
            if (b.Left(at, 8) < 8 || size > b.Length - at - 8) return;
            long from = at + 8;
            if (b.Is(at, "text"))
            {
                d.Message = TextCodec.Message(b.Take(from, size), page);
            }
            else if (b.Is(at, "MIDI"))
            {
                d.Macros = Macros(b, from, (int)size);
            }
            else if (b.Is(at, "PNAM"))
            {
                for (int i = 0; i < d.Patterns.Count && (i + 1) * 32L <= size; i++) d.Patterns[i] = d.Patterns[i] with { Name = TextCodec.Field(b, from + i * 32L, 32, page) };
                Later(d, "PNAM", from, size, b, d.Patterns.Count == 0);
            }
            else if (b.Is(at, "CNAM"))
            {
                d.NeedChannels((int)Math.Min(size / 20, ModelLimits.Channels));
                for (int i = 0; i < d.Channels.Count && (i + 1) * 20L <= size; i++) d.Channels[i] = d.Channels[i] with { Name = TextCodec.Field(b, from + i * 20L, 20, page) };
            }
            else if (b.Is(at, "CHFX"))
            {
                d.NeedChannels((int)Math.Min(size / 4, ModelLimits.Channels));
                for (int i = 0; i < d.Channels.Count && (i + 1) * 4L <= size; i++) d.Channels[i] = d.Channels[i] with { Plugin = (int)Math.Min(b.U32(from + i * 4L), ModelLimits.Plugins) };
            }
            else if (SlotOf(b, at) > 0 && size >= 132)
            {
                Plugin(r, d, SlotOf(b, at), from, size);
            }
            else
            {
                return;
            }

            r.Reach(from + size);
        }
    }

    // In an IT file the names of the patterns stand before the patterns: they wait among the extras until there are any.
    private static void Later(ModuleDraft d, string id, long from, long size, Bytes b, bool wait)
    {
        if (wait) d.Extras.Add(new TrackerExtra(id, ExtraPlace.Header, -1, b.Take(from, size)));
    }

    /// <summary>Gives the patterns the names that waited for them.</summary>
    internal static void NamePatterns(ModuleDraft d, CodePage page)
    {
        for (int i = d.Extras.Count - 1; i >= 0; i--)
        {
            TrackerExtra waiting = d.Extras[i];
            if (waiting.Order != -1 || waiting.Id != "PNAM") continue;
            d.Extras.RemoveAt(i);
            byte[] names = waiting.Data.ToArray();
            for (int p = 0; p < d.Patterns.Count && (p + 1) * 32 <= names.Length; p++)
            {
                d.Patterns[p] = d.Patterns[p] with { Name = TextCodec.Decode(names.AsSpan(p * 32, 32).ToArray(), page) };
            }
        }
    }

    /// <summary>The number of a plugin slot from the name of its part (FX00 is 1, F100 is 101); 0 when it is no such name.</summary>
    internal static int SlotOf(Bytes b, long at)
    {
        if (b.U8(at) != 'F') return 0;
        int high = b.U8(at + 1), ten = b.U8(at + 2) - '0', one = b.U8(at + 3) - '0';
        if (ten < 0 || ten > 9 || one < 0 || one > 9) return 0;
        int slot = high == 'X' ? ten * 10 + one + 1 : high >= '1' && high <= '9' ? (high - '0') * 100 + ten * 10 + one + 1 : 0;
        return slot > ModelLimits.Plugins ? 0 : slot;
    }

    /// <summary>The name of the part of a plugin slot.</summary>
    internal static string NameOf(int slot)
    {
        int n = slot - 1;
        string low = Foundations.Num.Text(n % 100).PadLeft(2, '0');
        return n < 100 ? "FX" + low : "F" + Foundations.Num.Text(n / 100) + low;
    }

    private static void Plugin(ReadContext r, ModuleDraft d, int slot, long at, long size)
    {
        Bytes b = r.File;
        int output = (int)(b.U32(at + 12) & 0xFF), program = 0;
        double dry = 0;
        long data = Math.Min(b.U32(at + 128), size - 132), p = at + 136 + data;

        // the length of what follows the data; a slot may end right after it (ReadMixPluginChunk, Load_it.cpp 2268-2310 of OpenMPT)
        long end = p > at + size ? p : Math.Min(at + size, p + b.U32(p - 4));
        while (p + 8 <= end)
        {
            if (b.Is(p, "DWRT"))
            {
                dry = b.F32(p + 4);
                if (!double.IsFinite(dry))
                {
                    dry = 0;
                    r.Issues.Warn("AMP7044", $"The dry part of plugin {slot} is no number: 0 is taken.", new TrackerPlace(ByteOffset: p, Chunk: NameOf(slot)));
                }

                p += 8;
            }
            else if (b.Is(p, "PROG"))
            {
                program = Math.Max(0, b.S32(p + 4));
                p += 8;
            }
            else
            {
                p += 8 + b.U32(p + 4);
            }
        }

        byte[] reserved = new byte[17];
        reserved[0] = (byte)b.U8(at + 11);
        for (int i = 0; i < 16; i++) reserved[i + 1] = (byte)b.U8(at + 16 + i);
        bool any = false;
        foreach (byte v in reserved) any |= v != 0;
        long magic = b.U32(at), id = b.U32(at + 4);
        string name = TextCodec.Stop(b, at + 32, 32, CodePage.Windows), library = TextCodec.Stop(b, at + 64, 64, CodePage.Windows);
        if (magic == 0 && id == 0) return;
        foreach (TrackerPlugin have in d.Plugins)
        {
            if (have.Slot != slot) continue;
            r.Issues.Warn("AMP7046", $"Plugin {slot} is there twice; the first one counts.", new TrackerPlace(ByteOffset: at, Chunk: NameOf(slot)));
            return;
        }

        d.Plugins.Add(new TrackerPlugin(slot, (uint)magic, (uint)id)
        {
            Routing = (byte)b.U8(at + 8),
            MixMode = (byte)b.U8(at + 9),
            Gain = (byte)b.U8(at + 10),
            Output = output >= 128 ? output - 127 : 0,
            Name = name,
            Library = library,
            DryWet = (float)dry,
            Program = program,
            Data = b.Take(at + 132, data),
            Reserved = any ? reserved : [],
        });
        string what = magic == TrackerPlugin.Vst2 ? $"Plugin {slot} is the VST plugin {library}: it is named, not loaded." : $"Plugin {slot} is {library} ({name}).";
        r.Issues.Note("AMP7051", what, new TrackerPlace(ByteOffset: at, Chunk: NameOf(slot)));
    }

    /// <summary>The macros of a block of 153 texts; the ones that are cut off are empty.</summary>
    internal static TrackerMidiMacros Macros(Bytes b, long at, int size)
    {
        string[] all = new string[153];
        for (int i = 0; i < 153; i++) all[i] = (i + 1) * 32 <= size ? TextCodec.Stop(b, at + i * 32, 32, CodePage.Latin1) : "";
        return new TrackerMidiMacros([.. all[0..9]], [.. all[9..25]], [.. all[25..153]]);
    }
}
