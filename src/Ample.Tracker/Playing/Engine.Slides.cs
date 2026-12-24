// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// Slides and swings of the volume column and the effect column (plan/tracker/CORE-EFFECTS.md sections 4 and 5).

internal sealed partial class Engine
{
    /// <summary>Whether a slide that skips the first tick moves now.</summary>
    private bool Moves => !first || (Gi[G.Speed] == 1 && quirks.Has(Quirk.SlidesAtSpeed1));

    private bool Tuned(int v) => Score.TuningOf(Vi[v + V.Instr]) is not null;

    private void SlideUp(int c, int param, bool regular) => SlidePitch(c, param, regular, 1);

    private void SlideDown(int c, int param, bool regular) => SlidePitch(c, param, regular, -1);

    private void SlidePitch(int c, int written, bool regular, int way)
    {
        int v = c * V.Size, param = ReadBefore(c) ? 0 : written;
        if (param != 0)
        {
            if (way > 0 || !quirks.Has(Quirk.Ft2PortaMemory)) Vi[v + V.Up] = param;
            if (way < 0 || !quirks.Has(Quirk.Ft2PortaMemory)) Vi[v + V.Down] = param;
        }
        else param = way > 0 ? Vi[v + V.Up] : Vi[v + V.Down];

        if (Tuned(v))
        {
            SlideTuned(v, param, regular, way);
            return;
        }

        bool fine = !regular && !Score.IsMod && !Score.IsXm;
        if (fine && param >= 0xE0 && (param & 15) != 0)
        {
            if (first) SlideFine(v, (param >= 0xF0 ? 4 : 1) * (param & 15) * way);
            return;
        }

        if (fine && param >= 0xE0) return;
        if (Moves) Slide(v, param * 4 * way, false);
    }

    /// <summary>A slide in steps of a tuning: each tick, spread over the row (Fx), or once (Ex).</summary>
    private void SlideTuned(int v, int param, bool regular, int way)
    {
        if (param >= 0xF0 && !regular)
        {
            if (tick == 0) Vi[v + V.TuneSlide] = 0;
            int now = (tick + 1) * (param - 0xF0) / Math.Max(1, Gi[G.Speed]);
            Vi[v + V.TuneSteps] += (now - Vi[v + V.TuneSlide]) * way;
            Vi[v + V.TuneSlide] = now;
        }
        else if (param >= 0xE0 && !regular)
        {
            if (first) Vi[v + V.TuneSteps] += (param - 0xE0) * way;
        }
        else Vi[v + V.TuneSteps] += param * way;
    }

    /// <summary>E1x and E2x.</summary>
    private void FineSlide(int v, int written, int way)
    {
        int param = written;
        if (Score.IsXm)
        {
            int at = v + (way > 0 ? V.FineUp : V.FineDown);
            if (param != 0) Vi[at] = param;
            else param = Vi[at];
        }

        if (first) SlideFine(v, param * 4 * way);
    }

    /// <summary>X1x and X2x.</summary>
    private void ExtraFine(int v, int written, int way)
    {
        int param = written;
        if (Score.IsXm)
        {
            int at = v + (way > 0 ? V.ExtraUp : V.ExtraDown);
            if (param != 0) Vi[at] = param;
            else param = Vi[at];
        }

        if (first) SlideFine(v, param * way);
    }

    /// <summary>A slide that is done once in a row. Down it stops at the longest period that 16 bits hold.</summary>
    private void SlideFine(int v, int amount)
    {
        Slide(v, amount, false);
        if (amount < 0 && Vi[v + V.Period] > 0xFFFF && !Score.Hertz && (!Score.Linear || Score.IsXm)) Vi[v + V.Period] = 0xFFFF;
    }

