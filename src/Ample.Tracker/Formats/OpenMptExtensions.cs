// After OpenMPT soundlib/InstrumentExtensions.cpp and Load_it.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Formats;

/// <summary>What OpenMPT adds behind an XM, IT or MPTM file: properties of the instruments and of the song.</summary>
internal static class OpenMptExtensions
{
    /// <summary>The most parts of one list that are read, known or not: OpenMPT writes about forty names, each once. The rest of a longer list
    /// is kept in one piece (finding 217).</summary>
    internal const int MostParts = 1024;

    /// <summary>Reads both lists, when they are there.</summary>
    internal static void Read(ReadContext r, ModuleDraft d)
    {
        Bytes b = r.File;
        if (b.Is(r.End, "XTPM"))
        {
            long at = r.End + 4;
            for (int parts = 0; parts < MostParts && b.Left(at, 6) == 6 && !b.Is(at, "STPM") && !b.Is(at, "228\u0004"); parts++)
            {
                r.Token.ThrowIfCancellationRequested();
                string id = b.Ascii(at, 4);
                int size = b.U16(at + 4);
                long total = (long)size * d.Instruments.Count, from = at + 6;
                if (!IsName(id) || b.Left(from, total) < total) break;
                bool known = true;
                for (int i = 0; i < d.Instruments.Count && known; i++)
                {
                    TrackerInstrument? changed = Instrument(d.Instruments[i], id, b, from + (long)i * size, size);
                    if (changed is null) known = false;
                    else d.Instruments[i] = changed;
                }

                if (!known) d.Keep(r, id, ExtraPlace.Instruments, at, b.Take(from, total));
                at = from + total;
            }

            r.Reach(at);
            for (int i = 0; i < d.Instruments.Count; i++) d.Instruments[i] = Checked(d.Instruments[i]);
        }

        if (!b.Is(r.End, "STPM")) return;
        long p = r.End + 4;

        // the list of behaviours is not written when none is on
        d.Profile = d.Profile with { Quirks = Profiles.FromBits([]) };
        for (int parts = 0; parts < MostParts && b.Left(p, 6) == 6 && !b.Is(p, "228\u0004"); parts++)
        {
            r.Token.ThrowIfCancellationRequested();
            string id = b.Ascii(p, 4);
            int size = b.U16(p + 4);
            if (!IsName(id) || b.Left(p + 6, size) < size) break;
            if (!Song(r, d, id, p + 6, size)) d.Keep(r, id, ExtraPlace.Song, p, b.Take(p + 6, size));
            p += 6 + size;
        }

        r.Reach(p);
    }

    private static bool IsName(string id)
    {
        for (int i = 0; i < id.Length; i++)
        {
            if (id[i] < ' ' || id[i] > '~') return false;
        }

        return true;
    }

    // A whole number of any length, the low byte first.
    private static int Whole(Bytes b, long at, int size) => size switch
    {
        0 => 0,
        1 => b.U8(at),
        2 or 3 => b.U16(at),
        _ => b.S32(at),
    };

