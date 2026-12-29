// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// New notes, new instruments, what happens to the old ones, and key off. The order of the decisions is OpenMPT's: every line holds a case
// that an old program treats in its own way (plan/tracker/CORE-EFFECTS-NOTES.md).

internal sealed partial class Engine
{
    /// <summary>Gives a voice another instrument or sample, as far as its program does that at this place.</summary>
    private void ChangeInstrument(int c, int instr, bool porta, bool setVolume, bool resetEnvelopes)
    {
        int v = c * V.Size, note = Vi[v + V.NewNote], cell = Vi[v + V.RowNote];
        if (note == 0 && quirks.Has(Quirk.ItInstrWithoutNoteCut)) return;
        int ins = Score.ByInstruments && instr < Score.Instruments.Length ? instr : 0;
        int sample = Score.ByInstruments ? 0 : instr < Score.Samples.Length ? instr : 0;
        ScoreInstrument mine = Score.Instruments[ins];
        if (ins != 0 && IsNote(note))
        {
            int mapped = Score.SampleOf(ins, note);
            if (mapped == 0 && quirks.Has(Quirk.ItEmptyMap) && !mine.Midi)
            {
                Vi[v + V.Instr] = ins;
                return;
            }

            if (!IsNote(Score.NoteOf(ins, note))) return;
            sample = mapped;
        }
        else if (Score.ByInstruments)
        {
            if (note != 0 && !IsNote(note)) return;
            if (quirks.Has(Quirk.ItEmptyMap) && !mine.Midi)
            {
                Vi[v + V.Instr] = 0;
                Vi[v + V.Swap] = 0;
                Vi[v + V.NewInstr] = 0;
                return;
            }

            sample = 0;
        }

        int oldSample = Vi[v + V.Sample], oldInstr = Vi[v + V.Instr];
        bool newIns = ins != oldInstr, newSample = !Score.NoSample(oldSample) && sample != oldSample, tuned = Score.TuningOf(ins) is not null;
        bool compatible = Score.Profile.CompatibleGxx, onlyVolume = false;
        if (!porta || newIns || newSample) Vi[v + V.Finetune] = 0x8000;
        if (porta && tuned && !newIns && newSample) return;
        if (newSample && porta)
        {
            if (quirks.Has(Quirk.ItPortaInstrument) && compatible && Steps(v)) sample = oldSample;
            if ((!newIns && Score.IsXm && ins != 0) || (Score.IsMod && Steps(v)) || (quirks.Has(Quirk.St3PortaSample) && Steps(v))) onlyVolume = true;
            if (quirks.Has(Quirk.ItFilterResetPorta) && !Score.ByInstruments) Vi[v + V.FilterFresh] = 1;
        }

        if (Score.ByInstruments && !newIns && newSample && quirks.Has(Quirk.ItMultisampleNumber) && !IsNote(cell) && Plays(v)) onlyVolume = true;
        if (!Steps(v) && Score.IsIt && !mine.Midi) newIns = true;
        if ((newIns || newSample) && porta && quirks.Has(Quirk.Ft2PortaIgnoreInstr) && (oldInstr != 0 || oldSample != 0))
        {
            ins = oldInstr;
            sample = oldSample;
            mine = Score.Instruments[ins];
            newIns = false;
        }
        else Vi[v + V.Instr] = ins;

        ScoreSample sound = Score.Samples[sample];
        if (setVolume && (!(Score.IsMod || Score.IsS3m) || sound.HasSound || mine.Midi))
        {
            Vi[v + V.Volume] = !Score.NoSample(sample) ? sound.Source.Volume * 4 : mine.Midi ? mine.Source.GlobalVolume * 2 : 0;
        }

        if (onlyVolume)
        {
            if (!newSample || Score.NoSample(sample)) return;
            if (quirks.Has(Quirk.ModSampleSwap)) Vi[v + V.Fine] = sound.Source.Finetune;
            else if (Score.IsS3m && sound.HasSound) Vi[v + V.C5] = sound.Source.C5Rate;
            return;
        }

        int level = Vi[v + V.InstVolume];
        Vi[v + V.Swap] = 0;
        Vi[v + V.NewInstr] = 0;
        if (ins != 0 && ((!quirks.Has(Quirk.ItNnaReset) && sample != 0) || mine.Midi || newIns)) Vi[v + V.Nna] = (int)mine.Source.Nna;
        Vi[v + V.InstVolume] = sound.Source.GlobalVolume * (ins != 0 ? mine.Source.GlobalVolume : 128);
        if ((setVolume || !Score.IsXm) && !quirks.Has(Quirk.ItPanningReset)) PanOfInstrument(v, ins, sample);
        if (resetEnvelopes) RestartEnvelopes(c, ins, porta, newIns, instr);
        if (Score.NoSample(sample) && (ins == 0 || !mine.Midi))
        {
            Vi[v + V.Sample] = 0;
            Vi[v + V.InstVolume] = 0;
            // OpenMPT forgets the sound here and its length a tick later, so the envelopes go on for one more tick, and a carried one with them
            if (!Score.IsIt || !Score.ByInstruments) Vi[v + V.Length] = 0;
            return;
        }

        bool wasOff = Vi[v + V.KeyOff] != 0;
        if (porta && !Score.NoSample(sample) && sample == oldSample)
        {
            if (newIns && ins != 0 && quirks.Has(Quirk.ItNoSustainOnPorta)) PressKey(v);
            if ((Score.IsS3m || Score.IsIt) && Vi[v + V.Length] != 0) return;
            if (!Score.IsXm || !quirks.Has(Quirk.KeepOffOnPorta) || Vi[v + V.RowInstr] != 0) PressKey(v);
        }
        else
        {
            PressKey(v);
            bool keepsWay = (quirks.Has(Quirk.ItPingpongKeep) || !Score.IsIt) && sample == oldSample && !newIns;
            if (!keepsWay) Vi[v + V.Backward] = 0;
            if (ins != 0) TakeEnvelopes(v, mine);
            if (ins != 0) TakeFilter(v, mine.Source);
        }

        if (Score.NoSample(sample))
        {
            Vi[v + V.Sample] = 0;
            Vi[v + V.Length] = 0;
            return;
        }

        if (porta && Vi[v + V.Length] == 0 && (quirks.Has(Quirk.Ft2PortaNoNote) || quirks.Has(Quirk.ItPortaNoNote)))
        {
            // its sound is over, so nothing is left that could glide to silence (Sndmix.cpp 2534 and 2656-2659 of OpenMPT)
            StandStill(c);
            Vd[c * W.Size + W.GainL] = 0;
            Vd[c * W.Size + W.GainR] = 0;
        }

        if (cell == TrackerNote.Off && quirks.Has(Quirk.ItOffInstrOldFx) && Score.Profile.OldEffects && newSample)
        {
            // the sample before goes on, with the envelopes of the new instrument
            Vi[v + V.InstVolume] = level;
            Vi[v + V.Volume] = sound.Source.Volume * 4;
            SetOwnPan(v, sound.Source.Pan ?? -1);
            return;
        }

        Vi[v + V.Sample] = sample;
        Vi[v + V.Opl] = sound.IsOpl ? 1 : 0;
        if (sound.IsOpl) PatchOpl(c, sound);
        if (quirks.Has(Quirk.ItWaves))
        {
            Vi[v + V.AutoDepth] = 0;
            Vi[v + V.AutoPos] = 0;
        }

        if (tuned)
        {
            Vi[v + V.C5] = sound.Source.C5Rate;
            Vi[v + V.Fine] = 0;
        }
        else if (!porta || newSample || Score.NoSample(oldSample) || !(Score.IsMod || Score.IsXm))
        {
            Vi[v + V.C5] = sound.Source.C5Rate;
            Vi[v + V.Fine] = sound.Source.Finetune;
        }

        Vi[v + V.Transpose] = Score.IsXm || Score.IsMod ? sound.Source.RelativeNote : 0;
        if (!quirks.Has(Quirk.Ft2KeepPortaTarget) && !Score.IsMod) Vi[v + V.PortaTarget] = 0;
        Vi[v + V.TuneSteps] = 0;
        bool held = !quirks.Has(Quirk.ItNoSustainOnPorta) || !porta || (ins != 0 && !wasOff);
        TakeLoops(v, sound, held);
        if (Score.IsIt && (Vi[v + V.Pos] < 0 || Vi[v + V.Pos] >= Vi[v + V.Length])) GoTo(v, 0);
    }

