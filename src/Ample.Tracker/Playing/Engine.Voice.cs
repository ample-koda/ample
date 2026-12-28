// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// What a voice does at a tick: its envelopes, its volume, its pan and its pitch, in the order of plan/tracker/CORE-ENGINE.md section 3.

internal sealed partial class Engine
{
    // the pitch that is worked on, its part below one in 1/256, and the factor of a tuned swing
    private int pitch;
    private int pitchPart;
    private double sway;

    // a pan envelope of FT2 that reached its held point stays there, also after the key goes up
    private const int Stuck = 2;

    // whether the tick is the first of the voice's row, and its number
    private bool opens;
    private int beat;

    private void MoveVoice(int c)
    {
        int v = c * V.Size, w = c * W.Size;
        bool outside = c >= Score.Channels && c < Score.Spare;
        beat = outside ? Vi[v + V.OwnTick] - 1 : tick;
        opens = outside ? beat == 0 : first;
        if (Plugins is not null && Vi[v + V.Trigger] != 0) PlugVolume(c);
        if (Vi[v + V.Period] == 0 && Vi[v + V.PlugNote] == 0 && Vd[w + W.GainL] == 0 && Vd[w + W.GainR] == 0) Vi[v + V.Length] = 0;
        bool sounds = Vi[v + V.Length] != 0;
        if (!sounds && Vi[v + V.PlugNote] == 0)
        {
            LeaveRest(c, 0);
            Vi[v + V.Owner] = 0;
            StandStill(c);
            FilterOfNote(c);
            RunMacros(c);
            // the vibrato of a silent channel goes on, for the note that comes (ReadNote, Sndmix.cpp 2356-2374 of OpenMPT)
            pitch = 0;
            if (c < Score.Channels)
            {
                SwingVibrato(v);
                // and so do its envelopes, outside IT (Sndmix.cpp 2464-2470)
                if (Vi[v + V.Instr] != 0 && !quirks.Has(Quirk.ItEnvelopePosition)) AdvanceEnvelopes(v, Score.Instruments[Vi[v + V.Instr]]);
            }

            LeaveTick(v);
            return;
        }

        int ins = Vi[v + V.Instr], inst = Vi[v + V.InstVolume];
        ScoreInstrument mine = Score.Instruments[ins];
        double whole = inst / 8192.0;
        SwingVolumeAndPan(v);
        if (quirks.Has(Quirk.ItSwing)) whole = Math.Clamp(inst / 128 + Vi[v + V.VolSwing], 0, 64) / 64.0;
        int volume = Vi[v + V.Volume];
        if (quirks.Has(Quirk.MptOldSwingBehaviour) && !quirks.Has(Quirk.ItSwing)) volume = Math.Clamp(volume + Vi[v + V.VolSwing], 0, 256);
        volume = Math.Clamp(TremoloOf(v, volume), 0, 256);
        volume = TremorNow(v, volume);
        double level = volume / 256.0;
        if (ins != 0)
        {
            if (quirks.Has(Quirk.ItEnvelopePosition)) AdvanceEnvelopes(v, mine);
            level *= VolumeEnvelope(v, mine);
            level *= FadeNow(v, mine);
            PanEnvelope(v, mine);
            int note = Vi[v + V.Note], separation = mine.Source.PitchPanSeparation;
            if (!quirks.Has(Quirk.ItPitchPan) && separation != 0 && note != 0)
            {
                Vi[v + V.RealPan] = Math.Clamp(Vi[v + V.RealPan] + (note - mine.Source.PitchPanCenter) * separation / 2, 0, 256);
            }
        }
        else if (Vi[v + V.Fading] != 0)
        {
            Vi[v + V.Fade] = 0;
            level = 0;
        }

        level *= whole * (Vi[v + V.ChanVolume] / 64.0);
        ownLevel = Score.ByMaster ? level : level * (Gi[G.GlobalVolume] / 256.0);
        Vd[w + W.Level] = level * (Gi[G.GlobalVolume] / 256.0);
        LimitPeriod(v);
        pitch = Vi[v + V.Period];
        pitchPart = 0;
        sway = 1;
        bool pitched = pitch != 0 && (sounds || Vi[v + V.PlugNote] != 0);
        if (pitched) ShapeNote(v);
        SwingPan(v);
        if (Vi[v + V.Surround] != 0 && Gi[G.SurroundAll] == 0 && quirks.Has(Quirk.ItNoSurroundPan)) Vi[v + V.RealPan] = 128;
        FilterOfNote(c);
        RunMacros(c);
        if (pitched)
        {
            PitchEnvelope(c, mine);
            SwingVibrato(v);
            SwingSample(v);
            SetStep(c);
        }
        else
        {
            if (c < Score.Channels) SwingVibrato(v);
            Vi[v + V.Inc] = 0;
            Vd[w + W.IncFrac] = 0;
        }

        if (Vi[v + V.PlugNote] != 0)
        {
            PlugTremor(c, volume);
            PlugArpeggio(c);
            MovePlug(c);
        }

        if (ins != 0 && !quirks.Has(Quirk.ItEnvelopePosition)) AdvanceEnvelopes(v, mine);
        // an FM note ends in the tick after the one that silences it, as a sample with its glide does
        bool chipSounds = Vi[v + V.Opl] != 0 && level != 0;
        if (Vi[v + V.Opl] != 0 && pitched) MoveOpl(c, mine, level);
        bool gone = !chipSounds && Vi[v + V.Fading] != 0 && Vi[v + V.Fade] == 0 && Vd[w + W.GainL] == 0 && Vd[w + W.GainR] == 0;
        if (gone && (!quirks.Has(Quirk.Ft2ProcessSilent) || Vi[v + V.Owner] != 0)) Vi[v + V.Length] = 0;
        // a glide to nothing at the end of a fade ends the note (Fastmix.cpp, MixChannel), and the next tick finds it over
        if (Vi[v + V.Fading] != 0 && Vi[v + V.Fade] == 0 && (Vd[w + W.GainL] != 0 || Vd[w + W.GainR] != 0))
        {
            Vi[v + V.Fading] = 2;
        }

        if (Score.IsIt && Score.ByInstruments && Vi[v + V.Sample] == 0) Vi[v + V.Length] = 0;
        SetKernel(v, mine);
        SetGoals(c);

        // a note in the background that can no longer be heard ends, so that its envelopes stand still for a carry
        if (c >= Score.Spare && (Vi[v + V.Volume] == 0 || Vi[v + V.ChanVolume] == 0 || Vi[v + V.InstVolume] == 0)) Vi[v + V.Length] = 0;
        LeaveTick(v);
    }

