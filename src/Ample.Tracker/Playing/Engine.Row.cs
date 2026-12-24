// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// One tick of one cell: the note, the volume column and the effect.

internal sealed partial class Engine
{
    /// <summary>One tick of a cell. For IT the first tick of a cell is the one its delay ends at, for all that the cell does.</summary>
    private void RunChannel(int c)
    {
        bool row = first;
        RunCell(c);
        first = row;
    }

    private void RunCell(int c)
    {
        int v = c * V.Size;
        int volCmd = Vi[v + V.RowVolCmd], vol = Vi[v + V.RowVol], cmd = Vi[v + V.RowCmd], param = Vi[v + V.RowParam];
        int note = Vi[v + V.RowNote], instr = Vi[v + V.RowInstr], start = 0;
        Vi[v + V.Trigger] = 0;
        if (TrackerNote.IsParameter((byte)note))
        {
            MoveParameter(instr, vol, param, note == TrackerNote.ParameterSmooth);
            return;
        }

        if (quirks.Has(Quirk.ItEmptyMapIgnoresCell) && instr > 0 && instr < Score.Instruments.Length && !Score.Instruments[instr].Midi)
        {
            // the cell does nothing at all, but its note and its number stay for the cells after it
            int seek = note != 0 ? note : Vi[v + V.NewNote];
            if (IsNote(seek) && Score.SampleOf(instr, seek) == 0)
            {
                Vi[v + V.NewNote] = seek;
                Vi[v + V.LastNote] = seek;
                Vi[v + V.NewInstr] = instr;
                ClearCell(v);
                return;
            }
        }

        if (!first) TurnLoop(c);
        else if (instr != 0) Vi[v + V.EfxOffset] = 0;
        bool extended = cmd is (int)TrackerEffect.ModExtended or (int)TrackerEffect.S3mExtended;
        if (cmd == (int)TrackerEffect.DelayCut)
        {
            start = param >> 4;
            CutNote(c, start + (param & 15), quirks.Has(Quirk.ItCutStops));
        }
        else if (extended)
        {
            if (param == 0 && (Score.IsS3m || Score.IsIt)) param = Vi[v + V.Extended];
            else Vi[v + V.Extended] = param;
            if ((param & 0xF0) == 0xD0)
            {
                start = param & 15;
                if (start == 0)
                {
                    if (Score.IsIt) start = 1;
                    else if (Score.IsS3m) return;
                }
                else if (start >= Gi[G.Speed] + Gi[G.TickDelay] && quirks.Has(Quirk.ItOutOfRangeDelay))
                {
                    if (instr != 0) Vi[v + V.NewInstr] = instr;
                    return;
                }
            }
            else if (first && (param & 0xF0) == 0xE0) DelayRow(cmd, param & 15);
        }

        int inRow = tick % span;
        bool strike = tick == start;
        if (quirks.Has(Quirk.Ft2OutOfRangeDelay) && start >= Gi[G.Speed]) strike = false;
        else if (quirks.Has(Quirk.RowDelayWithNoteDelay) && start > 0 && inRow == start) strike = true;
        if (quirks.Has(Quirk.ItFirstTickHandling)) first = inRow == start;
        Vi[v + V.Trigger] = strike ? 1 : 0;
        bool porta = RowGlides(v);
        if (quirks.Has(Quirk.Ft2PortaDelay) && start != 0) porta = false;
        if (Score.IsPt && instr != 0 && tick == 0)
        {
            Vi[v + V.NoteOffset] = 0;
            if (!strike && Steps(v))
            {
                Vi[v + V.NewInstr] = instr;
                if (instr < Score.Samples.Length)
                {
                    WaitFor(v, instr);
                    Vi[v + V.Volume] = Score.Samples[instr].Source.Volume * 4;
                    Vi[v + V.Fine] = Score.Samples[instr].Source.Finetune;
                }
            }
        }

        if (start != 0 && note == TrackerNote.Off && volCmd == (int)VolumeCommand.Panning && quirks.Has(Quirk.Ft2PanWithDelayedNoteOff)) volCmd = 0;
        if (strike && porta && Vi[v + V.Fading] != 0 && Vi[v + V.Fade] == 0 && quirks.Has(Quirk.ItPortaNoNote))
        {
            // a note that ended in the tick before is no note to glide from; in FT2 a faded note still runs on, and a glide picks it up
            StandStill(c);
        }

        if (strike) porta = StrikeCell(c, note, instr, porta, volCmd, vol, cmd, param);
        if (quirks.Has(Quirk.St3NoMutedChannels) && c < Score.Channels && Score.Module.Channels[c].Muted) return;
        bool column = tick >= start;
        if (quirks.Has(Quirk.Ft2VolColDelay) && start != 0)
        {
            column = tick != 0 && (tick != start || (instr == 0 && volCmd != (int)VolumeCommand.TonePortamento));
        }

        if (first && ReadBefore(c)) PrepareSlides(v, volCmd, vol, cmd, param);
        if (volCmd > (int)VolumeCommand.Panning && volCmd != (int)VolumeCommand.Raw && column)
        {
            if (VolumeEffect(c, volCmd, vol, cmd, start, strike)) cmd = 0;
        }

        if (cmd != 0) RunEffect(c, cmd, param, volCmd, vol, strike, porta);
        if (quirks.Has(Quirk.St3EffectMemory) && param != 0) RememberSt3(v, param);
        if (instr != 0) Vi[v + V.OldInstr] = instr;
    }

