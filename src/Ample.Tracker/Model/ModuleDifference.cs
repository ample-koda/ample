using System.Collections.Immutable;

namespace Ample.Tracker;

/// <summary>One thing that is not the same in two modules.</summary>
internal sealed record ModuleChange(TrackerPlace Place, string What);

/// <summary>Compares two modules field by field, for the check after writing a file and for the person who edits.</summary>
internal static class ModuleDifference
{
    /// <summary>The most places in a list.</summary>
    internal const int Most = 200;

    /// <summary>What differs, at most 200 places. The bytes of the file and where it came from do not count.</summary>
    internal static List<ModuleChange> Find(TrackerModule a, TrackerModule b)
    {
        List<ModuleChange> found = [];
        TrackerPlace song = TrackerPlace.None;
        Text(found, song, "title", a.Title, b.Title);
        Text(found, song, "artist", a.Artist, b.Artist);
        Text(found, song, "message", a.Message, b.Message);
        Text(found, song, "made with", a.MadeWith, b.MadeWith);
        Text(found, song, "saved with", a.SavedWith, b.SavedWith);
        Profile(found, a.Profile, b.Profile);
        Count(found, "channels", a.Channels.Length, b.Channels.Length);
        for (int i = 0; i < Math.Min(a.Channels.Length, b.Channels.Length); i++)
            if (a.Channels[i] != b.Channels[i]) Add(found, song with { Channel = i + 1 }, $"channel {i + 1}");
        Count(found, "sequences", a.Sequences.Length, b.Sequences.Length);
        for (int i = 0; i < Math.Min(a.Sequences.Length, b.Sequences.Length); i++) Sequence(found, i, a.Sequences[i], b.Sequences[i]);
        Count(found, "patterns", a.Patterns.Length, b.Patterns.Length);
        for (int i = 0; i < Math.Min(a.Patterns.Length, b.Patterns.Length); i++) Pattern(found, i, a.Patterns[i], b.Patterns[i]);
        Count(found, "samples", a.Samples.Length, b.Samples.Length);
        for (int i = 0; i < Math.Min(a.Samples.Length, b.Samples.Length); i++) Sample(found, i + 1, a.Samples[i], b.Samples[i]);
        Count(found, "instruments", a.Instruments.Length, b.Instruments.Length);
        for (int i = 0; i < Math.Min(a.Instruments.Length, b.Instruments.Length); i++) Instrument(found, i + 1, a.Instruments[i], b.Instruments[i]);
        Count(found, "plugins", a.Plugins.Length, b.Plugins.Length);
        for (int i = 0; i < Math.Min(a.Plugins.Length, b.Plugins.Length); i++) Plugin(found, a.Plugins[i], b.Plugins[i]);
        Count(found, "tunings", a.Tunings.Length, b.Tunings.Length);
        for (int i = 0; i < Math.Min(a.Tunings.Length, b.Tunings.Length); i++)
            if (!SameTuning(a.Tunings[i], b.Tunings[i])) Add(found, song, $"tuning {i}");
        Texts(found, "global macro", a.Macros.Global, b.Macros.Global);
        Texts(found, "macro SF", a.Macros.Parametered, b.Macros.Parametered);
        Texts(found, "macro Z", a.Macros.Fixed, b.Macros.Fixed);
        Texts(found, "edit history", a.EditHistory, b.EditHistory);
        if (!a.RawPeriods.AsSpan().SequenceEqual(b.RawPeriods.AsSpan())) Add(found, song, "raw periods");
        if (!a.MidiMappings.Span.SequenceEqual(b.MidiMappings.Span)) Add(found, song, "MIDI mappings");
        Count(found, "kept chunks", a.Extras.Length, b.Extras.Length);
        for (int i = 0; i < Math.Min(a.Extras.Length, b.Extras.Length); i++)
        {
            TrackerExtra x = a.Extras[i], y = b.Extras[i];
            if (x.Id != y.Id || x.Place != y.Place || x.Order != y.Order || !x.Data.Span.SequenceEqual(y.Data.Span)) Add(found, song, $"kept chunk {x.Id}");
        }

        return found;
    }

