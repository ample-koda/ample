namespace Ample.Tracker.Formats;

/// <summary>A module while it is being read: everything can still change.</summary>
internal sealed class ModuleDraft
{
    /// <summary>Makes it.</summary>
    internal ModuleDraft(TrackerProfile profile)
    {
        Profile = profile;
    }

    /// <summary>The macros of a song from a program that has none: its Zxx do nothing. A song without Zxx keeps what it has.</summary>
    internal static TrackerMidiMacros Quiet(TrackerMidiMacros macros, IReadOnlyList<TrackerPattern> patterns)
    {
        bool used = false;
        foreach (TrackerPattern p in patterns)
        {
            foreach (TrackerCell cell in p.Cells) used = used || cell.Effect is TrackerEffect.Macro or TrackerEffect.MacroSmooth;
        }

        if (!used) return macros;
        string[] chosen = new string[16], own = new string[128];
        Array.Fill(chosen, "");
        Array.Fill(own, "");
        return new TrackerMidiMacros(macros.Global, [.. chosen], [.. own]);
    }

    /// <summary>The profile.</summary>
    internal TrackerProfile Profile { get; set; }

    /// <summary>The title.</summary>
    internal string Title { get; set; } = "";

    /// <summary>The maker.</summary>
    internal string Artist { get; set; } = "";

    /// <summary>The message.</summary>
    internal string Message { get; set; } = "";

    /// <summary>The program that made it.</summary>
    internal string MadeWith { get; set; } = "";

    /// <summary>The program that saved it last.</summary>
    internal string SavedWith { get; set; } = "";

    /// <summary>The version of OpenMPT or ModPlug that saved it, such as 0x01170302; 0 when another program did.</summary>
    internal int Version { get; set; }

    /// <summary>The order list.</summary>
    internal List<ushort> Orders { get; } = [];

    /// <summary>Where the song starts again.</summary>
    internal int Restart { get; set; }

    /// <summary>The tempo at the start, in 1/10000 BPM.</summary>
    internal int Tempo { get; set; } = 1250000;

    /// <summary>The speed at the start.</summary>
    internal int Speed { get; set; } = 6;

    /// <summary>The channels.</summary>
    internal List<TrackerChannel> Channels { get; } = [];

    /// <summary>The samples.</summary>
    internal List<TrackerSample> Samples { get; } = [];

    /// <summary>The instruments.</summary>
    internal List<TrackerInstrument> Instruments { get; } = [];

    /// <summary>The patterns.</summary>
    internal List<TrackerPattern> Patterns { get; } = [];

    /// <summary>The order lists of an MPTM file; empty when there is only the one above.</summary>
    internal List<TrackerSequence> Sequences { get; } = [];

    /// <summary>The plugins.</summary>
    internal List<TrackerPlugin> Plugins { get; } = [];

    /// <summary>The tunings.</summary>
    internal List<TrackerTuning> Tunings { get; } = [];

    /// <summary>The macros.</summary>
    internal TrackerMidiMacros Macros { get; set; } = ModuleFacts.Macros;

    /// <summary>The MIDI map.</summary>
    internal byte[] MidiMappings { get; set; } = [];

    /// <summary>The sessions.</summary>
    internal List<string> EditHistory { get; } = [];

    /// <summary>For a module that will be an XM: how many samples each instrument has there.</summary>
    internal List<int> Owned { get; } = [];

    /// <summary>What is kept.</summary>
    internal List<TrackerExtra> Extras { get; } = [];

    // how many parts each place has, once one was kept there: a part does not count the ones before it (finding 217)
    private readonly Dictionary<ExtraPlace, int> kept = [];

    /// <summary>Keeps a piece that we do not play, and says so.</summary>
    internal void Keep(ReadContext r, string id, ExtraPlace place, long at, byte[] data)
    {
        if (!kept.TryGetValue(place, out int order))
        {
            foreach (TrackerExtra e in Extras)
            {
                if (e.Place == place) order++;
            }
        }

        kept[place] = order + 1;
        Extras.Add(new TrackerExtra(id, place, order, data));
        r.Issues.Note("AMP7053", $"The part {id} ({data.Length} bytes) is not known to AMPLE: it is kept as it is.", new TrackerPlace(ByteOffset: at, Chunk: id));
    }

    /// <summary>Makes the list of channels as long as this.</summary>
    internal void NeedChannels(int count)
    {
        while (Channels.Count < Math.Min(count, ModelLimits.Channels)) Channels.Add(new TrackerChannel());
    }

    /// <summary>Whether all patterns with all the channels stay within the limits: every pattern is made as wide as the song, so what counts is the
    /// number of channels at the end, not the one a pattern was read with. Reports it when they do not.</summary>
    internal bool Fits(ReadContext r)
    {
        long rows = 0;
        foreach (TrackerPattern p in Patterns)
        {
            NeedChannels(p.Channels);
            rows += p.Rows;
        }

        return r.Within(Patterns.Count, 0, Channels.Count, 0, 0, rows * Channels.Count, 0);
    }

    /// <summary>The finished module of a reader, or null with the reason in the issues when it is over the limits.</summary>
    internal TrackerModule? Build(ReadContext r) => Fits(r) ? Build() : null;

    /// <summary>The finished module. A reader of a file uses the one with its context, which looks at the limits first.</summary>
    internal TrackerModule Build()
    {
        foreach (TrackerPattern p in Patterns) NeedChannels(p.Channels);
        for (int i = 0; i < Patterns.Count; i++) Patterns[i] = Widen(Patterns[i], Channels.Count);
        if (Sequences.Count == 0) Sequences.Add(new TrackerSequence("", [.. Orders], Restart, Tempo, Speed));
        return new TrackerModule
        {
            Title = Title,
            Artist = Artist,
            Message = Message,
            MadeWith = MadeWith,
            SavedWith = SavedWith,
            Profile = Profile,
            Channels = [.. Channels],
            Samples = [.. Samples],
            Instruments = [.. Instruments],
            Patterns = [.. Patterns],
            Sequences = [.. Sequences],
            Plugins = [.. Plugins],
            Tunings = [.. Tunings],
            Macros = Macros,
            MidiMappings = MidiMappings,
            EditHistory = [.. EditHistory],
            Extras = [.. Extras],
        };
    }

    /// <summary>A pattern with more channels, or with fewer.</summary>
    internal static TrackerPattern Widen(TrackerPattern p, int channels)
    {
        if (p.Channels == channels) return p;
        TrackerCell[] cells = new TrackerCell[p.Rows * channels];
        for (int row = 0; row < p.Rows; row++)
        {
            for (int c = 0; c < channels && c < p.Channels; c++) cells[row * channels + c] = p.Cells[row * p.Channels + c];
        }

        return p with { Channels = channels, Cells = [.. cells] };
    }

    /// <summary>The names of a tuning in the order of their notes; of two names for one note the first counts.</summary>
    internal static List<TuningName> SortNames(List<TuningName> names)
    {
        List<TuningName> sorted = [];
        foreach (TuningName n in names)
        {
            int at = sorted.Count;
            while (at > 0 && sorted[at - 1].Index > n.Index) at--;
            if (at == 0 || sorted[at - 1].Index != n.Index) sorted.Insert(at, n);
        }

        return sorted;
    }
}
