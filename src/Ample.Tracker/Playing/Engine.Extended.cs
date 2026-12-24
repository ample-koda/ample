// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// Exy and Sxy, offsets, retriggers and the inverted loop (plan/tracker/CORE-EFFECTS.md sections 1 and 5).

internal sealed partial class Engine
{
    /// <summary>Whether something that is done once in a row is due: a repeated row does not do it again.</summary>
    private bool Once => tick == 0;

    private void RunModExtended(int c, int param)
    {
        int v = c * V.Size, low = param & 15;
        switch (param >> 4)
        {
            case 0:
                if (first && Score.Amiga != 0) Gi[G.Light] = (low & 1) == 0 ? 1 : 0;
                break;
            case 1:
                if (low != 0 || Score.IsXm) FineSlide(v, low, 1);
                break;
            case 2:
                if (low != 0 || Score.IsXm) FineSlide(v, low, -1);
                break;
            case 3:
                Vi[v + V.Glissando] = low != 0 ? 1 : 0;
                break;
            case 4:
                Vi[v + V.VibratoWave] = low & 7;
                break;
            case 5:
                if (first) FineTuneTo(v, low);
                break;
            case 6:
                if (first) PatternLoop(c, low);
                break;
            case 7:
                Vi[v + V.TremoloWave] = low & 7;
                break;
            case 8:
                if (first) SetPan(v, (low * 256 + 8) / 15, false);
                break;
            case 9:
                Retrigger(c, low, 0);
                break;
            case 10:
                if (low != 0 || Score.IsXm) FineVolume(v, low, 1, false);
                break;
            case 11:
                if (low != 0 || Score.IsXm) FineVolume(v, low, -1, false);
                break;
            case 12:
                CutNote(c, low, false);
                break;
            case 15:
                if (Score.IsMod)
                {
                    if (!first) break;
                    Vi[v + V.EfxSpeed] = low;
                    TurnLoop(c);
                }
                else Vi[v + V.Macro] = low;

                break;
        }
    }

    /// <summary>E5x.</summary>
    private void FineTuneTo(int v, int low)
    {
        int note = Vi[v + V.RowNote];
        if (Score.IsXm)
        {
            if (!IsNote(note)) return;
            Vi[v + V.Fine] = low * 16 - 128;
        }
        else Vi[v + V.Fine] = low > 7 ? low - 16 : low;

        if (Vi[v + V.Period] != 0 && IsNote(note)) Vi[v + V.Period] = PeriodOf(Vi[v + V.Note], Vi[v + V.Fine], Vi[v + V.C5]);
    }

    private void RunS3mExtended(int c, int param)
    {
        int v = c * V.Size, low = param & 15;
        switch (param >> 4)
        {
            case 0:
                if (first && Score.Amiga != 0) Gi[G.Light] = (low & 1) == 0 ? 1 : 0;
                break;
            case 1:
                Vi[v + V.Glissando] = low != 0 ? 1 : 0;
                break;
            case 2:
                if (!first) break;
                if (!Score.IsXm)
                {
                    Vi[v + V.C5] = Tables.FinetuneRates[low];
                    Vi[v + V.Fine] = 0;
                }
                else Vi[v + V.Fine] = low * 16 - 128;

                if (Vi[v + V.Period] != 0)
                {
                    Vi[v + V.Period] = PeriodOf(Vi[v + V.Note], Vi[v + V.Fine], Vi[v + V.C5]);
                    // after a note that ended there is no note to tune: its pitch is 0, and a voice without one falls silent at once
                    if (Vi[v + V.Period] == 0) Vi[v + V.Length] = 0;
                }

                break;
            case 3:
                Vi[v + V.VibratoWave] = WaveOf(low);
                break;
            case 4:
                Vi[v + V.TremoloWave] = WaveOf(low);
                break;
            case 5:
                Vi[v + V.PanbrelloWave] = WaveOf(low);
                if (quirks.Has(Quirk.ItWaves)) Vi[v + V.PanbrelloPos] = 0;
                break;
            case 6:
                if (Once) Gi[G.TickDelay] += low;
                break;
            case 7:
                if (first) RunPast(c, low);
                break;
            case 8:
                if (first) SetPan(v, (low * 256 + 8) / 15, false);
                break;
            case 9:
                if (first) RunSound(c, low);
                break;
            case 10:
                if (!first) break;
                Vi[v + V.HighOffset] = low;
                if (!quirks.Has(Quirk.ItHighOffsetNoRetrig) && IsNote(Vi[v + V.RowNote]) && low * 65536 < Vi[v + V.Length]) GoTo(v, low * 65536);
                break;
            case 11:
                if (first) PatternLoop(c, low);
                break;
            case 12:
                if (low == 0 && quirks.Has(Quirk.St3Cut0)) break;
                CutNote(c, low == 0 && Score.IsIt ? 1 : low, quirks.Has(Quirk.ItCutStops) || Score.IsS3m);
                break;
            case 15:
                if (!Score.IsS3m) Vi[v + V.Macro] = low;
                break;
        }
    }

