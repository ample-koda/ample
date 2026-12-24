using System.Collections.Immutable;
using System.Text;
using Ample.Tracker.Formats;
using Ample.Tracker.Playing;
using Ample.Tracker.Text;

namespace Ample.Tracker;

public static partial class TrackerDependencies
{
    public static partial IReadOnlyList<TrackerExternalSample> Samples(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        List<TrackerExternalSample> found = [];
        for (int i = 0; i < module.Samples.Length; i++)
        {
            string path = module.Samples[i].ExternalPath ?? "";
            if (path.Length > 0) found.Add(new TrackerExternalSample(i + 1, path, SafeName(path)));
        }

        return found;
    }

    public static partial IReadOnlyList<TrackerPluginNeed> Plugins(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        List<TrackerPluginNeed> found = [];
        foreach (TrackerPlugin p in module.Plugins)
        {
            if (p.Id == 0 && p.Magic == 0) continue;
            BuiltInKind kind = BuiltIn.KindOf(p);
            string format = p.Magic == TrackerPlugin.Dmo ? "dmo" : kind != BuiltInKind.None ? "builtin" : p.Magic == TrackerPlugin.Vst2 ? "vst2" : "unknown";
            bool plays = false;
            foreach (TrackerInstrument i in module.Instruments) plays = plays || i.Plugin == p.Slot;
            found.Add(new TrackerPluginNeed(p.Slot, format, Letters(p.Magic), p.Id, p.Name, p.Library, plays, Uses(module, p.Slot)));
        }

        return found;
    }

    public static partial TrackerModule WithSample(TrackerModule module, int sample, TrackerSampleBytes bytes)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(bytes);
        if (sample < 1 || sample > module.Samples.Length) throw new ArgumentException($"There is no sample {sample}.");
        TrackerSample old = module.Samples[sample - 1];
        WavSound wav = WavFile.Read(bytes.Wav.ToArray());
        if (wav.Error.Length > 0) throw new ArgumentException($"The file cannot be used: {wav.Error}.");
        int frames = wav.Data.Length / wav.Channels;
        if (old.Frames > 0 && old.Frames < frames) frames = old.Frames;
        short[] data = wav.Data.AsSpan(0, frames * wav.Channels).ToArray();
        TrackerSample made = old with
        {
            Encoding = wav.Wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
            Channels = wav.Channels,
            Frames = frames,
            Data = data,
            Sha256 = Hashing.OfSamples(data),
            Missing = false,
            Loop = Inside(old.Loop, frames),
            Sustain = Inside(old.Sustain, frames),
        };
        ImmutableArray<TrackerSample> all = module.Samples.SetItem(sample - 1, made);
        return module with { Samples = all };
    }

    private static TrackerLoop? Inside(TrackerLoop? loop, int frames)
    {
        if (loop is null) return null;
        TrackerLoop l = loop.Value;
        return SampleCoding.Fit(l.Start, l.End, frames, l.Kind);
    }

    /// <summary>The places that lead sound or notes to a slot: channels, instruments, the sum, and slots before it that are used themselves.</summary>
    private static int Uses(TrackerModule module, int slot)
    {
        int uses = 0;
        foreach (TrackerChannel c in module.Channels)
        {
            if (c.Plugin == slot) uses++;
        }

        foreach (TrackerInstrument i in module.Instruments)
        {
            if (i.Plugin == slot) uses++;
        }

        foreach (TrackerPlugin p in module.Plugins)
        {
            if (p.Slot == slot && (p.Routing & 1) != 0) uses++;
            if (p.Output == slot && p.Slot < slot && Uses(module, p.Slot) > 0) uses++;
        }

        return uses;
    }

    /// <summary>The four letters of a number, the high byte first.</summary>
    private static string Letters(uint magic)
    {
        StringBuilder text = new();
        for (int i = 0; i < 4; i++)
        {
            int letter = (int)((magic >> (24 - i * 8)) & 255);
            text.Append(letter >= 32 && letter < 127 ? (char)letter : '_');
        }

        return text.ToString();
    }

    /// <summary>Whether Windows takes a name for a device (CON, LPT1), also with an ending behind it.</summary>
    private static bool IsDevice(string name)
    {
        int dot = name.IndexOf('.');
        string first = (dot < 0 ? name : name.Substring(0, dot)).Trim().ToUpperInvariant();
        if (first == "CON" || first == "PRN" || first == "AUX" || first == "NUL") return true;
        return first.Length == 4 && (first.StartsWith("COM", StringComparison.Ordinal) || first.StartsWith("LPT", StringComparison.Ordinal)) && first[3] >= '1' && first[3] <= '9';
    }

    /// <summary>The last part of a path, with only what a file name can have on every system; it can never lead to another folder.</summary>
    private static string SafeName(string path)
    {
        int from = 0;
        for (int i = 0; i < path.Length; i++)
        {
            if (path[i] == '/' || path[i] == '\\' || path[i] == ':') from = i + 1;
        }

        string name = path.Substring(from).Trim();
        StringBuilder safe = new();
        for (int i = 0; i < name.Length && safe.Length < 120; i++)
        {
            char c = name[i];
            safe.Append(c < ' ' || c == '"' || c == '<' || c == '>' || c == '|' || c == '*' || c == '?' ? '_' : c);
        }

        string text = safe.ToString();
        while (text.EndsWith('.') || text.EndsWith(' ')) text = text.Substring(0, text.Length - 1);
        if (text.Length == 0 || text[0] == '.') return "sample" + text;
        return IsDevice(text) ? "sample-" + text : text;
    }
}