    /// <summary>EEx and SEx.</summary>
    private void DelayRow(int cmd, int times)
    {
        if (cmd == (int)TrackerEffect.S3mExtended && (Score.IsS3m || Score.IsIt))
        {
            if (Gi[G.RowDelay] != 0 || (Score.IsS3m && times == 0)) return;
        }

        Gi[G.RowDelay] = 1 + times;
    }

    private void RememberSt3(int v, int param)
    {
        Vi[v + V.Extended] = param;
        Vi[v + V.VolumeSlide] = param;
        Vi[v + V.Up] = param;
        Vi[v + V.Down] = param;
        Vi[v + V.Tremor] = param;
        Vi[v + V.Arpeggio] = param;
        Vi[v + V.Retrigger] = param;
        Vi[v + V.TremoloDepth] = (param & 15) * 4;
        Vi[v + V.TremoloSpeed] = param >> 4 & 15;
    }

    /// <summary>The note, the instrument and the set values of a cell. Gives back whether the note still glides.</summary>
    private bool StrikeCell(int c, int rowNote, int rowInstr, bool rowPorta, int volCmd, int vol, int cmd, int param)
    {
        int v = c * V.Size, note = rowNote, instr = rowInstr;
        bool porta = rowPorta;
        bool goesOn = !porta && instr == 0 && Vi[v + V.Loop] != 0 && Plays(v) && quirks.Has(Quirk.ContinueSampleWithoutInstr);
        if (goesOn) porta = true;
        if (instr != 0)
        {
            // the number waits until something takes it
            Vi[v + V.NewInstr] = instr;
            WaitFor(v, Score.SampleOf(instr, IsNote(note) ? note : Vi[v + V.LastNote]));
        }

        if (IsNote(note) && quirks.Has(Quirk.Ft2Transpose))
        {
            // the sample that the cell brings counts, not the one before it
            int moved = note + Vi[v + V.Transpose], brought = instr != 0 && !porta ? Score.SampleOf(instr, note) : 0;
            if (brought != 0) moved = note + Score.Samples[brought].Source.RelativeNote;
            if (moved < 12 || moved > 131) note = 0;
        }
        else if ((note == 0 || IsNote(note)) && Score.ByInstruments && Score.IsIt)
        {
            int check = instr != 0 ? instr : Vi[v + V.OldInstr];
            if (check >= Score.Instruments.Length)
            {
                note = 0;
                instr = 0;
            }
        }

        if (cmd == (int)TrackerEffect.KeyOff && param == 0 && quirks.Has(Quirk.Ft2KeyOff))
        {
            note = 0;
            instr = 0;
        }

        bool fresh = note == 0 && instr != 0, reload = quirks.Has(Quirk.Ft2ReloadSampleSettings) && instr != 0;
        bool keep = Score.IsIt || quirks.Has(Quirk.St3SampleSwap);

        // a sample that was stopped starts again with its number alone, when it has a loop
        if (quirks.Has(Quirk.ModSampleSwap) && !Steps(v) && instr < Score.Samples.Length && Score.Samples[instr].LoopEnd > 0) keep = true;
        if (Score.IsXm)
        {
            bool sets = volCmd == (int)VolumeCommand.Volume || cmd == (int)TrackerEffect.Volume, sharp = quirks.Has(Quirk.Ft2KeyOff);
            if (note == TrackerNote.Off && ((instr == 0 && !sets) || !sharp) && !Score.Instruments[Vi[v + V.Instr]].Volume.On)
            {
                Vi[v + V.Quick] = 1;
                Vi[v + V.Volume] = 0;
                note = 0;
                instr = 0;
                fresh = false;
                if (Gi[G.First] != 0 && quirks.Has(Quirk.Ft2NoteOffFlags)) Vi[v + V.Fading] = 1;
            }
            else if (quirks.Has(Quirk.Ft2RetrigWithNoteDelay) && Gi[G.First] == 0)
            {
                fresh = true;
                porta = false;
                if (note == 0) note = Math.Clamp(Vi[v + V.Note] - Vi[v + V.Transpose], 0, 120);
                else if (!IsNote(note))
                {
                    note = 0;
                    keep = false;
                    reload = true;
                }
                else if (instr != 0 || !quirks.Has(Quirk.Ft2NoteDelayWithoutInstr))
                {
                    keep = true;
                    reload = true;
                }
            }
        }

        if ((fresh && !quirks.Has(Quirk.Ft2ReloadSampleSettings)) || reload)
        {
            int old = Score.ByInstruments ? Vi[v + V.Sample] : instr < Score.Samples.Length ? instr : 0;
            if (old != 0)
            {
                ScoreSample sample = Score.Samples[old];
                if (!Score.IsS3m || sample.HasSound)
                {
                    Vi[v + V.Volume] = sample.Source.Volume * 4;
                    Vi[v + V.Quick] = 1;
                }

                if (reload) SetOwnPan(v, sample.Source.Pan ?? 128);
            }
        }

        if (quirks.Has(Quirk.Ft2Tremor) && instr != 0) Vi[v + V.TremorCount] = 0x20;
        if (Score.ByInstruments && quirks.Has(Quirk.ItOffInstrOldFx) && instr != 0 && !IsNote(note)
            && (porta ? Score.Profile.CompatibleGxx : Score.Profile.OldEffects))
        {
            ResetEnvelopes(v);
            Vi[v + V.Quick] = 1;
            Vi[v + V.Fade] = FullFade;
        }

        if (fresh)
        {
            if (quirks.Has(Quirk.ItInstrWithoutNoteCut))
            {
                bool again = quirks.Has(Quirk.ItMultisampleNumber) && !Steps(v);
                bool other = Score.ByInstruments ? instr < Score.Instruments.Length && Vi[v + V.Instr] != instr : Vi[v + V.Sample] != instr;
                if (other || again) note = Vi[v + V.Note];
            }

            if (Score.ByInstruments && Score.IsXm)
            {
                ResetEnvelopes(v);
                Vi[v + V.Quick] = 1;
                Vi[v + V.Fading] = 0;
                Vi[v + V.AutoDepth] = 0;
                Vi[v + V.AutoPos] = 0;
                Vi[v + V.Fade] = FullFade;
                if (quirks.Has(Quirk.Ft2NoteOffFlags)) Vi[v + V.KeyOff] = 0;
            }

            if (!keep) instr = 0;
        }

        if (note != 0 && !IsNote(note))
        {
            if (quirks.Has(Quirk.ItInstrWithOff) && instr != 0)
            {
                int old = Score.SampleOf(instr, Vi[v + V.LastNote]);
                if (old != 0) Vi[v + V.Volume] = Score.Samples[old].Source.Volume * 4;
            }

            if (!quirks.Has(Quirk.ItOffInstrOldFx) || !Score.Profile.OldEffects) instr = 0;
        }

        int previous = Vi[v + V.NewNote];
        if (IsNote(note))
        {
            Vi[v + V.NewNote] = note;
            Vi[v + V.LastNote] = note;
            if (!porta) LeaveOldNote(c, instr, note, false);
            TakeBackPan(v);
        }

        if (instr != 0) porta = TakeInstrument(c, instr, note, porta);
        if (note != 0)
        {
            TakeNote(c, note, instr, porta, previous);

            // the looped sample goes on at the pitch of the new note
            if (goesOn) Vi[v + V.Period] = Vi[v + V.PortaTarget];
        }

        if (volCmd == (int)VolumeCommand.Volume)
        {
            Vi[v + V.Volume] = Math.Min(vol, 64) * 4;
            Vi[v + V.Quick] = 1;
        }
        else if (volCmd == (int)VolumeCommand.Panning) SetPan(v, Math.Min(vol, 64) * 4, false);

        return porta;
    }