    private int WaveOf(int low) => Score.IsS3m ? low & 3 : quirks.Has(Quirk.ItWaves) ? low < 4 ? low : 0 : low & 7;

    /// <summary>S7x: the old notes of the channel, the new note action, the envelopes.</summary>
    private void RunPast(int c, int low)
    {
        int v = c * V.Size;
        if (low < 3)
        {
            for (int b = Score.Spare; b < Score.Voices; b++)
            {
                int t = b * V.Size;
                if (Vi[t + V.Owner] != c + 1) continue;
                if (low == 1) KeyUp(b);
                else if (low == 2) Vi[t + V.Fading] = 1;
                else StopVoice(t);
                if (Vi[t + V.PlugNote] != 0) PlugOff(b);
                if (Vi[t + V.Opl] == 0) continue;
                if (low == 0) Opl?.Cut(b);
                else Opl?.Off(b);
            }

            return;
        }

        switch (low)
        {
            case 3:
                Vi[v + V.Nna] = (int)NewNoteAction.Cut;
                break;
            case 4:
                Vi[v + V.Nna] = (int)NewNoteAction.Continue;
                break;
            case 5:
                Vi[v + V.Nna] = (int)NewNoteAction.Off;
                break;
            case 6:
                Vi[v + V.Nna] = (int)NewNoteAction.Fade;
                break;
            case 7:
                Vi[v + V.VolOn] = 0;
                break;
            case 8:
                Vi[v + V.VolOn] = 1;
                break;
            case 9:
                Vi[v + V.PanOn] = 0;
                break;
            case 10:
                Vi[v + V.PanOn] = 1;
                break;
            case 11:
                Vi[v + V.PitchOn] = 0;
                break;
            case 12:
                Vi[v + V.PitchOn] = 1;
                break;
            case 13:
                if (Score.IsMptm) SetPitchEnvelope(v, 0);
                break;
            case 14:
                if (Score.IsMptm) SetPitchEnvelope(v, 1);
                break;
        }
    }

    private void SetPitchEnvelope(int v, int filter)
    {
        Vi[v + V.PitchOn] = 1;
        Vi[v + V.PitchFilter] = filter;
    }