    private void PressKey(int v)
    {
        Vi[v + V.KeyOff] = 0;
        Vi[v + V.Fading] = 0;
    }

    private void StandStill(int c)
    {
        Vi[c * V.Size + V.Inc] = 0;
        Vd[c * W.Size + W.IncFrac] = 0;
    }

    private void GoTo(int v, int frame)
    {
        Vi[v + V.Pos] = frame;
        Vd[v / V.Size * W.Size + W.Frac] = 0;
        Vi[v + V.Wrapped] = 0;
    }

    /// <summary>The frames of a sample. One of the FM chip has 4 of silence (ModSample::SetAdlib, ModSample.cpp 664 of OpenMPT).</summary>
    private static int FramesOf(ScoreSample sound) => sound.IsOpl && sound.Length == 0 ? 4 : sound.Length;

    /// <summary>Length and loop of a sample: the loop of the held key when it has one and the key is down.</summary>
    private void TakeLoops(int v, ScoreSample sound, bool held)
    {
        Vi[v + V.Length] = FramesOf(sound);
        Vi[v + V.Held] = 0;
        Vi[v + V.Loop] = 0;
        Vi[v + V.PingPong] = 0;
        Vi[v + V.LoopStart] = 0;
        Vi[v + V.LoopEnd] = 0;
        if (held && sound.HoldEnd > 0)
        {
            Vi[v + V.Held] = 1;
            Vi[v + V.Loop] = 1;
            Vi[v + V.LoopStart] = sound.HoldStart;
            Vi[v + V.LoopEnd] = sound.HoldEnd;
            Vi[v + V.PingPong] = sound.HoldPingPong ? 1 : 0;
        }
        else if (sound.LoopEnd > 0)
        {
            Vi[v + V.Loop] = 1;
            Vi[v + V.LoopStart] = sound.LoopStart;
            Vi[v + V.LoopEnd] = sound.LoopEnd;
            Vi[v + V.PingPong] = sound.PingPong ? 1 : 0;
        }

        if (PlaysOnceFirst(v, sound)) return;
        if (Vi[v + V.Loop] != 0) Vi[v + V.Length] = Vi[v + V.LoopEnd];
    }

