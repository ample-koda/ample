// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// Zxx and \xx: MIDI macros, which move the filter of a voice or its plugin (plan/tracker/CORE-EFFECTS.md section 7).

internal sealed partial class Engine
{
    private readonly int[] message = new int[Macro.MostBytes + 2];
    private int filled;
    private bool half;

    private void RunMacros(int c)
    {
        int v = c * V.Size, command = Vi[v + V.RowCmd], param = Vi[v + V.RowParam];
        bool smooth = command == (int)TrackerEffect.MacroSmooth;
        if (c >= Score.Spare || (!smooth && (command != (int)TrackerEffect.Macro || !opens))) return;
        int[] macro = param < 128 ? Score.Macros[Vi[v + V.Macro] & 15] : Score.Macros[param - 112];
        Fill(c, macro, param, smooth);
        int at = 0, running = 0;
        while (at < filled)
        {
            int status = message[at], length;
            if (status == 0xF0)
            {
                bool inner = filled - at >= 4 && (message[at + 1] == 0xF0 || message[at + 1] == 0xF1);
                if (inner) length = 4;
                else
                {
                    int end = at + 1;
                    while (end < filled && message[end] != 0xF7) end++;
                    if (end == filled) message[filled++] = 0xF7;
                    length = end - at + 1;
                }

                if (inner) RunInside(c, message[at + 1] == 0xF1, message[at + 2], message[at + 3], smooth);
                else Plugins?.Raw(SlotOf(c), Vi[v + V.PlugChannel], message, at, length);
            }
            else if (status < 128)
            {
                if (running == 0 || at == 0)
                {
                    at++;
                    continue;
                }

                at--;
                message[at] = running;
                continue;
            }
            else
            {
                length = Math.Min(Macro.LengthOf(status), filled - at);
                if (status < 0xF0) running = status;
                if (status is 0xFA or 0xFC or 0xFF) OpenAllFilters();
                Plugins?.Raw(SlotOf(c), Vi[v + V.PlugChannel], message, at, length);
            }

            at += length;
        }
    }

    /// <summary>MIDI start, stop and reset open the filter of every channel.</summary>
    private void OpenAllFilters()
    {
        for (int c = 0; c < Score.Spare; c++)
        {
            Vi[c * V.Size + V.Cutoff] = 127;
            Vi[c * V.Size + V.Resonance] = 0;
        }
    }

    private void Put(int value)
    {
        if (half) filled++;
        half = false;
        if (filled < Macro.MostBytes) message[filled++] = value & 255;
    }

    /// <summary>The value of z in a message for outside, which a smooth macro moves over the row; a message for the inside moves by itself.</summary>
    private int Smooth(int v, int param, int before)
    {
        bool inner = filled >= 3 && message[filled - 3] == 0xF0 && message[filled - 2] >= 0xF0;
        return inner || before == 0 ? param : (int)OnTheWay(before - 1, param, true);
    }

    private void Fill(int c, int[] macro, int param, bool smooth)
    {
        int v = c * V.Size, before = Vi[v + V.MacroValue], after = 0;
        filled = 0;
        half = false;
        TrackerInstrument source = Score.Instruments[Vi[v + V.Instr]].Source;
        foreach (int code in macro)
        {
            if (code < 16 || code == 'c')
            {
                int digit = code < 16 ? code : Math.Max(0, MidiChannelOf(c, source) - 1) & 15;
                if (filled >= Macro.MostBytes) return;
                if (half) message[filled] = message[filled] * 16 + digit;
                else message[filled] = digit;
                if (half) filled++;
                half = !half;
                continue;
            }

            switch (code)
            {
                case 'n':
                    Put(Math.Max(0, Vi[v + V.LastNote] - 1));
                    break;
                case 'v':
                    Put(LoudnessByte(v, Vi[v + V.Volume] / 256.0));
                    break;
                case 'u':
                    Put(Math.Clamp((int)(Vd[c * W.Size + W.Level] * 128), 1, 127));
                    break;
                case 'x':
                    Put(Math.Min(127, Vi[v + V.Pan] / 2));
                    break;
                case 'y':
                    Put(Math.Min(127, Vi[v + V.RealPan] / 2));
                    break;
                case 'a':
                    Put(source.MidiBank > 0 ? (source.MidiBank - 1) >> 7 & 127 : 0);
                    break;
                case 'b':
                    Put(source.MidiBank > 0 ? (source.MidiBank - 1) & 127 : 0);
                    break;
                case 'o':
                    Put(Vi[v + V.Offset] >> 8);
                    break;
                case 'p':
                    Put(source.MidiProgram > 0 ? source.MidiProgram - 1 & 127 : 0);
                    break;
                case 'h':
                    Put(c & 127);
                    break;
                case 'm':
                    Put(Vi[v + V.Backward]);
                    break;
                case 'z':
                    int value = smooth ? Smooth(v, param, before) : param;
                    if (after == 0 || value != param) after = value < 128 ? value + 1 : after;
                    Put(value);
                    break;
                case 's':
                    PutChecksum();
                    break;
            }
        }

        if (half) filled++;
        half = false;

        // the memory is one more than the value, so that 0 is none
        if (after != 0) Vi[v + V.MacroValue] = after;
    }

