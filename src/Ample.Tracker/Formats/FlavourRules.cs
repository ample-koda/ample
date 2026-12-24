// After OpenMPT soundlib/mod_specifications.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>What a flavour of a format can hold. A flavour is the dialect of one program: the old one, that every player knows, or the one
/// that OpenMPT writes.</summary>
internal sealed class FlavourRules
{
    private static readonly FlavourRules[] All =
    [
        new(TrackerFormat.Mod, "pt", "protracker-2.3", 4, 128, 128, 31, 0, 64, 64, 0, 0, false, false, 131070),
        new(TrackerFormat.Mod, "multi", "mod-pc", 99, 128, 128, 31, 0, 64, 64, 0, 0, false, false, 131070),
        new(TrackerFormat.S3m, "st3", "scream-tracker-3-sb", 32, 100, 255, 99, 0, 64, 64, 0, 0, false, false, 64000),
        new(TrackerFormat.S3m, "modern", "s3m-openmpt", 32, 100, 255, 255, 0, 64, 64, 0, 0, true, false, 1 << 28),
        new(TrackerFormat.Xm, "ft2", "fasttracker-2.09", 32, 256, 255, 2048, 128, 1, 256, 12, 16, false, false, 1 << 28),
        new(TrackerFormat.Xm, "mpt", "xm-openmpt", 127, 256, 255, 3999, 255, 1, 1024, 12, 32, true, true, 1 << 28),
        new(TrackerFormat.It, "it214", "impulse-tracker-2.14", 64, 200, 256, 99, 99, 32, 200, 25, 0, false, false, 1 << 28),
        new(TrackerFormat.It, "it215", "impulse-tracker-2.14", 64, 200, 256, 99, 99, 32, 200, 25, 0, false, false, 1 << 28),
        new(TrackerFormat.It, "mpt", "it-openmpt", 127, 240, 256, 3999, 255, 1, 1024, 240, 0, true, true, 1 << 28),
        new(TrackerFormat.Mptm, "mpt", "openmpt", 128, 4000, 4000, 3999, 255, 1, 1024, 240, 0, true, true, 1 << 28),
    ];

    private FlavourRules(
        TrackerFormat format, string flavour, string profile, int channels, int patterns, int orders, int samples, int instruments, int lowRows, int highRows, int points, int samplesEach,
        bool stereo, bool extended, int frames)
    {
        Format = format;
        Flavour = flavour;
        Profile = profile;
        Channels = channels;
        Patterns = patterns;
        Orders = orders;
        Samples = samples;
        Instruments = instruments;
        LowRows = lowRows;
        HighRows = highRows;
        Points = points;
        SamplesEach = samplesEach;
        Stereo = stereo;
        Extended = extended;
        Frames = frames;
    }

    internal TrackerFormat Format { get; }

    internal string Flavour { get; }

    /// <summary>The profile that a module of another format gets.</summary>
    internal string Profile { get; }

    internal int Channels { get; }

    internal int Patterns { get; }

    internal int Orders { get; }

    internal int Samples { get; }

    internal int Instruments { get; }

    internal int LowRows { get; }

    internal int HighRows { get; }

    /// <summary>The most points of an envelope.</summary>
    internal int Points { get; }

    /// <summary>The most samples of one instrument, where a sample belongs to an instrument; 0 elsewhere.</summary>
    internal int SamplesEach { get; }

    internal bool Stereo { get; }

    /// <summary>The flavour has the extra parts of OpenMPT.</summary>
    internal bool Extended { get; }

    /// <summary>The most frames of a sample.</summary>
    internal int Frames { get; }

    /// <summary>The program of a format that has samples of 16 bits.</summary>
    internal bool Wide => Format != TrackerFormat.Mod && Flavour != "st3";

    /// <summary>The rules of a flavour, or null when the format has no such flavour.</summary>
    internal static FlavourRules? Of(TrackerFormat format, string flavour)
    {
        foreach (FlavourRules r in All)
        {
            if (r.Format == format && r.Flavour == flavour) return r;
        }

        return null;
    }

    /// <summary>The flavour that fits a module best when nobody chose one: the old dialect when that loses nothing.</summary>
    internal static string Choose(TrackerModule m, TrackerFormat target)
    {
        bool own = m.Profile.Format == target;
        switch (target)
        {
            case TrackerFormat.Mod:
                return own ? m.Channels.Length == 4 && m.Profile.Name != "mod-pc" ? "pt" : "multi" : m.Channels.Length <= 4 && PaulaNotes(m) ? "pt" : "multi";
            case TrackerFormat.S3m:
                return PlainSamples(m, 99, 64000) ? "st3" : "modern";
            case TrackerFormat.Xm:
                return NeedsMore(m, Of(target, "ft2")!) ? "mpt" : "ft2";
            case TrackerFormat.It:
                if (NeedsMore(m, Of(target, "it214")!)) return "mpt";
                foreach (TrackerSample s in m.Samples)
                {
                    if (own && s.Source.Storage == SampleStorage.It215) return "it215";
                }

                return "it214";
            default:
                return "mpt";
        }
    }