    /// <summary>Gives a voice the loops of a sample that takes over at the end of the one before.</summary>
    internal void TakeSample(int v, ScoreSample sound)
    {
        TakeLoops(v, sound, true);
        Vi[v + V.Backward] = 0;
    }

    /// <summary>ProTracker plays the whole sample before a loop that starts at 0.</summary>
    private bool PlaysOnceFirst(int v, ScoreSample sound)
    {
        if (Vi[v + V.Loop] == 0 || Vi[v + V.LoopStart] != 0 || Vi[v + V.Held] != 0 || Vi[v + V.LoopEnd] >= sound.Length) return false;
        if (!sound.OneShot && !quirks.Has(Quirk.ModOneShotLoops)) return false;
        Vi[v + V.LoopEnd] = sound.Length;
        return true;
    }

    private void TakeEnvelopes(int v, ScoreInstrument mine)
    {
        Vi[v + V.VolOn] = mine.Volume.On ? 1 : 0;
        Vi[v + V.PanOn] = mine.Pan.On ? 1 : 0;
        Vi[v + V.PitchOn] = mine.Pitch.On ? 1 : 0;
        Vi[v + V.PitchFilter] = mine.Pitch.IsFilter ? 1 : 0;
        if (mine.Pitch.On && mine.Pitch.IsFilter && !quirks.Has(Quirk.ItFilter) && Vi[v + V.Cutoff] == 0) Vi[v + V.Cutoff] = 127;
    }

    private void TakeFilter(int v, TrackerInstrument source)
    {
        if (source.Cutoff is not null) Vi[v + V.Cutoff] = source.Cutoff.Value;
        if (source.Resonance is not null) Vi[v + V.Resonance] = source.Resonance.Value;
    }

    private void RestartEnvelopes(int c, int ins, bool porta, bool newIns, int instr)
    {
        int v = c * V.Size;
        bool compatible = Score.Profile.CompatibleGxx, off = Vi[v + V.KeyOff] != 0, fading = Vi[v + V.Fading] != 0, gone = Vi[v + V.Fade] == 0;
        bool reset, all;
        if (quirks.Has(Quirk.ItEnvelopeReset))
        {
            reset = Vi[v + V.Length] == 0 || (instr != 0 && porta && compatible) || (instr != 0 && !porta && (fading || off) && Score.Profile.OldEffects);
            all = gone || newIns || (quirks.Has(Quirk.ItCarryAfterOff) ? !IsNote(Vi[v + V.RowNote]) : off);
        }
        else
        {
            reset = !porta || !Score.IsIt || compatible || Vi[v + V.Length] == 0 || (fading && gone);
            all = !Score.IsIt || newIns || ins == 0 || off || fading;
        }

        if (reset)
        {
            Vi[v + V.Quick] = 1;
            if (ins != 0)
            {
                ScoreInstrument mine = Score.Instruments[ins];
                if (all) ResetEnvelopes(v);
                else ResetWithoutCarry(v, mine);

                // IT looks here at the voice that it moved last, which can be an older note or that of another channel
                if (!all && quirks.Has(Quirk.ItCarryCompatGxx) && porta && compatible) CopyCarried(v, Gi[G.LastMoved], mine);
            }

            if (quirks.Has(Quirk.ItWaves)) return;
            Vi[v + V.AutoDepth] = 0;
            Vi[v + V.AutoPos] = 0;
        }
        else if (ins != 0 && !Score.Instruments[ins].Volume.On)
        {
            if (quirks.Has(Quirk.ItPortaInstrument)) ResetVolumeEnvelope(v);
            else ResetEnvelopes(v);
        }
    }

    private void CopyCarried(int v, int last, ScoreInstrument mine)
    {
        int from = last * V.Size;
        if (mine.Volume.Carry) Vi[v + V.VolPos] = last != 0 ? Vi[from + V.VolPos] : 0;
        if (mine.Pan.Carry) Vi[v + V.PanPos] = last != 0 ? Vi[from + V.PanPos] : 0;
        if (mine.Pitch.Carry) Vi[v + V.PitchPos] = last != 0 ? Vi[from + V.PitchPos] : 0;
    }

    private void ResetVolumeEnvelope(int v)
    {
        Vi[v + V.VolPos] = 0;
        Vi[v + V.VolRelease] = -1;
    }

    private void ResetEnvelopes(int v)
    {
        ResetVolumeEnvelope(v);
        Vi[v + V.PanPos] = 0;
        Vi[v + V.PitchPos] = 0;
    }

