using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes the instruments and their keys.</summary>
internal static class InstrumentEdits
{
    /// <summary>Whether the cells of a module name instruments.</summary>
    internal static bool InCells(TrackerModule m) => m.Profile.InstrumentMode && m.Instruments.Length > 0;

    /// <summary>A map in which every key plays one sample at its own note.</summary>
    internal static NoteMapEntry[] WholeMap(int sample)
    {
        NoteMapEntry[] map = new NoteMapEntry[TrackerInstrument.Keys];
        for (int i = 0; i < map.Length; i++) map[i] = new NoteMapEntry((byte)(i + 1), (ushort)sample);
        return map;
    }

    // Whether nothing is said about an instrument.
    private static bool IsNothing(TrackerInstrument i) => SoundWriter.Instrument(1, i)[0] == "instrument 1 { }";

    /// <summary>Puts an instrument at a free number, or behind the last; its number, or -1 and refused.</summary>
    internal static int Put(EditState state, TrackerInstrument i, int? at)
    {
        int count = state.Now.Instruments.Length, number = at ?? count + 1;
        if (number < 1 || number > ModelLimits.Instruments)
        {
            state.Over($"Instruments have the numbers 1 to {ModelLimits.Instruments}.");
            return -1;
        }

        if (number <= count && !IsNothing(state.Now.Instruments[number - 1]))
        {
            state.Bad($"Instrument {number} is there already.");
            return -1;
        }

        List<TrackerInstrument> all = [.. state.Now.Instruments];
        while (all.Count < number) all.Add(TrackerInstrument.Empty);
        all[number - 1] = i;
        state.Now = state.Now with { Instruments = [.. all] };
        return number;
    }

    /// <summary>Adds an instrument that plays one sample on every key; 0 is none.</summary>
    internal static void Add(EditState state, string name, int sample, int? at)
    {
        if (!EditRun.IsLine(state, "A name", name) || (sample != 0 && state.Sample(sample) is null)) return;
        TrackerInstrument i = new TrackerInstrument { Name = name };
        Put(state, sample == 0 ? i : i with { Map = [.. WholeMap(sample)] }, at);
    }

    // How many cells name a number.
    private static int Uses(TrackerModule m, int number)
    {
        int uses = 0;
        foreach (TrackerPattern p in m.Patterns)
        {
            for (int i = 0; i < p.Cells.Length; i++) uses += p.Cells[i].Instrument == number && !TrackerNote.IsParameter(p.Cells[i].Note) ? 1 : 0;
        }

        return uses;
    }

    /// <summary>The sentence about cells that name something that went.</summary>
    internal static void SayUses(EditState state, string what, int number)
    {
        int uses = Uses(state.Now, number);
        if (uses > 0) state.StillUsed($"{uses} {(uses == 1 ? "cell names" : "cells name")} {what} {number}, which is empty now.");
    }

    private static bool Plays(TrackerInstrument i, int sample)
    {
        for (int k = 0; k < i.Map.Length; k++)
        {
            if (i.Map[k].Sample == sample) return true;
        }

        return false;
    }

    /// <summary>Empties an instrument, with the samples that only it plays when wanted.</summary>
    internal static void Delete(EditState state, int instrument, bool withSamples)
    {
        TrackerInstrument? old = state.Instrument(instrument);
        if (old is null) return;
        if (InCells(state.Now)) SayUses(state, "instrument", instrument);
        state.SetInstrument(instrument, TrackerInstrument.Empty);
        for (int s = 1; s <= state.Now.Samples.Length && withSamples; s++)
        {
            if (!Plays(old, s)) continue;
            bool other = false;
            foreach (TrackerInstrument i in state.Now.Instruments) other = other || Plays(i, s);
            if (!other) state.SetSample(s, TrackerSample.Empty);
        }
    }

    /// <summary>Adds a copy behind the last.</summary>
    internal static void Duplicate(EditState state, int instrument)
    {
        TrackerInstrument? i = state.Instrument(instrument);
        if (i is not null) Put(state, i, null);
    }

    /// <summary>The numbers of a kind with two of them swapped.</summary>
    internal static int[] Swapped(int count, int a, int b)
    {
        int[] to = new int[count + 1];
        for (int i = 0; i <= count; i++) to[i] = i == a ? b : i == b ? a : i;
        return to;
    }

