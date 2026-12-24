// After OpenMPT soundlib/InstrumentExtensions.cpp and Sndfile save code (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Writes what OpenMPT adds to an XM, IT or MPTM file: the counterpart of <see cref="OpenMptChunks"/> and
/// <see cref="OpenMptExtensions"/>.</summary>
internal static class ExtensionWriter
{
    // ---- The parts with a name of four letters and a length ----

    /// <summary>The names of the patterns, the names and plugins of the channels, and the plugins.</summary>
    internal static void Chunks(ByteWriter w, TrackerModule m, CodePage page)
    {
        int patterns = 0, names = 0, plugins = 0;
        for (int i = 0; i < m.Patterns.Length; i++)
        {
            if (m.Patterns[i].Name.Length > 0) patterns = i + 1;
        }

        for (int i = 0; i < m.Channels.Length; i++)
        {
            if (m.Channels[i].Name.Length > 0) names = i + 1;
            if (m.Channels[i].Plugin != 0) plugins = i + 1;
        }

        if (patterns > 0) Open(w, "PNAM", patterns * 32);
        for (int i = 0; i < patterns; i++) w.Field(m.Patterns[i].Name, page, 32);
        if (names > 0) Open(w, "CNAM", names * 20);
        for (int i = 0; i < names; i++) w.Field(m.Channels[i].Name, page, 20);
        if (plugins > 0) Open(w, "CHFX", plugins * 4);
        for (int i = 0; i < plugins; i++) w.U32(m.Channels[i].Plugin);
        foreach (TrackerPlugin p in m.Plugins) Plugin(w, p);
    }

    private static void Open(ByteWriter w, string id, int size)
    {
        w.Ascii(id);
        w.U32(size);
    }

    private static void Plugin(ByteWriter w, TrackerPlugin p)
    {
        bool dry = p.DryWet != 0, program = p.Program != 0;
        int more = (dry ? 8 : 0) + (program ? 8 : 0);
        byte[] data = p.Data.ToArray(), reserved = p.Reserved.Length == 17 ? p.Reserved.ToArray() : new byte[17];
        Open(w, OpenMptChunks.NameOf(p.Slot), 136 + data.Length + more);
        w.U32(p.Magic);
        w.U32(p.Id);
        w.U8(p.Routing);
        w.U8(p.MixMode);
        w.U8(p.Gain);
        w.U8(reserved[0]);
        w.U32(p.Output == 0 ? 0 : 127 + p.Output);
        for (int i = 1; i < 17; i++) w.U8(reserved[i]);
        w.Field(p.Name, CodePage.Windows, 32);
        w.Field(p.Library, CodePage.Windows, 64);
        w.U32(data.Length);
        w.Put(data);

        // the parts after the data have a length together (SaveMixPlugins, Load_it.cpp 2126-2168 of OpenMPT)
        w.U32(more);
        if (dry)
        {
            w.Ascii("DWRT");
            w.F32(p.DryWet);
        }

        if (!program) return;
        w.Ascii("PROG");
        w.S32(p.Program);
    }

    /// <summary>Whether the macros are other ones than every module has.</summary>
    internal static bool HasMacros(TrackerModule m) => !TargetFit.SameMacros(m.Macros, ModuleFacts.Macros);

    /// <summary>The block of 153 macros.</summary>
    internal static void Macros(ByteWriter w, TrackerMidiMacros macros)
    {
        foreach (string text in macros.Global) w.Field(text, CodePage.Latin1, 32);
        foreach (string text in macros.Parametered) w.Field(text, CodePage.Latin1, 32);
        foreach (string text in macros.Fixed) w.Field(text, CodePage.Latin1, 32);
    }

    // ---- The properties of the instruments ----

    /// <summary>The list of the instruments. A property stands there for all of them, or not at all.</summary>
    internal static void Instruments(ByteWriter w, TrackerModule m)
    {
        ByteWriter all = new ByteWriter();
        bool xm = m.Profile.Format == TrackerFormat.Xm;
        if (!xm)
        {
            Fields(all, m, "..OF", 4);
            Fields(all, m, "...P", 4);
        }

        Fields(all, m, "..VR", 2);
        Fields(all, m, ".PiM", 1);
        Fields(all, m, "..CM", 1);
        Fields(all, m, "..PM", 1);
        Fields(all, m, "..BM", 2);
        Fields(all, m, "HEVP", 1);
        Fields(all, m, "HOVP", 1);
        Fields(all, m, "...R", 1);
        if (!xm)
        {
            Fields(all, m, "..SC", 1);
            Fields(all, m, "..SR", 1);
            Fields(all, m, "..MF", 1);
            Fields(all, m, "DWPM", 1);
            Fields(all, m, "LTTP", 2);
            Fields(all, m, "PTTF", 2);
            Envelopes(all, m, 0, "..EV", ".[PV", ".[EV", "NREV");
            Envelopes(all, m, 1, "..EP", ".[PP", ".[EP", "NREA");
            Envelopes(all, m, 2, ".EiP", "[PiP", "[EiP", "NREP");
        }

        foreach (TrackerExtra e in m.Extras)
        {
            if (e.Place != ExtraPlace.Instruments) continue;
            all.Ascii(e.Id);
            all.U16(m.Instruments.Length == 0 ? 0 : e.Data.Length / m.Instruments.Length);
            all.Put(e.Data.ToArray());
        }

        if (all.Length == 0) return;
        w.Ascii("XTPM");
        w.Put(all.ToArray());
    }