    /// <summary>S9x: surround and the direction of the sample.</summary>
    private void RunSound(int c, int low)
    {
        int v = c * V.Size;
        switch (low)
        {
            case 0:
                Vi[v + V.Surround] = 0;
                break;
            case 1:
                Vi[v + V.Surround] = 1;
                Vi[v + V.Pan] = 128;
                break;
            case 10:
                Gi[G.SurroundAll] = 0;
                break;
            case 11:
                Gi[G.SurroundAll] = 1;
                break;
            case 12:
            case 13:
                Gi[G.OldFilter] = low - 12;
                break;
            case 14:
                Vi[v + V.Backward] = 0;
                break;
            case 15:
                if (Vi[v + V.Pos] == 0 && Vi[v + V.Length] > 0 && (IsNote(Vi[v + V.RowNote]) || Vi[v + V.Loop] == 0))
                {
                    // the very end of the last frame (ExtendedChannelEffect, Snd_fx.cpp 5477-5479 of OpenMPT)
                    GoTo(v, Vi[v + V.Length] - 1);
                    Vd[c * W.Size + W.Frac] = 4294967295.0;
                }

                Vi[v + V.Backward] = 1;
                break;
        }
    }

    /// <summary>EFx turns a byte of the loop round, one after another. The sample itself changes, for this player only.</summary>
    private void TurnLoop(int c)
    {
        int v = c * V.Size, sample = Vi[v + V.Sample];
        if (!Score.IsMod || Vi[v + V.EfxSpeed] == 0 || sample == 0) return;
        ScoreSample sound = Score.Samples[sample];
        if (sound.LoopEnd == 0 || sound.Stereo || sound.Source.Encoding != SampleEncoding.Pcm8) return;
        Vi[v + V.EfxDelay] += Tables.InvertLoopSpeeds[Vi[v + V.EfxSpeed] & 15];
        if (Vi[v + V.EfxDelay] < 128) return;
        Vi[v + V.EfxDelay] = 0;
        Vi[v + V.EfxOffset]++;
        if (Vi[v + V.EfxOffset] >= sound.LoopEnd - sound.LoopStart) Vi[v + V.EfxOffset] = 0;
        Turned.Turn(sample, sound.LoopStart + Vi[v + V.EfxOffset]);
    }

    /// <summary>9xx and Oxx.</summary>
    private void OffsetTo(int c, int param, int volCmd, int vol)
    {
        int v = c * V.Size, high = 0;
        long all = Extended(c, param, 2), offset = all % 1099511627776L, rows = all / 1099511627776L;
        bool cue = volCmd == (int)VolumeCommand.Cue;
        if (rows == 0)
        {
            offset *= 256;
            if (offset != 0 && (!quirks.Has(Quirk.Ft2OffsetMemoryRequiresNote) || IsNote(Vi[v + V.RowNote]))) Vi[v + V.Offset] = (int)offset;
            else if (!cue) offset = Vi[v + V.Offset];
            if (!cue || vol != 0) high = Vi[v + V.HighOffset] * 65536;
        }

        if (cue)
        {
            // next to cue 0 the parameter is a part of the sample
            if (vol == 0)
            {
                long whole = rows == 2 ? 16777216 : 65536;
                offset = (Vi[v + V.Length] * offset + whole / 2) / whole;
            }
            else if (HasCue(v, vol)) offset += CueOf(Vi[v + V.Sample], vol);
            Vi[v + V.Offset] = (int)Math.Min(offset, 0x3FFFFFFF);
        }

        StartAt(c, (int)Math.Min(offset + high, 0x3FFFFFFF));
    }