    private int LoudnessByte(int v, double volume)
    {
        if (quirks.Has(Quirk.ItSwing) || quirks.Has(Quirk.MptOldSwingBehaviour)) volume = Math.Max(0.0, volume + Vi[v + V.VolSwing] / 256.0);
        double all = volume * (Vi[v + V.InstVolume] / 8192.0) * (Vi[v + V.ChanVolume] / 64.0) * (Gi[G.GlobalVolume] / 256.0);
        return Math.Clamp((int)(all * 128), 1, 127);
    }

    /// <summary>The checksum of a Roland message: over what follows its first five bytes, or six when the number of its model starts with 0.</summary>
    private void PutChecksum()
    {
        if (half) filled++;
        half = false;
        int start = filled - 1;
        while (start > 0 && message[start] != 0xF0) start--;
        if (start < 0 || filled - start < 3 || message[start] != 0xF0) return;
        int sum = 0, head = message[start + 3] != 0 ? 5 : 6;
        if (filled - start < head) return;
        for (int i = start + head; i < filled; i++) sum += message[i];
        Put(-sum & 127);
    }

    /// <summary>The value on the way to a goal that a smooth macro reaches at the end of its row.</summary>
    private double OnTheWay(double now, double goal, bool smooth)
    {
        int left = TicksOnRow - tick;
        return smooth && left > 1 ? now + (goal - now) / left : goal;
    }

    /// <summary>The messages F0 F0 and F0 F1, which mean something inside the tracker.</summary>
    private void RunInside(int c, bool wide, int code, int value, bool smooth)
    {
        int v = c * V.Size, w = c * W.Size;
        if (value > 127) return;
        if (wide || code >= 128)
        {
            int slot = SlotOf(c), parameter = wide ? 128 + code : code & 127;
            if (Plugins is null || slot == 0) return;
            double goal = value / 127.0, now = Plugins.Get(slot, parameter);
            Plugins.Set(slot, parameter, OnTheWay(now < 0 ? goal : now, goal, smooth));
            return;
        }

        switch (code)
        {
            case 0:
                Vi[v + V.Cutoff] = (int)Math.Floor(OnTheWay(Vi[v + V.Cutoff], value, smooth) + 0.5);
                Vi[v + V.KeepCutoff] = 0;
                int open = SetFilter(v, w, 256, Vi[v + V.Filter] == 0);
                if (open >= 0 && Vi[v + V.Opl] != 0) Opl?.Modulation(c, open / 4);
                break;
            case 1:
                Vi[v + V.Resonance] = (int)Math.Floor(OnTheWay(Vi[v + V.Resonance], value, smooth) + 0.5);
                Vi[v + V.KeepResonance] = 0;
                SetFilter(v, w, 256, Vi[v + V.Filter] == 0);
                break;
            case 2:
                if (value >= 32) break;
                Vi[v + V.HighPass] = value >> 4;
                SetFilter(v, w, 256, Vi[v + V.Filter] == 0);
                break;
            case 3:
                if (Plugins is not null && SlotOf(c) != 0) Plugins.SetDry(SlotOf(c), OnTheWay(Plugins.DryOf(SlotOf(c)), (127 - value) / 127.0, smooth));
                break;
        }
    }
}