    /// <summary>IT reads the parameters of slides once per row, before any of them moves: two slides that share a memory both take the last one.</summary>
    private void PrepareSlides(int v, int volCmd, int vol, int cmd, int param)
    {
        bool glides = cmd is (int)TrackerEffect.TonePortamento or (int)TrackerEffect.TonePortamentoVolumeSlide;
        if (glides) KeepGlide(v, cmd == (int)TrackerEffect.TonePortamento ? param : 0);
        if (volCmd == (int)VolumeCommand.TonePortamento) KeepGlide(v, Tables.ItVolumePorta[Math.Min(vol, 9)]);
        if (vol != 0 && volCmd is (int)VolumeCommand.PortamentoUp or (int)VolumeCommand.PortamentoDown) KeepSlide(v, vol << 2, !glides);
        if (param != 0 && cmd is (int)TrackerEffect.PortamentoUp or (int)TrackerEffect.PortamentoDown) KeepSlide(v, param, true);
    }

    /// <summary>Whether a tone portamento and the slides up and down remember one parameter.</summary>
    private bool OneMemory => !Score.Profile.CompatibleGxx && quirks.Has(Quirk.ItPortaMemoryShare);

    private void KeepSlide(int v, int param, bool alsoGlide)
    {
        Vi[v + V.Up] = param;
        Vi[v + V.Down] = param;
        if (alsoGlide && OneMemory) Vi[v + V.PortaSlide] = param;
    }

    private void KeepGlide(int v, int param)
    {
        int value = param;
        if (OneMemory)
        {
            if (value == 0) value = Vi[v + V.Up];
            Vi[v + V.Up] = value & 255;
            Vi[v + V.Down] = value & 255;
        }

        if (value != 0) Vi[v + V.PortaSlide] = value;
    }

    /// <summary>Whether the parameters of slides were read before the row began.</summary>
    private bool ReadBefore(int c) => c < Score.Channels && quirks.Has(Quirk.ItDoublePortamentoSlides);

    /// <summary>Tone portamento.</summary>
    private void GlideTo(int c, int written)
    {
        int v = c * V.Size;
        Vi[v + V.Porta] = 1;
        if (!ReadBefore(c)) KeepGlide(v, written);
        int speed = Vi[v + V.PortaSlide];
        if (Tuned(v))
        {
            GlideTuned(v, speed);
            return;
        }

        if (Vi[v + V.Opl] != 0 && IsNote(Vi[v + V.RowNote]) && quirks.Has(Quirk.St3TonePortaWithAdlibNote)) return;
        int period = Vi[v + V.Period], target = Vi[v + V.PortaTarget];
        if (period != 0 && target != 0 && Moves)
        {
            int rise = Score.Hertz ? speed * 4 : -speed * 4;
            if (speed == 0 && Vi[v + V.RowCmd] == (int)TrackerEffect.TonePortamentoVolumeSlide && quirks.Has(Quirk.ItDoublePortamentoSlides))
            {
                // Lxx of IT without a speed: a pitch below its goal is there at once, one above it falls 1 Hz a tick with linear slides
                if (period > 1 && Score.Linear) period--;
                if (period < target) period = target;
            }
            else if (period < target || Vi[v + V.PortaReached] != 0)
            {
                period = Math.Min(SlidePeriod(period, rise, true), target);
            }
            else if (period > target)
            {
                period = SlidePeriod(period, -rise, true);
                if (period < target) period = target;
                if (period == target && quirks.Has(Quirk.Ft2PortaDirection)) Vi[v + V.PortaReached] = 1;
            }

            Vi[v + V.Period] = period;
        }

        if (Vi[v + V.Period] == target && (quirks.Has(Quirk.ItPortaTargetReached) || Score.IsMod)) Vi[v + V.PortaTarget] = 0;
    }

    /// <summary>The parameter is the number of fine steps in a row, or of notes with glissando.</summary>
    private void GlideTuned(int v, int speed)
    {
        int left = Vi[v + V.PortaTarget];
        if (speed == 0 || left == 0) return;
        if (tick == 0) Vi[v + V.TuneSlide] = 0;
        int now = (tick + 1) * speed / Math.Max(1, Gi[G.Speed]);
        if (Vi[v + V.Glissando] != 0) now *= Score.TuningOf(Vi[v + V.Instr])!.FineSteps + 1;
        int step = now - Vi[v + V.TuneSlide];
        Vi[v + V.TuneSlide] = now;
        step = Math.Min(step, Math.Abs(left));
        if (left < 0) step = -step;
        Vi[v + V.TuneSteps] += step;
        Vi[v + V.PortaTarget] = left - step;
    }