    /// <summary>Whether all notes are in the three octaves of ProTracker.</summary>
    internal static bool PaulaNotes(TrackerModule m)
    {
        foreach (TrackerPattern p in m.Patterns)
        {
            foreach (TrackerCell c in p.Cells)
            {
                if (TrackerNote.IsNote(c.Note) && (c.Note < LowPaula || c.Note > HighPaula)) return false;
            }
        }

        return true;
    }

    /// <summary>The lowest note of ProTracker, period 856.</summary>
    internal const int LowPaula = 49;

    /// <summary>The highest note of ProTracker, period 113.</summary>
    internal const int HighPaula = 84;

    private static bool PlainSamples(TrackerModule m, int most, int frames)
    {
        if (m.Samples.Length > most) return false;
        foreach (TrackerSample s in m.Samples)
        {
            if (s.Channels > 1 || s.Encoding == SampleEncoding.Pcm16 || s.Frames > frames) return false;
        }

        return true;
    }

    // Whether a module has something that only the extra parts of OpenMPT hold, or more of something than the old program took.
    private static bool NeedsMore(TrackerModule m, FlavourRules old)
    {
        TrackerProfile p = m.Profile, plain = Profiles.Of(old.Profile)!;
        if (p.Format == old.Format)
        {
            if (p.Name is "xm-openmpt" or "it-openmpt" || p.Mix != plain.Mix || p.SynthPreAmp != plain.SynthPreAmp) return true;
            if (p.Resampling != Profiles.Of(p.Name)!.Resampling || !p.Quirks.Equals(Profiles.Of(p.Name)!.Quirks)) return true;
        }

        bool xm = old.Format == TrackerFormat.Xm;
        if (p.Tempo != TempoMode.Classic || p.Swing.Length > 0 || m.Artist.Length > 0 || m.Plugins.Length > 0 || m.MidiMappings.Length > 0) return true;
        if (m.Channels.Length > old.Channels || m.Patterns.Length > old.Patterns || m.Samples.Length > old.Samples || m.Instruments.Length > old.Instruments) return true;
        if (xm && (m.Message.Length > 0 || p.GlobalVolume != 256 || p.SamplePreAmp != 48)) return true;
        foreach (TrackerChannel c in m.Channels)
        {
            if (c.Name.Length > 0 || c.Color is not null || c.Plugin != 0) return true;
        }

        foreach (TrackerPattern t in m.Patterns)
        {
            if (t.Name.Length > 0 || t.Rows > old.HighRows || (t.Rows < old.LowRows && p.Format == old.Format)) return true;
        }

        TrackerSequence? first = m.Sequences.Length > 0 ? m.Sequences[0] : null;
        if (first is not null && (first.Tempo % 10000 != 0 || (!xm && (first.Restart != 0 || first.Tempo > 2550000)))) return true;
        foreach (TrackerSample s in m.Samples)
        {
            if (s.Channels > 1 || s.Cues.Length > 0 || (!xm && (s.Opl is not null || s.ExternalPath is not null))) return true;
        }

        foreach (TrackerInstrument i in m.Instruments)
        {
            if (MoreThanOld(i, old, p)) return true;
        }

        foreach (TrackerExtra e in m.Extras)
        {
            if (p.Format == old.Format && e.Place is ExtraPlace.Instruments or ExtraPlace.Song) return true;
        }

        return false;
    }

    private static bool MoreThanOld(TrackerInstrument i, FlavourRules old, TrackerProfile p)
    {
        if (i.Plugin != 0 || i.VolumeRamp != 0 || i.Resampling != ResamplingChoice.Default || i.VelocityStyle != PluginVelocity.ChannelVolume) return true;
        if (i.VolumeStyle != PluginVolume.MidiVolume) return true;
        if (old.Format == TrackerFormat.Xm) return i.MidiBank != 0;
        if (i.RandomCutoff != 0 || i.RandomResonance != 0 || i.Filter != FilterMode.Unchanged || i.LockTempo != 0) return true;
        if (p.Format == old.Format && (i.Fadeout % 32 != 0 || (i.Pan is not null && i.Pan.Value % 4 != 0) || (i.MidiChannel != 0 && i.PitchWheelDepth != p.PitchWheelDepth))) return true;
        return More(i.VolumeEnvelope, old.Points) || More(i.PanEnvelope, old.Points) || More(i.PitchEnvelope, old.Points);
    }

    private static bool More(TrackerEnvelope e, int points) => e.Points.Length > points || e.ReleaseNode is not null;
}