    /// <summary>The limits of the period of a channel itself; ST3 has them for the sound only.</summary>
    private void LimitPeriod(int v)
    {
        int period = Vi[v + V.Period];
        if (Score.Hertz || period == 0) return;
        if (period < Score.MinPeriod && !Score.IsS3m) Vi[v + V.Period] = Score.MinPeriod;
        else if (period >= Score.MaxPeriod && quirks.Has(Quirk.ApplyUpperPeriodLimit)) Vi[v + V.Period] = Score.MaxPeriod;
    }

    /// <summary>What holds for one tick only.</summary>
    private void LeaveTick(int v)
    {
        Vi[v + V.WasOff] = Vi[v + V.KeyOff];
        Vi[v + V.Quick] = 0;
        if (Vi[v + V.Length] == 0) Vi[v + V.Sounding] = 0;
        Vi[v + V.FilterFresh] = 0;
    }

    /// <summary>The random part of volume and pan: added to the channel itself except in the ways of IT and of older OpenMPT.</summary>
    private void SwingVolumeAndPan(int v)
    {
        bool apart = quirks.Has(Quirk.ItSwing) || quirks.Has(Quirk.MptOldSwingBehaviour);
        if (!apart && Vi[v + V.VolSwing] != 0)
        {
            Vi[v + V.Volume] = Math.Clamp(Vi[v + V.Volume] + Vi[v + V.VolSwing], 0, 256);
            Vi[v + V.VolSwing] = 0;
        }

        int pan = Math.Clamp(Vi[v + V.Pan] + Vi[v + V.PanSwing], 0, 256);
        if (!apart)
        {
            Vi[v + V.Pan] = pan;
            Vi[v + V.PanSwing] = 0;
        }

        Vi[v + V.RealPan] = pan;
    }

    /// <summary>One value of a wave.</summary>
    private int WaveAt(int wave, int position)
    {
        int kind = wave & 3;
        if (quirks.Has(Quirk.ItWaves))
        {
            int at = position & 255;
            return kind switch { 1 => 64 - (at + 1) / 2, 2 => at < 128 ? 64 : 0, 3 => RandomWave(), _ => Tables.ItSine[at] };
        }

        int place = position & 63;
        return kind switch
        {
            1 => (place < 32 ? 0 : 255) - place * 4,
            2 => place < 32 ? 127 : -127,
            3 => Tables.ModRandom[place],
            _ => Tables.ModSine[place],
        };
    }

    /// <summary>Whether a swing goes on at this tick.</summary>
    private bool SwingsOn => !opens || (Score.IsIt && !Score.Profile.OldEffects);

    private int TremoloOf(int v, int volume)
    {
        if (Vi[v + V.Tremolo] == 0 || (opens && Score.IsPt)) return volume;
        int result = volume, position = Vi[v + V.TremoloPos];
        if (volume > 0 || quirks.Has(Quirk.ItWaves))
        {
            int delta = WaveAt(Vi[v + V.TremoloWave], position);
            if ((Vi[v + V.TremoloWave] & 3) == 1 && quirks.Has(Quirk.Ft2ModTremoloRampWaveform))
            {
                // FT2 looks at the vibrato here, and we do as it does
                int ramp = position * 4 & 127, other = Vi[v + V.VibratoPos];
                if (!opens && Vi[v + V.Vibrato] != 0) other += Vi[v + V.VibratoSpeed];
                if ((other & 63) >= 32) ramp ^= 127;
                delta = (position & 63) >= 32 ? -ramp : ramp;
            }

            result += delta * Vi[v + V.TremoloDepth] / (Score.IsXm || Score.IsMod || quirks.Has(Quirk.ItWaves) ? 32 : 64);
        }

        if (SwingsOn) Vi[v + V.TremoloPos] = (position + Vi[v + V.TremoloSpeed] * (quirks.Has(Quirk.ItWaves) ? 4 : 1)) & 255;
        return result;
    }