    /// <summary>Puts a voice at a frame of its sample, with what each program does beyond the end.</summary>
    private void StartAt(int c, int written)
    {
        int v = c * V.Size, frame = written;

        // IT also takes an offset next to an instrument number alone, for the note before it
        int note = quirks.Has(Quirk.ItOffsetWithInstrNumber) && Vi[v + V.RowInstr] != 0 ? Vi[v + V.NewNote] : Vi[v + V.RowNote];
        if (quirks.Has(Quirk.St3OffsetNoInstr)) Vi[v + V.NoteOffset] = 0;
        Vi[v + V.NoteOffset] = (int)Math.Min((long)Vi[v + V.NoteOffset] + frame, 0x3FFFFFFF);
        int start = Vi[v + V.LoopStart], end = Vi[v + V.LoopEnd];
        if (Vi[v + V.Loop] != 0 && frame >= end && quirks.Has(Quirk.GusLoopWrap)) frame = (frame - start) % (end - start) + start;
        if (!IsNote(note) && !quirks.Has(Quirk.ApplyOffsetWithoutNote)) return;
        if (Vi[v + V.Instr] != 0 && IsNote(note) && Score.SampleOf(Vi[v + V.Instr], note) == 0) return;
        if (quirks.Has(Quirk.PtOffset))
        {
            int at = Vi[v + V.NoteOffset];
            GoTo(v, at);
            Vi[v + V.NoteOffset] = (int)Math.Min((long)at + frame, 0x3FFFFFFF);
        }
        else GoTo(v, frame);

        int length = Vi[v + V.Length];
        if (Vi[v + V.Pos] < length && (Vi[v + V.Loop] == 0 || Vi[v + V.Pos] < end)) return;
        if (quirks.Has(Quirk.Ft2St3OffsetOutOfRange))
        {
            Vi[v + V.Quick] = 1;
            Vi[v + V.Period] = 0;
        }
        else if (Score.IsMod)
        {
            if (Vi[v + V.Loop] != 0) GoTo(v, start);
        }
        else if (!Score.IsXm)
        {
            bool old = Score.Profile.OldEffects;
            if (quirks.Has(Quirk.ItOffset)) GoTo(v, old ? length : 0);
            else GoTo(v, old && length > 4 ? length - 2 : start);
        }
    }

    /// <summary>Qxy and Rxy.</summary>
    private void RunRetrigger(int c, int written, int volCmd, int vol)
    {
        int v = c * V.Size, param = written;
        if (Score.IsXm)
        {
            if ((param & 0xF0) == 0) param |= Vi[v + V.Retrigger] & 0xF0;
            if ((param & 15) == 0) param |= Vi[v + V.Retrigger] & 15;
            Vi[v + V.Retrigger] = param;
            param += 256;
        }
        else if (param != 0) Vi[v + V.Retrigger] = param;
        else param = Vi[v + V.Retrigger];

        Retrigger(c, param, volCmd == (int)VolumeCommand.Cue ? vol + 1 : 0);
    }

    /// <summary>Counts the ticks of a retrigger and says whether it is due. The parameter has 256 added for FT2's Rxy.</summary>
    private bool CountRetrigger(int v, int param)
    {
        int speed = param & 15, count = Vi[v + V.RetrigCount], note = Vi[v + V.RowNote];
        bool multi = param >= 256, due = false;
        if (quirks.Has(Quirk.ItRetrigger))
        {
            if (tick == 0 && note != 0) Vi[v + V.RetrigCount] = speed;
            else if (count <= 1)
            {
                Vi[v + V.RetrigCount] = speed;
                due = true;
            }
            else Vi[v + V.RetrigCount] = count - 1;

            return due;
        }

        if (quirks.Has(Quirk.Ft2Retrigger) && multi)
        {
            if (first)
            {
                if (Vi[v + V.RowInstr] > 0 && (note == 0 || IsNote(note))) count = 1;
                if (Vi[v + V.RowVolCmd] == (int)VolumeCommand.Volume && Vi[v + V.RowVol] != 0)
                {
                    Vi[v + V.RetrigCount] = count;
                    return false;
                }
            }

            if (count >= speed && (!first || !IsNote(note)))
            {
                due = true;
                count = 0;
            }

            Vi[v + V.RetrigCount] = count + 1;
            return due;
        }

        if (Score.IsS3m || Score.IsIt)
        {
            due = count != 0 && count % Math.Max(1, speed) == 0;
            Vi[v + V.RetrigCount] = count + 1;
            return due;
        }

        if (Score.IsMod)
        {
            int now = tick % Math.Max(1, Gi[G.Speed]);
            if (now == 0 && IsNote(note)) return false;
            return speed != 0 && now % speed == 0;
        }

        int real = speed;
        if (multi && Vi[v + V.RowVolCmd] == (int)VolumeCommand.Volume && (Vi[v + V.RowParam] & 0xF0) != 0) real++;
        if (!first || multi)
        {
            if (real == 0) real = 1;
            if (!multi && tick % real == 0) due = true;
            count++;
        }
        else count = 0;

        if (count >= real && (tick != 0 || (multi && note == 0))) due = true;
        if (quirks.Has(Quirk.Ft2Retrigger) && param == 0) due = tick == 0;
        Vi[v + V.RetrigCount] = due ? 0 : count;
        return due;
    }