    private void ResetWithoutCarry(int v, ScoreInstrument mine)
    {
        if (!mine.Volume.Carry) ResetVolumeEnvelope(v);
        if (!mine.Pan.Carry) Vi[v + V.PanPos] = 0;
        if (!mine.Pitch.Carry) Vi[v + V.PitchPos] = 0;
    }

    /// <summary>The pan that an instrument or its sample brings; the sample's goes first. It ends surround as well.</summary>
    private void PanOfInstrument(int v, int ins, int sample)
    {
        int pan = ins != 0 ? Score.Instruments[ins].Source.Pan ?? -1 : -1;
        if (sample != 0) pan = Score.Samples[sample].Source.Pan ?? pan;
        if (pan < 0) return;
        SetOwnPan(v, pan);
        if (quirks.Has(Quirk.PanOverride) && Gi[G.SurroundAll] == 0) Vi[v + V.Surround] = 0;
    }

    private void SetOwnPan(int v, int pan)
    {
        if (pan < 0) return;
        if (quirks.Has(Quirk.ItDoNotOverrideChannelPan))
        {
            Vi[v + V.KeepPan] = Vi[v + V.Pan] + 1;
            Vi[v + V.KeepSurround] = Vi[v + V.Surround];
        }

        Vi[v + V.Pan] = pan;
    }

    /// <summary>What the last instrument set on the channel goes back.</summary>
    private void TakeBackPan(int v)
    {
        if (Vi[v + V.KeepPan] != 0)
        {
            Vi[v + V.Pan] = Vi[v + V.KeepPan] - 1;
            if (Vi[v + V.KeepSurround] != 0) Vi[v + V.Surround] = 1;
            Vi[v + V.KeepPan] = 0;
        }

        if (Vi[v + V.KeepCutoff] != 0) Vi[v + V.Cutoff] = Vi[v + V.KeepCutoff] - 1;
        if (Vi[v + V.KeepResonance] != 0) Vi[v + V.Resonance] = Vi[v + V.KeepResonance] - 1;
        Vi[v + V.KeepCutoff] = 0;
        Vi[v + V.KeepResonance] = 0;
    }

    private void ChangeNote(int c, int written, bool glides, bool resetEnvelopes)
    {
        if (written == 0) return;
        int v = c * V.Size, ins = Vi[v + V.Instr], instr = Vi[v + V.RowInstr], sample = Vi[v + V.Sample], note = written;
        bool porta = glides;
        ScoreInstrument mine = Score.Instruments[ins];
        if (ins != 0 && IsNote(note))
        {
            int mapped = Score.SampleOf(ins, note);
            if (mapped != 0) sample = mapped;
            else if (quirks.Has(Quirk.ItEmptyMap) && !mine.Midi) return;
            note = Score.NoteOf(ins, note);
        }

        if (!IsNote(note))
        {
            EndNote(c, note, porta);
            return;
        }

        ScoreSample sound = Score.Samples[sample];
        TrackerTuning? tuning = Score.TuningOf(ins);
        if (tuning is not null)
        {
            // the steps to go; the voice stands at the new note, as many steps away from it
            int before = Vi[v + V.Note];
            bool goes = porta && before != 0;
            Vi[v + V.PortaTarget] = goes ? StepsBetween(tuning, before, note) - Vi[v + V.TuneSteps] : 0;
            if (goes) Vi[v + V.TuneSteps] = -Vi[v + V.PortaTarget];
        }

        if (!porta)
        {
            if (Score.IsXm && sample != 0)
            {
                Vi[v + V.Transpose] = sound.Source.RelativeNote;
                Vi[v + V.Fine] = sound.Source.Finetune;
            }

            if (sample != 0 && quirks.Has(Quirk.ItMultisample)) Vi[v + V.C5] = sound.Source.C5Rate;
        }
        else if (!Steps(v))
        {
            if (quirks.Has(Quirk.Ft2PortaNoNote) && (!mine.Midi || quirks.Has(Quirk.PluginIgnoreTonePortamento)))
            {
                Vi[v + V.Period] = 0;
                return;
            }

            if (quirks.Has(Quirk.ItPortaNoNote)) porta = false;
        }

        if (Score.IsXm || Score.IsMod) note = Math.Clamp(note + Vi[v + V.Transpose], 12, 131);
        else note = Math.Clamp(note, 1, 128); // what a keyboard gives can lie above the notes of a pattern (NOTE_MAX, modcommand.h of OpenMPT)
        Vi[v + V.Note] = quirks.Has(Quirk.ItRealNote) ? written : note;
        Vi[v + V.PanNote] = written;
        if (!porta || Score.IsS3m || Score.IsIt)
        {
            Vi[v + V.Swap] = 0;
            Vi[v + V.NewInstr] = 0;
        }

        int period = PeriodOf(note, Vi[v + V.Fine], Vi[v + V.C5]);
        if (tuning is not null && sample != 0)
        {
            period = Math.Max(1, (int)Math.Min(0x3FFFFFFF, Vi[v + V.C5] * TuningRatios.Of(tuning, Vi[v + V.Note] - 61, 0)));
        }

        Vi[v + V.PanbrelloOffset] = 0;
        if (quirks.Has(Quirk.ItPanningReset)) PanOfInstrument(v, ins, sample);
        if (quirks.Has(Quirk.ItPitchPan) && ins != 0 && mine.Source.PitchPanSeparation != 0)
        {
            if (Vi[v + V.KeepPan] == 0)
            {
                Vi[v + V.KeepPan] = Vi[v + V.Pan] + 1;
                Vi[v + V.KeepSurround] = 0;
            }

            Vi[v + V.Pan] = Math.Clamp(Vi[v + V.Pan] + (written - mine.Source.PitchPanCenter) * mine.Source.PitchPanSeparation / 2, 0, 256);
        }

        if (resetEnvelopes && !porta) SwingOf(v, ins, mine);
        if (Score.NoSample(sample) && !mine.Midi) return;
        if (period != 0)
        {
            if (!porta || Vi[v + V.Period] == 0 || tuning is not null) Vi[v + V.Period] = period;
            bool keeps = quirks.Has(Quirk.Ft2KeepPortaTarget) || quirks.Has(Quirk.ItClearPortaTarget) || Score.IsMod;
            if (tuning is null && (porta || !keeps))
            {
                Vi[v + V.PortaTarget] = period;
                Vi[v + V.PortaReached] = 0;
            }

            if (!porta || (Vi[v + V.Length] == 0 && !Score.IsS3m))
            {
                StartSample(c, sample, sound);
                // the silence that a MOD plays before its first number is no note
                if (sample != 0 || !Score.IsMod) CountStrike(v, written);
            }

            if (Vi[v + V.Pos] >= Vi[v + V.Length])
            {
                // only the whole part (NoteChange, Snd_fx.cpp 2143 of OpenMPT)
                Vi[v + V.Pos] = Vi[v + V.LoopStart];
                Vi[v + V.Wrapped] = 0;
            }
        }
        else porta = false;

        bool compatible = Score.Profile.CompatibleGxx;
        if (!porta || !Score.IsIt || (Vi[v + V.Fading] != 0 && Vi[v + V.Fade] == 0) || (compatible && instr != 0))
        {
            if (Score.IsIt && Vi[v + V.Fading] != 0 && Vi[v + V.Fade] == 0)
            {
                ResetEnvelopes(v);
                if (!quirks.Has(Quirk.ItWaves))
                {
                    Vi[v + V.AutoDepth] = 0;
                    Vi[v + V.AutoPos] = 0;
                }

                Vi[v + V.Fading] = 0;
                Vi[v + V.Fade] = FullFade;
            }

            if ((!porta || !compatible || instr != 0) && (!Score.IsXm || instr != 0))
            {
                Vi[v + V.Fading] = 0;
                Vi[v + V.Fade] = FullFade;
            }
        }

        if (!quirks.Has(Quirk.KeepOffOnPorta) || !porta || (compatible && instr != 0)) Vi[v + V.KeyOff] = 0;
        if (!porta) BeginVoice(c, resetEnvelopes);
    }