    private int TremorNow(int v, int volume)
    {
        int count = Vi[v + V.TremorCount], param = Vi[v + V.Tremor], on = param >> 4, off = param & 15;
        bool runs = Vi[v + V.Command] == Tremors, silent;
        if (quirks.Has(Quirk.Ft2Tremor))
        {
            if ((count & 0x80) == 0) return volume;
            if (!opens && runs)
            {
                count &= ~0x20;
                count = count == 0x80 ? on | 0xC0 : count == 0xC0 ? off | 0x80 : count - 1;
                Vi[v + V.TremorCount] = count;
                Vi[v + V.Quick] = 1;
            }

            return (count & 0xE0) == 0x80 ? 0 : volume;
        }

        if (!runs) return volume;
        Vi[v + V.Quick] = 1;
        if (quirks.Has(Quirk.ItTremor))
        {
            if ((count & 0x80) != 0 && Vi[v + V.Length] != 0)
            {
                count = count == 0x80 ? on | 0xC0 : count == 0xC0 ? off | 0x80 : count - 1;
                Vi[v + V.TremorCount] = count;
            }

            return (count & 0xC0) == 0x80 ? 0 : volume;
        }

        int all = on + off;
        if (!Score.IsIt || Score.Profile.OldEffects)
        {
            all += 2;
            on++;
        }

        if (Score.IsXm)
        {
            if (opens) count = Math.Max(0, count - 1);
            else Vi[v + V.TremorCount] = (count + 1) & 255;
            silent = count % Math.Max(1, all) >= on;
        }
        else
        {
            if (count >= all) count = 0;
            silent = count >= on;
            Vi[v + V.TremorCount] = count + 1;
        }

        return silent ? 0 : volume;
    }

    /// <summary>Whether an envelope counts: S77 and its like only hold it still in IT, and so does the held pan of FT2.</summary>
    private bool EnvelopeCounts(int v, ScoreEnvelope envelope, int on) => envelope.Ticks.Length > 0 && (Vi[v + on] != 0
        || (envelope.On && (quirks.Has(Quirk.ItEnvelopePosition) || quirks.Has(Quirk.Ft2PanSustainRelease))));

    private double VolumeEnvelope(int v, ScoreInstrument mine)
    {
        ScoreEnvelope envelope = mine.Volume;
        bool early = quirks.Has(Quirk.ItEnvelopePosition);
        if (!EnvelopeCounts(v, envelope, V.VolOn) || (early && Vi[v + V.VolPos] == 0)) return 1;
        int at = Vi[v + V.VolPos] - (early ? 1 : 0), saved = Vi[v + V.VolRelease];
        double value = envelope.At(at, 4);
        if (envelope.ReleaseTick >= 0 && saved >= 0)
        {
            int node = envelope.ReleaseValue;
            if (at == envelope.ReleaseTick) value = node;
            if (quirks.Has(Quirk.LegacyReleaseNode)) value = saved / 4.0 + (value - node) * 2;
            else value = node > 0 ? Math.Floor(saved * value / node) / 4 : 0;
        }

        return Math.Clamp(value, 0.0, 128.0) / 64;
    }

    private double FadeNow(int v, ScoreInstrument mine)
    {
        if (Vi[v + V.Fading] == 0) return 1;
        int speed = mine.Source.Fadeout;
        if (speed != 0) Vi[v + V.Fade] = Math.Max(0, Vi[v + V.Fade] - speed * 2);
        else if (Vi[v + V.Fade] != 0) return 1;
        return Vi[v + V.Fade] / 65536.0;
    }

    private void PanEnvelope(int v, ScoreInstrument mine)
    {
        bool early = quirks.Has(Quirk.ItEnvelopePosition);
        if (!EnvelopeCounts(v, mine.Pan, V.PanOn) || (early && Vi[v + V.PanPos] == 0)) return;
        double value = mine.Pan.At(Vi[v + V.PanPos] - (early ? 1 : 0), 1);
        int pan = Vi[v + V.RealPan], room = pan >= 128 ? 256 - pan : pan;
        Vi[v + V.RealPan] = Math.Clamp(pan + (int)(value * room / 32), 0, 256);
    }

    /// <summary>The pitch envelope moves the pitch, or the filter when it is one for that.</summary>
    private void PitchEnvelope(int c, ScoreInstrument mine)
    {
        int v = c * V.Size, w = c * W.Size, value = 0;
        bool early = quirks.Has(Quirk.ItEnvelopePosition), filter = Vi[v + V.PitchFilter] != 0;
        bool counts = Vi[v + V.Instr] != 0 && EnvelopeCounts(v, mine.Pitch, V.PitchOn);
        if (counts && early && Vi[v + V.PitchPos] == 0)
        {
            // IT sets the filter as if the envelope was halfway
            counts = filter && quirks.Has(Quirk.ItStoppedFilterEnvAtStart);
        }
        else if (counts) value = (int)(mine.Pitch.At(Vi[v + V.PitchPos] - (early ? 1 : 0), 8) * 8);

        if (!counts || !filter)
        {
            if (Steered(c)) SetFilter(v, w, 256, Vi[v + V.Filter] == 0);
            if (!counts) return;
            int size = Math.Min(255, Math.Abs(value));
            TrackerTuning? tuning = Score.TuningOf(Vi[v + V.Instr]);
            if (tuning is null) pitch = Scaled((value > 0) == Score.Hertz ? Tables.SlideUp[size] : Tables.SlideDown[size]);
            else
            {
                // in a tuning the envelope counts in fine steps of it
                int at = Vi[v + V.Note] - 61, steps = Vi[v + V.TuneSteps];
                sway *= TuningRatios.Of(tuning, at, steps + value) / TuningRatios.Of(tuning, at, steps);
            }

            return;
        }

        int open = SetFilter(v, w, value, Vi[v + V.Filter] == 0);
        if (open >= 0 && Vi[v + V.Opl] != 0) Opl?.Modulation(c, open / 4);
    }

    /// <summary>Whether a curve from outside moves the cutoff of a voice.</summary>
    private bool Steered(int c)
    {
        if (Controls is null) return false;
        int channel = ChannelOf(c);
        return Controls.Has(0, TrackerControl.Cutoff) || (channel >= 1 && Controls.Has(channel, TrackerControl.Cutoff));
    }

