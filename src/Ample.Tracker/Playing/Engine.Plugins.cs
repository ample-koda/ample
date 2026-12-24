// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Playing;

// Notes, bends, volumes and parameters for the plugins of a module.

internal sealed partial class Engine
{
    /// <summary>Notes per slot that no plugin played, because there is none.</summary>
    internal readonly int[] Unplayed = new int[256];

    /// <summary>The slot that a macro moves: that of the channel, else that of the instrument; 0 is none.</summary>
    private int SlotOf(int c)
    {
        int v = c * V.Size, channel = c < Score.Channels ? c + 1 : c >= Score.Spare ? Vi[v + V.Owner] : 0;
        if (channel >= 1 && channel <= Score.Channels && Score.Module.Channels[channel - 1].Plugin != 0) return Score.Module.Channels[channel - 1].Plugin;
        int instr = Vi[v + V.Instr];

        // a song that starts in the middle: nothing plays yet, and a macro reaches the plugin of what played before
        if (instr == 0 && Score.Chase.Length > 0 && c < Score.Channels) instr = Score.Chase[c * ChasePart + 7];
        return Score.Instruments[instr].Source.Plugin;
    }

    /// <summary>The slot that the sound of a voice goes through: that of its instrument, else that of its channel.</summary>
    internal int EffectOf(int c)
    {
        int v = c * V.Size, own = Score.Instruments[Vi[v + V.Instr]].Source.Plugin;
        if (own != 0) return own;
        int channel = c < Score.Channels ? c + 1 : c >= Score.Spare ? Vi[v + V.Owner] : 0;
        return channel >= 1 && channel <= Score.Channels ? Score.Module.Channels[channel - 1].Plugin : 0;
    }

    /// <summary>The slot that plays the notes of a voice: that of its instrument, and by an old behaviour else that of its channel. 0 is none.</summary>
    private int PlayerOf(int c)
    {
        ScoreInstrument mine = Score.Instruments[Vi[c * V.Size + V.Instr]];
        return mine.Midi ? EffectOf(c) : 0;
    }

    private static int MidiChannelOf(int c, TrackerInstrument source) => source.MidiChannel > 16 ? c % 16 + 1 : source.MidiChannel;

    /// <summary>A note for a plugin. A note that is glided to goes on, and only its bend moves; old versions of OpenMPT struck it again.</summary>
    private void PlugOn(int c, int written, bool porta)
    {
        int v = c * V.Size, ins = Vi[v + V.Instr], slot = PlayerOf(c);
        if (slot == 0) return;
        bool old = quirks.Has(Quirk.MidiCcBugEmulation);
        if (Plugins is null || !Plugins.Plays(slot)) Unplayed[slot & 255]++;
        bool glides = porta && !old && !quirks.Has(Quirk.PluginIgnoreTonePortamento);
        if (glides) return;
        if (Vi[v + V.PlugNote] != 0) PlugOff(c);
        if (Vi[v + V.Sample] == 0) CountStrike(v, written);
        if (Plugins is null || Vi[v + V.Muted] != 0 || Score.Silent[ins & 255] != 0) return;
        TrackerInstrument source = Score.Instruments[ins].Source;
        int note = Math.Clamp(Score.NoteOf(ins, written) - 1, 1, 127), channel = MidiChannelOf(c, source), loud = Vi[v + V.Volume];
        if (!old)
        {
            int said = VolumeInCell(v) * 2;
            if (source.VelocityStyle != PluginVelocity.ChannelVolume) loud = source.GlobalVolume * 2;
            else if (said >= 0) loud = said;
            loud += Vi[v + V.VolSwing] * (quirks.Has(Quirk.ItSwing) ? 4 : 1);
        }

        int velocity = Math.Clamp(Math.Clamp(loud, 0, 256) / 2, 1, 127);
        Plugins.Choose(slot, channel, source.MidiProgram, source.MidiBank);
        if (Vi[v + V.PlugSlot] != slot || Vi[v + V.PlugChannel] != channel) Vi[v + V.PlugBend] = 8192;
        Vi[v + V.PlugSlot] = slot;
        Vi[v + V.PlugChannel] = channel;
        Vi[v + V.PlugNote] = note;
        Vi[v + V.PlugVelocity] = velocity;
        Plugins.NoteOn(slot, channel, note, velocity);
    }