    /// <summary>ProTracker: the sample that takes over at the end of the loop or the sample that sounds.</summary>
    private void WaitFor(int v, int sample)
    {
        if (quirks.Has(Quirk.ModSampleSwap)) Vi[v + V.Swap] = sample == Vi[v + V.Sample] ? 0 : sample;
    }

    private bool TakeInstrument(int c, int instr, int note, bool rowPorta)
    {
        int v = c * V.Size, old = Vi[v + V.Sample];
        bool porta = rowPorta;
        ChangeInstrument(c, instr, porta, true, true);
        int now = Vi[v + V.Sample];

        // another sample in a voice that no note took away: what sounded dies out (Snd_fx.cpp 3144-3152 of OpenMPT)
        if (old != now) LeaveRest(c, 0);

        // the chip gets the sound of the sample that is there now, also when the number itself did nothing: without the two bits of its sides, so a note that rings on
        // is silent until a tick of its voice gives it a side (Snd_fx.cpp 3129-3132 and OPL::Patch of OpenMPT)
        if (Score.Samples[now].IsOpl) PatchOpl(c, Score.Samples[now]);
        if (Score.IsMod)
        {
            if (!porta || !quirks.Has(Quirk.ModSampleSwap)) Vi[v + V.NewInstr] = 0;
        }
        else if (!quirks.Has(Quirk.ItInstrWithOff) || IsNote(note)) Vi[v + V.NewInstr] = 0;

        if (quirks.Has(Quirk.ItPortamentoSwapResetsPos))
        {
            if (IsNote(note) && old != now) GoTo(v, 0);
        }
        else if (Score.IsIt && old != now && IsNote(note)) porta = false;
        else if (quirks.Has(Quirk.St3SampleSwap) && old != now && (porta || !IsNote(note)) && Vi[v + V.Pos] > Vi[v + V.Length])
        {
            Vi[v + V.Length] = 0;
        }
        else if (quirks.Has(Quirk.ModSampleSwap) && !Steps(v)) GoTo(v, 0);

        return porta;
    }