    /// <summary>Vibrato: speed and depth in one parameter.</summary>
    private void SwingPitch(int v, int param, bool fine)
    {
        Vi[v + V.Vibrato] = 1;
        if ((param & 15) != 0) Vi[v + V.VibratoDepth] = (param & 15) * (fine && !quirks.Has(Quirk.St3VibratoMemory) ? 1 : 4);
        if ((param & 0xF0) != 0) Vi[v + V.VibratoSpeed] = param >> 4;
    }

    /// <summary>A volume slide. One of the volume column that keeps its parameter to itself takes nothing from the memory either.</summary>
    private void SlideVolume(int v, int written, bool remember)
    {
        int param = written;
        if (remember)
        {
            if (param == 0) param = Vi[v + V.VolumeSlide];
            else Vi[v + V.VolumeSlide] = param;
        }

        int volume = Vi[v + V.Volume];
        if (Score.IsMod || Score.IsXm) param = (param & 0xF0) != 0 ? param & 0xF0 : param & 15;
        else if ((param & 15) == 15)
        {
            if ((param & 0xF0) != 0)
            {
                FineVolume(v, param >> 4, 1, false);
                return;
            }

            if (first && !Score.Profile.FastVolumeSlides) volume -= 60;
        }
        else if ((param & 0xF0) == 0xF0)
        {
            if ((param & 15) != 0)
            {
                FineVolume(v, param & 15, -1, false);
                return;
            }

            if (first && !Score.Profile.FastVolumeSlides) volume += 60;
        }

        if (!first || Score.Profile.FastVolumeSlides)
        {
            if ((param & 15) == 0) volume += param >> 2;
            else if (!Score.IsIt || (param & 0xF0) == 0) volume -= (param & 15) * 4;
            if (Score.IsMod) Vi[v + V.Quick] = 1;
        }

        Vi[v + V.Volume] = Math.Clamp(volume, 0, 256);
    }

    /// <summary>The volume part of Kxy and Lxy.</summary>
    private void SlideCombined(int v, int param)
    {
        if (first && quirks.Has(Quirk.S3mIgnoreCombinedFineSlides)) return;
        SlideVolume(v, param, true);
    }

    private void FineVolume(int v, int written, int way, bool column)
    {
        // only FT2 has a memory for each way
        int param = written, at = v + (way > 0 || !Score.IsXm ? V.FineVolUp : V.FineVolDown);
        if (column && !Score.IsXm) at = v + V.VolumeColumn;
        if (param != 0) Vi[at] = param;
        else param = Vi[at];
        if (!first) return;
        Vi[v + V.Volume] = Math.Clamp(Vi[v + V.Volume] + param * 4 * way, 0, 256);
        if (Score.IsMod) Vi[v + V.Quick] = 1;
    }

    private void SlidePan(int v, int written, bool remember)
    {
        int param = written, step = 0;
        if (param == 0 && remember) param = Vi[v + V.PanSlide];
        else if (remember) Vi[v + V.PanSlide] = param;
        int left = param >> 4, right = param & 15;
        if (Score.IsXm)
        {
            // FT2 turns it round: the first digit goes right, and goes first
            if (first) return;
            step = left != 0 ? left * 4 : -right * 4;
            if (quirks.Has(Quirk.Ft2PanSlide)) step /= 4;
        }
        else if (right == 15 && left != 0)
        {
            if (first) step = -left * 4;
        }
        else if (left == 15 && right != 0)
        {
            if (first) step = right * 4;
        }
        else if (!first)
        {
            if (right == 0) step = -left * 4;
            else if (!Score.IsIt || left == 0) step = right * 4;
        }

        if (step == 0) return;
        Vi[v + V.Pan] = Math.Clamp(Vi[v + V.Pan] + step, 0, 256);
        Vi[v + V.KeepPan] = 0;
    }

