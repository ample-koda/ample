// After OpenMPT soundlib/plugins/PlugInterface.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).

namespace Ample.Tracker.Playing;

/// <summary>The plugin slots of a module: the effects that are built in, those of the machine, the order in which they run and how their
/// sound joins the rest. What a tick asks of them waits here until its frames are made.</summary>
internal sealed partial class PluginRack
{
    /// <summary>The frames of one call to a plugin of the machine.</summary>
    internal const int Quantum = 512;

    private const int Parameters = 1000;
    private const int MostEvents = 2048;
    private const int HeldWords = 64;

    /// <summary>The event that sets the dry part, next to the numbers of the parameters.</summary>
    private const int DryEvent = -1;
    private const int TickEvent = -2;

    /// <summary>How many slots there are.</summary>
    internal readonly int Count;

    /// <summary>True when a plugin of the machine plays: then the song is made in blocks of <see cref="Quantum"/>.</summary>
    internal readonly bool HasHost;

    /// <summary>True when an effect or a plugin really plays.</summary>
    internal readonly bool Sounds;

    /// <summary>True when a built-in effect plays.</summary>
    internal readonly bool HasBuiltIn;

    /// <summary>How many frames the sound comes later than it was asked for, through the slowest way.</summary>
    internal readonly int Latency;

    /// <summary>Where voices of a slot are added, left and right, per place in the row of slots.</summary>
    internal readonly double[][] BusL;
    internal readonly double[][] BusR;

    /// <summary>The effects, by place.</summary>
    internal readonly BuiltIn[] Effects;

    /// <summary>The last known values: 1000 per slot, or -1.</summary>
    internal readonly double[] Values;

    /// <summary>The dry parts.</summary>
    internal readonly double[] Dry;

    /// <summary>The notes that a plugin still holds: 16 channels of 128, as bits.</summary>
    internal readonly int[] Held;

    /// <summary>The program and the bank (times 256) that every channel of every slot has, both from 1; 0 is not known.</summary>
    internal readonly int[] Programs;

    private readonly int unchosen;
    private readonly TrackerPlugin[] slots;
    private readonly int[] placeOf = new int[256];
    private readonly ITrackerPlugins? host;
    private readonly bool[] hosted;
    private readonly int[] output;
    private readonly double[] gain;
    private readonly int[] mode;
    private readonly bool[] wide;
    private readonly double inside;
    private readonly double[] mixedDry;
    private readonly int tickRate;

    // what waits: place, offset, parameter, value
    private readonly int[] eventPlace = new int[MostEvents];
    private readonly int[] eventAt = new int[MostEvents];
    private readonly int[] eventWhat = new int[MostEvents];
    private readonly double[] eventValue = new double[MostEvents];
    private int waiting;

    /// <summary>The offset in the block that is being made; the engine's tick starts there.</summary>
    internal int Offset;

    private readonly double[] wetL = new double[Quantum];
    private readonly double[] wetR = new double[Quantum];
    private readonly float[] given = new float[Quantum * 2];
    private readonly float[] taken = new float[Quantum * 2];

    /// <summary>Set for the walk up to a first row in the middle: it keeps what the plugins are told.</summary>
    internal PluginChase? Keeps;