    /// <summary>Swaps two numbers in the cells.</summary>
    internal static void SwapInCells(EditState state, int a, int b)
    {
        List<TrackerPattern> patterns = [];
        foreach (TrackerPattern p in state.Now.Patterns)
        {
            TrackerCell[] cells = [.. p.Cells];
            bool changed = false;
            for (int i = 0; i < cells.Length; i++)
            {
                int n = cells[i].Instrument;
                if ((n != a && n != b) || n == 0 || TrackerNote.IsParameter(cells[i].Note)) continue;
                cells[i] = cells[i] with { Instrument = (byte)(n == a ? b : a) };
                changed = true;
            }

            patterns.Add(changed ? p with { Cells = [.. cells] } : p);
        }

        state.Now = state.Now with { Patterns = [.. patterns] };
    }

    /// <summary>Swaps two instruments, in the cells too.</summary>
    internal static void Move(EditState state, int instrument, int to)
    {
        TrackerInstrument? a = state.Instrument(instrument), b = state.Instrument(to);
        if (a is null || b is null || instrument == to) return;
        state.Move("instrument", Swapped(state.Now.Instruments.Length, instrument, to));
        state.SetInstrument(instrument, b);
        state.SetInstrument(to, a);
        if (InCells(state.Now)) SwapInCells(state, instrument, to);
    }

    private static string Statement(string field, string value) => field switch
    {
        "filter" => value == "unchanged" ? "" : "filter " + value,
        "cutoff" => "filter cutoff " + value,
        "resonance" => "filter resonance " + value,
        "random-volume" => "random volume " + value,
        "random-pan" => "random pan " + value,
        "random-cutoff" => "random cutoff " + value,
        "random-resonance" => "random resonance " + value,
        "center" => "pitch-pan 0 center " + value,
        "midi-channel" => "midi channel " + value,
        "midi-program" => "midi program " + value,
        "midi-bank" => "midi bank " + value,
        "midi-bend" => "midi bend " + value,
        _ => field + " " + value,
    };

    /// <summary>The fields that a person can set.</summary>
    internal static readonly string[] Fields =
    [
        "name", "file-name", "nna", "dct", "dca", "fadeout", "volume", "pan", "cutoff", "resonance", "filter", "random-volume", "random-pan", "random-cutoff", "random-resonance", "pitch-pan",
        "center", "ramp", "resampling", "tuning", "lock-tempo", "plugin", "velocity", "plugin-volume", "midi-channel", "midi-program", "midi-bank", "midi-bend", "xm-type",
    ];

    /// <summary>Sets one field with the words of the text; an empty value puts the default back.</summary>
    internal static void Set(EditState state, int instrument, string field, string value)
    {
        TrackerInstrument? i = state.Instrument(instrument);
        if (i is null || state.Choice("The field", field, Fields) < 0) return;
        if (field == "name" || field == "file-name")
        {
            if (EditRun.IsLine(state, "A name", value)) state.SetInstrument(instrument, field == "name" ? i with { Name = value } : i with { FileName = value });
            return;
        }

        string word = value.Trim();
        if (field == "tuning" && word.Length > 0 && (Num.Int(word, 0) < 1 || Num.Int(word, 0) > state.Now.Tunings.Length))
        {
            state.NotThere($"tuning {word}");
            return;
        }

        string statement = word.Length == 0 ? "" : Statement(field, word);
        SectionResult? r = EditRun.Parsed(state, "instrument", $"instrument 1 {{\n{statement}\n}}");
        if (r is null) return;
        TrackerInstrument said = r.Instrument!;
        TrackerInstrument made = field switch
        {
            "nna" => i with { Nna = said.Nna },
            "dct" => i with { Dct = said.Dct },
            "dca" => i with { Dca = said.Dca },
            "fadeout" => i with { Fadeout = said.Fadeout },
            "volume" => i with { GlobalVolume = said.GlobalVolume },
            "pan" => i with { Pan = said.Pan },
            "cutoff" => i with { Cutoff = said.Cutoff },
            "resonance" => i with { Resonance = said.Resonance },
            "filter" => i with { Filter = said.Filter },
            "random-volume" => i with { RandomVolume = said.RandomVolume },
            "random-pan" => i with { RandomPan = said.RandomPan },
            "random-cutoff" => i with { RandomCutoff = said.RandomCutoff },
            "random-resonance" => i with { RandomResonance = said.RandomResonance },
            "pitch-pan" => i with { PitchPanSeparation = said.PitchPanSeparation },
            "center" => i with { PitchPanCenter = said.PitchPanCenter },
            "ramp" => i with { VolumeRamp = said.VolumeRamp },
            "resampling" => i with { Resampling = said.Resampling },
            "tuning" => i with { Tuning = said.Tuning },
            "lock-tempo" => i with { LockTempo = said.LockTempo },
            "plugin" => i with { Plugin = said.Plugin },
            "velocity" => i with { VelocityStyle = said.VelocityStyle },
            "plugin-volume" => i with { VolumeStyle = said.VolumeStyle },
            "midi-channel" => i with { MidiChannel = said.MidiChannel },
            "midi-program" => i with { MidiProgram = said.MidiProgram },
            "midi-bank" => i with { MidiBank = said.MidiBank },
            "midi-bend" => i with { PitchWheelDepth = said.PitchWheelDepth },
            _ => i with { XmTypeByte = said.XmTypeByte },
        };
        state.SetInstrument(instrument, made);
    }