    /// <summary>The filter that a struck note starts with: that of its instrument, or what its channel has.</summary>
    private void FilterOfNote(int c)
    {
        int v = c * V.Size, ins = Vi[v + V.Instr];
        if (Vi[v + V.FilterFresh] == 0) return;
        bool uses = Gi[G.OldFilter] == 0;
        if (ins != 0)
        {
            TrackerInstrument source = Score.Instruments[ins].Source;
            if (source.Cutoff is not null || source.Resonance is not null) uses = true;
            TakeFilter(v, source);
            if (uses && source.Filter != FilterMode.Unchanged) Vi[v + V.HighPass] = source.Filter == FilterMode.HighPass ? 1 : 0;
        }
        else
        {
            Vi[v + V.VolSwing] = 0;
            Vi[v + V.PanSwing] = 0;
            Vi[v + V.CutSwing] = 0;
            Vi[v + V.ResSwing] = 0;
        }

        if (!uses || (Vi[v + V.Cutoff] >= 127 && !quirks.Has(Quirk.ItFilter))) return;
        if (SetFilter(v, c * W.Size, 256, true) >= 0 && Vi[v + V.Opl] != 0) Opl?.Modulation(c, Vi[v + V.Cutoff] / 2);
    }

    /// <summary>The pitch times a factor of 1/65536.</summary>
    private int Scaled(int factor) => (int)Math.Clamp((long)pitch * factor / 65536, 1, 0x3FFFFFFF);

    private void AdvanceEnvelopes(int v, ScoreInstrument mine)
    {
        AdvanceEnvelope(v, mine.Volume, V.VolOn, V.VolPos, 0);
        AdvanceEnvelope(v, mine.Pan, V.PanOn, V.PanPos, 1);
        AdvanceEnvelope(v, mine.Pitch, V.PitchOn, V.PitchPos, 2);
    }

    private void AdvanceEnvelope(int v, ScoreEnvelope envelope, int on, int place, int kind)
    {
        if (Vi[v + on] is 0 or Stuck || envelope.Ticks.Length == 0) return;
        bool early = quirks.Has(Quirk.ItEnvelopePosition), ended = false;
        int position = Vi[v + place], last = envelope.LastTick;
        bool holds = envelope.HoldEnd >= 0;
        if (!early)
        {
            position++;
            if (envelope.LoopEnd >= 0)
            {
                bool escapes = holds && envelope.LoopEnd == envelope.HoldEnd && Vi[v + V.KeyOff] != 0 && quirks.Has(Quirk.Ft2EnvelopeEscape);
                if (position == envelope.LoopEnd + (Score.IsXm ? 0 : 1) && !escapes) position = envelope.LoopStart;
            }

            if (holds && Vi[v + V.KeyOff] == 0)
            {
                if (position == envelope.HoldEnd + 1)
                {
                    position = envelope.HoldStart;
                    if (kind == 1 && quirks.Has(Quirk.Ft2PanSustainRelease)) Vi[v + on] = Stuck;
                }
            }
            else if (position > last)
            {
                position = last;
                ended = true;
            }
        }
        else
        {
            bool released = kind == 0 && Vi[v + V.VolRelease] >= 0 && !quirks.Has(Quirk.ReleaseNodePastSustainBug);
            int start = last, end = last;
            if (holds && Vi[v + V.WasOff] == 0 && !released)
            {
                start = envelope.HoldStart;
                end = envelope.HoldEnd + 1;
            }
            else if (envelope.LoopEnd >= 0)
            {
                start = envelope.LoopStart;
                end = envelope.LoopEnd + 1;
            }
            else ended = position > end;

            if (position >= end) position = start;
            position++;
        }

        if (kind == 0 && ended)
        {
            if (Score.IsIt || Vi[v + V.KeyOff] != 0) Vi[v + V.Fading] = 1;
            if (envelope.LastValue == 0 && (Vi[v + V.Owner] != 0 || Score.IsIt)) StopVoice(v);
        }

        Vi[v + place] = position;
    }

    // the period of an arpeggio that runs out of the table of ProTracker: nearly standing still
    private const int NoPeriod = 0x3FFFFFFF;

    /// <summary>Glissando, arpeggio and the limits of an Amiga.</summary>
    private void ShapeNote(int v)
    {
        int fine = Vi[v + V.Fine], c5 = Vi[v + V.C5];
        bool steps = Vi[v + V.Glissando] != 0 && Vi[v + V.Porta] != 0 && !Tuned(v) && (!Score.IsPt || (RowGlides(v) && !opens));
        if (steps)
        {
            // rounded again only when the period changed, not when the rate of the sample did (cachedPeriod, Sndmix.cpp 2344-2350 of OpenMPT)
            if (Vi[v + V.StepFrom] != pitch)
            {
                Vi[v + V.StepFrom] = pitch;
                Vi[v + V.StepTo] = PeriodOf(NoteFrom(pitch, fine, c5), fine, c5);
            }

            pitch = Vi[v + V.StepTo];
        }

        if (Vi[v + V.Command] == Arpeggiates) Arpeggiate(v);
        if (!Score.Profile.AmigaLimits || pitch == NoPeriod) return;
        int low = 452, high = 3424;
        if (Score.IsMod)
        {
            low = Math.Max(low, Tables.TunedPeriods[(fine & 15) * 12 + 11] / 2);
            high = Tables.TunedPeriods[(fine & 15) * 12] * 2;
        }

        pitch = Math.Clamp(pitch, low, high);
        Vi[v + V.Period] = Math.Clamp(Vi[v + V.Period], low, high);
    }