    // The number that a property has in the file.
    private static int Value(TrackerInstrument i, string id)
    {
        if (id == "..OF") return i.Fadeout;
        if (id == "...P") return i.Pan ?? 128;
        if (id == "..VR") return i.VolumeRamp;
        if (id == ".PiM") return i.Plugin;
        if (id == "..CM") return i.MidiChannel;
        if (id == "..PM") return i.MidiProgram;
        if (id == "..BM") return i.MidiBank;
        if (id == "HEVP") return i.VelocityStyle == PluginVelocity.NoteVolume ? 1 : 0;
        if (id == "HOVP") return NumberOf(i.VolumeStyle);
        if (id == "...R") return OpenMptExtensions.NumberOf(i.Resampling);
        if (id == "..SC") return i.RandomCutoff;
        if (id == "..SR") return i.RandomResonance;
        if (id == "..MF") return i.Filter == FilterMode.LowPass ? 0 : i.Filter == FilterMode.HighPass ? 1 : 255;
        if (id == "DWPM") return i.PitchWheelDepth & 255;
        if (id == "LTTP") return i.LockTempo / 10000;
        return i.LockTempo % 10000;
    }

    private static int NumberOf(PluginVolume style) => style switch
    {
        PluginVolume.DryWet => 1,
        PluginVolume.Ignore => 2,
        PluginVolume.Custom => 3,
        _ => 0,
    };

    // Whether the instrument itself, as the file has it, does not say this value.
    private static bool Needs(TrackerInstrument i, string id, int value, TrackerModule m)
    {
        if (id == "..OF") return value % 32 != 0;
        if (id == "...P") return value % 4 != 0;
        if (id == "...R") return value != 5;
        if (id == "..MF") return value != 255;
        if (id == "DWPM") return i.PitchWheelDepth != m.Profile.PitchWheelDepth;
        return value != 0;
    }

    private static void Fields(ByteWriter w, TrackerModule m, string id, int size)
    {
        bool needed = false;
        foreach (TrackerInstrument i in m.Instruments) needed |= Needs(i, id, Value(i, id), m);
        if (!needed) return;
        w.Ascii(id);
        w.U16(size);
        foreach (TrackerInstrument i in m.Instruments)
        {
            int value = Value(i, id);
            if (size == 1) w.U8(value);
            else if (size == 2) w.U16(value);
            else w.U32(value);
        }
    }

    private static TrackerEnvelope EnvelopeOf(TrackerInstrument i, int which) => which == 0 ? i.VolumeEnvelope : which == 1 ? i.PanEnvelope : i.PitchEnvelope;

    // The instrument itself holds 25 points. With more, the number comes first, then the ticks, then the values.
    private static void Envelopes(ByteWriter w, TrackerModule m, int which, string counts, string ticks, string values, string nodes)
    {
        int most = 0, middle = which == 0 ? 0 : 32;
        bool released = false;
        foreach (TrackerInstrument i in m.Instruments)
        {
            TrackerEnvelope e = EnvelopeOf(i, which);
            most = Math.Max(most, e.Points.Length);
            released |= e.ReleaseNode is not null;
        }

        if (most > 25)
        {
            w.Ascii(counts);
            w.U16(4);
            foreach (TrackerInstrument i in m.Instruments) w.U32(EnvelopeOf(i, which).Points.Length);
            w.Ascii(ticks);
            w.U16(most * 2);
            foreach (TrackerInstrument i in m.Instruments)
            {
                TrackerEnvelope e = EnvelopeOf(i, which);
                for (int p = 0; p < most; p++) w.U16(p < e.Points.Length ? e.Points[p].Tick : 0);
            }

            w.Ascii(values);
            w.U16(most);
            foreach (TrackerInstrument i in m.Instruments)
            {
                TrackerEnvelope e = EnvelopeOf(i, which);
                for (int p = 0; p < most; p++) w.U8(p < e.Points.Length ? e.Points[p].Value + middle : 0);
            }
        }

        if (!released) return;
        w.Ascii(nodes);
        w.U16(1);
        foreach (TrackerInstrument i in m.Instruments) w.U8(EnvelopeOf(i, which).ReleaseNode ?? 255);
    }