    private void Retrigger(int c, int param, int cue)
    {
        int v = c * V.Size;
        bool counts = quirks.Has(Quirk.ItRetrigger);
        bool blocked = (Vi[v + V.Length] == 0 && quirks.Has(Quirk.ItRetrigShort) && Vi[v + V.PlugNote] == 0)
            || (Vi[v + V.Fade] == 0 && quirks.Has(Quirk.St3RetrigAfterNoteCut));
        if (blocked && !counts) return;
        bool due = CountRetrigger(v, param);
        if (blocked || !due) return;
        int counted = Vi[v + V.RetrigCount];
        int change = (param >> 4) & 15, volume = Vi[v + V.Volume], instr = Vi[v + V.RowInstr];
        if (change != 0)
        {
            if (!quirks.Has(Quirk.Ft2Retrigger) || Vi[v + V.RowVolCmd] != (int)VolumeCommand.Volume)
            {
                volume = Tables.RetriggerScale[change] != 0 ? volume * Tables.RetriggerScale[change] / 16 : volume + Tables.RetriggerAdd[change] * 4;
            }

            volume = Math.Clamp(volume, 0, 256);
            Vi[v + V.Quick] = 1;
        }

        int note = Vi[v + V.NewNote], period = Vi[v + V.Period];
        bool real = Vi[v + V.Opl] != 0 && quirks.Has(Quirk.OplRealRetrig);
        if (IsNote(note) && Vi[v + V.Length] != 0 && (!Score.IsS3m || real)) LeaveOldNote(c, 0, note, true);
        bool reset = Score.IsXm && param < 256;
        if (reset && instr != 0) ChangeInstrument(c, instr, false, false, true);
        if (quirks.Has(Quirk.ModSampleSwap) && instr != 0)
        {
            // ProTracker starts the sample of the number at once, at the fine tune that was
            int fine = Vi[v + V.Fine];
            ChangeInstrument(c, instr, false, false, true);
            Vi[v + V.Fine] = fine;
        }

        int fading = Vi[v + V.Fading], offset = Vi[v + V.NoteOffset];
        if (Score.IsS3m) Vi[v + V.NoteOffset] = 0;
        bool held = counts || (Score.IsS3m && Vi[v + V.Length] != 0 && !real);
        ChangeNote(c, note, held, reset);
        Vi[v + V.RetrigCount] = counted;
        if (instr == 0) Vi[v + V.NoteOffset] = offset;
        if (fading != 0 && Score.IsXm) Vi[v + V.Fading] = 1;
        Vi[v + V.Volume] = volume;
        if (Score.ByInstruments) Vi[v + V.RowNote] = note;
        if (IsNote(note)) PlugOn(c, note, false);
        if (Score.IsIt && Vi[v + V.RowNote] == 0 && period != 0) Vi[v + V.Period] = period;
        if (held)
        {
            GoTo(v, 0);
            if (IsNote(note)) CountStrike(v, note);
        }

        if (cue < 1 || !HasCue(v, cue - 1)) return;
        if (cue > 1) Vi[v + V.Offset] = CueOf(Vi[v + V.Sample], cue - 1);
        StartAt(c, Vi[v + V.Offset]);
    }
}