    /// <summary>The next gains of a voice rise from nothing.</summary>
    private void FromSilence(int c)
    {
        int v = c * V.Size, w = c * W.Size;
        Vd[w + W.GainL] = 0;
        Vd[w + W.GainR] = 0;
        Vd[w + W.StepL] = 0;
        Vd[w + W.StepR] = 0;
        Vd[w + W.GoalL] = 0;
        Vd[w + W.GoalR] = 0;
        Vi[v + V.Ramp] = 0;
    }

    /// <summary>What every struck note starts with.</summary>
    private void BeginVoice(int c, bool resetEnvelopes)
    {
        int v = c * V.Size;
        Vi[v + V.FilterFresh] = 1;
        Vi[v + V.Filter] = 0;
        Vi[v + V.Quick] = 1;
        bool counts = quirks.Has(Quirk.ItRetrigger) || quirks.Has(Quirk.ItTremor) || quirks.Has(Quirk.Ft2Retrigger) || quirks.Has(Quirk.Ft2Tremor);
        if (!counts)
        {
            Vi[v + V.RetrigCount] = 0;
            Vi[v + V.TremorCount] = 0;
        }

        if (resetEnvelopes)
        {
            Vi[v + V.AutoDepth] = 0;
            Vi[v + V.AutoPos] = 0;
        }

        FromSilence(c);
        Paula?.Clear(c);
        if (Vi[v + V.Opl] == 0) return;
        if (quirks.Has(Quirk.OplOffOnNote)) Opl?.Off(c);
        else if (quirks.Has(Quirk.OplStop0hz)) Opl?.Frequency(c, 0, true);
    }

    /// <summary>Every struck note has a number, so that whoever follows notes can tell two of them apart.</summary>
    private void CountStrike(int v, int written)
    {
        Gi[G.Strikes]++;
        Vi[v + V.Struck] = Gi[G.Strikes];
        Vi[v + V.Shift] = Vi[v + V.Note] - written;
    }