    private void TakeNote(int c, int note, int instr, bool porta, int previous)
    {
        int v = c * V.Size;
        if (instr == 0 && Vi[v + V.NewInstr] != 0 && IsNote(note))
        {
            // the number that waited goes with the note before this one
            if (quirks.Has(Quirk.ItEmptyMapIgnoresCell) && IsNote(previous)) Vi[v + V.NewNote] = previous;
            ChangeInstrument(c, Vi[v + V.NewInstr], porta, Score.NoSample(Vi[v + V.Sample]) && Vi[v + V.Instr] == 0, !Score.IsXm);
            Vi[v + V.NewNote] = note;
            Vi[v + V.NewInstr] = 0;
            Vi[v + V.Swap] = 0;
        }

        ChangeNote(c, note, porta, !Score.IsXm);
        if (porta && Score.IsXm && instr != 0)
        {
            Vi[v + V.Quick] = 1;
            ResetEnvelopes(v);
            Vi[v + V.AutoDepth] = 0;
            Vi[v + V.AutoPos] = 0;
        }

        if (Vi[v + V.Opl] != 0 && (note is TrackerNote.Cut or TrackerNote.Off || (note == TrackerNote.Fade && !quirks.Has(Quirk.OplFlexibleNoteOff))))
        {
            if (quirks.Has(Quirk.OplStop0hz)) Opl?.Frequency(c, 0, true);
            Opl?.Off(c);
        }

        if (IsNote(note)) PlugOn(c, note, porta);
        else if (Vi[v + V.PlugNote] != 0) PlugOff(c);
    }