    private static void Add(List<ModuleChange> found, TrackerPlace place, string what)
    {
        if (found.Count < Most) found.Add(new ModuleChange(place with { Field = what }, what));
    }

    private static void Text(List<ModuleChange> found, TrackerPlace place, string what, string a, string b)
    {
        if (a != b) Add(found, place, what);
    }

    private static void Flag(List<ModuleChange> found, TrackerPlace place, string what, bool same)
    {
        if (!same) Add(found, place, what);
    }

    private static void Count(List<ModuleChange> found, string what, int a, int b)
    {
        if (a != b) Add(found, TrackerPlace.None, $"number of {what}: {a} and {b}");
    }

    private static void Texts(List<ModuleChange> found, string what, ImmutableArray<string> a, ImmutableArray<string> b)
    {
        Count(found, what, a.Length, b.Length);
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++) Text(found, TrackerPlace.None, $"{what} {i}", a[i], b[i]);
    }

    private static void Profile(List<ModuleChange> found, TrackerProfile a, TrackerProfile b)
    {
        TrackerPlace at = TrackerPlace.None;
        Text(found, at, "profile", a.Name, b.Name);
        Flag(found, at, "format", a.Format == b.Format);
        for (int q = 0; q < Quirk.Count; q++)
            if (a.Quirks.Has(q) != b.Quirks.Has(q)) Add(found, at, $"quirk {Quirk.Names[q]}");
        Flag(found, at, "pitch law", a.Pitch == b.Pitch);
        Flag(found, at, "tempo mode", a.Tempo == b.Tempo);
        Flag(found, at, "rows per beat", a.RowsPerBeat == b.RowsPerBeat && a.RowsPerMeasure == b.RowsPerMeasure);
        Flag(found, at, "swing", a.Swing.AsSpan().SequenceEqual(b.Swing.AsSpan()));
        Flag(found, at, "mix law", a.Mix == b.Mix);
        Flag(found, at, "global volume", a.GlobalVolume == b.GlobalVolume);
        Flag(found, at, "pre-amp", a.SamplePreAmp == b.SamplePreAmp && a.SynthPreAmp == b.SynthPreAmp);
        Flag(found, at, "pan separation", a.PanSeparation == b.PanSeparation);
        Flag(found, at, "pitch wheel depth", a.PitchWheelDepth == b.PitchWheelDepth);
        Flag(found, at, "stereo", a.Stereo == b.Stereo);
        Flag(found, at, "Amiga limits", a.AmigaLimits == b.AmigaLimits);
        Flag(found, at, "fast volume slides", a.FastVolumeSlides == b.FastVolumeSlides);
        Flag(found, at, "old effects", a.OldEffects == b.OldEffects);
        Flag(found, at, "compatible Gxx", a.CompatibleGxx == b.CompatibleGxx);
        Flag(found, at, "extended filter range", a.ExtendedFilterRange == b.ExtendedFilterRange);
        Flag(found, at, "vertical blank timing", a.VBlank == b.VBlank);
        Flag(found, at, "instruments", a.InstrumentMode == b.InstrumentMode);
        Flag(found, at, "silent notes", a.PlayZeroVolume == b.PlayZeroVolume);
        Flag(found, at, "resampling", a.Resampling == b.Resampling);
        Flag(found, at, "ramping", a.Ramp == b.Ramp);
    }

    private static void Sequence(List<ModuleChange> found, int number, TrackerSequence a, TrackerSequence b)
    {
        TrackerPlace at = TrackerPlace.None with { Sequence = number };
        Text(found, at, "sequence name", a.Name, b.Name);
        Flag(found, at, "restart place", a.Restart == b.Restart);
        Flag(found, at, "tempo", a.Tempo == b.Tempo);
        Flag(found, at, "speed", a.Speed == b.Speed);
        if (a.Orders.Length != b.Orders.Length) Add(found, at, $"number of orders: {a.Orders.Length} and {b.Orders.Length}");
        for (int i = 0; i < Math.Min(a.Orders.Length, b.Orders.Length); i++)
            if (a.Orders[i] != b.Orders[i]) Add(found, at with { Order = i }, $"order {i}");
    }

    private static void Pattern(List<ModuleChange> found, int number, TrackerPattern a, TrackerPattern b)
    {
        if (a == b) return;
        TrackerPlace at = TrackerPlace.None with { Pattern = number };
        Text(found, at, "pattern name", a.Name, b.Name);
        Flag(found, at, "pattern colour", a.Color == b.Color);
        Flag(found, at, "pattern beat", a.RowsPerBeat == b.RowsPerBeat && a.RowsPerMeasure == b.RowsPerMeasure);
        Flag(found, at, "pattern swing", a.Swing.AsSpan().SequenceEqual(b.Swing.AsSpan()));
        Flag(found, at, "pattern is stored", a.Exists == b.Exists);
        if (a.Rows != b.Rows || a.Channels != b.Channels)
        {
            Add(found, at, $"pattern size: {a.Rows} x {a.Channels} and {b.Rows} x {b.Channels}");
            return;
        }

        for (int i = 0; i < a.Cells.Length; i++)
            if (a.Cells[i] != b.Cells[i]) Add(found, at with { Row = i / a.Channels, Channel = i % a.Channels + 1 }, "cell");
    }

    private static bool SameLoop(TrackerLoop? a, TrackerLoop? b) => a == b;

    private static void Sample(List<ModuleChange> found, int number, TrackerSample a, TrackerSample b)
    {
        if (ReferenceEquals(a, b)) return;
        TrackerPlace at = TrackerPlace.None;
        string s = $"sample {number}:";
        Text(found, at, $"{s} name", a.Name, b.Name);
        Text(found, at, $"{s} file name", a.FileName, b.FileName);
        Flag(found, at, $"{s} encoding", a.Encoding == b.Encoding);
        Flag(found, at, $"{s} length", a.Frames == b.Frames && a.Channels == b.Channels);
        Flag(found, at, $"{s} sound", a.Data.Span.SequenceEqual(b.Data.Span));
        Flag(found, at, $"{s} rate", a.C5Rate == b.C5Rate);
        Flag(found, at, $"{s} relative note", a.RelativeNote == b.RelativeNote);
        Flag(found, at, $"{s} finetune", a.Finetune == b.Finetune);
        Flag(found, at, $"{s} volume", a.Volume == b.Volume && a.GlobalVolume == b.GlobalVolume);
        Flag(found, at, $"{s} pan", a.Pan == b.Pan);
        Flag(found, at, $"{s} loop", SameLoop(a.Loop, b.Loop));
        Flag(found, at, $"{s} sustain loop", SameLoop(a.Sustain, b.Sustain));
        Flag(found, at, $"{s} vibrato", a.Vibrato == b.Vibrato);
        Flag(found, at, $"{s} cue points", a.Cues.AsSpan().SequenceEqual(b.Cues.AsSpan()));
        Flag(found, at, $"{s} FM patch", a.Opl is null ? b.Opl is null : a.Opl.Equals(b.Opl));
        Flag(found, at, $"{s} external file", a.ExternalPath == b.ExternalPath);
        Flag(found, at, $"{s} way it is stored", a.Source == b.Source);
    }

    private static void Instrument(List<ModuleChange> found, int number, TrackerInstrument a, TrackerInstrument b)
    {
        if (ReferenceEquals(a, b)) return;
        TrackerPlace at = TrackerPlace.None;
        string s = $"instrument {number}:";
        Text(found, at, $"{s} name", a.Name, b.Name);
        Text(found, at, $"{s} file name", a.FileName, b.FileName);
        Flag(found, at, $"{s} note map", a.Map.AsSpan().SequenceEqual(b.Map.AsSpan()));
        Flag(found, at, $"{s} fadeout", a.Fadeout == b.Fadeout);
        Flag(found, at, $"{s} global volume", a.GlobalVolume == b.GlobalVolume);
        Flag(found, at, $"{s} pan", a.Pan == b.Pan && a.PitchPanSeparation == b.PitchPanSeparation && a.PitchPanCenter == b.PitchPanCenter);
        Flag(found, at, $"{s} volume envelope", SameEnvelope(a.VolumeEnvelope, b.VolumeEnvelope));
        Flag(found, at, $"{s} pan envelope", SameEnvelope(a.PanEnvelope, b.PanEnvelope));
        Flag(found, at, $"{s} pitch envelope", SameEnvelope(a.PitchEnvelope, b.PitchEnvelope));
        Flag(found, at, $"{s} new note action", a.Nna == b.Nna && a.Dct == b.Dct && a.Dca == b.Dca);
        Flag(found, at, $"{s} filter", a.Cutoff == b.Cutoff && a.Resonance == b.Resonance && a.Filter == b.Filter);
        Flag(found, at, $"{s} random", a.RandomVolume == b.RandomVolume && a.RandomPan == b.RandomPan
            && a.RandomCutoff == b.RandomCutoff && a.RandomResonance == b.RandomResonance);
        Flag(found, at, $"{s} plugin", a.Plugin == b.Plugin && a.VelocityStyle == b.VelocityStyle && a.VolumeStyle == b.VolumeStyle);
        Flag(found, at, $"{s} MIDI", a.MidiChannel == b.MidiChannel && a.MidiProgram == b.MidiProgram && a.MidiBank == b.MidiBank
            && a.PitchWheelDepth == b.PitchWheelDepth);
        Flag(found, at, $"{s} ramp", a.VolumeRamp == b.VolumeRamp);
        Flag(found, at, $"{s} resampling", a.Resampling == b.Resampling);
        Flag(found, at, $"{s} tuning", a.Tuning == b.Tuning);
        Flag(found, at, $"{s} pitch and tempo lock", a.LockTempo == b.LockTempo);
        Flag(found, at, $"{s} type byte", a.XmTypeByte == b.XmTypeByte);
    }

    /// <summary>Whether two envelopes are the same in everything.</summary>
    internal static bool SameEnvelope(TrackerEnvelope a, TrackerEnvelope b) => a.On == b.On && a.Carry == b.Carry && a.IsFilter == b.IsFilter
        && a.Loop == b.Loop && a.Sustain == b.Sustain && a.ReleaseNode == b.ReleaseNode && a.Points.AsSpan().SequenceEqual(b.Points.AsSpan());

    private static void Plugin(List<ModuleChange> found, TrackerPlugin a, TrackerPlugin b)
    {
        TrackerPlace at = TrackerPlace.None;
        string s = $"plugin {a.Slot}:";
        Flag(found, at, $"{s} which plugin", a.Slot == b.Slot && a.Magic == b.Magic && a.Id == b.Id);
        Flag(found, at, $"{s} name", a.Name == b.Name && a.Library == b.Library);
        Flag(found, at, $"{s} routing", a.Routing == b.Routing && a.MixMode == b.MixMode && a.Gain == b.Gain && a.Output == b.Output);
        Flag(found, at, $"{s} dry and wet", a.DryWet == b.DryWet);
        Flag(found, at, $"{s} program", a.Program == b.Program);
        Flag(found, at, $"{s} state", a.Data.Span.SequenceEqual(b.Data.Span) && a.Reserved.Span.SequenceEqual(b.Reserved.Span));
    }

    private static bool SameTuning(TrackerTuning a, TrackerTuning b) => a.Name == b.Name && a.Kind == b.Kind && a.FirstNote == b.FirstNote
        && a.GroupSize == b.GroupSize && a.GroupRatio == b.GroupRatio && a.FineSteps == b.FineSteps
        && a.Ratios.AsSpan().SequenceEqual(b.Ratios.AsSpan()) && a.NoteNames.AsSpan().SequenceEqual(b.NoteNames.AsSpan());
}