    private void StartSample(int c, int sample, ScoreSample sound)
    {
        int v = c * V.Size;
        Vi[v + V.Sample] = sample;
        Vi[v + V.Opl] = sound.IsOpl ? 1 : 0;
        if (sound.IsOpl) PatchOpl(c, sound);
        Vi[v + V.Backward] = 0;
        Vi[v + V.Porta] = 0;
        GoTo(v, 0);
        TakeLoops(v, sound, true);
        if ((quirks.Has(Quirk.PtOffset) || quirks.Has(Quirk.St3OffsetNoInstr)) && Vi[v + V.RowInstr] == 0)
        {
            Vi[v + V.Pos] = Math.Min(Vi[v + V.NoteOffset], Math.Max(0, FramesOf(sound) - 1));
        }
        else Vi[v + V.NoteOffset] = 0;

        if (Vi[v + V.VibratoWave] < 4)
        {
            Vi[v + V.VibratoPos] = Score.IsIt && !quirks.Has(Quirk.ItWaves) && !Score.Profile.OldEffects ? 16 : 0;
        }

        if (!quirks.Has(Quirk.ItWaves) && Vi[v + V.TremoloWave] < 4) Vi[v + V.TremoloPos] = 0;
    }

    /// <summary>The random part of volume, pan and filter that a note gets.</summary>
    private void SwingOf(int v, int ins, ScoreInstrument mine)
    {
        Vi[v + V.VolSwing] = 0;
        Vi[v + V.PanSwing] = 0;
        Vi[v + V.CutSwing] = 0;
        Vi[v + V.ResSwing] = 0;
        if (ins == 0) return;
        TrackerInstrument source = mine.Source;
        if (quirks.Has(Quirk.ItNnaReset)) Vi[v + V.Nna] = (int)source.Nna;
        ResetWithoutCarry(v, mine);
        if (source.RandomVolume != 0)
        {
            int full = quirks.Has(Quirk.ItSwing) ? Vi[v + V.InstVolume] / 128 : (Vi[v + V.Volume] + 1) / 2;
            Vi[v + V.VolSwing] = (RandomSwing() * source.RandomVolume / 64 + 1) * full / 199;
        }

        if (source.RandomPan != 0)
        {
            Vi[v + V.PanSwing] = RandomSwing() * source.RandomPan * 4 / 128;
            if (!quirks.Has(Quirk.ItSwing) && Vi[v + V.KeepPan] == 0)
            {
                Vi[v + V.KeepPan] = Vi[v + V.Pan] + 1;
                Vi[v + V.KeepSurround] = 0;
            }
        }

        if (source.RandomCutoff != 0)
        {
            Vi[v + V.CutSwing] = (source.RandomCutoff * (RandomSwing() + 1) / 128 * Vi[v + V.Cutoff] + 1) / 128;
            Vi[v + V.KeepCutoff] = Vi[v + V.Cutoff] + 1;
        }

        if (source.RandomResonance == 0) return;
        Vi[v + V.ResSwing] = (source.RandomResonance * (RandomSwing() + 1) / 128 * Vi[v + V.Resonance] + 1) / 128;
        Vi[v + V.KeepResonance] = Vi[v + V.Resonance] + 1;
    }

    /// <summary>Key off, cut and fade in the note column.</summary>
    private void EndNote(int c, int note, bool porta)
    {
        int v = c * V.Size;
        if (note == TrackerNote.Off || !Score.IsIt)
        {
            KeyUp(c);
            if (!porta && quirks.Has(Quirk.ItOffInstrOldFx) && Score.Profile.OldEffects && Vi[v + V.RowInstr] != 0) PressKey(v);
        }
        else if (Score.ByInstruments) Vi[v + V.Fading] = 1;

        // a note of the FM chip in an S3M is not cut: its key went up
        if (note == TrackerNote.Cut && !(Score.IsS3m && Vi[v + V.Opl] != 0))
        {
            bool sharp = quirks.Has(Quirk.ItInstrWithOff);
            if (!Score.IsIt || (Score.ByInstruments && !sharp)) Vi[v + V.Volume] = 0;
            StopVoice(v);
            if (sharp) StandStill(c);
        }

        if (!quirks.Has(Quirk.ItClearOldNoteAfterCut)) return;
        Vi[v + V.Note] = 0;
        Vi[v + V.NewNote] = 0;
    }