    /// <summary>Gives an instrument a tuning; 0 takes it away.</summary>
    internal static void Tuning(EditState state, int instrument, int tuning) => Set(state, instrument, "tuning", tuning == 0 ? "" : Num.Text(tuning));

    // A key by its name; 0 and refused when it is none.
    private static int Key(EditState state, string name)
    {
        int key = CellText.NoteOf(name.Trim());
        if (key >= 1 && key <= TrackerInstrument.Keys) return key;
        state.Bad($"{name} is no key from C-0 to B-9.");
        return 0;
    }

    // The map of an instrument, with a note of its own for every key.
    private static NoteMapEntry[] MapOf(TrackerInstrument i)
    {
        if (i.Map.Length == 0) return WholeMap(0);
        NoteMapEntry[] map = [.. i.Map];
        for (int k = 0; k < map.Length; k++)
        {
            if (map[k].Note == 0) map[k] = map[k] with { Note = (byte)(k + 1) };
        }

        return map;
    }

    /// <summary>Sets what a range of keys plays: a sample, and one note for all or, with an empty text, the note of the key.</summary>
    internal static void SetMap(EditState state, int instrument, string from, string to, int? sample, string? note)
    {
        TrackerInstrument? i = state.Instrument(instrument);
        if (i is null) return;
        int low = Key(state, from), high = Key(state, to), played = note is null || note.Trim().Length == 0 ? 0 : Key(state, note);
        if (sample is not null && sample.Value != 0) state.Sample(sample.Value);
        if (state.Refused) return;
        NoteMapEntry[] map = MapOf(i);
        for (int k = Math.Min(low, high); k <= Math.Max(low, high); k++)
        {
            NoteMapEntry e = map[k - 1];
            map[k - 1] = new NoteMapEntry(note is null ? e.Note : (byte)(played == 0 ? k : played), sample is null ? e.Sample : (ushort)sample.Value);
        }

        state.SetInstrument(instrument, i with { Map = [.. map] });
    }

    /// <summary>Moves the notes that a range of keys plays.</summary>
    internal static void TransposeMap(EditState state, int instrument, int steps, string from, string to)
    {
        TrackerInstrument? i = state.Instrument(instrument);
        if (i is null) return;
        int low = Key(state, from), high = Key(state, to);
        if (state.Refused) return;
        NoteMapEntry[] map = MapOf(i);
        for (int k = Math.Min(low, high); k <= Math.Max(low, high); k++)
        {
            // Keys without a sample play nothing: their notes do not stand in the way of the others.
            int note = map[k - 1].Note + steps;
            if (map[k - 1].Sample == 0) continue;
            if (note < 1 || note > TrackerInstrument.Keys)
            {
                state.Bad($"The key {CellText.NoteName(k)} would play a note outside C-0 to B-9.");
                return;
            }

            map[k - 1] = map[k - 1] with { Note = (byte)note };
        }

        state.SetInstrument(instrument, i with { Map = [.. map] });
    }

    /// <summary>Turns a module whose cells name samples into one with an instrument for each sample.</summary>
    internal static void OfSamples(EditState state)
    {
        TrackerModule m = state.Now;
        if (InCells(m))
        {
            state.Bad("The cells of this module name instruments already.");
            return;
        }

        if (m.Samples.Length > ModelLimits.Instruments)
        {
            state.Over($"This module has {m.Samples.Length} samples; it can have at most {ModelLimits.Instruments} instruments.");
            return;
        }

        state.Now = m with { Instruments = [.. FormatConversion.InstrumentsOf(m)], Profile = m.Profile with { InstrumentMode = true } };
    }
}