    private void Arpeggiate(int v)
    {
        int both = Vi[v + V.Arpeggio], fine = Vi[v + V.Fine], c5 = Vi[v + V.C5], speed = Math.Max(1, Gi[G.Speed]);
        if (Tuned(v))
        {
            int go = beat % 3 == 1 ? both >> 4 : beat % 3 == 2 ? both & 15 : 0;
            TrackerTuning tuning = Score.TuningOf(Vi[v + V.Instr])!;
            int at = Vi[v + V.Note] - 61;
            if (go != 0) sway *= TuningRatios.Of(tuning, at + go, Vi[v + V.TuneSteps]) / TuningRatios.Of(tuning, at, Vi[v + V.TuneSteps]);
            return;
        }

        if (quirks.Has(Quirk.ItArpeggio))
        {
            int now = beat % span % 3, steps = now == 1 ? both >> 4 : now == 2 ? both & 15 : 0;
            if (steps == 0) return;
            double factor = Tables.SlideUp[steps * 16];
            double moved = Score.Hertz ? pitch * factor / 65536 : pitch * 65536.0 / factor;
            pitch = (int)Math.Clamp(Math.Floor(moved + 0.5), 1.0, 1073741823.0);
            return;
        }

        if (quirks.Has(Quirk.Ft2Arpeggio))
        {
            if (opens) return;
            int place = speed - beat % speed;
            place = place > 16 ? 2 : place == 16 ? 0 : place % 3;
            if (place == 0) return;
            int up = place == 1 ? both >> 4 : both & 15;
            int goal = NoteFrom(pitch, fine, c5) + up;
            pitch = PeriodOf(goal, fine, c5);
            if (goal >= 109) pitch = Math.Max(pitch, PeriodOf(109, 0, c5));
            return;
        }

        int note = Score.IsMod ? NoteFrom(pitch, fine, c5) : Vi[v + V.Note];
        note += beat % 3 == 1 ? both >> 4 : beat % 3 == 2 ? both & 15 : 0;
        if (note == Vi[v + V.Note] && !quirks.Has(Quirk.St3PortaAfterArpeggio)) return;
        if (quirks.Has(Quirk.PtArpeggioWrap))
        {
            if (note == 85)
            {
                pitch = NoPeriod;
                return;
            }

            if (note > 85) note -= 37;
        }

        pitch = PeriodOf(note, fine, c5);
        if (quirks.Has(Quirk.St3PortaAfterArpeggio)) Vi[v + V.ArpNote] = note;
    }

    private void SwingPan(int v)
    {
        int delta = Vi[v + V.PanbrelloOffset];
        if (Vi[v + V.Panbrello] != 0)
        {
            int position = Vi[v + V.PanbrelloPos];
            delta = WaveAt(Vi[v + V.PanbrelloWave], quirks.Has(Quirk.ItWaves) ? position : (position + 16) >> 2);
            if (quirks.Has(Quirk.ItSampleAndHoldPanbrello) && (Vi[v + V.PanbrelloWave] & 3) == 3)
            {
                if (position == 0 || position >= Vi[v + V.PanbrelloSpeed])
                {
                    position = 0;
                    Vi[v + V.PanbrelloRandom] = delta;
                }

                position++;
                delta = Vi[v + V.PanbrelloRandom];
            }
            else position += Vi[v + V.PanbrelloSpeed];

            Vi[v + V.PanbrelloPos] = position & 255;
            if (quirks.Has(Quirk.ItPanbrelloHold)) Vi[v + V.PanbrelloOffset] = delta;
        }

        if (delta != 0) Vi[v + V.RealPan] = Math.Clamp((delta * Vi[v + V.PanbrelloDepth] + 2) / 8 + Vi[v + V.RealPan], 0, 256);
    }

    private void SwingVibrato(int v)
    {
        if (Vi[v + V.Vibrato] == 0) return;
        int command = Vi[v + V.RowCmd];
        bool effect = command is (int)TrackerEffect.Vibrato or (int)TrackerEffect.FineVibrato or (int)TrackerEffect.VibratoVolumeSlide;
        bool column = Vi[v + V.RowVolCmd] == (int)VolumeCommand.VibratoDepth;
        if (column && effect)
        {
            // both columns: FT2 goes on twice, IT swings twice
            if (Score.IsXm && !opens) Vi[v + V.VibratoPos] = (Vi[v + V.VibratoPos] + Vi[v + V.VibratoSpeed]) & 255;
            else if (Score.IsIt)
            {
                SwingPitch(v, Vi[v + V.RowVol], false);
                SwingOnce(v, command);
            }
        }

        SwingOnce(v, command);
    }

    private void SwingOnce(int v, int command)
    {
        bool on = SwingsOn, it = quirks.Has(Quirk.ItWaves);
        if (on && it) Vi[v + V.VibratoPos] = (Vi[v + V.VibratoPos] + 4 * Vi[v + V.VibratoSpeed]) & 255;
        int wave = Vi[v + V.VibratoWave], delta = WaveAt(wave, Vi[v + V.VibratoPos]), depth = Vi[v + V.VibratoDepth];
        if (on && !it) Vi[v + V.VibratoPos] = (Vi[v + V.VibratoPos] + Vi[v + V.VibratoSpeed]) & 255;
        if (Tuned(v))
        {
            sway += 0.05 * delta * depth / 7680.0;
            return;
        }

        if (opens && Score.IsPt) return;
        if ((Score.IsXm || Score.IsMod) && (wave & 3) == 1) delta = -delta;
        int parts = 64;
        if (it && Score.Profile.OldEffects) parts = 32;
        else if (it) delta = -delta;
        else
        {
            if (Score.IsIt && !Score.Profile.OldEffects) parts = 128;
            if (quirks.Has(Quirk.St2Vibrato)) parts = 32;
            if (quirks.Has(Quirk.St3VibratoMemory) && command == (int)TrackerEffect.FineVibrato) parts *= 4;
        }

        pitch = SlideOrStop(v, pitch, -(delta * depth) / parts, false);
    }