    internal PluginRack(Score score, ITrackerPlugins? plugins)
    {
        host = plugins;
        tickRate = score.Rate;
        slots = SlotsOf(score.Module);
        Count = slots.Length;
        Effects = new BuiltIn[Count];
        BusL = new double[Count][];
        BusR = new double[Count][];
        Values = new double[Count * Parameters];
        Dry = new double[Count];
        Held = new int[Count * HeldWords];
        Programs = new int[Count * 16];
        unchosen = score.Quirks.Has(Quirk.PluginDefaultProgramAndBank1) ? 257 : 0;
        hosted = new bool[Count];
        output = new int[Count];
        gain = new double[Count];
        mode = new int[Count];
        wide = new bool[Count];
        mixedDry = new double[Count];
        Array.Fill(placeOf, -1);
        for (int i = 0; i < Count; i++) placeOf[slots[i].Slot] = i;
        bool any = false, built = false, own = false;
        for (int i = 0; i < Count; i++)
        {
            TrackerPlugin slot = slots[i];
            Effects[i] = new BuiltIn(BuiltIn.KindOf(slot), slot, score.Rate, score.SaltOf(slot.Slot));
            hosted[i] = Effects[i].Kind == BuiltInKind.None && host is not null && host.Has(slot.Slot);
            BusL[i] = new double[Quantum];
            BusR[i] = new double[Quantum];
            output[i] = slot.Output > slot.Slot && slot.Output < 256 ? placeOf[slot.Output] : -1;
            bool effect = Effects[i].Kind != BuiltInKind.None && Effects[i].Kind != BuiltInKind.Midi;
            any = any || hosted[i] || effect;
            built = built || effect;
            own = own || hosted[i];
        }

        // a plugin that is an instrument is as loud as the mix law says; one that says nothing is one when an instrument of the module plays it
        for (int i = 0; i < Count; i++)
        {
            TrackerPlugin slot = slots[i];
            bool plays = hosted[i] && (Says(slot.Slot) ?? IsPlayed(score, i)), old = plays && score.Quirks.Has(Quirk.PluginInstrumentMix);
            gain[i] = (slot.Gain == 0 ? 1 : slot.Gain / 10.0) * (plays ? Levels.OfPlugins(score.Profile) : 1);
            mode[i] = old ? 6 : slot.MixMode;
            wide[i] = !old && (slot.Routing & 8) != 0;
        }

        Sounds = any;
        HasBuiltIn = built;
        HasHost = own;
        inside = Levels.InPlugins(score.Profile);
        goal = new int[Count];
        gather = new int[Count];
        delays = new float[Count * 3 + 1][];
        delayAt = new int[Count * 3 + 1];
        dryDelays = new float[Count][];
        dryAt = new int[Count];
        Latency = MeasureLatency();
        Reset();
    }

    private static TrackerPlugin[] SlotsOf(TrackerModule module)
    {
        int most = 0, count = 0;
        foreach (TrackerPlugin slot in module.Plugins) most = Math.Max(most, slot.Slot);
        most = Math.Min(most, 255);
        TrackerPlugin[] all = new TrackerPlugin[module.Plugins.Length];
        for (int number = 1; number <= most; number++)
        {
            foreach (TrackerPlugin slot in module.Plugins)
            {
                if (slot.Slot != number || (count > 0 && all[count - 1].Slot == number)) continue;
                all[count++] = slot;
            }
        }

        TrackerPlugin[] result = new TrackerPlugin[count];
        for (int i = 0; i < count; i++) result[i] = all[i];
        return result;
    }

    // In JavaScript a set of plugins may leave the question out.
    //js-skip
    private bool? Says(int slot) => host!.IsInstrument(slot);
    //js: says(slot) { return this.host.isInstrument?.(slot) ?? null; }

    private bool IsPlayed(Score score, int place)
    {
        foreach (ScoreInstrument i in score.Instruments)
        {
            // an LFO hands the notes on to the slot behind it
            if (i.Plugin != 0 && Behind(PlaceOf(i.Plugin)) == place) return true;
        }

        return false;
    }

    /// <summary>As at the start of the song; the plugins of the machine too.</summary>
    internal void Reset()
    {
        waiting = 0;
        Offset = 0;
        Array.Clear(Held);
        Array.Fill(Programs, unchosen);
        Array.Fill(Values, -1);
        for (int i = 0; i < Count; i++)
        {
            Effects[i].Reset();
            double dry = slots[i].DryWet;
            Dry[i] = dry > 0 ? Math.Min(dry, 1) : 0;
            mixedDry[i] = Dry[i];
            ReadValues(i);
            if (hosted[i]) host!.Reset(slots[i].Slot);
        }

        ClearDelays();
    }

    private void ReadValues(int place)
    {
        int from = place * Parameters;
        double[] knobs = Effects[place].Knobs;
        for (int i = 0; i < knobs.Length; i++) Values[from + i] = knobs[i];
        if (Effects[place].Kind != BuiltInKind.None) return;
        byte[] data = slots[place].Data.ToArray();
        if (data.Length < 8 || DataWords.Int(data, 0) != 0) return;
        for (int i = 0; i < Parameters && i * 4 + 8 <= data.Length; i++)
        {
            double value = DataWords.Float(data, i * 4 + 4);
            if (value >= 0 && value <= 1) Values[from + i] = value;
        }
    }

    /// <summary>The place of a slot, or -1.</summary>
    internal int PlaceOf(int slot) => slot > 0 && slot < 256 ? placeOf[slot] : -1;