    /// <summary>Releases the note of a plugin. In old versions of OpenMPT the notes that the channel left behind ended with it.</summary>
    private void PlugOff(int c)
    {
        int v = c * V.Size;
        int note = Vi[v + V.PlugNote], other = Vi[v + V.PlugArp];
        if (other != 0 && other != note) Plugins?.NoteOff(Vi[v + V.PlugSlot], Vi[v + V.PlugChannel], other);
        Plugins?.NoteOff(Vi[v + V.PlugSlot], Vi[v + V.PlugChannel], note);
        Vi[v + V.PlugNote] = 0;
        Vi[v + V.PlugArp] = 0;
        if (c >= Score.Spare || !quirks.Has(Quirk.LegacyPluginNnaBehaviour)) return;
        for (int b = Score.Spare; b < Score.Voices; b++)
        {
            int t = b * V.Size;
            if (Vi[t + V.Owner] != c + 1 || Vi[t + V.PlugNote] == 0) continue;
            PlugOff(b);
            Vi[t + V.KeyOff] = 1;
        }
    }

    // Whether the plugin of the instrument itself plays this voice: only that one gets the notes of an arpeggio and a tremor.
    private bool OwnPlug(int c)
    {
        int v = c * V.Size, ins = Vi[v + V.Instr];
        return Plugins is not null && Vi[v + V.Muted] == 0 && Score.Silent[ins & 255] == 0 && Score.Instruments[ins].Source.Plugin != 0
            && Score.Instruments[ins].Source.Plugin == Vi[v + V.PlugSlot];
    }

    private int StrikeOf(int v) => Math.Clamp(Vi[v + V.Volume] / 2, 1, 127);

    /// <summary>An arpeggio gives a plugin notes of its own: the next one starts and the last one ends, at every tick that moves. The note
    /// itself comes back in the row behind it.</summary>
    private void PlugArpeggio(int c)
    {
        int v = c * V.Size, was = Vi[v + V.PlugArp], home = Vi[v + V.PlugNote], slot = Vi[v + V.PlugSlot], channel = Vi[v + V.PlugChannel];
        bool here = Vi[v + V.RowCmd] == (int)TrackerEffect.Arpeggio, struck = IsNote(Vi[v + V.RowNote]), glides = Vi[v + V.Porta] != 0;
        if ((!here && was == 0) || !OwnPlug(c)) return;
        int turn = here ? tick % Math.Max(1, Gi[G.Speed]) % 3 : 0, both = Vi[v + V.Arpeggio];
        int note = Math.Clamp(home + (turn == 1 ? both >> 4 : turn == 2 ? both & 15 : 0), 1, 127);
        bool starts = here ? was != note && (tick != 0 || !struck || glides) : Vi[v + V.RowNote] == TrackerNote.None || glides;
        if (starts) Plugins!.NoteOn(slot, channel, note, StrikeOf(v));
        if (was != 0)
        {
            if (!here || was != note) Plugins!.NoteOff(slot, channel, was);
        }
        else if (tick == 0 && !struck)
        {
            Plugins!.NoteOff(slot, channel, home);
        }

        Vi[v + V.PlugArp] = here ? note : 0;
    }

    /// <summary>A tremor ends the note of a plugin and strikes it again.</summary>
    private void PlugTremor(int c, int volume)
    {
        int v = c * V.Size, slot = Vi[v + V.PlugSlot], channel = Vi[v + V.PlugChannel], note = Vi[v + V.PlugNote];
        if (Vi[v + V.Command] != Tremors || !OwnPlug(c)) return;
        bool sounds = Plugins!.Holds(slot, channel, note);
        if (volume == 0 && sounds) Plugins.NoteOff(slot, channel, note);
        else if (volume != 0 && !sounds) Plugins.NoteOn(slot, channel, note, StrikeOf(v));
    }