    /// <summary>The vibrato that a sample has itself.</summary>
    private void SwingSample(int v)
    {
        AutoVibrato own = Score.Samples[Vi[v + V.Sample]].Source.Vibrato;
        if (own.Depth == 0) return;
        int depth = Vi[v + V.AutoDepth], most = own.Depth * 256, position = Vi[v + V.AutoPos];
        VibratoWave wave = own.Wave;
        bool tuned = Tuned(v);
        if (quirks.Has(Quirk.ItWaves) && !tuned)
        {
            if (own.Speed == 0) return;
            depth = Math.Min(depth + own.Sweep, most);
            Vi[v + V.AutoDepth] = depth;
            Vi[v + V.AutoPos] = (position + own.Speed) & 255;
            int at = wave switch
            {
                VibratoWave.Random => RandomWave(),
                VibratoWave.RampDown => 64 - (position + 1) / 2,
                VibratoWave.RampUp => (position + 1) / 2 - 64,
                VibratoWave.Square => position < 128 ? 64 : 0,
                _ => Tables.ItSine[position],
            };
            int size = at * (depth / 256) / 64, steps = Math.Abs(size);
            if (steps == 0)
            {
                // the highest rate counts when the swing stands still as well (LimitMax, Sndmix.cpp 1886 of OpenMPT)
                pitch = Math.Min(pitch, 8388607);
                return;
            }

            bool rises = (size > 0) == Score.Hertz;
            double all = Math.Min(pitch, 8388607) * 256.0;
            double next = Math.Floor(all * (rises ? Tables.SlideUp[steps / 4] : Tables.SlideDown[steps / 4]) / 65536);
            if ((steps & 3) != 0) next += Math.Floor(all * (rises ? Tables.FineSlideUp[steps & 3] : Tables.FineSlideDown[steps & 3]) / 65536) - all;
            pitch = (int)Math.Floor(next / 256);
            pitchPart = (int)(next - pitch * 256.0);
            return;
        }

        if (Score.IsIt)
        {
            depth = Math.Min(depth + own.Sweep * 2, most);
            Vi[v + V.AutoDepth] = depth;
        }
        else if (own.Sweep == 0) depth = most;
        else
        {
            bool off = Vi[v + V.KeyOff] != 0;
            if (!off && depth <= most)
            {
                depth += most / own.Sweep;
                Vi[v + V.AutoDepth] = depth;
            }

            // FT2 forgets a sweep that is not done when the key goes up
            if (depth > most) depth = most;
            else if (off && quirks.Has(Quirk.Ft2AutovibratoAbort)) depth = most / own.Sweep;
        }

        position = (position + own.Speed) & 255;
        int swing = wave switch
        {
            VibratoWave.Random => Tables.ModRandom[position & 63],
            VibratoWave.RampDown => ((64 - position / 2) & 127) - 64,
            VibratoWave.RampUp => ((64 + position / 2) & 127) - 64,
            VibratoWave.Square => (position & 128) != 0 ? 64 : -64,
            _ => -Tables.ItSine[position],
        };
        if (wave == VibratoWave.Random) position = (position + 1) & 255;
        Vi[v + V.AutoPos] = position;
        if (tuned)
        {
            sway += 0.05 * own.Depth * swing / 4096;
            return;
        }

        int n = swing * depth / 256;
        if (Score.IsXm)
        {
            pitch = Math.Max(1, pitch + n / 64);
            return;
        }

        bool higher = (n >= 0) == Score.Hertz;
        int far = Math.Abs(n), one = far / 256;
        int from = higher ? Tables.SlideUp[one] : Tables.SlideDown[one], to = higher ? Tables.SlideUp[one + 1] : Tables.SlideDown[one + 1];
        double moved = Math.Floor(pitch * (double)(from + (to - from) * (far / 4 & 63) / 64) / 256);
        pitch = (int)Math.Clamp(Math.Floor(moved / 256), 1.0, 1073741823.0);
        pitchPart = (int)(moved - Math.Floor(moved / 256) * 256);
    }

    /// <summary>The step through the sample for the pitch that all this gives.</summary>
    private void SetStep(int c)
    {
        int v = c * V.Size, w = c * W.Size, ins = Vi[v + V.Instr];
        if (pitch <= Score.MinPeriod)
        {
            if (quirks.Has(Quirk.St3LimitPeriod)) Vi[v + V.Length] = 0;
            pitch = Score.MinPeriod;
        }

        double frequency = FrequencyOf(pitch, pitchPart, Vi[v + V.C5]) / 16, factor = Score.PitchFactor * sway;
        if (Score.Options.TempoMapMovesPitch) factor *= Outer.RatioAt(Frame);
        TrackerTuning? tuning = Score.TuningOf(ins);
        if (tuning is not null)
        {
            // a sixteenth of a Hz counts (ModChannel.cpp, UpdatePeriodFromTuning)
            double exact = Vi[v + V.C5] * TuningRatios.Of(tuning, Vi[v + V.Note] - 61, 0);
            if (Math.Floor(exact) == pitch) frequency = Math.Floor(exact * 16 + 0.5) / 16;
        }

        if (tuning is not null && Vi[v + V.TuneSteps] != 0)
        {
            int at = Vi[v + V.Note] - 61, steps = Vi[v + V.TuneSteps], notes = tuning.FineSteps + 1;
            if (Vi[v + V.Glissando] != 0 && Vi[v + V.Porta] != 0) steps -= steps % notes;
            factor *= TuningRatios.Of(tuning, at, steps) / TuningRatios.Of(tuning, at, 0);
        }

        int tune = Vi[v + V.Finetune] - 0x8000;
        if (tune != 0) factor *= CentsToRatio(tune * 100.0 * (ins == 0 ? 1 : Score.Instruments[ins].Source.PitchWheelDepth) / 32768);
        int locked = ins == 0 ? 0 : Score.Instruments[ins].Source.LockTempo;
        if (locked != 0) factor *= (double)Gi[G.Tempo] / locked;
        double cents = ControlAt(c, TrackerControl.Pitch) + Vi[v + V.Bent];
        if (cents != 0) factor *= CentsToRatio(cents);
        frequency *= factor;
        Vd[w + W.Frequency] = frequency;
        double step = Math.Min(frequency / Score.Rate, 1048576.0), whole = Math.Floor(step);
        Vi[v + V.Inc] = (int)whole;
        Vd[w + W.IncFrac] = Math.Floor((step - whole) * 4294967296.0);
    }