    private static TrackerInstrument? Instrument(TrackerInstrument i, string id, Bytes b, long at, int size)
    {
        int v = Whole(b, at, size);
        if (id == "..OF") return i with { Fadeout = Math.Clamp(v, 0, 65535) };
        if (id == "...P") return i.Pan is null ? i : i with { Pan = Math.Clamp(v, 0, 256) };
        if (id == "..VR" || id == "..RV") return i with { VolumeRamp = (ushort)v };
        if (id == ".PiM") return i with { Plugin = Math.Clamp(v, 0, ModelLimits.Plugins) };
        if (id == "..CM") return i with { MidiChannel = (byte)Math.Clamp(v, 0, 17) };
        if (id == "..PM") return i with { MidiProgram = (byte)Math.Clamp(v, 0, 128) };
        if (id == "..BM") return i with { MidiBank = (ushort)v };
        if (id == "HEVP") return i with { VelocityStyle = v == 1 ? PluginVelocity.NoteVolume : PluginVelocity.ChannelVolume };
        if (id == "HOVP") return i with { VolumeStyle = VolumeStyleOf(v) };
        if (id == "...R") return i with { Resampling = ResamplingOf(v & 255) };
        if (id == "..SC") return i with { RandomCutoff = Math.Clamp(v, 0, 64) };
        if (id == "..SR") return i with { RandomResonance = Math.Clamp(v, 0, 64) };
        if (id == "..MF") return i with { Filter = (v & 255) == 0 ? FilterMode.LowPass : (v & 255) == 1 ? FilterMode.HighPass : FilterMode.Unchanged };
        if (id == "DWPM") return i with { PitchWheelDepth = size == 1 ? b.S8(at) : Math.Clamp(v, -128, 127) };
        if (id == "LTTP") return i with { LockTempo = (v & 0xFFFF) * 10000 + i.LockTempo % 10000 };
        if (id == "PTTF") return i with { LockTempo = i.LockTempo / 10000 * 10000 + Math.Clamp(v & 0xFFFF, 0, 9999) };
        if (id == "NREV") return i with { VolumeEnvelope = i.VolumeEnvelope with { ReleaseNode = Node(v) } };
        if (id == "NREA") return i with { PanEnvelope = i.PanEnvelope with { ReleaseNode = Node(v) } };
        if (id == "NREP") return i with { PitchEnvelope = i.PitchEnvelope with { ReleaseNode = Node(v) } };
        if (id == "..EV" || id == ".[PV" || id == ".[EV") return i with { VolumeEnvelope = Reshape(i.VolumeEnvelope, id, b, at, size, 0) };
        if (id == "..EP" || id == ".[PP" || id == ".[EP") return i with { PanEnvelope = Reshape(i.PanEnvelope, id, b, at, size, 32) };
        if (id == ".EiP" || id == "[PiP" || id == "[EiP") return i with { PitchEnvelope = Reshape(i.PitchEnvelope, id, b, at, size, 32) };
        return null;
    }

    private static int? Node(int v) => (v & 255) < ModelLimits.Points ? v & 255 : null;

    // The number of points can come after the release node: only at the end it is known whether there is such a point.
    internal static TrackerInstrument Checked(TrackerInstrument i) =>
        i with { VolumeEnvelope = Marked(i.VolumeEnvelope), PanEnvelope = Marked(i.PanEnvelope), PitchEnvelope = Marked(i.PitchEnvelope) };

    private static TrackerEnvelope Marked(TrackerEnvelope e) => e with
    {
        Loop = Inside(e.Loop, e.Points.Length),
        Sustain = Inside(e.Sustain, e.Points.Length),
        ReleaseNode = e.ReleaseNode is not null && e.ReleaseNode.Value < e.Points.Length ? e.ReleaseNode : null,
    };

    private static EnvelopeRange? Inside(EnvelopeRange? r, int count) =>
        r is null || count == 0 ? null : new EnvelopeRange(Math.Min(r.Value.Start, count - 1), Math.Min(r.Value.End, count - 1));

    private static PluginVolume VolumeStyleOf(int v) => v switch
    {
        1 => PluginVolume.DryWet,
        2 => PluginVolume.Ignore,
        3 => PluginVolume.Custom,
        _ => PluginVolume.MidiVolume,
    };

    /// <summary>The interpolation of a number in a file.</summary>
    internal static ResamplingChoice ResamplingOf(int v) => v switch
    {
        0 => ResamplingChoice.Nearest,
        1 => ResamplingChoice.Linear,
        2 => ResamplingChoice.Cubic,
        3 => ResamplingChoice.Sinc8LowPass,
        4 => ResamplingChoice.Sinc8,
        255 => ResamplingChoice.Amiga,
        _ => ResamplingChoice.Default,
    };

    /// <summary>The number of an interpolation in a file.</summary>
    internal static int NumberOf(ResamplingChoice choice) => choice switch
    {
        ResamplingChoice.Nearest => 0,
        ResamplingChoice.Linear => 1,
        ResamplingChoice.Cubic => 2,
        ResamplingChoice.Sinc8LowPass => 3,
        ResamplingChoice.Sinc8 => 4,
        ResamplingChoice.Amiga => 255,
        _ => 5,
    };