    /// <summary>The volume column from slides on. True: the effect column has nothing more to do.</summary>
    private bool VolumeEffect(int c, int volCmd, int value, int cmd, int start, bool strike)
    {
        int v = c * V.Size, vol = value;
        if (volCmd == (int)VolumeCommand.TonePortamento)
        {
            if (Score.IsIt)
            {
                GlideTo(c, Tables.ItVolumePorta[Math.Min(vol, 9)]);
                return false;
            }

            bool clear = Score.IsXm && cmd == (int)TrackerEffect.TonePortamento;
            if (clear) vol *= 2;
            GlideTo(c, quirks.Has(Quirk.Ft2PortaDelay) && start != 0 ? 0 : vol * 16);
            return clear;
        }

        bool apart = quirks.Has(Quirk.ItVolColMemory);
        if (quirks.Has(Quirk.Ft2VolColMemory) && vol == 0)
        {
            if (volCmd == (int)VolumeCommand.PanLeft && Gi[G.First] == 0) Vi[v + V.Pan] = 0;
            if (volCmd != (int)VolumeCommand.VibratoDepth) return false;
        }
        else if (!apart)
        {
            // one memory for all that the column does
            if (vol != 0) Vi[v + V.VolumeColumn] = vol;
            else vol = Vi[v + V.VolumeColumn];
        }

        if (volCmd is (int)VolumeCommand.SlideUp or (int)VolumeCommand.SlideDown)
        {
            if (vol == 0 && apart)
            {
                vol = Vi[v + V.VolumeColumn];
                if (vol == 0) return false;
            }
            else Vi[v + V.VolumeColumn] = vol;
        }

        switch ((VolumeCommand)volCmd)
        {
            case VolumeCommand.SlideUp:
                SlideVolume(v, vol << 4, !quirks.Has(Quirk.ItVolColNoSlidePropagation));
                break;
            case VolumeCommand.SlideDown:
                SlideVolume(v, vol, !quirks.Has(Quirk.ItVolColNoSlidePropagation));
                break;
            case VolumeCommand.FineUp:
                if (tick == start || !apart) FineVolume(v, vol, 1, apart);
                break;
            case VolumeCommand.FineDown:
                if (tick == start || !apart) FineVolume(v, vol, -1, apart);
                break;
            case VolumeCommand.VibratoSpeed:
                if (quirks.Has(Quirk.Ft2VolColVibrato)) Vi[v + V.VibratoSpeed] = vol & 15;
                else SwingPitch(v, vol << 4, false);
                break;
            case VolumeCommand.VibratoDepth:
                SwingPitch(v, vol, false);
                break;
            case VolumeCommand.PanLeft:
                SlidePan(v, vol, !quirks.Has(Quirk.Ft2VolColMemory));
                break;
            case VolumeCommand.PanRight:
                SlidePan(v, vol << 4, !quirks.Has(Quirk.Ft2VolColMemory));
                break;
            case VolumeCommand.PortamentoUp:
                SlideUp(c, vol << 2, quirks.Has(Quirk.ItVolColFinePortamento));
                break;
            case VolumeCommand.PortamentoDown:
                SlideDown(c, vol << 2, quirks.Has(Quirk.ItVolColFinePortamento));
                break;
            case VolumeCommand.Cue:
                if (strike && HasCue(v, vol))
                {
                    int cue = vol == 0 ? Vi[v + V.Offset] : CueOf(Vi[v + V.Sample], vol);
                    Vi[v + V.Offset] = cue;
                    StartAt(c, cue);
                }

                break;
        }

        return false;
    }

    /// <summary>Whether the sample of a voice has the cue; 0 is the last offset. The FM chip has none.</summary>
    private bool HasCue(int v, int number) => number <= 9 && Vi[v + V.Sample] != 0 && Vi[v + V.Opl] == 0;