    /// <summary>The value of the curves from outside for a voice, at the frame of this tick: that of the module and that of its channel.</summary>
    private double ControlAt(int c, TrackerControl what)
    {
        if (Controls is null) return 0;
        int channel = ChannelOf(c);
        double value = 0;
        if (Controls.Has(0, what))
        {
            Controls.Fill(0, what, Frame, curve);
            value = curve[0];
        }

        if (channel < 1 || !Controls.Has(channel, what)) return value;
        Controls.Fill(channel, what, Frame, curve);
        return value + curve[0];
    }

    /// <summary>
    /// The coefficients of the filter. The envelope is -256 to 256; 256 is none. Gives the cutoff that counts, 0 to 254, or -1 when the
    /// filter stays as it is.
    /// </summary>
    private int SetFilter(int v, int w, int envelope, bool reset)
    {
        int cutoff = Math.Clamp(Vi[v + V.Cutoff] + Vi[v + V.CutSwing], 0, 127), resonance = Math.Clamp(Vi[v + V.Resonance] + Vi[v + V.ResSwing], 0, 127);
        if (!quirks.Has(Quirk.MptOldSwingBehaviour))
        {
            Vi[v + V.Cutoff] = cutoff;
            Vi[v + V.Resonance] = resonance;
            Vi[v + V.CutSwing] = 0;
            Vi[v + V.ResSwing] = 0;
        }

        int moved = (int)ControlAt(v / V.Size, TrackerControl.Cutoff);
        if (moved != 0) cutoff = Math.Clamp(cutoff + moved, 0, 127);
        int open = cutoff * (envelope + 256) / 256;
        if (quirks.Has(Quirk.ItFilter) && resonance == 0 && open >= 254)
        {
            // IT keeps a filter that is open at its last setting until the next note
            if (Vi[v + V.FilterFresh] != 0) Vi[v + V.Filter] = 0;
            return -1;
        }

        Vi[v + V.Filter] = 1;
        bool wide = Score.Profile.ExtendedFilterRange;
        double turn = 2 * Math.PI * Filter.Frequency(cutoff, envelope, wide, Score.Rate), damp = Filter.Damping[resonance], d, e;
        if (quirks.Has(Quirk.ItFilter) && !wide)
        {
            double r = Score.Rate / turn;
            d = damp * r + damp - 1;
            e = r * r;
        }
        else
        {
            double r = turn / Score.Rate;
            d = Math.Min((1 - 2 * damp) * r, 2.0);
            d = (2 * damp - d) / r;
            e = 1 / (r * r);
        }

        double gain = 1 / (1 + d + e);
        Vd[w + W.A0] = Vi[v + V.HighPass] != 0 ? 1 - gain : gain;
        Vd[w + W.B0] = (d + e + e) * gain;
        Vd[w + W.B1] = -e * gain;
        if (!reset) return open;
        Vd[w + W.Y1L] = 0;
        Vd[w + W.Y2L] = 0;
        Vd[w + W.Y1R] = 0;
        Vd[w + W.Y2R] = 0;
        return open;
    }

    private void SetKernel(int v, ScoreInstrument mine)
    {
        int kernel = Score.KernelForAll ? Score.Kernel : Score.KernelNumber(mine.Source.Resampling, Score.Kernel);


        // a step of exactly one frame needs no reading between frames; a swing would click if it went in and out of that
        bool even = Vi[v + V.Inc] == 1 && Vd[v / V.Size * W.Size + W.IncFrac] == 0 && Vi[v + V.Vibrato] == 0 && Vi[v + V.AutoDepth] == 0;
        Vi[v + V.Kernel] = even && kernel != 5 ? 0 : kernel;
    }

    /// <summary>The number that lanes and silent instruments go by: the instrument, or the sample in a module without instruments.</summary>
    internal int SoundNumber(int v) => Score.ByInstruments ? Vi[v + V.Instr] : Vi[v + V.Sample];

    /// <summary>Whether the instrument of a voice has to be silent. Such a voice keeps its level and lives as any other; only the mixer leaves it out, so
    /// that the notes after it find the same voice as in the whole song.</summary>
    internal bool LeavesOut(int v) => Score.Silent[SoundNumber(v) & 255] != 0;

    /// <summary>Lets the last value of a voice die out from a frame of this piece on; the voice itself has none any more.</summary>
    internal void LeaveRest(int c, int from)
    {
        int v = c * V.Size, w = c * W.Size;
        double left = Vd[w + W.LastL], right = Vd[w + W.LastR];
        if (left == 0 && right == 0) return;
        Vd[w + W.LastL] = 0;
        Vd[w + W.LastR] = 0;
        bool ear = c < Score.Spare ? c >= Score.Ear : Vi[v + V.Owner] > Score.Ear;
        Rests.Add(Frame + from, c, ear ? -1 : ChannelOf(c), Vi[v + V.LastSound], Vi[v + V.LastEffect], left, right);
    }