    /// <summary>The place where the voices of a slot sound, or -1 when they go to the sum: nothing plays there.</summary>
    internal int BusOf(int slot)
    {
        int place = PlaceOf(slot);
        return place >= 0 && (hosted[place] || Effects[place].Kind != BuiltInKind.None || output[place] >= 0) ? place : -1;
    }

    /// <summary>Whether a slot plays notes.</summary>
    internal bool Plays(int slot)
    {
        int place = Behind(PlaceOf(slot));
        return place >= 0 && hosted[place];
    }

    // An LFO hands on what it is told to the slot behind it.
    private int Behind(int place)
    {
        int at = place;
        while (at >= 0 && Effects[at].Kind == BuiltInKind.Lfo) at = output[at];
        return at;
    }

    private void Wait(int place, int what, double value)
    {
        if (waiting == MostEvents)
        {
            // more than one block can hold: at once
            Apply(place, what, value);
            return;
        }

        eventPlace[waiting] = place;
        eventAt[waiting] = Offset;
        eventWhat[waiting] = what;
        eventValue[waiting] = value;
        waiting++;
    }

    /// <summary>Takes over at once what waits for the next frames; for a run without sound.</summary>
    internal void Settle()
    {
        for (int i = 0; i < waiting; i++) Apply(eventPlace[i], eventWhat[i], eventValue[i]);
        waiting = 0;
    }

    private void Apply(int place, int what, double value)
    {
        if (what == DryEvent) mixedDry[place] = value;
        else if (what == TickEvent) Effects[place].Marks[1] = (int)value;
        else Effects[place].Set(what, value);
    }

    /// <summary>The value of a parameter, or that a person asks for it when nobody knows it: -1.</summary>
    internal double Get(int slot, int parameter)
    {
        int place = PlaceOf(slot);
        return place < 0 || parameter < 0 || parameter >= Parameters ? -1 : Values[place * Parameters + parameter];
    }

    internal void Set(int slot, int parameter, double value)
    {
        int place = PlaceOf(slot);
        if (place < 0 || parameter < 0 || parameter >= Parameters) return;
        double now = Math.Clamp(value, 0.0, 1.0);
        Values[place * Parameters + parameter] = now;
        if (hosted[place]) host!.Send(slot, new TrackerPluginEvent(Offset, TrackerPluginEventKind.Parameter, 0, parameter, 0, (float)now));
        else if (Effects[place].Kind == BuiltInKind.Lfo) Effects[place].Set(parameter, now);
        else if (Effects[place].Kind != BuiltInKind.None) Wait(place, parameter, now);
    }

    internal double DryOf(int slot)
    {
        int place = PlaceOf(slot);
        return place < 0 ? 0 : Dry[place];
    }

    internal void SetDry(int slot, double value)
    {
        int place = PlaceOf(slot);
        if (place < 0) return;
        Dry[place] = Math.Clamp(value, 0.0, 1.0);
        Wait(place, DryEvent, Dry[place]);
    }

    /// <summary>Sends an event to a plugin of the machine; nothing happens without one.</summary>
    internal void Send(int slot, TrackerPluginEventKind kind, int channel, int a, int b, double value)
    {
        int place = Behind(PlaceOf(slot));
        if (place >= 0 && hosted[place]) host!.Send(slots[place].Slot, new TrackerPluginEvent(Offset, kind, channel, a, b, (float)value));
    }

    /// <summary>The bend of a note.</summary>
    internal void Bend(int slot, int channel, int bend)
    {
        Send(slot, TrackerPluginEventKind.Bend, channel, bend, 0, 0);
        int place = Behind(PlaceOf(slot));
        if (place >= 0) Keeps?.ForgetBend(slots[place].Slot, channel);
    }

    /// <summary>Gives a channel the program and the bank of an instrument, when it has another; 0 leaves it as it is.</summary>
    internal void Choose(int slot, int channel, int program, int bank)
    {
        int place = PlaceOf(slot);
        if (place < 0) return;
        int at = place * 16 + Math.Clamp(channel, 1, 16) - 1, now = Programs[at], hadProgram = now % 256, hadBank = now / 256;
        if ((program <= 0 || program == hadProgram) && (bank <= 0 || bank == hadBank)) return;
        int wanted = program > 0 ? program : hadProgram, from = bank > 0 ? bank : hadBank;
        Programs[at] = wanted + from * 256;
        Send(slot, TrackerPluginEventKind.ProgramChange, channel, Math.Max(0, wanted - 1), bank > 0 ? bank - 1 : -1, 0);
    }