    /// <summary>The key goes up: the held loop ends, and a voice without an end of its own fades.</summary>
    private void KeyUp(int c)
    {
        int v = c * V.Size, ins = Vi[v + V.Instr];
        bool down = Vi[v + V.KeyOff] == 0;
        Vi[v + V.KeyOff] = 1;
        if (ins != 0 && Vi[v + V.VolOn] == 0) Vi[v + V.Fading] = 1;
        if (Vi[v + V.Length] == 0) return;
        if (down && Vi[v + V.Held] != 0 && Vi[v + V.Sample] != 0)
        {
            ScoreSample sound = Score.Samples[Vi[v + V.Sample]];
            TakeLoops(v, sound, false);
            if (Vi[v + V.PingPong] == 0) Vi[v + V.Backward] = 0;
            int start = Vi[v + V.LoopStart], end = Vi[v + V.LoopEnd];
            if (Vi[v + V.Loop] != 0 && Vi[v + V.Pos] > end)
            {
                // the part of a frame is lost (CSoundFile::KeyOff, Snd_fx.cpp of OpenMPT)
                Vi[v + V.Pos] = start + (Vi[v + V.Pos] - start) % (end - start);
                Vd[c * W.Size + W.Frac] = 0;
                Vi[v + V.Wrapped] = 1;
            }
        }

        if (ins == 0) return;
        ScoreInstrument mine = Score.Instruments[ins];
        if ((mine.Volume.LoopEnd >= 0 || Score.IsXm) && mine.Source.Fadeout != 0) Vi[v + V.Fading] = 1;
        if (mine.Volume.ReleaseTick < 0 || Vi[v + V.VolRelease] >= 0) return;
        Vi[v + V.VolRelease] = (int)(mine.Volume.At(Math.Max(0, Vi[v + V.VolPos]), 4) * 4);
        Vi[v + V.VolPos] = mine.Volume.ReleaseTick;
    }

    /// <summary>New note action and duplicate check: what the voices that a channel has do when its next note comes. A note that is cut, as in
    /// every format but IT, ends in the background, so that it does not click.</summary>
    private void LeaveOldNote(int c, int instr, int note, bool cuts)
    {
        int v = c * V.Size, w = c * W.Size;
        if (!IsNote(note) || c >= Score.Ear) return;
        bool plugged = Vi[v + V.PlugNote] != 0;
        if (!Score.IsIt || !Score.ByInstruments || cuts)
        {
            if (plugged) PlugOff(c);
            bool quiet = Vi[v + V.Opl] != 0 ? Vd[w + W.Level] == 0 : Vd[w + W.GainL] == 0 && Vd[w + W.GainR] == 0;
            if (Vi[v + V.Length] == 0 || quiet) return;
            if (Vi[v + V.Opl] != 0)
            {
                Opl?.Cut(c);
                return;
            }

            int end = FreeVoice(v);
            if (end < 0) return;
            MoveAway(c, end);
            StopVoice(end * V.Size);
            Stand(c);
            FromSilence(c);
            return;
        }

        int ins = instr != 0 && instr < Score.Instruments.Length ? instr : Vi[v + V.Instr], sample = Vi[v + V.Sample], mapped = note;
        if (ins != 0)
        {
            // IT compares the notes as they are written
            if (!quirks.Has(Quirk.ItDct) || !quirks.Has(Quirk.ItRealNote)) mapped = Score.NoteOf(ins, note);
            int brought = Score.SampleOf(ins, note);
            if (brought != 0) sample = brought;
            else if (quirks.Has(Quirk.ItEmptyMap) && !Score.Instruments[ins].Midi) return;
        }

        CheckDuplicate(c, ins, mapped, sample);
        for (int b = Score.Spare; b < Score.Voices; b++)
        {
            if (Vi[b * V.Size + V.Owner] == c + 1) CheckDuplicate(b, ins, mapped, sample);
        }

        Gi[G.LastMoved] = 0;
        plugged = Vi[v + V.PlugNote] != 0;
        if (!Steps(v) && !plugged) return;
        int spare = FreeVoice(v);
        if (Vi[v + V.Instr] == ins) Gi[G.LastMoved] = Math.Max(0, spare);

        // a note of a plugin that goes on moves away with its voice
        bool moves = Vi[v + V.Nna] == (int)NewNoteAction.Continue && spare >= 0;
        if (plugged && !moves) PlugOff(c);
        if (spare < 0)
        {
            Lost++;
            return;
        }

        int t = spare * V.Size;
        bool fm = Vi[v + V.Opl] != 0, nna = quirks.Has(Quirk.OplNna);
        MoveAway(c, spare);
        switch ((NewNoteAction)Vi[t + V.Nna])
        {
            case NewNoteAction.Off:
                KeyUp(spare);
                if (fm && nna) Opl?.Move(c, spare);
                if (fm) Opl?.Off(nna ? spare : c);
                break;
            case NewNoteAction.Cut:
                Vi[t + V.Fade] = 0;
                Vi[t + V.Fading] = 1;
                if (fm) Opl?.Cut(c);
                break;
            case NewNoteAction.Fade:
                Vi[t + V.Fading] = 1;
                if (fm && nna) Opl?.Move(c, spare);
                else if (fm) Opl?.Off(c);
                break;
            default:
                if (fm) Opl?.Move(c, spare);
                break;
        }

        if (Vi[t + V.Volume] == 0) StopVoice(t);
        Stand(c);
    }