    private int CueOf(int sample, int number)
    {
        TrackerSample source = Score.Samples[sample].Source;
        return number <= source.Cues.Length ? source.Cues[number - 1] : source.Cues.Length == 0 ? number * 2048 : 0;
    }

    private void RunEffect(int c, int cmd, int param, int volCmd, int vol, bool strike, bool porta)
    {
        int v = c * V.Size;
        switch ((TrackerEffect)cmd)
        {
            case TrackerEffect.Arpeggio:
                if (tick != 0 || (param == 0 && (Score.IsXm || Score.IsMod))) break;
                if ((Vi[v + V.Period] == 0 || Vi[v + V.Note] == 0) && Score.IsIt && !quirks.Has(Quirk.ItArpeggio)) break;
                Vi[v + V.Command] = Arpeggiates;
                if (param != 0) Vi[v + V.Arpeggio] = param;
                break;
            case TrackerEffect.PortamentoUp:
                if (param != 0 || !Score.IsMod) SlideUp(c, param, false);
                break;
            case TrackerEffect.PortamentoDown:
                if (param != 0 || !Score.IsMod) SlideDown(c, param, false);
                break;
            case TrackerEffect.TonePortamento:
                GlideTo(c, param);
                break;
            case TrackerEffect.Vibrato:
                SwingPitch(v, param, false);
                break;
            case TrackerEffect.TonePortamentoVolumeSlide:
                if (param != 0 || !Score.IsMod) SlideCombined(v, param);
                GlideTo(c, 0);
                break;
            case TrackerEffect.VibratoVolumeSlide:
                if (param != 0 || !Score.IsMod) SlideCombined(v, param);
                SwingPitch(v, 0, false);
                break;
            case TrackerEffect.Tremolo:
                Vi[v + V.Tremolo] = 1;
                if ((param & 15) != 0) Vi[v + V.TremoloDepth] = (param & 15) * 4;
                if ((param & 0xF0) != 0) Vi[v + V.TremoloSpeed] = param >> 4;
                break;
            case TrackerEffect.Panning8:
                if (first) PanTo(v, param);
                break;
            case TrackerEffect.Offset:
                if (strike && !(porta && Score.IsXm)) OffsetTo(c, param, volCmd, vol);
                break;
            case TrackerEffect.VolumeSlide:
                if (param != 0 || !Score.IsMod) SlideVolume(v, param, true);
                break;
            case TrackerEffect.PositionJump:
                if (first) JumpTo(c, param);
                break;
            case TrackerEffect.Volume:
                if (!first) break;
                Vi[v + V.Volume] = param < 64 ? param * 4 : 256;
                Vi[v + V.Quick] = 1;
                break;
            case TrackerEffect.PatternBreak:
                if (first) BreakTo(c, param);
                break;
            case TrackerEffect.Retrigger:
                RunRetrigger(c, param, volCmd, vol);
                break;
            case TrackerEffect.Speed:
                if (first && (param != 0 || !Score.IsS3m)) SetSpeed(param);
                break;
            case TrackerEffect.Tempo:
                TempoTo(c, param);
                break;
            case TrackerEffect.Tremor:
                TremorOf(v, param);
                break;
            case TrackerEffect.ModExtended:
                RunModExtended(c, param);
                break;
            case TrackerEffect.S3mExtended:
                RunS3mExtended(c, param);
                break;
            case TrackerEffect.ChannelVolume:
                if (!first || param > 64) break;
                Vi[v + V.ChanVolume] = param;
                Vi[v + V.Quick] = 1;
                break;
            case TrackerEffect.ChannelVolumeSlide:
                SlideChannel(v, param);
                break;
            case TrackerEffect.GlobalVolume:
                if (first) GlobalTo(param);
                break;
            case TrackerEffect.GlobalVolumeSlide:
                SlideGlobal(v, param);
                break;
            case TrackerEffect.KeyOff:
                ReleaseAt(c, param);
                break;
            case TrackerEffect.FineVibrato:
                SwingPitch(v, param, true);
                break;
            case TrackerEffect.Panbrello:
                Vi[v + V.Panbrello] = 1;
                if ((param & 15) != 0) Vi[v + V.PanbrelloDepth] = param & 15;
                if ((param & 0xF0) != 0) Vi[v + V.PanbrelloSpeed] = param >> 4;
                break;
            case TrackerEffect.ExtraFinePortamento:
                if ((param & 0xF0) == 0x10) ExtraFine(v, param & 15, 1);
                else if ((param & 0xF0) == 0x20) ExtraFine(v, param & 15, -1);
                else if (!quirks.Has(Quirk.Ft2RestrictXCommand) && (param >> 4) is 5 or 6 or 7 or 9 or 10) RunS3mExtended(c, param);
                break;
            case TrackerEffect.PanningSlide:
                SlidePan(v, param, true);
                break;
            case TrackerEffect.EnvelopePosition:
                if (!first) break;
                Vi[v + V.VolPos] = param;
                if (quirks.Has(Quirk.Ft2SetPanPosition) && Score.Instruments[Vi[v + V.Instr]].Volume.HoldEnd < 0) break;
                Vi[v + V.PanPos] = param;
                Vi[v + V.PitchPos] = param;
                break;
            case TrackerEffect.Finetune:
                if (first) TuneTo(c, param, false);
                break;
            case TrackerEffect.FinetuneSmooth:
                TuneTo(c, param, true);
                break;
        }
    }