    // ---- The properties of the song ----

    /// <summary>The list of the song.</summary>
    internal static void Song(ByteWriter w, TrackerModule m)
    {
        TrackerProfile p = m.Profile;
        TrackerSequence song = m.Sequences[0];
        bool xm = p.Format == TrackerFormat.Xm;
        w.Ascii("STPM");
        Number(w, "VWSL", WriterMark.Version);
        Number(w, "..TD", song.Tempo / 10000);
        if (song.Tempo % 10000 != 0) Number(w, "DTFR", song.Tempo % 10000);
        Number(w, ".BPR", p.RowsPerBeat);
        Number(w, ".MPR", p.RowsPerMeasure);
        Number(w, "...C", m.Channels.Length);
        Number(w, "..MT", p.Tempo == TempoMode.Alternative ? 1 : p.Tempo == TempoMode.Modern ? 2 : 0);
        Number(w, ".MMP", (int)p.Mix);
        Number(w, ".APS", p.SamplePreAmp);
        Number(w, "VTSV", p.SynthPreAmp);
        Number(w, ".VGD", p.GlobalVolume);
        if (!xm && song.Restart != 0) Number(w, "..PR", song.Restart);
        Number(w, "RSMP", OpenMptExtensions.NumberOf(p.Resampling));
        for (int i = 0; i < m.Samples.Length; i++)
        {
            if (m.Samples[i].Cues.Length > 0) Cues(w, i + 1, m.Samples[i]);
        }

        if (p.Swing.Length > 0)
        {
            w.Ascii("SWNG");
            w.U16(2 + p.Swing.Length * 4);
            Swing(w, [.. p.Swing]);
        }

        bool rules = false;
        foreach (TrackerExtra e in m.Extras) rules |= e.Place == ExtraPlace.Song && e.Id == ".FSM";
        if (!rules) Part(w, ".FSM", Profiles.StoredBits(p.Quirks));
        if (m.Artist.Length > 0) Part(w, "AUTH", TextCodec.Utf8Bytes(m.Artist));
        if (m.MidiMappings.Length > 0) Part(w, "AMIM", m.MidiMappings.ToArray());
        Colors(w, m);
        if (!xm && m.Channels.Length > 64)
        {
            w.Ascii("SnhC");
            w.U16((m.Channels.Length - 64) * 2);
            for (int c = 64; c < m.Channels.Length; c++)
            {
                w.U8(ItWriter.PanOf(m.Channels[c]));
                w.U8(m.Channels[c].Volume);
            }
        }

        foreach (TrackerExtra e in m.Extras)
        {
            if (e.Place == ExtraPlace.Song) Part(w, e.Id, e.Data.ToArray());
        }
    }

    private static void Number(ByteWriter w, string id, int value)
    {
        w.Ascii(id);
        w.U16(4);
        w.U32(value);
    }

    private static void Part(ByteWriter w, string id, byte[] data)
    {
        w.Ascii(id);
        w.U16(data.Length);
        w.Put(data);
    }

    private static void Cues(ByteWriter w, int number, TrackerSample s)
    {
        w.Ascii("CUES");
        w.U16(2 + s.Cues.Length * 4);
        w.U16(number);
        foreach (int cue in s.Cues) w.U32(cue);
    }

    /// <summary>The weights of the rows of a beat.</summary>
    internal static void Swing(ByteWriter w, uint[] swing)
    {
        w.U16(swing.Length);
        foreach (uint row in swing) w.U32(row);
    }

    private static void Colors(ByteWriter w, TrackerModule m)
    {
        bool any = false;
        foreach (TrackerChannel c in m.Channels) any |= c.Color is not null;
        if (!any) return;
        w.Ascii("CCOL");
        w.U16(m.Channels.Length * 4);
        foreach (TrackerChannel c in m.Channels)
        {
            int color = c.Color ?? 0;
            w.U8((color >> 16) & 255);
            w.U8((color >> 8) & 255);
            w.U8(color & 255);
            w.U8(c.Color is null ? 1 : 0);
        }
    }

    /// <summary>What stood behind the last part of a file that is known.</summary>
    internal static void Tail(ByteWriter w, TrackerModule m)
    {
        foreach (TrackerExtra e in m.Extras)
        {
            if (e.Place == ExtraPlace.End) w.Put(e.Data.ToArray());
        }
    }
}