    // Envelopes of more than 25 points come in three parts: how many, the ticks, the values.
    private static TrackerEnvelope Reshape(TrackerEnvelope e, string id, Bytes b, long at, int size, int middle)
    {
        bool ticks = id == ".[PV" || id == ".[PP" || id == "[PiP", values = id == ".[EV" || id == ".[EP" || id == "[EiP";
        int count = ticks || values ? e.Points.Length : Math.Clamp(Whole(b, at, size), 0, ModelLimits.Points);
        EnvelopePoint[] points = new EnvelopePoint[count];
        for (int i = 0; i < count; i++)
        {
            EnvelopePoint old = i < e.Points.Length ? e.Points[i] : new EnvelopePoint(0, 0);
            int tick = ticks && i * 2 + 1 < size ? Math.Min(b.U16(at + i * 2), ModelLimits.EnvelopeTicks) : old.Tick;
            int value = values && i < size ? Math.Min(b.U8(at + i), 64) - middle : old.Value;
            points[i] = new EnvelopePoint(tick, value);
        }

        return e with { Points = [.. points] };
    }

    private static bool Song(ReadContext r, ModuleDraft d, string id, long at, int size)
    {
        Bytes b = r.File;
        int v = Whole(b, at, size);
        TrackerProfile p = d.Profile;
        if (id == "..TD")
        {
            d.Tempo = Math.Clamp(v, 1, 1000) * 10000 + d.Tempo % 10000;
        }
        else if (id == "DTFR")
        {
            d.Tempo = Math.Min(d.Tempo / 10000 * 10000 + Math.Clamp(v, 0, 9999), ModelLimits.MaxTempo);
        }
        else if (id == ".BPR")
        {
            d.Profile = p with { RowsPerBeat = Math.Clamp(v, 0, ModelLimits.Rows) };
        }
        else if (id == ".MPR")
        {
            d.Profile = p with { RowsPerMeasure = Math.Clamp(v, 0, ModelLimits.Rows) };
        }
        else if (id == "...C")
        {
            d.NeedChannels(Math.Clamp(v, 0, ModelLimits.Channels));
        }
        else if (id == "..MT")
        {
            d.Profile = p with { Tempo = v == 1 ? TempoMode.Alternative : v == 2 ? TempoMode.Modern : TempoMode.Classic };
        }
        else if (id == ".MMP")
        {
            d.Profile = p with { Mix = v >= 0 && v <= 5 ? (MixLaw)v : MixLaw.Original };
        }
        else if (id == ".VWC")
        {
            d.MadeWith = VersionOf(v);
        }
        else if (id == "VWSL")
        {
            if (v == WriterMark.Version) return true;
            if (v != 0) d.SavedWith = VersionOf(v);

            // up to 1.17.02.45 it could be left at 0
            d.Version = v != 0 ? v : p.Format == TrackerFormat.Xm ? Math.Max(d.Version, 0x01170000) : d.Version;
            if (v != 0 && v < 0x01180000 && p.Name == "openmpt") d.Profile = p with { Name = "openmpt-legacy" };
        }
        else if (id == ".APS")
        {
            d.Profile = p with { SamplePreAmp = Math.Clamp(v, 0, 2000) };
        }
        else if (id == "VTSV")
        {
            d.Profile = p with { SynthPreAmp = Math.Clamp(v, 0, 2000) };
        }
        else if (id == ".VGD")
        {
            d.Profile = p with { GlobalVolume = Math.Clamp(v, 0, 256) };
        }
        else if (id == "..PR")
        {
            if (p.Format != TrackerFormat.Xm) d.Restart = Math.Max(0, v);
        }
        else if (id == "RSMP")
        {
            d.Profile = p with { Resampling = ResamplingOf(v) };
        }
        else if (id == ".FSM")
        {
            byte[] bits = b.Take(at, size);
            d.Profile = p with { Quirks = Profiles.FromBits(bits) };
            bool more = false;
            for (int i = Quirk.Stored; i < bits.Length * 8; i++) more |= ((bits[i / 8] >> (i % 8)) & 1) != 0;
            if (more) d.Keep(r, id, ExtraPlace.Song, at, bits);
        }
        else if (id == "AUTH")
        {
            d.Artist = TextCodec.Decode(b.Take(at, size), CodePage.Utf8);
        }
        else if (id == "AMIM")
        {
            d.MidiMappings = b.Take(at, size);
        }
        else if (id == "SWNG")
        {
            d.Profile = p with { Swing = [.. Swing(b, at, size, Math.Max(1, p.RowsPerBeat))] };
        }
        else if (id == "CUES")
        {
            Cues(d, b, at, size);
        }
        else if (id == "SnhC")
        {
            d.NeedChannels(Math.Min(64 + size / 2, ModelLimits.Channels));
            for (int i = 0; i < size / 2 && 64 + i < d.Channels.Count; i++) d.Channels[64 + i] = Strip(d.Channels[64 + i], b.U8(at + i * 2), b.U8(at + i * 2 + 1));
        }
        else if (id == "CCOL")
        {
            d.NeedChannels(Math.Min(size / 4, ModelLimits.Channels));
            for (int i = 0; i < size / 4 && i < d.Channels.Count; i++)
            {
                long c = at + i * 4;
                if (b.U8(c + 3) == 0) d.Channels[i] = d.Channels[i] with { Color = (b.U8(c) << 16) | (b.U8(c + 1) << 8) | b.U8(c + 2) };
            }
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>A channel with the pan byte and volume byte of an IT file.</summary>
    internal static TrackerChannel Strip(TrackerChannel channel, int pan, int volume)
    {
        if (pan == 255) return channel;
        int place = pan & 127;
        return channel with { Pan = place <= 64 ? place * 4 : 128, Surround = place == 100, Muted = pan >= 128, Volume = Math.Min(volume, 64) };
    }

    /// <summary>The weights of the rows of a beat, brought to a mean of one: so many as are there, or as many as <paramref name="rows"/> says.</summary>
    internal static uint[] Swing(Bytes b, long at, int size, int rows = -1)
    {
        int count = Math.Min(b.U16(at), Math.Max(0, (size - 2) / 4));
        uint[] swing = new uint[Math.Min(count, ModelLimits.Rows)];
        for (int i = 0; i < swing.Length; i++) swing[i] = (uint)b.U32(at + 2 + i * 4);
        swing = Level(swing);
        if (rows < 0 || rows == swing.Length || swing.Length == 0) return swing;
        uint[] fitted = new uint[rows];
        for (int i = 0; i < rows; i++) fitted[i] = i < swing.Length ? swing[i] : 1u << 24;
        return Level(fitted);
    }

    // Each weight between a quarter and four, together as many ones as there are rows; what rounding leaves goes to the first.
    internal static uint[] Level(uint[] swing)
    {
        if (swing.Length == 0) return swing;
        long sum = 0;
        foreach (uint weight in swing) sum += Math.Clamp((long)weight, 1L << 22, 1L << 26);
        long mean = sum / swing.Length, left = (1L << 24) * swing.Length;
        long[] even = new long[swing.Length];
        for (int i = 0; i < swing.Length; i++)
        {
            even[i] = (Math.Clamp((long)swing[i], 1L << 22, 1L << 26) * (1L << 24) + mean / 2) / mean;
            left -= even[i];
        }

        even[0] += left;
        uint[] made = new uint[swing.Length];
        for (int i = 0; i < made.Length; i++) made[i] = (uint)even[i];
        return made;
    }

    private static void Cues(ModuleDraft d, Bytes b, long at, int size)
    {
        int sample = b.U16(at);
        if (sample < 1 || sample > d.Samples.Count) return;
        List<int> cues = [];
        for (int i = 0; i < 9 && 2 + i * 4 + 4 <= size; i++) cues.Add((int)Math.Min(b.U32(at + 2 + i * 4), ModelLimits.Frames));
        d.Samples[sample - 1] = d.Samples[sample - 1] with { Cues = [.. cues] };
    }

    /// <summary>The name of a version of OpenMPT from its number, 0x01300601 is 1.30.06.01.</summary>
    internal static string VersionOf(long number)
    {
        string hex = Num.ToHex(number, 8);
        return $"OpenMPT {Num.Int(hex.Substring(0, 2), 0)}.{hex.Substring(2, 2)}.{hex.Substring(4, 2)}.{hex.Substring(6, 2)}";
    }
}