    /// <summary>The bend of a note of a plugin at this tick. Old versions of OpenMPT bent it a little less than it should.</summary>
    private void MovePlug(int c)
    {
        int v = c * V.Size, w = c * W.Size, slot = Vi[v + V.PlugSlot], depth = Score.Instruments[Vi[v + V.Instr]].Source.PitchWheelDepth;
        if (Plugins is null || c >= Score.Spare || PlayerOf(c) != slot || Vi[v + V.Period] == 0 || depth == 0 || Vi[v + V.PlugArp] != 0) return;
        double home = FrequencyOf(PeriodOf(Vi[v + V.Note], Vi[v + V.Fine], Vi[v + V.C5]), 0, Vi[v + V.C5]) / 16, now = Vd[w + W.Frequency];
        double steps = home > 0 && now > 0 && now != home ? Logs.Log2(now / home) * 12 : 0;
        if (quirks.Has(Quirk.OldMidiPitchBends)) steps = steps * 208 / 255;
        int bend = (int)Math.Clamp(Math.Floor(8192 + steps * 8192 / depth + 0.5), 0.0, 16383.0);
        if (bend == Vi[v + V.PlugBend]) return;
        Vi[v + V.PlugBend] = bend;
        Plugins.Bend(slot, Vi[v + V.PlugChannel], bend);
    }

    /// <summary>The volume that a cell writes, 0 to 128; -1 when it writes none.</summary>
    private int VolumeInCell(int v)
    {
        if (Vi[v + V.RowVolCmd] == (int)VolumeCommand.Volume) return Math.Min(Vi[v + V.RowVol], 64) * 2;
        return Vi[v + V.RowCmd] == (int)TrackerEffect.Volume ? Math.Min(Vi[v + V.RowParam], 64) * 2 : -1;
    }

    /// <summary>The volume that a cell writes, or that a note brings, for the plugin of the instrument.</summary>
    private void PlugVolume(int c)
    {
        int v = c * V.Size, ins = Vi[v + V.Instr], slot = PlayerOf(c), note = Vi[v + V.RowNote];
        if (Plugins is null || slot == 0 || Vi[v + V.Muted] != 0 || Score.Silent[ins & 255] != 0) return;
        TrackerInstrument source = Score.Instruments[ins].Source;
        int channel = MidiChannelOf(c, source), volume = Math.Min(127, VolumeInCell(v));
        bool written = volume >= 0;
        if (quirks.Has(Quirk.MidiCcBugEmulation))
        {
            // controller 39, the fine volume, with its number and its value the wrong way round
            if (written && note == TrackerNote.None) Plugins.Send(slot, TrackerPluginEventKind.Controller, channel, volume / 2, 39, 0);
            return;
        }

        bool strikes = IsNote(note) || (note != TrackerNote.None && quirks.Has(Quirk.MidiVolumeOnNoteOffBug));
        if (strikes ? source.VelocityStyle != PluginVelocity.NoteVolume : !written) return;
        if (!written) volume = Math.Min(127, source.GlobalVolume);
        if (source.VolumeStyle == PluginVolume.MidiVolume) Plugins.Send(slot, TrackerPluginEventKind.Controller, channel, 7, volume, 0);
        else if (source.VolumeStyle == PluginVolume.DryWet) Plugins.SetDry(slot, 1 - volume / 127.0);
    }

    /// <summary>The notes PC and PCs: a parameter of a slot, at once or on a line over the row.</summary>
    private void MoveParameter(int slot, int parameter, int value, bool smooth)
    {
        if (Plugins is null || (!smooth && tick != 0)) return;
        double goal = Math.Min(value, 999) / 999.0, now = Plugins.Get(slot, parameter);
        Plugins.Set(slot, parameter, OnTheWay(now < 0 ? goal : now, goal, smooth));
    }
}