    private void TempoTo(int c, int param)
    {
        int v = c * V.Size;
        if (Score.Profile.VBlank || quirks.Has(Quirk.ModVblank))
        {
            if (first && param != 0) SetSpeed(param);
            return;
        }

        int value = (int)Math.Min(Extended(c, param, 1) % 1099511627776L, 65535);
        if (Score.IsS3m || Score.IsIt)
        {
            if (value != 0) Vi[v + V.TempoSlide] = value;
            else value = Vi[v + V.TempoSlide];
        }

        SetTempo(value);
    }

    private void TremorOf(int v, int value)
    {
        if (!first) return;
        int param = value;
        if (quirks.Has(Quirk.ItTremor))
        {
            if (param != 0 && !Score.Profile.OldEffects)
            {
                if ((param & 0xF0) != 0) param -= 0x10;
                if ((param & 0x0F) != 0) param -= 1;
                Vi[v + V.Tremor] = param;
            }

            Vi[v + V.TremorCount] |= 0x80;
        }
        else if (quirks.Has(Quirk.Ft2Tremor)) Vi[v + V.TremorCount] |= 0x80;

        Vi[v + V.Command] = Tremors;
        if (param != 0) Vi[v + V.Tremor] = param;
    }

    private void ReleaseAt(int c, int param)
    {
        int v = c * V.Size;
        if (!quirks.Has(Quirk.Ft2KeyOff))
        {
            if (first) KeyUp(c);
            return;
        }

        if (tick != param) return;
        if (!Score.Instruments[Vi[v + V.Instr]].Volume.On)
        {
            if (param == 0 && (Vi[v + V.RowInstr] != 0 || Vi[v + V.RowVolCmd] != 0)) Vi[v + V.Fading] = 1;
            else
            {
                Vi[v + V.Quick] = 1;
                Vi[v + V.Volume] = 0;
            }
        }

        KeyUp(c);
        if (Vi[v + V.PlugNote] != 0) PlugOff(c);
    }

    private void CutNote(int c, int at, bool stops)
    {
        int v = c * V.Size, now = tick;
        bool sharp = quirks.Has(Quirk.ItNoteCutWithPorta);
        if (sharp && IsNote(Vi[v + V.RowNote]) && RowGlides(v))
        {
            // next to a note that is glided to nothing is cut, except when the row plays again
            if (tick < span) return;
            if (Gi[G.RowDelay] != 0) now = tick % span;
        }

        if (now != at) return;
        if (stops)
        {
            // an instrument number that wakes the voice gives it the pitch of its note again
            if (sharp) Vi[v + V.Period] = 0;
            StandStill(c);
            Vi[v + V.Fade] = 0;
            Vi[v + V.Fading] = 1;
        }
        else Vi[v + V.Volume] = 0;

        Vi[v + V.Quick] = 1;
        if (Vi[v + V.PlugNote] != 0) PlugOff(c);
        if (Vi[v + V.Opl] != 0) Opl?.Cut(c);
    }
}