    /// <summary>The step of a slide with fine forms: x up, y down, both at the ticks that are theirs.</summary>
    private int StepOf(int param)
    {
        int up = param >> 4, down = param & 15;
        if (down == 15 && up != 0) return first ? up : 0;
        if (up == 15 && down != 0) return first ? -down : 0;
        if (first) return 0;
        if (Score.IsIt && up != 0 && down != 0) return 0;
        return up != 0 && !(down != 0 && Score.IsS3m) ? up : -down;
    }

    private void SlideChannel(int v, int written)
    {
        int param = written;
        if (param != 0) Vi[v + V.ChanSlide] = param;
        else param = Vi[v + V.ChanSlide];
        int step = StepOf(param);
        if (step == 0) return;
        Vi[v + V.ChanVolume] = Math.Clamp(Vi[v + V.ChanVolume] + step, 0, 64);
    }

    private void SlideGlobal(int v, int written)
    {
        int param = written;
        bool own = quirks.Has(Quirk.PerChannelGlobalVolSlide);
        if (param == 0) param = own ? Vi[v + V.GlobalSlide] : Gi[G.GlobalSlide];
        else if (own) Vi[v + V.GlobalSlide] = param;
        else Gi[G.GlobalSlide] = param;
        if (Score.IsXm) param = (param & 0xF0) != 0 ? param & 0xF0 : param & 15;
        int step = Score.IsXm ? first ? 0 : (param & 0xF0) != 0 ? param >> 4 : -(param & 15) : StepOf(param);
        if (Score.IsS3m && !first && (param & 0xF0) != 0) step = (param & 15) == 15 || (param >> 4 == 15 && (param & 15) != 0) ? 0 : param >> 4;
        Gi[G.GlobalVolume] = Math.Clamp(Gi[G.GlobalVolume] + step * (Score.IsIt ? 2 : 4), 0, 256);
    }

    private void GlobalTo(int param)
    {
        int value = Score.IsIt ? param : param * 2;
        if (value <= 128) Gi[G.GlobalVolume] = value * 2;
        else if (!Score.IsIt && !Score.IsS3m) Gi[G.GlobalVolume] = 256;
    }

    /// <summary>8xx and Xxx.</summary>
    private void PanTo(int v, int param)
    {
        if (!Score.IsS3m)
        {
            SetPan(v, param, true);
            return;
        }

        if (param <= 0x80) SetPan(v, param * 2, true);
        else if (param == 0xA4)
        {
            SetPan(v, 128, true);
            if (!quirks.Has(Quirk.ModIgnorePanning)) Vi[v + V.Surround] = 1;
        }
        else SetPan(v, Vi[v + V.Pan], true);
    }

    /// <summary>Sets the pan, 0 to 256; wide is true for a pan of 8 bits, which always ends surround.</summary>
    private void SetPan(int v, int pan, bool wide)
    {
        if (quirks.Has(Quirk.ModIgnorePanning)) return;
        if (Gi[G.SurroundAll] == 0 && (wide || quirks.Has(Quirk.PanOverride))) Vi[v + V.Surround] = 0;
        Vi[v + V.Pan] = Math.Clamp(pan, 0, 256);
        Vi[v + V.Quick] = 1;
        Vi[v + V.KeepPan] = 0;
        if (!quirks.Has(Quirk.PanOverride)) return;
        Vi[v + V.PanSwing] = 0;
        Vi[v + V.PanbrelloOffset] = 0;
    }

    /// <summary>+xx and *xx: the fine tune of the channel, 0x8000 in the middle.</summary>
    private void TuneTo(int c, int param, bool smooth)
    {
        int v = c * V.Size;
        long all = Extended(c, param, 1), value = all % 1099511627776L;
        int goal = (int)Math.Min(65535, all >= 1099511627776L ? value : value * 256);
        if (smooth)
        {
            // the ticks that S6x and SEx add count as well (SetFinetune, Snd_fx.cpp 4477-4494 of OpenMPT)
            int left = TicksOnRow - tick;
            if (left > 1) goal = Vi[v + V.Finetune] + (goal - Vi[v + V.Finetune]) / left;
        }

        Vi[v + V.Finetune] = goal;
    }
}