    /// <summary>The channel that a voice belongs to, from 1; 0 for a note from outside.</summary>
    internal int ChannelOf(int c)
    {
        int channel = c >= Score.Spare ? Vi[c * V.Size + V.Owner] : c + 1;
        return channel <= Score.Channels ? channel : 0;
    }

    /// <summary>Gives a voice its sound on the FM chip. One that has to be silent takes no place there.</summary>
    private void PatchOpl(int c, ScoreSample sound)
    {
        int v = c * V.Size, number = Score.ByInstruments ? Vi[v + V.Instr] : Vi[v + V.Sample];
        if (Score.Silent[number & 255] != 0) return;
        Opl?.Patch(c, sound.Source.Opl!);
        Vi[v + V.OplSound] = number;
    }

    /// <summary>Tells the FM chip what this tick is. The global volume reaches it with the whole mix, or in the oldest mix laws not at all.</summary>
    private void MoveOpl(int c, ScoreInstrument mine, double level)
    {
        int v = c * V.Size, w = c * W.Size;
        if (Opl is null) return;
        bool off = Vi[v + V.KeyOff] != 0, faded = Vi[v + V.Fading] != 0 && Vi[v + V.Fade] == 0;
        bool goes = quirks.Has(Quirk.OplFlexibleNoteOff) || Vi[v + V.Fading] == 0 || Score.IsS3m;
        if (goes && !(Score.IsS3m && off))
        {
            bool silent = off || faded;
            if (!quirks.Has(Quirk.OplStop0hz) || !silent) Opl.Frequency(c, Vd[w + W.Frequency] * 261.625 / 8363, silent);
        }

        if (goes)
        {
            Opl.Volume(c, (int)Math.Floor(level * 63 + 0.5));
            Opl.Pan(c, Vi[v + V.RealPan]);
            // the chip knows left, the middle and right (OPL::Pan), and that is where the voice is from now on
            Vi[v + V.RealPan] = Vi[v + V.RealPan] < 85 ? 0 : Vi[v + V.RealPan] > 170 ? 256 : 128;
        }

        ScoreEnvelope volume = mine.Volume;
        bool ended = Vi[v + V.Instr] != 0 && volume.On && volume.Ticks.Length > 0 && volume.LoopEnd < 0 && volume.HoldEnd < 0
            && Vi[v + V.VolPos] >= volume.LastTick && volume.LastValue == 0;
        if (ended)
        {
            Opl.Cut(c);
            if (!quirks.Has(Quirk.OplNoResetAtEnvelopeEnd)) Vi[v + V.Opl] = 0;
            Vi[v + V.Fading] = 1;
            Vi[v + V.Fade] = 0;
        }
        else if (faded && quirks.Has(Quirk.OplFlexibleNoteOff))
        {
            Opl.Cut(c);
            Vi[v + V.Opl] = 0;
        }
    }

    // the level of the voice that moves now, without a global volume that belongs to the whole mix
    private double ownLevel;

    /// <summary>Where the gains of a voice go in this tick, and how fast.</summary>
    private void SetGoals(int c)
    {
        int v = c * V.Size, w = c * W.Size;
        double level = ownLevel * Score.Loudness, left, right;
        int pan = 128 + (Vi[v + V.RealPan] - 128) * Score.Profile.PanSeparation / 128;
        if (Vi[v + V.Opl] != 0 || Vi[v + V.Period] == 0) level = 0;
        if (Score.Law == 2)
        {
            left = level * Tables.XmPan[256 - Math.Min(pan, 255)] / 65536;
            right = level * Tables.XmPan[Math.Min(pan, 255)] / 65536;
        }
        else if (Score.Law == 1)
        {
            left = level * Math.Min(128, 256 - pan) / 256;
            right = level * Math.Min(128, pan) / 256;
        }
        else
        {
            left = level * (256 - pan) / 256;
            right = level * pan / 256;
        }

        if (Vi[v + V.Surround] != 0) right = -right;
        double nowLeft = Vd[w + W.GainL], nowRight = Vd[w + W.GainR];
        Vd[w + W.GoalL] = left;
        Vd[w + W.GoalR] = right;
        Vi[v + V.Sounding] = 1;
        if (left == nowLeft && right == nowRight)
        {
            Vi[v + V.Ramp] = 0;
            return;
        }

        bool up = Math.Abs(left) > Math.Abs(nowLeft) || Math.Abs(right) > Math.Abs(nowRight);
        int frames = up ? Score.RampUp : Score.RampDown, own = Score.Instruments[Vi[v + V.Instr]].Source.VolumeRamp;
        if (Score.CutsOnly && (left != 0 || right != 0)) frames = 0;
        else if (up && own != 0) frames = Math.Max(1, (int)((long)Score.Rate * own / 100000));
        else if (Vi[v + V.Quick] == 0 && (nowLeft != 0 || nowRight != 0) && (left != 0 || right != 0) && frames != 0) frames = Math.Max(frames, Gi[G.Left]);
        if (frames == 0)
        {
            Vd[w + W.GainL] = left;
            Vd[w + W.GainR] = right;
            Vi[v + V.Ramp] = 0;
            return;
        }

        Vd[w + W.StepL] = (left - nowLeft) / frames;
        Vd[w + W.StepR] = (right - nowRight) / frames;
        Vi[v + V.Ramp] = frames;
    }
}