    /// <summary>Strikes a note.</summary>
    internal void NoteOn(int slot, int channel, int note, int velocity)
    {
        int place = PlaceOf(slot);
        if (place < 0) return;
        int bit = Math.Max(0, channel - 1) * 128 + note;
        Held[place * HeldWords + bit / 32] |= 1 << (bit % 32);
        for (int at = place; at >= 0 && Effects[at].Kind == BuiltInKind.Lfo; at = output[at]) Effects[at].Set(8, 0);
        Send(slot, TrackerPluginEventKind.NoteOn, channel, note, velocity, 0);
    }

    /// <summary>Whether a plugin holds a note.</summary>
    internal bool Holds(int slot, int channel, int note)
    {
        int place = PlaceOf(slot), bit = Math.Max(0, channel - 1) * 128 + note;
        return place >= 0 && (Held[place * HeldWords + bit / 32] >> (bit % 32) & 1) != 0;
    }

    /// <summary>Releases a note.</summary>
    internal void NoteOff(int slot, int channel, int note)
    {
        int place = PlaceOf(slot);
        if (place < 0) return;
        int bit = Math.Max(0, channel - 1) * 128 + note;
        Held[place * HeldWords + bit / 32] &= ~(1 << (bit % 32));
        Send(slot, TrackerPluginEventKind.NoteOff, channel, note, 0, 0);
    }

    /// <summary>Releases every note that a plugin still holds: the end of the song.</summary>
    internal void AllNotesOff()
    {
        for (int i = 0; i < Count; i++)
        {
            for (int bit = 0; bit < HeldWords * 32; bit++)
            {
                if ((Held[i * HeldWords + bit / 32] >> (bit % 32) & 1) != 0) NoteOff(slots[i].Slot, bit / 128 + 1, bit % 128);
            }
        }
    }

    /// <summary>A MIDI message of a macro. Notes, controllers and bends go as what they are, the rest as bytes.</summary>
    internal void Raw(int slot, int channel, int[] message, int at, int length)
    {
        int place = PlaceOf(slot);
        if (place < 0 || length < 1) return;
        int status = message[at] & 0xF0, own = message[at] < 0xF0 ? (message[at] & 15) + 1 : Math.Max(1, channel);
        int one = length > 1 ? message[at + 1] & 127 : 0, two = length > 2 ? message[at + 2] & 127 : 0;
        if (status == 0xB0 && length == 3) Send(slot, TrackerPluginEventKind.Controller, own, one, two, 0);
        else if (status == 0xC0 && length == 2) Send(slot, TrackerPluginEventKind.ProgramChange, own, one, -1, 0);
        else if (status == 0xE0 && length == 3) Send(slot, TrackerPluginEventKind.Bend, own, one + two * 128, 0, 0);
        else if (status == 0x90 && length == 3 && two > 0) NoteOn(slot, own, one, two);
        else if ((status == 0x80 || status == 0x90) && length == 3) NoteOff(slot, own, one);
        else
        {
            for (int i = 0; i < length; i += 4)
            {
                int bytes = 0, count = Math.Min(4, length - i);
                for (int b = 0; b < count; b++) bytes |= (message[at + i + b] & 255) << (b * 8);
                Send(slot, TrackerPluginEventKind.RawMidi, own, bytes, count, i + 4 >= length ? 1 : 0);
            }
        }
    }

    /// <summary>What the slots themselves do at the start of a tick: waves that move other slots, echoes that count in ticks.</summary>
    internal void Tick(int frames, int tempo)
    {
        for (int i = 0; i < Count; i++)
        {
            BuiltIn effect = Effects[i];
            if (effect.Kind == BuiltInKind.SymModEcho) Wait(i, TickEvent, frames);
            if (effect.Kind != BuiltInKind.Lfo || effect.Moves < 0 || output[i] < 0 || (slots[i].Routing & 2) != 0) continue;
            if (!effect.MoveLfo(frames, tempo)) continue;
            int target = slots[output[i]].Slot;
            if (!effect.ToController) Set(target, effect.Moves, effect.WaveValue);
            else
            {
                int value = (int)Math.Floor(effect.WaveValue * 127 + 0.5);
                if (effect.Marks[1] == value + 1) continue;
                effect.Marks[1] = value + 1;
                Send(target, TrackerPluginEventKind.Controller, (effect.Moves >> 8 & 15) + 1, effect.Moves & 127, value, 0);
            }
        }
    }
}