    /// <summary>Gives the sound of a channel to a voice in the background, whose own one ends.</summary>
    private void MoveAway(int c, int spare)
    {
        int v = c * V.Size, t = spare * V.Size;
        if (Vi[t + V.PlugNote] != 0) PlugOff(spare);
        if (Vi[t + V.Opl] != 0) Opl?.Cut(spare);
        LeaveRest(spare, 0);
        for (int i = 0; i < V.Size; i++) Vi[t + i] = Vi[v + i];
        for (int i = 0; i < W.Size; i++) Vd[spare * W.Size + i] = Vd[c * W.Size + i];
        Paula?.Move(c, spare);
        Vd[c * W.Size + W.LastL] = 0;
        Vd[c * W.Size + W.LastR] = 0;
        Vi[t + V.Owner] = c + 1;
        Vi[v + V.PlugNote] = 0;
        Vi[v + V.PlugArp] = 0;
        // a voice keeps the cell that moved it away, and swings on with a Yxy that stands there (ProcessPanbrello, Sndmix.cpp 1409-1451 of OpenMPT)
        bool swings = Vi[v + V.RowCmd] == (int)TrackerEffect.Panbrello;
        // both columns of an IT swing in every tick of the voice as well (ProcessVibrato after VOLCMD_VIBRATODEPTH, Sndmix.cpp 2405-2425 of OpenMPT)
        int row = Vi[v + V.RowCmd];
        bool both = Score.IsIt && Vi[v + V.RowVolCmd] == (int)VolumeCommand.VibratoDepth
            && row is (int)TrackerEffect.Vibrato or (int)TrackerEffect.FineVibrato or (int)TrackerEffect.VibratoVolumeSlide;
        ResetRow(t);
        ClearCell(t);
        if (both)
        {
            Vi[t + V.RowCmd] = row;
            Vi[t + V.RowVolCmd] = (int)VolumeCommand.VibratoDepth;
            Vi[t + V.RowVol] = Vi[v + V.RowVol];
            Vi[t + V.Vibrato] = 1;
        }

        if (swings) Vi[t + V.Panbrello] = 1;
        Vi[t + V.Porta] = 0;
        Vi[t + V.PanbrelloOffset] = 0;
        Vi[t + V.Trigger] = 0;
        Vi[t + V.Swap] = 0;
    }

    /// <summary>The sound of a channel has gone. Its step stays: a voice that was moved away is not one that was cut, and its envelopes can be
    /// carried.</summary>
    private void Stand(int c)
    {
        int v = c * V.Size;
        Vi[v + V.Length] = 0;
        GoTo(v, 0);
    }

    private void CheckDuplicate(int b, int ins, int note, int sample)
    {
        int v = b * V.Size, old = Vi[v + V.Instr];
        if (old == 0) return;
        TrackerInstrument mine = Score.Instruments[old].Source;
        bool same = old == ins, hit = false;
        switch (mine.Dct)
        {
            case DuplicateCheck.Note:
                hit = same && Vi[v + V.Note] == note;
                break;
            case DuplicateCheck.Sample:
                hit = sample != 0 && Vi[v + V.Sample] == sample && (same || !quirks.Has(Quirk.ItDct));
                break;
            case DuplicateCheck.Instrument:
                hit = same;
                break;
            case DuplicateCheck.Plugin:
                hit = Score.Instruments[old].Plugin != 0 && Score.Instruments[old].Plugin == Score.Instruments[ins].Plugin;
                break;
        }

        if (!hit) return;
        if (Vi[v + V.PlugNote] != 0 && mine.Dct != DuplicateCheck.Sample) PlugOff(b);
        bool fm = Vi[v + V.Opl] != 0;
        switch (mine.Dca)
        {
            case DuplicateAction.Cut:
                KeyUp(b);
                Vi[v + V.Volume] = 0;
                if (fm) Opl?.Cut(b);
                break;
            case DuplicateAction.Off:
                KeyUp(b);
                if (fm) Opl?.Off(b);
                break;
            case DuplicateAction.Fade:
                Vi[v + V.Fading] = 1;
                if (fm && !quirks.Has(Quirk.OplNna)) Opl?.Off(b);
                break;
        }

        if (Vi[v + V.Volume] == 0) StopVoice(v);
    }

    /// <summary>A voice in the background for an old note: a free one, or the softest that is softer than the note itself; -1 is none.</summary>
    private int FreeVoice(int from)
    {
        for (int b = Score.Spare; b < Score.Voices; b++)
        {
            int v = b * V.Size;
            if ((Vi[v + V.Length] == 0 && Vi[v + V.PlugNote] == 0) || Vi[v + V.Owner] == 0) return b;
        }

        if (Vi[from + V.Fade] == 0 && Vi[from + V.Length] != 0) return -1;
        int found = -1, position = 0;
        double least = LoudnessOf(from);
        for (int b = Score.Spare; b < Score.Voices; b++)
        {
            int v = b * V.Size;
            if (Vi[v + V.Fade] == 0 && Vi[v + V.Length] != 0) return b;
            double loud = LoudnessOf(v);
            if (Vi[v + V.Loop] != 0) loud /= 2;

            // of two that are as loud the older one goes: the one that is further in its envelope, or has none
            bool older = Vi[v + V.VolPos] > position || Vi[v + V.VolOn] == 0;
            if (loud > least || (loud == least && !older)) continue;
            found = b;
            least = loud;
            position = Vi[v + V.VolPos];
        }

        return found;
    }

    private double LoudnessOf(int v) => Math.Floor(Vd[v / V.Size * W.Size + W.Level] * 16384) * 512 + Vi[v + V.Volume];
}
