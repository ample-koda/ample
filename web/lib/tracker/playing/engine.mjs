// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// The twin of src/Ample.Tracker/Playing/Engine.cs,
// src/Ample.Tracker/Playing/Engine.Flow.cs,
// src/Ample.Tracker/Playing/Engine.Row.cs,
// src/Ample.Tracker/Playing/Engine.Notes.cs,
// src/Ample.Tracker/Playing/Engine.Pitch.cs,
// src/Ample.Tracker/Playing/Engine.Slides.cs,
// src/Ample.Tracker/Playing/Engine.Extended.cs,
// src/Ample.Tracker/Playing/Engine.Voice.cs,
// src/Ample.Tracker/Playing/Engine.Macros.cs,
// src/Ample.Tracker/Playing/Engine.Master.cs,
// src/Ample.Tracker/Playing/Engine.Plugins.cs,
// src/Ample.Tracker/Playing/Engine.State.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// After OpenMPT soundlib/Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { exp2 } from '../../deterministic-math.mjs';
import { logsLog2 } from '../foundations/logs.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerNoteIsParameter } from '../model/cell.mjs';
import { DuplicateAction, DuplicateCheck, FilterMode, NewNoteAction, PluginVelocity, PluginVolume } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { MixLaw, PitchLaw } from '../model/profile.mjs';
import { Quirk } from '../model/quirk.mjs';
import { SampleEncoding, VibratoWave } from '../model/sample.mjs';
import { Filter, filterFrequency } from './filter.mjs';
import { G, V, W } from './layout.g.mjs';
import { Macro, macroLengthOf } from './macro.mjs';
import { OplBank } from './opl-bank.mjs';
import { TrackerControl } from './options.mjs';
import { PaulaBank } from './paula-bank.mjs';
import { TrackerPluginEventKind } from './plugin-contract.mjs';
import { Rests } from './rests.mjs';
import { Score } from './score.mjs';
import { Tables } from './tables.mjs';
import { OuterClock } from './outer-clock.mjs';
import { TickClock } from './tick-clock.mjs';
import { tuningRatiosOf } from './tuning-ratios.mjs';
import { TurnedLoops } from './turned-loops.mjs';

// The replay engine: rows, ticks, notes, effects and envelopes. All that it remembers is in flat lists, so that a state is a copy.
// Allocates nothing after it is made.
// the numbers of a channel in score.chase
const chasePart = 6;

export class Engine {
  // What LookAhead found: the order and the row, whether the list ends before them, whether there are any.
  aheadOrder = 0;
  aheadRow = 0;
  aheadOver = false;
  aheadEmpty = false;
  message = new Int32Array(Macro.MostBytes + 2);
  filled = 0;
  half = false;
  // The whole mix at full volume: 256 times 4096.
  static whole = 1048576;
  // The lowest and the highest place that a sample can have in pitch, in 1/16 Hz.
  static mostFrequency = 4294967295.0;
  // Notes per slot that no plugin played, because there is none.
  unplayed = new Int32Array(256);
  // the pitch that is worked on, its part below one in 1/256, and the factor of a tuned swing
  pitch = 0;
  pitchPart = 0;
  sway = 0;
  // a pan envelope of FT2 that reached its held point stays there, also after the key goes up
  static stuck = 2;
  // whether the tick is the first of the voice's row, and its number
  opens = false;
  beat = 0;
  // the period of an arpeggio that runs out of the table of ProTracker: nearly standing still
  static noPeriod = 0x3FFFFFFF;
  // the level of the voice that moves now, without a global volume that belongs to the whole mix
  ownLevel = 0;
  // What Command holds.
  static arpeggiates = 1;
  static tremors = 2;
  // A whole fade.
  static fullFade = 65536;
  score = null;
  // The numbers of the voices, by V.
  vi = null;
  // The fractions of the voices, by W.
  vd = null;
  // The numbers of the song, by G.
  gi = new Int32Array(G.Size);
  clock = null;
  // The FM chip, or null when no sample needs it.
  opl = null;
  // The sound chip of the Amiga, or null when no voice uses it or nothing is heard.
  paula = null;
  // The samples that EFx changes.
  turned = null;
  // What the voices left behind that ended away from silence.
  rests = null;
  // The plugins, or null when the module uses none.
  plugins = null;
  // What a program outside moves, or null.
  controls = null;
  // The next frame, counted from the start of play.
  frame = 0;
  // True when the tick that just began is the first of a row.
  rowBegan = false;
  // True when the row that just began follows the end of the order list.
  songOver = false;
  // The frame where the song ends and the tail begins; long.MaxValue while nobody knows it.
  endFrame = Number.MAX_SAFE_INTEGER;
  // The frames where the song starts again.
  passes = [];
  // How many voices were wanted and not free.
  lost = 0;
  quirks = null;
  options = null;
  curve = new Float32Array(1);
  // the tick of the channel that is worked on: that of the row, or its own for a note from outside
  tick = 0;
  span = 0;
  // ticks before the row starts again
  first = false;

  // Whether something that is done once in a row is due: a repeated row does not do it again.
  get once() { return this.tick === 0; }

  runModExtended(c, param) {
    let v = c * V.Size, low = param & 15;
    switch (param >> 4) {
      case 0:
        if (this.first && this.score.amiga !== 0) this.gi[G.Light] = (low & 1) === 0 ? 1 : 0;
        break;
      case 1:
        if (low !== 0 || this.score.isXm) this.fineSlide(v, low, 1);
        break;
      case 2:
        if (low !== 0 || this.score.isXm) this.fineSlide(v, low, -1);
        break;
      case 3:
        this.vi[v + V.Glissando] = low !== 0 ? 1 : 0;
        break;
      case 4:
        this.vi[v + V.VibratoWave] = low & 7;
        break;
      case 5:
        if (this.first) this.fineTuneTo(v, low);
        break;
      case 6:
        if (this.first) this.patternLoop(c, low);
        break;
      case 7:
        this.vi[v + V.TremoloWave] = low & 7;
        break;
      case 8:
        if (this.first) this.setPan(v, Math.trunc((low * 256 + 8) / 15), false);
        break;
      case 9:
        this.retrigger(c, low, 0);
        break;
      case 10:
        if (low !== 0 || this.score.isXm) this.fineVolume(v, low, 1, false);
        break;
      case 11:
        if (low !== 0 || this.score.isXm) this.fineVolume(v, low, -1, false);
        break;
      case 12:
        this.cutNote(c, low, false);
        break;
      case 15:
        if (this.score.isMod) {
          if (!this.first) break;
          this.vi[v + V.EfxSpeed] = low;
          this.turnLoop(c);
        } else this.vi[v + V.Macro] = low;

        break;
    }
  }

  // E5x.
  fineTuneTo(v, low) {
    let note = this.vi[v + V.RowNote];
    if (this.score.isXm) {
      if (!Engine.isNote(note)) return;
      this.vi[v + V.Fine] = low * 16 - 128;
    } else this.vi[v + V.Fine] = low > 7 ? low - 16 : low;

    if (this.vi[v + V.Period] !== 0 && Engine.isNote(note)) {
      this.vi[v + V.Period] = this.periodOf(this.vi[v + V.Note], this.vi[v + V.Fine], this.vi[v + V.C5]);
    }
  }

  runS3mExtended(c, param) {
    let v = c * V.Size, low = param & 15;
    switch (param >> 4) {
      case 0:
        if (this.first && this.score.amiga !== 0) this.gi[G.Light] = (low & 1) === 0 ? 1 : 0;
        break;
      case 1:
        this.vi[v + V.Glissando] = low !== 0 ? 1 : 0;
        break;
      case 2:
        if (!this.first) break;
        if (!this.score.isXm) {
          this.vi[v + V.C5] = Tables.FinetuneRates[low];
          this.vi[v + V.Fine] = 0;
        } else this.vi[v + V.Fine] = low * 16 - 128;

        if (this.vi[v + V.Period] !== 0) {
          this.vi[v + V.Period] = this.periodOf(this.vi[v + V.Note], this.vi[v + V.Fine], this.vi[v + V.C5]);
          // after a note that ended there is no note to tune: its pitch is 0, and a voice without one falls silent at once
          if (this.vi[v + V.Period] === 0) this.vi[v + V.Length] = 0;
        }
        break;
      case 3:
        this.vi[v + V.VibratoWave] = this.waveOf(low);
        break;
      case 4:
        this.vi[v + V.TremoloWave] = this.waveOf(low);
        break;
      case 5:
        this.vi[v + V.PanbrelloWave] = this.waveOf(low);
        if (this.quirks.bits[Quirk.ItWaves] !== 0) this.vi[v + V.PanbrelloPos] = 0;
        break;
      case 6:
        if (this.once) this.gi[G.TickDelay] += low;
        break;
      case 7:
        if (this.first) this.runPast(c, low);
        break;
      case 8:
        if (this.first) this.setPan(v, Math.trunc((low * 256 + 8) / 15), false);
        break;
      case 9:
        if (this.first) this.runSound(c, low);
        break;
      case 10:
        if (!this.first) break;
        this.vi[v + V.HighOffset] = low;
        if (!(this.quirks.bits[Quirk.ItHighOffsetNoRetrig] !== 0)
          && Engine.isNote(this.vi[v + V.RowNote]) && low * 65536 < this.vi[v + V.Length]) this.goTo(v, low * 65536);
        break;
      case 11:
        if (this.first) this.patternLoop(c, low);
        break;
      case 12:
        if (low === 0 && this.quirks.bits[Quirk.St3Cut0] !== 0) break;
        this.cutNote(c, low === 0 && this.score.isIt ? 1 : low, this.quirks.bits[Quirk.ItCutStops] !== 0 || this.score.isS3m);
        break;
      case 15:
        if (!this.score.isS3m) this.vi[v + V.Macro] = low;
        break;
    }
  }

  waveOf(low) { return this.score.isS3m ? low & 3 : this.quirks.bits[Quirk.ItWaves] !== 0 ? low < 4 ? low : 0 : low & 7; }

  // S7x: the old notes of the channel, the new note action, the envelopes.
  runPast(c, low) {
    let v = c * V.Size;
    if (low < 3) {
      for (let b = this.score.spare; b < this.score.voices; b++) {
        let t = b * V.Size;
        if (this.vi[t + V.Owner] !== c + 1) continue;
        if (low === 1) this.keyUp(b);
        else if (low === 2) this.vi[t + V.Fading] = 1;
        else this.stopVoice(t);
        if (this.vi[t + V.PlugNote] !== 0) this.plugOff(b);
        if (this.vi[t + V.Opl] === 0) continue;
        if (low === 0) this.opl?.cut(b);
        else this.opl?.off(b);
      }

      return;
    }

    switch (low) {
      case 3:
        this.vi[v + V.Nna] = NewNoteAction.Cut;
        break;
      case 4:
        this.vi[v + V.Nna] = NewNoteAction.Continue;
        break;
      case 5:
        this.vi[v + V.Nna] = NewNoteAction.Off;
        break;
      case 6:
        this.vi[v + V.Nna] = NewNoteAction.Fade;
        break;
      case 7:
        this.vi[v + V.VolOn] = 0;
        break;
      case 8:
        this.vi[v + V.VolOn] = 1;
        break;
      case 9:
        this.vi[v + V.PanOn] = 0;
        break;
      case 10:
        this.vi[v + V.PanOn] = 1;
        break;
      case 11:
        this.vi[v + V.PitchOn] = 0;
        break;
      case 12:
        this.vi[v + V.PitchOn] = 1;
        break;
      case 13:
        if (this.score.isMptm) this.setPitchEnvelope(v, 0);
        break;
      case 14:
        if (this.score.isMptm) this.setPitchEnvelope(v, 1);
        break;
    }
  }

  setPitchEnvelope(v, filter) {
    this.vi[v + V.PitchOn] = 1;
    this.vi[v + V.PitchFilter] = filter;
  }

  // S9x: surround and the direction of the sample.
  runSound(c, low) {
    let v = c * V.Size;
    switch (low) {
      case 0:
        this.vi[v + V.Surround] = 0;
        break;
      case 1:
        this.vi[v + V.Surround] = 1;
        this.vi[v + V.Pan] = 128;
        break;
      case 10:
        this.gi[G.SurroundAll] = 0;
        break;
      case 11:
        this.gi[G.SurroundAll] = 1;
        break;
      case 12:
      case 13:
        this.gi[G.OldFilter] = low - 12;
        break;
      case 14:
        this.vi[v + V.Backward] = 0;
        break;
      case 15:
        if (this.vi[v + V.Pos] === 0 && this.vi[v + V.Length] > 0
          && (Engine.isNote(this.vi[v + V.RowNote]) || this.vi[v + V.Loop] === 0)) {
          // the very end of the last frame (ExtendedChannelEffect, Snd_fx.cpp 5477-5479 of OpenMPT)
          this.goTo(v, this.vi[v + V.Length] - 1);
          this.vd[c * W.Size + W.Frac] = 4294967295;
        }

        this.vi[v + V.Backward] = 1;
        break;
    }
  }

  // EFx turns a byte of the loop round, one after another. The sample itself changes, for this player only.
  turnLoop(c) {
    let v = c * V.Size, sample = this.vi[v + V.Sample];
    if (!this.score.isMod || this.vi[v + V.EfxSpeed] === 0 || sample === 0) return;
    let sound = this.score.samples[sample];
    if (sound.loopEnd === 0 || sound.stereo || sound.source.encoding !== SampleEncoding.Pcm8) return;
    this.vi[v + V.EfxDelay] += Tables.InvertLoopSpeeds[this.vi[v + V.EfxSpeed] & 15];
    if (this.vi[v + V.EfxDelay] < 128) return;
    this.vi[v + V.EfxDelay] = 0;
    this.vi[v + V.EfxOffset]++;
    if (this.vi[v + V.EfxOffset] >= sound.loopEnd - sound.loopStart) this.vi[v + V.EfxOffset] = 0;
    this.turned.turn(sample, sound.loopStart + this.vi[v + V.EfxOffset]);
  }

  // 9xx and Oxx.
  offsetTo(c, param, volCmd, vol) {
    let v = c * V.Size, high = 0;
    let all = this.extended(c, param, 2), offset = all % 1099511627776, rows = Math.trunc(all / 1099511627776);
    let cue = volCmd === VolumeCommand.Cue;
    if (rows === 0) {
      offset *= 256;
      if (offset !== 0 && (!(this.quirks.bits[Quirk.Ft2OffsetMemoryRequiresNote] !== 0)
        || Engine.isNote(this.vi[v + V.RowNote]))) this.vi[v + V.Offset] = offset;
      else if (!cue) offset = this.vi[v + V.Offset];
      if (!cue || vol !== 0) high = this.vi[v + V.HighOffset] * 65536;
    }

    if (cue) {
      // next to cue 0 the parameter is a part of the sample
      if (vol === 0) {
        let whole = rows === 2 ? 16777216 : 65536;
        offset = Math.trunc((this.vi[v + V.Length] * offset + Math.trunc(whole / 2)) / whole);
      } else if (this.hasCue(v, vol)) offset += this.cueOf(this.vi[v + V.Sample], vol);
      this.vi[v + V.Offset] = Math.min(offset, 0x3FFFFFFF);
    }

    this.startAt(c, Math.min(offset + high, 0x3FFFFFFF));
  }

  // Puts a voice at a frame of its sample, with what each program does beyond the end.
  startAt(c, written) {
    let v = c * V.Size, frame = written;

    // IT also takes an offset next to an instrument number alone, for the note before it
    let note = this.quirks.bits[Quirk.ItOffsetWithInstrNumber] !== 0
      && this.vi[v + V.RowInstr] !== 0 ? this.vi[v + V.NewNote] : this.vi[v + V.RowNote];
    if (this.quirks.bits[Quirk.St3OffsetNoInstr] !== 0) this.vi[v + V.NoteOffset] = 0;
    this.vi[v + V.NoteOffset] = Math.min(this.vi[v + V.NoteOffset] + frame, 0x3FFFFFFF);
    let start = this.vi[v + V.LoopStart], end = this.vi[v + V.LoopEnd];
    if (this.vi[v + V.Loop] !== 0 && frame >= end && this.quirks.bits[Quirk.GusLoopWrap] !== 0) frame = (frame - start) % (end - start)
      + start;
    if (!Engine.isNote(note) && !(this.quirks.bits[Quirk.ApplyOffsetWithoutNote] !== 0)) return;
    if (this.vi[v + V.Instr] !== 0 && Engine.isNote(note) && this.score.sampleOf(this.vi[v + V.Instr], note) === 0) return;
    if (this.quirks.bits[Quirk.PtOffset] !== 0) {
      let at = this.vi[v + V.NoteOffset];
      this.goTo(v, at);
      this.vi[v + V.NoteOffset] = Math.min(at + frame, 0x3FFFFFFF);
    } else this.goTo(v, frame);

    let length = this.vi[v + V.Length];
    if (this.vi[v + V.Pos] < length && (this.vi[v + V.Loop] === 0 || this.vi[v + V.Pos] < end)) return;
    if (this.quirks.bits[Quirk.Ft2St3OffsetOutOfRange] !== 0) {
      this.vi[v + V.Quick] = 1;
      this.vi[v + V.Period] = 0;
    } else if (this.score.isMod) {
      if (this.vi[v + V.Loop] !== 0) this.goTo(v, start);
    } else if (!this.score.isXm) {
      let old = this.score.profile.oldEffects;
      if (this.quirks.bits[Quirk.ItOffset] !== 0) this.goTo(v, old ? length : 0);
      else this.goTo(v, old && length > 4 ? length - 2 : start);
    }
  }

  // Qxy and Rxy.
  runRetrigger(c, written, volCmd, vol) {
    let v = c * V.Size, param = written;
    if (this.score.isXm) {
      if ((param & 0xF0) === 0) param |= this.vi[v + V.Retrigger] & 0xF0;
      if ((param & 15) === 0) param |= this.vi[v + V.Retrigger] & 15;
      this.vi[v + V.Retrigger] = param;
      param += 256;
    } else if (param !== 0) this.vi[v + V.Retrigger] = param;
    else param = this.vi[v + V.Retrigger];

    this.retrigger(c, param, volCmd === VolumeCommand.Cue ? vol + 1 : 0);
  }

  // Counts the ticks of a retrigger and says whether it is due. The parameter has 256 added for FT2's Rxy.
  countRetrigger(v, param) {
    let speed = param & 15, count = this.vi[v + V.RetrigCount], note = this.vi[v + V.RowNote];
    let multi = param >= 256, due = false;
    if (this.quirks.bits[Quirk.ItRetrigger] !== 0) {
      if (this.tick === 0 && note !== 0) this.vi[v + V.RetrigCount] = speed;
      else if (count <= 1) {
        this.vi[v + V.RetrigCount] = speed;
        due = true;
      } else this.vi[v + V.RetrigCount] = count - 1;

      return due;
    }

    if (this.quirks.bits[Quirk.Ft2Retrigger] !== 0 && multi) {
      if (this.first) {
        if (this.vi[v + V.RowInstr] > 0 && (note === 0 || Engine.isNote(note))) count = 1;
        if (this.vi[v + V.RowVolCmd] === VolumeCommand.Volume && this.vi[v + V.RowVol] !== 0) {
          this.vi[v + V.RetrigCount] = count;
          return false;
        }
      }

      if (count >= speed && (!this.first || !Engine.isNote(note))) {
        due = true;
        count = 0;
      }

      this.vi[v + V.RetrigCount] = count + 1;
      return due;
    }

    if (this.score.isS3m || this.score.isIt) {
      due = count !== 0 && count % Math.max(1, speed) === 0;
      this.vi[v + V.RetrigCount] = count + 1;
      return due;
    }

    if (this.score.isMod) {
      let now = this.tick % Math.max(1, this.gi[G.Speed]);
      if (now === 0 && Engine.isNote(note)) return false;
      return speed !== 0 && now % speed === 0;
    }

    let real = speed;
    if (multi && this.vi[v + V.RowVolCmd] === VolumeCommand.Volume && (this.vi[v + V.RowParam] & 0xF0) !== 0) real++;
    if (!this.first || multi) {
      if (real === 0) real = 1;
      if (!multi && this.tick % real === 0) due = true;
      count++;
    } else count = 0;

    if (count >= real && (this.tick !== 0 || (multi && note === 0))) due = true;
    if (this.quirks.bits[Quirk.Ft2Retrigger] !== 0 && param === 0) due = this.tick === 0;
    this.vi[v + V.RetrigCount] = due ? 0 : count;
    return due;
  }

  retrigger(c, param, cue) {
    let v = c * V.Size;
    let counts = this.quirks.bits[Quirk.ItRetrigger] !== 0;
    let blocked = (this.vi[v + V.Length] === 0 && this.quirks.bits[Quirk.ItRetrigShort] !== 0
      && this.vi[v + V.PlugNote] === 0) || (this.vi[v + V.Fade] === 0 && this.quirks.bits[Quirk.St3RetrigAfterNoteCut] !== 0);
    if (blocked && !counts) return;
    let due = this.countRetrigger(v, param);
    if (blocked || !due) return;
    let counted = this.vi[v + V.RetrigCount];
    let change = (param >> 4) & 15, volume = this.vi[v + V.Volume], instr = this.vi[v + V.RowInstr];
    if (change !== 0) {
      if (!(this.quirks.bits[Quirk.Ft2Retrigger] !== 0) || this.vi[v + V.RowVolCmd] !== VolumeCommand.Volume) {
        volume = Tables.RetriggerScale[change] !== 0 ? Math.trunc(volume * Tables.RetriggerScale[change] / 16)
          : volume + Tables.RetriggerAdd[change] * 4;
      }

      volume = Math.min(256, Math.max(0, volume));
      this.vi[v + V.Quick] = 1;
    }

    let note = this.vi[v + V.NewNote], period = this.vi[v + V.Period];
    let real = this.vi[v + V.Opl] !== 0 && this.quirks.bits[Quirk.OplRealRetrig] !== 0;
    if (Engine.isNote(note) && this.vi[v + V.Length] !== 0 && (!this.score.isS3m || real)) this.leaveOldNote(c, 0, note, true);
    let reset = this.score.isXm && param < 256;
    if (reset && instr !== 0) this.changeInstrument(c, instr, false, false, true);
    if (this.quirks.bits[Quirk.ModSampleSwap] !== 0 && instr !== 0) {
      // ProTracker starts the sample of the number at once, at the fine tune that was
      let fine = this.vi[v + V.Fine];
      this.changeInstrument(c, instr, false, false, true);
      this.vi[v + V.Fine] = fine;
    }

    let fading = this.vi[v + V.Fading], offset = this.vi[v + V.NoteOffset];
    if (this.score.isS3m) this.vi[v + V.NoteOffset] = 0;
    let held = counts || (this.score.isS3m && this.vi[v + V.Length] !== 0 && !real);
    this.changeNote(c, note, held, reset);
    this.vi[v + V.RetrigCount] = counted;
    if (instr === 0) this.vi[v + V.NoteOffset] = offset;
    if (fading !== 0 && this.score.isXm) this.vi[v + V.Fading] = 1;
    this.vi[v + V.Volume] = volume;
    if (this.score.byInstruments) this.vi[v + V.RowNote] = note;
    if (Engine.isNote(note)) this.plugOn(c, note, false);
    if (this.score.isIt && this.vi[v + V.RowNote] === 0 && period !== 0) this.vi[v + V.Period] = period;
    if (held) {
      this.goTo(v, 0);
      if (Engine.isNote(note)) this.countStrike(v, note);
    }

    if (cue < 1 || !this.hasCue(v, cue - 1)) return;
    if (cue > 1) this.vi[v + V.Offset] = this.cueOf(this.vi[v + V.Sample], cue - 1);
    this.startAt(c, this.vi[v + V.Offset]);
  }

  // True when the next tick is the first of a row.
  get rowEnds() { return this.options.playPatterns && this.gi[G.Tail] === 0 && this.gi[G.Tick] + 1 >= this.ticksOnRow; }

  // Finds the row that comes next, without playing it.
  lookAhead() {
    let orders = this.score.orders;
    this.aheadOrder = this.gi[G.NextOrder];
    this.aheadRow = this.gi[G.NextRow];
    this.aheadOver = false;
    this.aheadEmpty = true;
    for (let steps = 0; steps <= orders.length * 2 + 2; steps++) {
      if (this.aheadOrder >= orders.length || orders[this.aheadOrder] === TrackerSequenceK.End) {
        if (this.aheadOver || orders.length === 0) return;
        this.aheadOver = true;
        this.aheadOrder = this.restartAfter(this.aheadOrder);
        continue;
      }

      let rows = this.score.rowsOf(orders[this.aheadOrder]);
      if (rows === 0) {
        this.aheadOrder++;
        continue;
      }

      if (this.aheadRow >= rows) this.aheadRow = 0;
      this.aheadEmpty = false;
      return;
    }
  }

  // Where the song goes on when it ends at an order: its restart place, else the start of the subtune, which is the first order after the
  // last end mark. A jump past the list always goes to the restart place.
  restartAfter(order) {
    let orders = this.score.orders;
    if (this.score.restart > 0 && this.score.restart < orders.length) return this.score.restart;
    if (order > orders.length) return 0;
    for (let at = order - 1; at > 0; at--) {
      if (orders[at] === TrackerSequenceK.End) return at + 1;
    }

    return 0;
  }

  nextRow() {
    let skip = this.quirks.bits[Quirk.ModRowDelayBreak] !== 0 && this.gi[G.RowDelay] > 1 && this.gi[G.Broken] !== 0;
    for (let round = skip ? 0 : 1; round < 2; round++) {
      this.gi[G.Row] = this.gi[G.NextRow];
      this.gi[G.Order] = this.gi[G.NextOrder];
      this.gi[G.RowDelay] = 0;
      this.gi[G.TickDelay] = 0;
      this.gi[G.Tick] = 0;
      this.gi[G.Broken] = 0;
      if (!this.findPattern()) return;
      this.gi[G.NextRow] = this.gi[G.Row] + 1;
      this.gi[G.NextOrder] = this.gi[G.Order];
      let turned = this.gi[G.Turned] !== 0;
      this.gi[G.Turned] = 0;
      if (this.gi[G.NextRow] >= this.score.rowsOf(this.gi[G.Pattern])) {
        this.gi[G.NextOrder]++;
        this.gi[G.NextRow] = 0;
        this.gi[G.Turned] = 1;
        if (this.quirks.bits[Quirk.Ft2E60Restart] !== 0) {
          this.gi[G.NextRow] = this.gi[G.LoopStart];
          this.gi[G.LoopStart] = 0;
        }
      }

      if (turned && this.score.isS3m) {
        for (let c = 0; c < this.score.channels; c++) this.vi[c * V.Size + V.LoopRow] = 0;
      }
    }

    let pattern = this.score.module.patterns[this.gi[G.Pattern]];
    for (let c = 0; c < this.score.channels; c++) {
      let v = c * V.Size;
      let cell = c < pattern.channels ? pattern.cells[this.gi[G.Row] * pattern.channels + c] : null;
      this.leaveRow(v, cell);
      this.setCell(v, cell);
      this.resetRow(v);
    }
  }

  // What happens to a channel between its old cell, which it still holds, and the new one.
  leaveRow(v, next) {
    let command = this.vi[v + V.RowCmd], param = this.vi[v + V.RowParam];
    if (this.quirks.bits[Quirk.St3PortaAfterArpeggio] !== 0 && this.vi[v
      + V.Command] === Engine.arpeggiates
      && (next.effect === TrackerEffect.PortamentoUp || next.effect === TrackerEffect.PortamentoDown)) {
      this.vi[v + V.Period] = this.periodOf(this.vi[v + V.ArpNote], this.vi[v + V.Fine], this.vi[v + V.C5]);
    }

    if (this.quirks.bits[Quirk.ModOutOfRangeNoteDelay] !== 0
      && !Engine.isNote(next.note) && Engine.isNote(this.vi[v
      + V.RowNote]) && command === TrackerEffect.ModExtended && (param & 0xF0) === 0xD0 && (param & 15) >= this.gi[G.Speed]) {
      this.vi[v + V.Period] = this.periodOf(this.vi[v + V.RowNote], this.vi[v + V.Fine], 0);
    }

    if (this.vi[v + V.Opl] !== 0 && this.vi[v + V.PortaTarget] !== 0
      && this.rowGlides(v) && Engine.isNote(this.vi[v + V.RowNote])
      && !Engine.isNote(next.note) && this.quirks.bits[Quirk.St3TonePortaWithAdlibNote] !== 0) {
      // the FM note next to a glide was left alone; it sounds now
      this.vi[v + V.Period] = this.vi[v + V.PortaTarget];
    }

    if (this.quirks.bits[Quirk.ModTempoSecondTick] !== 0 && !this.score.profile.vBlank
      && this.gi[G.Speed] === 1 && command === TrackerEffect.Tempo) {
      this.gi[G.Tempo] = Math.max(1, param) * 10000;
    }
  }

  // Whether the cell of a channel has a tone portamento, in one column or the other.
  rowGlides(v) { return this.vi[v + V.RowVolCmd] === VolumeCommand.TonePortamento
    || (this.vi[v + V.RowCmd] === TrackerEffect.TonePortamento || this.vi[v + V.RowCmd] === TrackerEffect.TonePortamentoVolumeSlide); }

  // Finds the pattern of the order, past skipped orders and the end of the list. False: there is nothing to play.
  findPattern() {
    let orders = this.score.orders;
    let order = this.gi[G.Order];
    let again = false;
    for (let steps = 0; steps <= orders.length * 2 + 2; steps++) {
      if (order >= orders.length || orders[order] === TrackerSequenceK.End) {
        if (again || orders.length === 0) break;
        again = true;
        this.songOver = true;
        order = this.restartAfter(order);
        this.gi[G.Turned] = 1;
        continue;
      }

      let pattern = orders[order];
      if (pattern === TrackerSequenceK.Skip || this.score.rowsOf(pattern) === 0) {
        order++;
        continue;
      }

      this.gi[G.Order] = order;
      this.gi[G.Pattern] = pattern;
      if (this.gi[G.Row] >= this.score.rowsOf(pattern)) this.gi[G.Row] = 0;
      return true;
    }

    this.gi[G.Ended] = 1;
    return false;
  }

  // Where the song goes after this row: loops, jumps and breaks of all channels together.
  navigate() {
    let loop = this.gi[G.LoopTarget] >= 0, jump = this.gi[G.JumpOrder] >= 0, wrap = this.gi[G.BreakRow] >= 0;
    let both = this.quirks.bits[Quirk.Ft2PatternLoopWithJumps] !== 0
      || (jump && (this.quirks.bits[Quirk.ItPatternLoopWithJumps] !== 0 || this.quirks.bits[Quirk.ItPatternLoopWithJumpsOld] !== 0));
    if ((!jump && !wrap) || (loop && !both)) {
      if (loop) this.loopBack();
      return;
    }

    let order = jump ? this.gi[G.JumpOrder] : this.gi[G.Order] + 1, goal = order;
    if (order >= this.score.orders.length) {
      // one past the end of the list and beyond: this is a jump, not an end, so it goes to the restart place
      order = this.score.orders.length + 1;
      goal = this.restartAfter(order);
    }

    if (goal !== this.gi[G.Order] && !(this.quirks.bits[Quirk.ItPatternLoopBreak] !== 0)
      && !(this.quirks.bits[Quirk.Ft2PatternLoopWithJumps] !== 0) && !this.score.isMod) {
      for (let c = 0; c < this.score.channels; c++) this.vi[c * V.Size + V.LoopCount] = 0;
    }

    this.gi[G.NextOrder] = order;
    this.gi[G.NextRow] = wrap ? this.gi[G.BreakRow] : 0;
    this.gi[G.Turned] = 1;
    this.gi[G.Broken] = 1;
  }

  loopBack() {
    this.gi[G.NextOrder] = this.gi[G.Order];
    this.gi[G.NextRow] = this.gi[G.LoopTarget];
    this.gi[G.Turned] = this.gi[G.LoopTarget] === 0 ? 1 : 0;

    // FT2 and ProTracker skip the first row of the loop when the row was delayed; IT and ST3 do not
    if (this.gi[G.RowDelay] !== 0 && !this.score.isS3m && !(this.score.isIt
      && !this.score.isMptm && this.quirks.bits[Quirk.ItPatternLoopWithJumps] !== 0)) this.gi[G.NextRow]++;
    if (this.gi[G.LoopTarget] < this.score.rowsOf(this.gi[G.Pattern])) return;
    this.gi[G.NextOrder]++;
    this.gi[G.NextRow] = 0;
    this.gi[G.Turned] = 1;
  }

  // E6x and SBx.
  patternLoop(c, count) {
    let home = this.score.isS3m || this.quirks.bits[Quirk.St3OneLoopState] !== 0 ? 0 : c, v = home * V.Size;
    if (count === 0) {
      this.vi[v + V.LoopRow] = this.gi[G.Row];
      return;
    }

    if (this.vi[v + V.LoopCount] !== 0) {
      this.vi[v + V.LoopCount]--;
      if (this.vi[v + V.LoopCount] === 0) {
        if (this.quirks.bits[Quirk.ItLoopTarget] !== 0 || this.score.isS3m) this.vi[v + V.LoopRow] = this.gi[G.Row] + 1;
        return;
      }
    } else {
      if (!(this.quirks.bits[Quirk.ItFt2PatternLoop] !== 0) && !this.score.isMod && !this.score.isS3m) {
        for (let other = 0; other < this.score.channels; other++) {
          if (this.vi[other * V.Size + V.LoopCount] !== 0) return;
        }
      }

      this.vi[v + V.LoopCount] = count;
    }

    this.gi[G.LoopStart] = this.vi[v + V.LoopRow];
    this.gi[G.LoopTarget] = this.vi[v + V.LoopRow];

    // FT2: a loop takes the place of a break on its left
    if (this.gi[G.BreakRow] >= 0 && this.quirks.bits[Quirk.Ft2PatternLoopWithJumps] !== 0) this.gi[G.BreakRow] = this.vi[v + V.LoopRow];
    // IT: a loop is stronger than a jump on its left, and a jump on its right is stronger than the loop
    if (this.quirks.bits[Quirk.ItPatternLoopWithJumps] !== 0) this.gi[G.JumpOrder] = -1;
  }

  // A parameter with the extension rows below its cell: the value, and the number of rows in the high part.
  extended(c, param, most) {
    let value = param;
    let rows = 0;
    if (c < this.score.channels && this.gi[G.Pattern] >= 0 && this.options.playPatterns) {
      let pattern = this.score.module.patterns[this.gi[G.Pattern]];
      let xmTempo = this.score.isXm && this.vi[c * V.Size + V.RowCmd] === TrackerEffect.Tempo;
      for (let row = this.gi[G.Row] + 1; rows < most && row < pattern.rows && c < pattern.channels; row++) {
        let cell = pattern.cells[row * pattern.channels + c];
        if (cell.effect !== TrackerEffect.ParameterExtension) break;
        if (xmTempo && value >= 32 && value < 256) value -= 32;
        value = value * 256 + (cell.param & 255);
        rows++;
      }
    }

    return value + rows * 1099511627776;
  }

  setSpeed(speed) {
    if (speed > 0) this.gi[G.Speed] = speed;
    else if (this.score.isXm) this.gi[G.Speed] = 65535;
    else if (this.score.isPt) this.gi[G.Stopped] = 1;
    if (speed === 0 && this.score.isXm) this.gi[G.Stopped] = 1;
  }

  setTempo(tempo) {
    let clamp = this.quirks.bits[Quirk.TempoClamp] !== 0;
    let low = this.score.isMod || this.score.isXm ? 1 : 32, high = clamp ? 255 : this.score.isIt && !this.score.isMptm ? 512 : 1000;
    if (tempo >= low) {
      if (this.first === (this.quirks.bits[Quirk.ModTempoSecondTick] !== 0)) return;
      this.gi[G.Tempo] = Math.min(tempo, high) * 10000;
    } else if (!this.first) {
      let step = (tempo & 15) * 10000;
      let next = (tempo & 0xF0) === 0x10 ? this.gi[G.Tempo] + step : this.gi[G.Tempo] - step;
      this.gi[G.Tempo] = Math.min(high * 10000, Math.max(this.score.isS3m ? 330000 : 320000, next));
    }
  }

  jumpTo(c, param) {
    let value = this.extended(c, param, 1) % 1099511627776;
    this.gi[G.JumpOrder] = Math.min(value, 65535);
    this.gi[G.LoopStart] = 0;
    if (this.gi[G.BreakRow] >= 0 && (this.score.isXm || this.quirks.bits[Quirk.ModBreakCancel] !== 0)) this.gi[G.BreakRow] = 0;
  }

  breakTo(c, param) {
    if (this.score.isS3m && (param >> 4) * 10 + (param & 15) >= 64) return;
    this.gi[G.LoopStart] = 0;
    if (this.score.isIt) {
      this.gi[G.BreakRow] = Math.min(this.extended(c, param, 1) % 1099511627776, 65535);
      return;
    }

    let row = (param >> 4) * 10 + (param & 15);
    this.gi[G.BreakRow] = row >= 64 && !this.score.isXm ? 0 : row;
  }

  runMacros(c) {
    let v = c * V.Size, command = this.vi[v + V.RowCmd], param = this.vi[v + V.RowParam];
    let smooth = command === TrackerEffect.MacroSmooth;
    if (c >= this.score.spare || (!smooth && (command !== TrackerEffect.Macro || !this.opens))) return;
    let macro = param < 128 ? this.score.macros[this.vi[v + V.Macro] & 15] : this.score.macros[param - 112];
    this.fill(c, macro, param, smooth);
    let at = 0, running = 0;
    while (at < this.filled) {
      let status = this.message[at], length = 0;
      if (status === 0xF0) {
        let inner = this.filled - at >= 4 && (this.message[at + 1] === 0xF0 || this.message[at + 1] === 0xF1);
        if (inner) length = 4;
        else {
          let end = at + 1;
          while (end < this.filled && this.message[end] !== 0xF7) end++;
          if (end === this.filled) this.message[this.filled++] = 0xF7;
          length = end - at + 1;
        }

        if (inner) {
          this.runInside(c, this.message[at + 1] === 0xF1, this.message[at + 2], this.message[at + 3], smooth);
        } else this.plugins?.raw(this.slotOf(c), this.vi[v + V.PlugChannel], this.message, at, length);
      } else if (status < 128) {
        if (running === 0 || at === 0) {
          at++;
          continue;
        }

        at--;
        this.message[at] = running;
        continue;
      } else {
        length = Math.min(macroLengthOf(status), this.filled - at);
        if (status < 0xF0) running = status;
        if (status === 0xFA || status === 0xFC || status === 0xFF) this.openAllFilters();
        this.plugins?.raw(this.slotOf(c), this.vi[v + V.PlugChannel], this.message, at, length);
      }

      at += length;
    }
  }

  // MIDI start, stop and reset open the filter of every channel.
  openAllFilters() {
    for (let c = 0; c < this.score.spare; c++) {
      this.vi[c * V.Size + V.Cutoff] = 127;
      this.vi[c * V.Size + V.Resonance] = 0;
    }
  }

  put(value) {
    if (this.half) this.filled++;
    this.half = false;
    if (this.filled < Macro.MostBytes) this.message[this.filled++] = value & 255;
  }

  // The value of z in a message for outside, which a smooth macro moves over the row; a message for the inside moves by itself.
  smooth(v, param, before) {
    let inner = this.filled >= 3 && this.message[this.filled - 3] === 0xF0 && this.message[this.filled - 2] >= 0xF0;
    return inner || before === 0 ? param : (this.onTheWay(before - 1, param, true) | 0);
  }

  fill(c, macro, param, smooth) {
    let v = c * V.Size, before = this.vi[v + V.MacroValue], after = 0;
    this.filled = 0;
    this.half = false;
    let source = this.score.instruments[this.vi[v + V.Instr]].source;
    for (const code of macro) {
      if (code < 16 || code === 'c'.charCodeAt(0)) {
        let digit = code < 16 ? code : Math.max(0, Engine.midiChannelOf(c, source) - 1) & 15;
        if (this.filled >= Macro.MostBytes) return;
        if (this.half) this.message[this.filled] = this.message[this.filled] * 16 + digit;
        else this.message[this.filled] = digit;
        if (this.half) this.filled++;
        this.half = !this.half;
        continue;
      }

      switch (String.fromCharCode(code)) {
        case 'n':
          this.put(Math.max(0, this.vi[v + V.LastNote] - 1));
          break;
        case 'v':
          this.put(this.loudnessByte(v, this.vi[v + V.Volume] / 256.0));
          break;
        case 'u':
          this.put(Math.min(127, Math.max(1, ((this.vd[c * W.Size + W.Level] * 128) | 0))));
          break;
        case 'x':
          this.put(Math.min(127, Math.trunc(this.vi[v + V.Pan] / 2)));
          break;
        case 'y':
          this.put(Math.min(127, Math.trunc(this.vi[v + V.RealPan] / 2)));
          break;
        case 'a':
          this.put(source.midiBank > 0 ? (source.midiBank - 1) >> 7 & 127 : 0);
          break;
        case 'b':
          this.put(source.midiBank > 0 ? (source.midiBank - 1) & 127 : 0);
          break;
        case 'o':
          this.put(this.vi[v + V.Offset] >> 8);
          break;
        case 'p':
          this.put(source.midiProgram > 0 ? source.midiProgram - 1 & 127 : 0);
          break;
        case 'h':
          this.put(c & 127);
          break;
        case 'm':
          this.put(this.vi[v + V.Backward]);
          break;
        case 'z':
          let value = smooth ? this.smooth(v, param, before) : param;
          if (after === 0 || value !== param) after = value < 128 ? value + 1 : after;
          this.put(value);
          break;
        case 's':
          this.putChecksum();
          break;
      }
    }

    if (this.half) this.filled++;
    this.half = false;

    // the memory is one more than the value, so that 0 is none
    if (after !== 0) this.vi[v + V.MacroValue] = after;
  }

  loudnessByte(v, volume) {
    if (this.quirks.bits[Quirk.ItSwing] !== 0 || this.quirks.bits[Quirk.MptOldSwingBehaviour] !== 0) volume = Math.max(0.0,
      volume + this.vi[v + V.VolSwing] / 256.0);
    let all = volume * (this.vi[v + V.InstVolume] / 8192.0) * (this.vi[v + V.ChanVolume] / 64.0) * (this.gi[G.GlobalVolume] / 256.0);
    return Math.min(127, Math.max(1, ((all * 128) | 0)));
  }

  // The checksum of a Roland message: over what follows its first five bytes, or six when the number of its model starts with 0.
  putChecksum() {
    if (this.half) this.filled++;
    this.half = false;
    let start = this.filled - 1;
    while (start > 0 && this.message[start] !== 0xF0) start--;
    if (start < 0 || this.filled - start < 3 || this.message[start] !== 0xF0) return;
    let sum = 0, head = this.message[start + 3] !== 0 ? 5 : 6;
    if (this.filled - start < head) return;
    for (let i = start + head; i < this.filled; i++) sum += this.message[i];
    this.put(-sum & 127);
  }

  // The value on the way to a goal that a smooth macro reaches at the end of its row.
  onTheWay(now, goal, smooth) {
    let left = this.ticksOnRow - this.tick;
    return smooth && left > 1 ? now + (goal - now) / left : goal;
  }

  // The messages F0 F0 and F0 F1, which mean something inside the tracker.
  runInside(c, wide, code, value, smooth) {
    let v = c * V.Size, w = c * W.Size;
    if (value > 127) return;
    if (wide || code >= 128) {
      let slot = this.slotOf(c), parameter = wide ? 128 + code : code & 127;
      if (this.plugins === null || slot === 0) return;
      let goal = value / 127.0, now = this.plugins.get(slot, parameter);
      this.plugins.set(slot, parameter, this.onTheWay(now < 0 ? goal : now, goal, smooth));
      return;
    }

    switch (code) {
      case 0:
        this.vi[v + V.Cutoff] = (Math.floor(this.onTheWay(this.vi[v + V.Cutoff], value, smooth) + 0.5) | 0);
        this.vi[v + V.KeepCutoff] = 0;
        let open = this.setFilter(v, w, 256, this.vi[v + V.Filter] === 0);
        if (open >= 0 && this.vi[v + V.Opl] !== 0) this.opl?.modulation(c, Math.trunc(open / 4));
        break;
      case 1:
        this.vi[v + V.Resonance] = (Math.floor(this.onTheWay(this.vi[v + V.Resonance], value, smooth) + 0.5) | 0);
        this.vi[v + V.KeepResonance] = 0;
        this.setFilter(v, w, 256, this.vi[v + V.Filter] === 0);
        break;
      case 2:
        if (value >= 32) break;
        this.vi[v + V.HighPass] = value >> 4;
        this.setFilter(v, w, 256, this.vi[v + V.Filter] === 0);
        break;
      case 3:
        if (this.plugins !== null && this.slotOf(c) !== 0) {
          this.plugins.setDry(this.slotOf(c), this.onTheWay(this.plugins.dryOf(this.slotOf(c)), (127 - value) / 127.0, smooth));
        }
        break;
    }
  }

  // What the whole mix has, so many frames before the end of the glide.
  masterAt(left) {
    let goal = this.gi[G.MasterGoal] < 0 ? this.gi[G.MasterFrom] : this.gi[G.MasterGoal];
    return left <= 0 ? goal : goal - (goal - this.gi[G.MasterFrom]) * left / this.gi[G.MasterFrames];
  }

  // Aims the glide at the global volume of this tick. The first one is there at once.
  aimMaster() {
    let goal = this.score.byMaster ? this.gi[G.GlobalVolume] * 4096 : Engine.whole, was = this.gi[G.MasterGoal];
    if (goal === was) return;
    let now = (Math.floor(this.masterAt(this.gi[G.MasterLeft]) + 0.5) | 0), ramp = goal > was ? this.score.masterUp : this.score.masterDown,
      frames = was < 0 ? 0 : ramp;
    if (frames > 0 && this.score.profile.mix === MixLaw.Rc2) {
      // this law takes far longer, so that a step never clicks
      let most = Math.max(50, Math.trunc(10000 / (ramp + 1))), way = Math.abs(goal - now);
      while (Math.trunc(way / frames) > most) frames += ramp;
    }

    this.gi[G.MasterFrom] = frames > 0 ? now : goal;
    this.gi[G.MasterGoal] = goal;
    this.gi[G.MasterLeft] = frames;
    this.gi[G.MasterFrames] = frames;
  }

  // The factor of the whole mix over the next frames; the glide itself moves with MoveMaster.
  fillMaster(curve, at, frames) {
    let left = this.gi[G.MasterLeft];
    for (let i = 0; i < frames; i++) curve[at + i] = this.masterAt(left - 1 - i) / Engine.whole;
  }

  // Goes on with the glide.
  moveMaster(frames) { this.gi[G.MasterLeft] = Math.max(0, this.gi[G.MasterLeft] - frames); }

  // Gives a voice another instrument or sample, as far as its program does that at this place.
  changeInstrument(c, instr, porta, setVolume, resetEnvelopes) {
    let v = c * V.Size, note = this.vi[v + V.NewNote], cell = this.vi[v + V.RowNote];
    if (note === 0 && this.quirks.bits[Quirk.ItInstrWithoutNoteCut] !== 0) return;
    let ins = this.score.byInstruments && instr < this.score.instruments.length ? instr : 0;
    let sample = this.score.byInstruments ? 0 : instr < this.score.samples.length ? instr : 0;
    let mine = this.score.instruments[ins];
    if (ins !== 0 && Engine.isNote(note)) {
      let mapped = this.score.sampleOf(ins, note);
      if (mapped === 0 && this.quirks.bits[Quirk.ItEmptyMap] !== 0 && !mine.midi) {
        this.vi[v + V.Instr] = ins;
        return;
      }

      if (!Engine.isNote(this.score.noteOf(ins, note))) return;
      sample = mapped;
    } else if (this.score.byInstruments) {
      if (note !== 0 && !Engine.isNote(note)) return;
      if (this.quirks.bits[Quirk.ItEmptyMap] !== 0 && !mine.midi) {
        this.vi[v + V.Instr] = 0;
        this.vi[v + V.Swap] = 0;
        this.vi[v + V.NewInstr] = 0;
        return;
      }

      sample = 0;
    }

    let oldSample = this.vi[v + V.Sample], oldInstr = this.vi[v + V.Instr];
    let newIns = ins !== oldInstr, newSample = !this.score.noSample(oldSample) && sample !== oldSample, tuned = this.score.tuningOf(ins) !== null;
    let compatible = this.score.profile.compatibleGxx, onlyVolume = false;
    if (!porta || newIns || newSample) this.vi[v + V.Finetune] = 0x8000;
    if (porta && tuned && !newIns && newSample) return;
    if (newSample && porta) {
      if (this.quirks.bits[Quirk.ItPortaInstrument] !== 0 && compatible && this.steps(v)) sample = oldSample;
      if ((!newIns && this.score.isXm && ins !== 0) || (this.score.isMod
        && this.steps(v)) || (this.quirks.bits[Quirk.St3PortaSample] !== 0 && this.steps(v))) onlyVolume = true;
      if (this.quirks.bits[Quirk.ItFilterResetPorta] !== 0 && !this.score.byInstruments) this.vi[v + V.FilterFresh] = 1;
    }

    if (this.score.byInstruments && !newIns && newSample && this.quirks.bits[Quirk.ItMultisampleNumber] !== 0
      && !Engine.isNote(cell) && this.plays(v)) onlyVolume = true;
    if (!this.steps(v) && this.score.isIt && !mine.midi) newIns = true;
    if ((newIns || newSample) && porta && this.quirks.bits[Quirk.Ft2PortaIgnoreInstr] !== 0 && (oldInstr !== 0 || oldSample !== 0)) {
      ins = oldInstr;
      sample = oldSample;
      mine = this.score.instruments[ins];
      newIns = false;
    } else this.vi[v + V.Instr] = ins;

    let sound = this.score.samples[sample];
    if (setVolume && (!(this.score.isMod || this.score.isS3m) || sound.hasSound || mine.midi)) {
      this.vi[v + V.Volume] = !this.score.noSample(sample) ? sound.source.volume * 4 : mine.midi ? mine.source.globalVolume * 2 : 0;
    }

    if (onlyVolume) {
      if (!newSample || this.score.noSample(sample)) return;
      if (this.quirks.bits[Quirk.ModSampleSwap] !== 0) this.vi[v + V.Fine] = sound.source.finetune;
      else if (this.score.isS3m && sound.hasSound) this.vi[v + V.C5] = sound.source.c5Rate;
      return;
    }

    let level = this.vi[v + V.InstVolume];
    this.vi[v + V.Swap] = 0;
    this.vi[v + V.NewInstr] = 0;
    if (ins !== 0 && ((!(this.quirks.bits[Quirk.ItNnaReset] !== 0)
      && sample !== 0) || mine.midi || newIns)) this.vi[v + V.Nna] = mine.source.nna;
    this.vi[v + V.InstVolume] = sound.source.globalVolume * (ins !== 0 ? mine.source.globalVolume : 128);
    if ((setVolume || !this.score.isXm) && !(this.quirks.bits[Quirk.ItPanningReset] !== 0)) this.panOfInstrument(v, ins, sample);
    if (resetEnvelopes) this.restartEnvelopes(c, ins, porta, newIns, instr);
    if (this.score.noSample(sample) && (ins === 0 || !mine.midi)) {
      this.vi[v + V.Sample] = 0;
      this.vi[v + V.InstVolume] = 0;
      // OpenMPT forgets the sound here and its length a tick later, so the envelopes go on for one more tick, and a carried one with them
      if (!this.score.isIt || !this.score.byInstruments) this.vi[v + V.Length] = 0;
      return;
    }

    let wasOff = this.vi[v + V.KeyOff] !== 0;
    if (porta && !this.score.noSample(sample) && sample === oldSample) {
      if (newIns && ins !== 0 && this.quirks.bits[Quirk.ItNoSustainOnPorta] !== 0) this.pressKey(v);
      if ((this.score.isS3m || this.score.isIt) && this.vi[v + V.Length] !== 0) return;
      if (!this.score.isXm || !(this.quirks.bits[Quirk.KeepOffOnPorta] !== 0) || this.vi[v + V.RowInstr] !== 0) this.pressKey(v);
    } else {
      this.pressKey(v);
      let keepsWay = (this.quirks.bits[Quirk.ItPingpongKeep] !== 0 || !this.score.isIt) && sample === oldSample && !newIns;
      if (!keepsWay) this.vi[v + V.Backward] = 0;
      if (ins !== 0) this.takeEnvelopes(v, mine);
      if (ins !== 0) this.takeFilter(v, mine.source);
    }

    if (this.score.noSample(sample)) {
      this.vi[v + V.Sample] = 0;
      this.vi[v + V.Length] = 0;
      return;
    }

    if (porta && this.vi[v + V.Length] === 0 && (this.quirks.bits[Quirk.Ft2PortaNoNote] !== 0
      || this.quirks.bits[Quirk.ItPortaNoNote] !== 0)) {
      // its sound is over, so nothing is left that could glide to silence (Sndmix.cpp 2534 and 2656-2659 of OpenMPT)
      this.standStill(c);
      this.vd[c * W.Size + W.GainL] = 0;
      this.vd[c * W.Size + W.GainR] = 0;
    }

    if (cell === TrackerNote.Off && this.quirks.bits[Quirk.ItOffInstrOldFx] !== 0 && this.score.profile.oldEffects && newSample) {
      // the sample before goes on, with the envelopes of the new instrument
      this.vi[v + V.InstVolume] = level;
      this.vi[v + V.Volume] = sound.source.volume * 4;
      this.setOwnPan(v, sound.source.pan ?? -1);
      return;
    }

    this.vi[v + V.Sample] = sample;
    this.vi[v + V.Opl] = sound.isOpl ? 1 : 0;
    if (sound.isOpl) this.patchOpl(c, sound);
    if (this.quirks.bits[Quirk.ItWaves] !== 0) {
      this.vi[v + V.AutoDepth] = 0;
      this.vi[v + V.AutoPos] = 0;
    }

    if (tuned) {
      this.vi[v + V.C5] = sound.source.c5Rate;
      this.vi[v + V.Fine] = 0;
    } else if (!porta || newSample || this.score.noSample(oldSample) || !(this.score.isMod || this.score.isXm)) {
      this.vi[v + V.C5] = sound.source.c5Rate;
      this.vi[v + V.Fine] = sound.source.finetune;
    }

    this.vi[v + V.Transpose] = this.score.isXm || this.score.isMod ? sound.source.relativeNote : 0;
    if (!(this.quirks.bits[Quirk.Ft2KeepPortaTarget] !== 0) && !this.score.isMod) this.vi[v + V.PortaTarget] = 0;
    this.vi[v + V.TuneSteps] = 0;
    let held = !(this.quirks.bits[Quirk.ItNoSustainOnPorta] !== 0) || !porta || (ins !== 0 && !wasOff);
    this.takeLoops(v, sound, held);
    if (this.score.isIt && (this.vi[v + V.Pos] < 0 || this.vi[v + V.Pos] >= this.vi[v + V.Length])) this.goTo(v, 0);
  }

  pressKey(v) {
    this.vi[v + V.KeyOff] = 0;
    this.vi[v + V.Fading] = 0;
  }

  standStill(c) {
    this.vi[c * V.Size + V.Inc] = 0;
    this.vd[c * W.Size + W.IncFrac] = 0;
  }

  goTo(v, frame) {
    this.vi[v + V.Pos] = frame;
    this.vd[Math.trunc(v / V.Size) * W.Size + W.Frac] = 0;
    this.vi[v + V.Wrapped] = 0;
  }

  // The frames of a sample. One of the FM chip has 4 of silence (ModSample::SetAdlib, ModSample.cpp 664 of OpenMPT).
  static framesOf(sound) { return sound.isOpl && sound.length === 0 ? 4 : sound.length; }

  // Length and loop of a sample: the loop of the held key when it has one and the key is down.
  takeLoops(v, sound, held) {
    this.vi[v + V.Length] = Engine.framesOf(sound);
    this.vi[v + V.Held] = 0;
    this.vi[v + V.Loop] = 0;
    this.vi[v + V.PingPong] = 0;
    this.vi[v + V.LoopStart] = 0;
    this.vi[v + V.LoopEnd] = 0;
    if (held && sound.holdEnd > 0) {
      this.vi[v + V.Held] = 1;
      this.vi[v + V.Loop] = 1;
      this.vi[v + V.LoopStart] = sound.holdStart;
      this.vi[v + V.LoopEnd] = sound.holdEnd;
      this.vi[v + V.PingPong] = sound.holdPingPong ? 1 : 0;
    } else if (sound.loopEnd > 0) {
      this.vi[v + V.Loop] = 1;
      this.vi[v + V.LoopStart] = sound.loopStart;
      this.vi[v + V.LoopEnd] = sound.loopEnd;
      this.vi[v + V.PingPong] = sound.pingPong ? 1 : 0;
    }

    if (this.playsOnceFirst(v, sound)) return;
    if (this.vi[v + V.Loop] !== 0) this.vi[v + V.Length] = this.vi[v + V.LoopEnd];
  }

  // Gives a voice the loops of a sample that takes over at the end of the one before.
  takeSample(v, sound) {
    this.takeLoops(v, sound, true);
    this.vi[v + V.Backward] = 0;
  }

  // ProTracker plays the whole sample before a loop that starts at 0.
  playsOnceFirst(v, sound) {
    if (this.vi[v + V.Loop] === 0 || this.vi[v + V.LoopStart] !== 0
      || this.vi[v + V.Held] !== 0 || this.vi[v + V.LoopEnd] >= sound.length) return false;
    if (!sound.oneShot && !(this.quirks.bits[Quirk.ModOneShotLoops] !== 0)) return false;
    this.vi[v + V.LoopEnd] = sound.length;
    return true;
  }

  takeEnvelopes(v, mine) {
    this.vi[v + V.VolOn] = mine.volume.on ? 1 : 0;
    this.vi[v + V.PanOn] = mine.pan.on ? 1 : 0;
    this.vi[v + V.PitchOn] = mine.pitch.on ? 1 : 0;
    this.vi[v + V.PitchFilter] = mine.pitch.isFilter ? 1 : 0;
    if (mine.pitch.on && mine.pitch.isFilter && !(this.quirks.bits[Quirk.ItFilter] !== 0)
      && this.vi[v + V.Cutoff] === 0) this.vi[v + V.Cutoff] = 127;
  }

  takeFilter(v, source) {
    if (source.cutoff !== null) this.vi[v + V.Cutoff] = source.cutoff;
    if (source.resonance !== null) this.vi[v + V.Resonance] = source.resonance;
  }

  restartEnvelopes(c, ins, porta, newIns, instr) {
    let v = c * V.Size;
    let compatible = this.score.profile.compatibleGxx, off = this.vi[v + V.KeyOff] !== 0, fading = this.vi[v + V.Fading] !== 0,
      gone = this.vi[v + V.Fade] === 0;
    let reset = false, all = false;
    if (this.quirks.bits[Quirk.ItEnvelopeReset] !== 0) {
      reset = this.vi[v + V.Length] === 0 || (instr !== 0 && porta
        && compatible) || (instr !== 0 && !porta && (fading || off) && this.score.profile.oldEffects);
      all = gone || newIns || (this.quirks.bits[Quirk.ItCarryAfterOff] !== 0 ? !Engine.isNote(this.vi[v + V.RowNote]) : off);
    } else {
      reset = !porta || !this.score.isIt || compatible || this.vi[v + V.Length] === 0 || (fading && gone);
      all = !this.score.isIt || newIns || ins === 0 || off || fading;
    }

    if (reset) {
      this.vi[v + V.Quick] = 1;
      if (ins !== 0) {
        let mine = this.score.instruments[ins];
        if (all) this.resetEnvelopes(v);
        else this.resetWithoutCarry(v, mine);

        // IT looks here at the voice that it moved last, which can be an older note or that of another channel
        if (!all && this.quirks.bits[Quirk.ItCarryCompatGxx] !== 0 && porta && compatible) this.copyCarried(v, this.gi[G.LastMoved],
          mine);
      }

      if (this.quirks.bits[Quirk.ItWaves] !== 0) return;
      this.vi[v + V.AutoDepth] = 0;
      this.vi[v + V.AutoPos] = 0;
    } else if (ins !== 0 && !this.score.instruments[ins].volume.on) {
      if (this.quirks.bits[Quirk.ItPortaInstrument] !== 0) this.resetVolumeEnvelope(v);
      else this.resetEnvelopes(v);
    }
  }

  copyCarried(v, last, mine) {
    let from = last * V.Size;
    if (mine.volume.carry) this.vi[v + V.VolPos] = last !== 0 ? this.vi[from + V.VolPos] : 0;
    if (mine.pan.carry) this.vi[v + V.PanPos] = last !== 0 ? this.vi[from + V.PanPos] : 0;
    if (mine.pitch.carry) this.vi[v + V.PitchPos] = last !== 0 ? this.vi[from + V.PitchPos] : 0;
  }

  resetVolumeEnvelope(v) {
    this.vi[v + V.VolPos] = 0;
    this.vi[v + V.VolRelease] = -1;
  }

  resetEnvelopes(v) {
    this.resetVolumeEnvelope(v);
    this.vi[v + V.PanPos] = 0;
    this.vi[v + V.PitchPos] = 0;
  }

  resetWithoutCarry(v, mine) {
    if (!mine.volume.carry) this.resetVolumeEnvelope(v);
    if (!mine.pan.carry) this.vi[v + V.PanPos] = 0;
    if (!mine.pitch.carry) this.vi[v + V.PitchPos] = 0;
  }

  // The pan that an instrument or its sample brings; the sample's goes first. It ends surround as well.
  panOfInstrument(v, ins, sample) {
    let pan = ins !== 0 ? this.score.instruments[ins].source.pan ?? -1 : -1;
    if (sample !== 0) pan = this.score.samples[sample].source.pan ?? pan;
    if (pan < 0) return;
    this.setOwnPan(v, pan);
    if (this.quirks.bits[Quirk.PanOverride] !== 0 && this.gi[G.SurroundAll] === 0) this.vi[v + V.Surround] = 0;
  }

  setOwnPan(v, pan) {
    if (pan < 0) return;
    if (this.quirks.bits[Quirk.ItDoNotOverrideChannelPan] !== 0) {
      this.vi[v + V.KeepPan] = this.vi[v + V.Pan] + 1;
      this.vi[v + V.KeepSurround] = this.vi[v + V.Surround];
    }

    this.vi[v + V.Pan] = pan;
  }

  // What the last instrument set on the channel goes back.
  takeBackPan(v) {
    if (this.vi[v + V.KeepPan] !== 0) {
      this.vi[v + V.Pan] = this.vi[v + V.KeepPan] - 1;
      if (this.vi[v + V.KeepSurround] !== 0) this.vi[v + V.Surround] = 1;
      this.vi[v + V.KeepPan] = 0;
    }

    if (this.vi[v + V.KeepCutoff] !== 0) this.vi[v + V.Cutoff] = this.vi[v + V.KeepCutoff] - 1;
    if (this.vi[v + V.KeepResonance] !== 0) this.vi[v + V.Resonance] = this.vi[v + V.KeepResonance] - 1;
    this.vi[v + V.KeepCutoff] = 0;
    this.vi[v + V.KeepResonance] = 0;
  }

  changeNote(c, written, glides, resetEnvelopes) {
    if (written === 0) return;
    let v = c * V.Size, ins = this.vi[v + V.Instr], instr = this.vi[v + V.RowInstr], sample = this.vi[v + V.Sample], note = written;
    let porta = glides;
    let mine = this.score.instruments[ins];
    if (ins !== 0 && Engine.isNote(note)) {
      let mapped = this.score.sampleOf(ins, note);
      if (mapped !== 0) sample = mapped;
      else if (this.quirks.bits[Quirk.ItEmptyMap] !== 0 && !mine.midi) return;
      note = this.score.noteOf(ins, note);
    }

    if (!Engine.isNote(note)) {
      this.endNote(c, note, porta);
      return;
    }

    let sound = this.score.samples[sample];
    let tuning = this.score.tuningOf(ins);
    if (tuning !== null) {
      // the steps to go; the voice stands at the new note, as many steps away from it
      let before = this.vi[v + V.Note];
      let goes = porta && before !== 0;
      this.vi[v + V.PortaTarget] = goes ? Engine.stepsBetween(tuning, before, note) - this.vi[v + V.TuneSteps] : 0;
      if (goes) this.vi[v + V.TuneSteps] = -this.vi[v + V.PortaTarget];
    }

    if (!porta) {
      if (this.score.isXm && sample !== 0) {
        this.vi[v + V.Transpose] = sound.source.relativeNote;
        this.vi[v + V.Fine] = sound.source.finetune;
      }

      if (sample !== 0 && this.quirks.bits[Quirk.ItMultisample] !== 0) this.vi[v + V.C5] = sound.source.c5Rate;
    } else if (!this.steps(v)) {
      if (this.quirks.bits[Quirk.Ft2PortaNoNote] !== 0 && (!mine.midi || this.quirks.bits[Quirk.PluginIgnoreTonePortamento] !== 0)) {
        this.vi[v + V.Period] = 0;
        return;
      }

      if (this.quirks.bits[Quirk.ItPortaNoNote] !== 0) porta = false;
    }

    if (this.score.isXm || this.score.isMod) note = Math.min(131, Math.max(12, note + this.vi[v + V.Transpose]));
    else note = Math.min(128, Math.max(1, note)); // what a keyboard gives can lie above the notes of a pattern (NOTE_MAX, modcommand.h of OpenMPT)
    this.vi[v + V.Note] = this.quirks.bits[Quirk.ItRealNote] !== 0 ? written : note;
    this.vi[v + V.PanNote] = written;
    if (!porta || this.score.isS3m || this.score.isIt) {
      this.vi[v + V.Swap] = 0;
      this.vi[v + V.NewInstr] = 0;
    }

    let period = this.periodOf(note, this.vi[v + V.Fine], this.vi[v + V.C5]);
    if (tuning !== null && sample !== 0) {
      period = Math.max(1, (Math.min(0x3FFFFFFF, this.vi[v + V.C5] * tuningRatiosOf(tuning, this.vi[v + V.Note] - 61, 0)) | 0));
    }

    this.vi[v + V.PanbrelloOffset] = 0;
    if (this.quirks.bits[Quirk.ItPanningReset] !== 0) this.panOfInstrument(v, ins, sample);
    if (this.quirks.bits[Quirk.ItPitchPan] !== 0 && ins !== 0 && mine.source.pitchPanSeparation !== 0) {
      if (this.vi[v + V.KeepPan] === 0) {
        this.vi[v + V.KeepPan] = this.vi[v + V.Pan] + 1;
        this.vi[v + V.KeepSurround] = 0;
      }

      this.vi[v + V.Pan] = Math.min(256, Math.max(0, this.vi[v
        + V.Pan] + Math.trunc((written - mine.source.pitchPanCenter) * mine.source.pitchPanSeparation / 2)));
    }

    if (resetEnvelopes && !porta) this.swingOf(v, ins, mine);
    if (this.score.noSample(sample) && !mine.midi) return;
    if (period !== 0) {
      if (!porta || this.vi[v + V.Period] === 0 || tuning !== null) this.vi[v + V.Period] = period;
      let keeps = this.quirks.bits[Quirk.Ft2KeepPortaTarget] !== 0
        || this.quirks.bits[Quirk.ItClearPortaTarget] !== 0 || this.score.isMod;
      if (tuning === null && (porta || !keeps)) {
        this.vi[v + V.PortaTarget] = period;
        this.vi[v + V.PortaReached] = 0;
      }

      if (!porta || (this.vi[v + V.Length] === 0 && !this.score.isS3m)) {
        this.startSample(c, sample, sound);
        // the silence that a MOD plays before its first number is no note
        if (sample !== 0 || !this.score.isMod) this.countStrike(v, written);
      }

      if (this.vi[v + V.Pos] >= this.vi[v + V.Length]) {
        // only the whole part (NoteChange, Snd_fx.cpp 2143 of OpenMPT)
        this.vi[v + V.Pos] = this.vi[v + V.LoopStart];
        this.vi[v + V.Wrapped] = 0;
      }
    } else porta = false;

    let compatible = this.score.profile.compatibleGxx;
    if (!porta || !this.score.isIt || (this.vi[v + V.Fading] !== 0 && this.vi[v + V.Fade] === 0) || (compatible && instr !== 0)) {
      if (this.score.isIt && this.vi[v + V.Fading] !== 0 && this.vi[v + V.Fade] === 0) {
        this.resetEnvelopes(v);
        if (!(this.quirks.bits[Quirk.ItWaves] !== 0)) {
          this.vi[v + V.AutoDepth] = 0;
          this.vi[v + V.AutoPos] = 0;
        }

        this.vi[v + V.Fading] = 0;
        this.vi[v + V.Fade] = Engine.fullFade;
      }

      if ((!porta || !compatible || instr !== 0) && (!this.score.isXm || instr !== 0)) {
        this.vi[v + V.Fading] = 0;
        this.vi[v + V.Fade] = Engine.fullFade;
      }
    }

    if (!(this.quirks.bits[Quirk.KeepOffOnPorta] !== 0) || !porta || (compatible && instr !== 0)) this.vi[v + V.KeyOff] = 0;
    if (!porta) this.beginVoice(c, resetEnvelopes);
  }

  // The next gains of a voice rise from nothing.
  fromSilence(c) {
    let v = c * V.Size, w = c * W.Size;
    this.vd[w + W.GainL] = 0;
    this.vd[w + W.GainR] = 0;
    this.vd[w + W.StepL] = 0;
    this.vd[w + W.StepR] = 0;
    this.vd[w + W.GoalL] = 0;
    this.vd[w + W.GoalR] = 0;
    this.vi[v + V.Ramp] = 0;
  }

  // What every struck note starts with.
  beginVoice(c, resetEnvelopes) {
    let v = c * V.Size;
    this.vi[v + V.FilterFresh] = 1;
    this.vi[v + V.Filter] = 0;
    this.vi[v + V.Quick] = 1;
    let counts = this.quirks.bits[Quirk.ItRetrigger] !== 0 || this.quirks.bits[Quirk.ItTremor] !== 0
      || this.quirks.bits[Quirk.Ft2Retrigger] !== 0 || this.quirks.bits[Quirk.Ft2Tremor] !== 0;
    if (!counts) {
      this.vi[v + V.RetrigCount] = 0;
      this.vi[v + V.TremorCount] = 0;
    }

    if (resetEnvelopes) {
      this.vi[v + V.AutoDepth] = 0;
      this.vi[v + V.AutoPos] = 0;
    }

    this.fromSilence(c);
    this.paula?.clear(c);
    if (this.vi[v + V.Opl] === 0) return;
    if (this.quirks.bits[Quirk.OplOffOnNote] !== 0) this.opl?.off(c);
    else if (this.quirks.bits[Quirk.OplStop0hz] !== 0) this.opl?.frequency(c, 0, true);
  }

  // Every struck note has a number, so that whoever follows notes can tell two of them apart.
  countStrike(v, written) {
    this.gi[G.Strikes]++;
    this.vi[v + V.Struck] = this.gi[G.Strikes];
    this.vi[v + V.Shift] = this.vi[v + V.Note] - written;
  }

  startSample(c, sample, sound) {
    let v = c * V.Size;
    this.vi[v + V.Sample] = sample;
    this.vi[v + V.Opl] = sound.isOpl ? 1 : 0;
    if (sound.isOpl) this.patchOpl(c, sound);
    this.vi[v + V.Backward] = 0;
    this.vi[v + V.Porta] = 0;
    this.goTo(v, 0);
    this.takeLoops(v, sound, true);
    let frames = Engine.framesOf(sound);
    if ((this.quirks.bits[Quirk.PtOffset] !== 0 || this.quirks.bits[Quirk.St3OffsetNoInstr] !== 0) && this.vi[v + V.RowInstr] === 0) {
      this.vi[v + V.Pos] = Math.min(this.vi[v + V.NoteOffset], Math.max(0, frames - 1));
    } else this.vi[v + V.NoteOffset] = 0;

    if (this.vi[v + V.VibratoWave] < 4) {
      this.vi[v + V.VibratoPos] = this.score.isIt && !(this.quirks.bits[Quirk.ItWaves] !== 0) && !this.score.profile.oldEffects ? 16 : 0;
    }

    if (!(this.quirks.bits[Quirk.ItWaves] !== 0) && this.vi[v + V.TremoloWave] < 4) this.vi[v + V.TremoloPos] = 0;
  }

  // The random part of volume, pan and filter that a note gets.
  swingOf(v, ins, mine) {
    this.vi[v + V.VolSwing] = 0;
    this.vi[v + V.PanSwing] = 0;
    this.vi[v + V.CutSwing] = 0;
    this.vi[v + V.ResSwing] = 0;
    if (ins === 0) return;
    let source = mine.source;
    if (this.quirks.bits[Quirk.ItNnaReset] !== 0) this.vi[v + V.Nna] = source.nna;
    this.resetWithoutCarry(v, mine);
    if (source.randomVolume !== 0) {
      let full = this.quirks.bits[Quirk.ItSwing] !== 0 ? Math.trunc(this.vi[v
        + V.InstVolume] / 128) : Math.trunc((this.vi[v + V.Volume] + 1) / 2);
      this.vi[v + V.VolSwing] = Math.trunc((Math.trunc(this.randomSwing() * source.randomVolume / 64) + 1) * full / 199);
    }

    if (source.randomPan !== 0) {
      this.vi[v + V.PanSwing] = Math.trunc(this.randomSwing() * source.randomPan * 4 / 128);
      if (!(this.quirks.bits[Quirk.ItSwing] !== 0) && this.vi[v + V.KeepPan] === 0) {
        this.vi[v + V.KeepPan] = this.vi[v + V.Pan] + 1;
        this.vi[v + V.KeepSurround] = 0;
      }
    }

    if (source.randomCutoff !== 0) {
      this.vi[v + V.CutSwing] = Math.trunc((Math.trunc(source.randomCutoff * (this.randomSwing()
        + 1) / 128) * this.vi[v + V.Cutoff] + 1) / 128);
      this.vi[v + V.KeepCutoff] = this.vi[v + V.Cutoff] + 1;
    }

    if (source.randomResonance === 0) return;
    this.vi[v + V.ResSwing] = Math.trunc((Math.trunc(source.randomResonance * (this.randomSwing()
      + 1) / 128) * this.vi[v + V.Resonance] + 1) / 128);
    this.vi[v + V.KeepResonance] = this.vi[v + V.Resonance] + 1;
  }

  // Key off, cut and fade in the note column.
  endNote(c, note, porta) {
    let v = c * V.Size;
    if (note === TrackerNote.Off || !this.score.isIt) {
      this.keyUp(c);
      if (!porta && this.quirks.bits[Quirk.ItOffInstrOldFx] !== 0
        && this.score.profile.oldEffects && this.vi[v + V.RowInstr] !== 0) this.pressKey(v);
    } else if (this.score.byInstruments) this.vi[v + V.Fading] = 1;

    // a note of the FM chip in an S3M is not cut: its key went up
    if (note === TrackerNote.Cut && !(this.score.isS3m && this.vi[v + V.Opl] !== 0)) {
      let sharp = this.quirks.bits[Quirk.ItInstrWithOff] !== 0;
      if (!this.score.isIt || (this.score.byInstruments && !sharp)) this.vi[v + V.Volume] = 0;
      this.stopVoice(v);
      if (sharp) this.standStill(c);
    }

    if (!(this.quirks.bits[Quirk.ItClearOldNoteAfterCut] !== 0)) return;
    this.vi[v + V.Note] = 0;
    this.vi[v + V.NewNote] = 0;
  }

  // The key goes up: the held loop ends, and a voice without an end of its own fades.
  keyUp(c) {
    let v = c * V.Size, ins = this.vi[v + V.Instr];
    let down = this.vi[v + V.KeyOff] === 0;
    this.vi[v + V.KeyOff] = 1;
    if (ins !== 0 && this.vi[v + V.VolOn] === 0) this.vi[v + V.Fading] = 1;
    if (this.vi[v + V.Length] === 0) return;
    if (down && this.vi[v + V.Held] !== 0 && this.vi[v + V.Sample] !== 0) {
      let sound = this.score.samples[this.vi[v + V.Sample]];
      this.takeLoops(v, sound, false);
      if (this.vi[v + V.PingPong] === 0) this.vi[v + V.Backward] = 0;
      let start = this.vi[v + V.LoopStart], end = this.vi[v + V.LoopEnd];
      if (this.vi[v + V.Loop] !== 0 && this.vi[v + V.Pos] > end) {
        // the part of a frame is lost (CSoundFile::KeyOff, Snd_fx.cpp of OpenMPT)
        this.vi[v + V.Pos] = start + (this.vi[v + V.Pos] - start) % (end - start);
        this.vd[c * W.Size + W.Frac] = 0;
        this.vi[v + V.Wrapped] = 1;
      }
    }

    if (ins === 0) return;
    let mine = this.score.instruments[ins];
    if ((mine.volume.loopEnd >= 0 || this.score.isXm) && mine.source.fadeout !== 0) this.vi[v + V.Fading] = 1;
    if (mine.volume.releaseTick < 0 || this.vi[v + V.VolRelease] >= 0) return;
    this.vi[v + V.VolRelease] = ((mine.volume.at(Math.max(0, this.vi[v + V.VolPos]), 4) * 4) | 0);
    this.vi[v + V.VolPos] = mine.volume.releaseTick;
  }

  // New note action and duplicate check: what the voices that a channel has do when its next note comes. A note that is cut, as in every
  // format but IT, ends in the background, so that it does not click.
  leaveOldNote(c, instr, note, cuts) {
    let v = c * V.Size, w = c * W.Size;
    if (!Engine.isNote(note) || c >= this.score.ear) return;
    let plugged = this.vi[v + V.PlugNote] !== 0;
    if (!this.score.isIt || !this.score.byInstruments || cuts) {
      if (plugged) this.plugOff(c);
      let quiet = this.vi[v + V.Opl] !== 0 ? this.vd[w + W.Level] === 0 : this.vd[w + W.GainL] === 0 && this.vd[w + W.GainR] === 0;
      if (this.vi[v + V.Length] === 0 || quiet) return;
      if (this.vi[v + V.Opl] !== 0) {
        this.opl?.cut(c);
        return;
      }

      let end = this.freeVoice(v);
      if (end < 0) return;
      this.moveAway(c, end);
      this.stopVoice(end * V.Size);
      this.stand(c);
      this.fromSilence(c);
      return;
    }

    let ins = instr !== 0 && instr < this.score.instruments.length ? instr : this.vi[v + V.Instr], sample = this.vi[v + V.Sample],
      mapped = note;
    if (ins !== 0) {
      // IT compares the notes as they are written
      if (!(this.quirks.bits[Quirk.ItDct] !== 0) || !(this.quirks.bits[Quirk.ItRealNote] !== 0)) mapped = this.score.noteOf(ins, note);
      let brought = this.score.sampleOf(ins, note);
      if (brought !== 0) sample = brought;
      else if (this.quirks.bits[Quirk.ItEmptyMap] !== 0 && !this.score.instruments[ins].midi) return;
    }

    this.checkDuplicate(c, ins, mapped, sample);
    for (let b = this.score.spare; b < this.score.voices; b++) {
      if (this.vi[b * V.Size + V.Owner] === c + 1) this.checkDuplicate(b, ins, mapped, sample);
    }

    this.gi[G.LastMoved] = 0;
    plugged = this.vi[v + V.PlugNote] !== 0;
    if (!this.steps(v) && !plugged) return;
    let spare = this.freeVoice(v);
    if (this.vi[v + V.Instr] === ins) this.gi[G.LastMoved] = Math.max(0, spare);

    // a note of a plugin that goes on moves away with its voice
    let moves = this.vi[v + V.Nna] === NewNoteAction.Continue && spare >= 0;
    if (plugged && !moves) this.plugOff(c);
    if (spare < 0) {
      this.lost++;
      return;
    }

    let t = spare * V.Size;
    let fm = this.vi[v + V.Opl] !== 0, nna = this.quirks.bits[Quirk.OplNna] !== 0;
    this.moveAway(c, spare);
    switch (this.vi[t + V.Nna]) {
      case NewNoteAction.Off:
        this.keyUp(spare);
        if (fm && nna) this.opl?.move(c, spare);
        if (fm) this.opl?.off(nna ? spare : c);
        break;
      case NewNoteAction.Cut:
        this.vi[t + V.Fade] = 0;
        this.vi[t + V.Fading] = 1;
        if (fm) this.opl?.cut(c);
        break;
      case NewNoteAction.Fade:
        this.vi[t + V.Fading] = 1;
        if (fm && nna) this.opl?.move(c, spare);
        else if (fm) this.opl?.off(c);
        break;
      default:
        if (fm) this.opl?.move(c, spare);
        break;
    }

    if (this.vi[t + V.Volume] === 0) this.stopVoice(t);
    this.stand(c);
  }

  // Gives the sound of a channel to a voice in the background, whose own one ends.
  moveAway(c, spare) {
    let v = c * V.Size, t = spare * V.Size;
    if (this.vi[t + V.PlugNote] !== 0) this.plugOff(spare);
    if (this.vi[t + V.Opl] !== 0) this.opl?.cut(spare);
    this.leaveRest(spare, 0);
    for (let i = 0; i < V.Size; i++) this.vi[t + i] = this.vi[v + i];
    for (let i = 0; i < W.Size; i++) this.vd[spare * W.Size + i] = this.vd[c * W.Size + i];
    this.paula?.move(c, spare);
    this.vd[c * W.Size + W.LastL] = 0;
    this.vd[c * W.Size + W.LastR] = 0;
    this.vi[t + V.Owner] = c + 1;
    this.vi[v + V.PlugNote] = 0;
    this.vi[v + V.PlugArp] = 0;
    // a voice keeps the cell that moved it away, and swings on with a Yxy that stands there (ProcessPanbrello, Sndmix.cpp 1409-1451 of OpenMPT)
    let swings = this.vi[v + V.RowCmd] === TrackerEffect.Panbrello;
    // both columns of an IT swing in every tick of the voice as well (ProcessVibrato after VOLCMD_VIBRATODEPTH, Sndmix.cpp 2405-2425 of OpenMPT)
    let row = this.vi[v + V.RowCmd], both = this.score.isIt && this.vi[v + V.RowVolCmd] === VolumeCommand.VibratoDepth
      && (row === TrackerEffect.Vibrato || row === TrackerEffect.FineVibrato || row === TrackerEffect.VibratoVolumeSlide);
    this.resetRow(t);
    this.clearCell(t);
    if (both) {
      this.vi[t + V.RowCmd] = row;
      this.vi[t + V.RowVolCmd] = VolumeCommand.VibratoDepth;
      this.vi[t + V.RowVol] = this.vi[v + V.RowVol];
      this.vi[t + V.Vibrato] = 1;
    }

    if (swings) this.vi[t + V.Panbrello] = 1;
    this.vi[t + V.Porta] = 0;
    this.vi[t + V.PanbrelloOffset] = 0;
    this.vi[t + V.Trigger] = 0;
    this.vi[t + V.Swap] = 0;
  }

  // The sound of a channel has gone. Its step stays: a voice that was moved away is not one that was cut, and its envelopes can be
  // carried.
  stand(c) {
    let v = c * V.Size;
    this.vi[v + V.Length] = 0;
    this.goTo(v, 0);
  }

  checkDuplicate(b, ins, note, sample) {
    let v = b * V.Size, old = this.vi[v + V.Instr];
    if (old === 0) return;
    let mine = this.score.instruments[old].source;
    let same = old === ins, hit = false;
    switch (mine.dct) {
      case DuplicateCheck.Note:
        hit = same && this.vi[v + V.Note] === note;
        break;
      case DuplicateCheck.Sample:
        hit = sample !== 0 && this.vi[v + V.Sample] === sample && (same || !(this.quirks.bits[Quirk.ItDct] !== 0));
        break;
      case DuplicateCheck.Instrument:
        hit = same;
        break;
      case DuplicateCheck.Plugin:
        hit = this.score.instruments[old].plugin !== 0 && this.score.instruments[old].plugin === this.score.instruments[ins].plugin;
        break;
    }

    if (!hit) return;
    if (this.vi[v + V.PlugNote] !== 0 && mine.dct !== DuplicateCheck.Sample) this.plugOff(b);
    let fm = this.vi[v + V.Opl] !== 0;
    switch (mine.dca) {
      case DuplicateAction.Cut:
        this.keyUp(b);
        this.vi[v + V.Volume] = 0;
        if (fm) this.opl?.cut(b);
        break;
      case DuplicateAction.Off:
        this.keyUp(b);
        if (fm) this.opl?.off(b);
        break;
      case DuplicateAction.Fade:
        this.vi[v + V.Fading] = 1;
        if (fm && !(this.quirks.bits[Quirk.OplNna] !== 0)) this.opl?.off(b);
        break;
    }

    if (this.vi[v + V.Volume] === 0) this.stopVoice(v);
  }

  // A voice in the background for an old note: a free one, or the softest that is softer than the note itself; -1 is none.
  freeVoice(from) {
    for (let b = this.score.spare; b < this.score.voices; b++) {
      let v = b * V.Size;
      if ((this.vi[v + V.Length] === 0 && this.vi[v + V.PlugNote] === 0) || this.vi[v + V.Owner] === 0) return b;
    }

    if (this.vi[from + V.Fade] === 0 && this.vi[from + V.Length] !== 0) return -1;
    let found = -1, position = 0;
    let least = this.loudnessOf(from);
    for (let b = this.score.spare; b < this.score.voices; b++) {
      let v = b * V.Size;
      if (this.vi[v + V.Fade] === 0 && this.vi[v + V.Length] !== 0) return b;
      let loud = this.loudnessOf(v);
      if (this.vi[v + V.Loop] !== 0) loud /= 2;

      // of two that are as loud the older one goes: the one that is further in its envelope, or has none
      let older = this.vi[v + V.VolPos] > position || this.vi[v + V.VolOn] === 0;
      if (loud > least || (loud === least && !older)) continue;
      found = b;
      least = loud;
      position = this.vi[v + V.VolPos];
    }

    return found;
  }

  loudnessOf(v) { return Math.floor(this.vd[Math.trunc(v / V.Size) * W.Size + W.Level] * 16384) * 512 + this.vi[v + V.Volume]; }

  // The period of a note from 1, with the fine tune and the rate of its sample.
  periodOf(written, fineTune, c5) {
    if (written < 1) return 0;
    let note = written - 1;
    if (!this.score.isMod && !this.score.isXm) {
      let octave = Math.trunc(note / 12);
      if (this.score.hertz) {
        let hertz = Math.floor(c5 * Tables.SlideUp[note % 12 * 16] * (1 << octave) / 2097152.0);
        return (Math.min(1073741823.0, Math.max(1.0, hertz)) | 0);
      }

      let base0 = Tables.S3mPeriods[note % 12] << 5;
      if (this.score.linear) return base0 >> octave;
      let rate = c5 < 1 ? 8363.0 : c5;
      return (Math.min(1073741823.0, Math.max(1.0, Math.floor(8363.0 * base0 / (rate * (1 << octave))))) | 0);
    }

    if (this.score.isXm) {
      if (note < 12) note = 12;
      note -= 12;
      let fine = this.quirks.bits[Quirk.Ft2FinetunePrecision] !== 0 ? fineTune & ~7 : fineTune;
      if (this.score.profile.pitch === PitchLaw.Ft2Linear) return Math.max(1, ((120 - note) << 6) - Math.trunc(fine / 2));
      let step = (note % 12) << 3, eighth = Math.trunc(fine / 16), part = Math.abs(fine) & 15;
      let one = Tables.XmPeriods[Math.min(103, Math.max(0, step + eighth + 8))];
      let next = fine < 0 ? eighth - 1 : eighth + 1;
      let two = Tables.XmPeriods[Math.min(103, Math.max(0, step + next + 8))];
      return ((one * (16 - part) + two * part) << 1) >> Math.trunc(note / 12);
    }

    if (fineTune !== 0 || note < 24 || note >= 24 + Tables.ModPeriods.length) {
      return (Tables.TunedPeriods[(fineTune & 15) * 12 + note % 12] << 5) >> Math.trunc(note / 12);
    }

    return Tables.ModPeriods[note - 24] << 2;
  }

  // The note whose period is nearest below, 1 to 128.
  noteFrom(period, fineTune, c5) {
    if (period === 0) return 0;
    let fine = this.quirks.bits[Quirk.Ft2Periods] !== 0 ? fineTune + 64 : fineTune;
    let low = 1, count = 128;
    while (count > 0) {
      let step = Math.trunc(count / 2), middle = low + step, there = this.periodOf(middle, fine, c5);
      if ((there > period && !this.score.hertz) || (there < period && this.score.hertz) || there === 0) {
        low = middle + 1;
        count -= step + 1;
      } else count = step;
    }

    return low;
  }

  // The pitch of a period in 1/16 Hz, a whole number; part is 1/256 of a period.
  frequencyOf(written, part, c5) {
    if (written < 1) return 0;
    let period = written;
    if (this.score.isXm) {
      let ft2 = this.quirks.bits[Quirk.Ft2Periods] !== 0;
      if (ft2) period &= 0xFFFF;
      if (this.score.profile.pitch === PitchLaw.Ft2Linear) {
        if (!ft2 && period > 29 * 768) return 0;
        // a period past the table makes a number without sign turn round (GetFreqFromPeriod)
        let octave = ft2 ? (14 - Math.trunc(((9216 + 767 - period) >>> 0) / 768)) & 0x1F : Math.trunc(period / 768) + 2;
        return Math.floor(Tables.XmLinear[period % 768] * 64.0 / Engine.powerOfTwo(octave));
      }

      return Math.floor(8363.0 * 1712 * 16 / Math.max(1, period));
    }

    if (this.score.isMod) return Math.floor(3546895.0 * 4 * 16 / period);
    // a period has 24 bits there, which in hertz is the highest pitch (GetFreqFromPeriod)
    let fine = Math.min(period, 0xFFFFFF) * 256.0 + part;
    if (this.score.hertz) return Math.floor(fine / 16);
    let top = this.score.linear ? c5 : 8363.0;
    return Math.min(Engine.mostFrequency, Math.floor(top * 1712 * 256 * 16 / fine));
  }

  static powerOfTwo(n) {
    let value = 1;
    for (let i = 0; i < n; i++) value *= 2;
    return value;
  }

  // Moves a period; amount above 0 is up in pitch. 0 comes back when the pitch left the range of the program and the voice stops.
  slidePeriod(period, amount, glides) {
    if (period === 0 || amount === 0) return period;
    let next = 0;
    if (this.score.linear && !this.score.isXm) {
      let size = Math.abs(amount);
      let rises = (amount > 0) === this.score.hertz;
      next = period;
      if (size < 16) {
        next = Engine.rounded(next, rises ? Tables.FineSlideUp[size] : Tables.FineSlideDown[size]);
      } else {
        for (let left = Math.trunc(size / 4); left > 0; left -= 255) {
          let part = Math.min(left, 255);
          next = Engine.rounded(next, rises ? Tables.SlideUp[part] : Tables.SlideDown[part]);
        }
      }

      if (next === period) next = rises ? period + 1 : Math.max(1, period - 1);
    } else if (this.score.hertz) {
      let under = 14317456.0 - amount * period;
      if (under <= 0) return glides ? 0x3FFFFFFF : 0;
      next = (Math.trunc(Math.floor(14317456.0 * period / under)) + 0);
    } else next = period - amount;

    if (next < 1) return this.score.isS3m && !glides ? 0 : 1;
    return Math.min(next, 0x3FFFFFFF);
  }

  // A period times a factor of 1/65536, rounded.
  static rounded(period, factor) { return Math.min(0x3FFFFFFF, Math.trunc((period * factor + 32768) / 65536)); }

  // Slides the pitch of a voice.
  slide(v, amount, glides) {
    if (this.vi[v + V.Period] === 0) return;
    this.vi[v + V.Period] = this.slideOrStop(v, this.vi[v + V.Period], amount, glides);
  }

  // Moves a period, and stops the voice when it left the range of the program.
  slideOrStop(v, period, amount, glides) {
    let next = this.slidePeriod(period, amount, glides);
    if (next !== 0 || period === 0) return next;
    this.stopVoice(v);
    return this.score.hertz ? 0 : 1;
  }

  // The fine steps from one note to another.
  static stepsBetween(tuning, from, to) { return (to - from) * (tuning.fineSteps + 1); }

  // The factor of a number of cents.
  static centsToRatio(cents) { return cents === 0 ? 1 : exp2(cents / 1200); }

  // The slot that a macro moves: that of the channel, else that of the instrument; 0 is none.
  slotOf(c) {
    let v = c * V.Size, channel = c < this.score.channels ? c + 1 : c >= this.score.spare ? this.vi[v + V.Owner] : 0;
    if (channel >= 1 && channel <= this.score.channels
      && this.score.module.channels[channel - 1].plugin !== 0) return this.score.module.channels[channel - 1].plugin;
    let instr = this.vi[v + V.Instr];

    // a song that starts in the middle: nothing plays yet, and a macro reaches the plugin of what played before
    if (instr === 0 && this.score.chase.length > 0 && c < this.score.channels) instr = this.score.chase[c * chasePart + 7];
    return this.score.instruments[instr].source.plugin;
  }

  // The slot that the sound of a voice goes through: that of its instrument, else that of its channel.
  effectOf(c) {
    let v = c * V.Size, own = this.score.instruments[this.vi[v + V.Instr]].source.plugin;
    if (own !== 0) return own;
    let channel = c < this.score.channels ? c + 1 : c >= this.score.spare ? this.vi[v + V.Owner] : 0;
    return channel >= 1 && channel <= this.score.channels ? this.score.module.channels[channel - 1].plugin : 0;
  }

  // The slot that plays the notes of a voice: that of its instrument, and by an old behaviour else that of its channel. 0 is none.
  playerOf(c) {
    let mine = this.score.instruments[this.vi[c * V.Size + V.Instr]];
    return mine.midi ? this.effectOf(c) : 0;
  }

  static midiChannelOf(c, source) { return source.midiChannel > 16 ? c % 16 + 1 : source.midiChannel; }

  // A note for a plugin. A note that is glided to goes on, and only its bend moves; old versions of OpenMPT struck it again.
  plugOn(c, written, porta) {
    let v = c * V.Size, ins = this.vi[v + V.Instr], slot = this.playerOf(c);
    if (slot === 0) return;
    let old = this.quirks.bits[Quirk.MidiCcBugEmulation] !== 0;
    if (this.plugins === null || !this.plugins.plays(slot)) this.unplayed[slot & 255]++;
    let glides = porta && !old && !(this.quirks.bits[Quirk.PluginIgnoreTonePortamento] !== 0);
    if (glides) return;
    if (this.vi[v + V.PlugNote] !== 0) this.plugOff(c);
    if (this.vi[v + V.Sample] === 0) this.countStrike(v, written);
    if (this.plugins === null || this.vi[v + V.Muted] !== 0 || this.score.silent[ins & 255] !== 0) return;
    let source = this.score.instruments[ins].source;
    let note = Math.min(127, Math.max(1, this.score.noteOf(ins, written) - 1)), channel = Engine.midiChannelOf(c, source),
      loud = this.vi[v + V.Volume];
    if (!old) {
      let said = this.volumeInCell(v) * 2;
      if (source.velocityStyle !== PluginVelocity.ChannelVolume) loud = source.globalVolume * 2;
      else if (said >= 0) loud = said;
      loud += this.vi[v + V.VolSwing] * (this.quirks.bits[Quirk.ItSwing] !== 0 ? 4 : 1);
    }

    let velocity = Math.min(127, Math.max(1, Math.trunc(Math.min(256, Math.max(0, loud)) / 2)));
    this.plugins.choose(slot, channel, source.midiProgram, source.midiBank);
    if (this.vi[v + V.PlugSlot] !== slot || this.vi[v + V.PlugChannel] !== channel) this.vi[v + V.PlugBend] = 8192;
    this.vi[v + V.PlugSlot] = slot;
    this.vi[v + V.PlugChannel] = channel;
    this.vi[v + V.PlugNote] = note;
    this.vi[v + V.PlugVelocity] = velocity;
    this.plugins.noteOn(slot, channel, note, velocity);
  }

  // Releases the note of a plugin. In old versions of OpenMPT the notes that the channel left behind ended with it.
  plugOff(c) {
    let v = c * V.Size;
    let note = this.vi[v + V.PlugNote], other = this.vi[v + V.PlugArp];
    if (other !== 0 && other !== note) this.plugins?.noteOff(this.vi[v + V.PlugSlot], this.vi[v + V.PlugChannel], other);
    this.plugins?.noteOff(this.vi[v + V.PlugSlot], this.vi[v + V.PlugChannel], note);
    this.vi[v + V.PlugNote] = 0;
    this.vi[v + V.PlugArp] = 0;
    if (c >= this.score.spare || !(this.quirks.bits[Quirk.LegacyPluginNnaBehaviour] !== 0)) return;
    for (let b = this.score.spare; b < this.score.voices; b++) {
      let t = b * V.Size;
      if (this.vi[t + V.Owner] !== c + 1 || this.vi[t + V.PlugNote] === 0) continue;
      this.plugOff(b);
      this.vi[t + V.KeyOff] = 1;
    }
  }

  // Whether the plugin of the instrument itself plays this voice: only that one gets the notes of an arpeggio and a tremor.
  ownPlug(c) {
    let v = c * V.Size, ins = this.vi[v + V.Instr];
    return this.plugins !== null && this.vi[v + V.Muted] === 0
      && this.score.silent[ins & 255] === 0 && this.score.instruments[ins].source.plugin !== 0
      && this.score.instruments[ins].source.plugin === this.vi[v + V.PlugSlot];
  }

  strikeOf(v) { return Math.min(127, Math.max(1, Math.trunc(this.vi[v + V.Volume] / 2))); }

  // An arpeggio gives a plugin notes of its own: the next one starts and the last one ends, at every tick that moves. The note itself
  // comes back in the row behind it.
  plugArpeggio(c) {
    let v = c * V.Size, was = this.vi[v + V.PlugArp], home = this.vi[v + V.PlugNote], slot = this.vi[v + V.PlugSlot],
      channel = this.vi[v + V.PlugChannel];
    let here = this.vi[v + V.RowCmd] === TrackerEffect.Arpeggio, struck = Engine.isNote(this.vi[v + V.RowNote]),
      glides = this.vi[v + V.Porta] !== 0;
    if ((!here && was === 0) || !this.ownPlug(c)) return;
    let turn = here ? this.tick % Math.max(1, this.gi[G.Speed]) % 3 : 0, both = this.vi[v + V.Arpeggio];
    let note = Math.min(127, Math.max(1, home + (turn === 1 ? both >> 4 : turn === 2 ? both & 15 : 0)));
    let starts = here ? was !== note && (this.tick !== 0 || !struck || glides) : this.vi[v + V.RowNote] === TrackerNote.None || glides;
    if (starts) this.plugins.noteOn(slot, channel, note, this.strikeOf(v));
    if (was !== 0) {
      if (!here || was !== note) this.plugins.noteOff(slot, channel, was);
    } else if (this.tick === 0 && !struck) {
      this.plugins.noteOff(slot, channel, home);
    }

    this.vi[v + V.PlugArp] = here ? note : 0;
  }

  // A tremor ends the note of a plugin and strikes it again.
  plugTremor(c, volume) {
    let v = c * V.Size, slot = this.vi[v + V.PlugSlot], channel = this.vi[v + V.PlugChannel], note = this.vi[v + V.PlugNote];
    if (this.vi[v + V.Command] !== Engine.tremors || !this.ownPlug(c)) return;
    let sounds = this.plugins.holds(slot, channel, note);
    if (volume === 0 && sounds) this.plugins.noteOff(slot, channel, note);
    else if (volume !== 0 && !sounds) this.plugins.noteOn(slot, channel, note, this.strikeOf(v));
  }

  // The bend of a note of a plugin at this tick. Old versions of OpenMPT bent it a little less than it should.
  movePlug(c) {
    let v = c * V.Size, w = c * W.Size, slot = this.vi[v + V.PlugSlot],
      depth = this.score.instruments[this.vi[v + V.Instr]].source.pitchWheelDepth;
    if (this.plugins === null || c >= this.score.spare || this.playerOf(c) !== slot
      || this.vi[v + V.Period] === 0 || depth === 0 || this.vi[v + V.PlugArp] !== 0) return;
    let home = this.frequencyOf(this.periodOf(this.vi[v + V.Note], this.vi[v + V.Fine], this.vi[v + V.C5]), 0, this.vi[v + V.C5]) / 16,
      now = this.vd[w + W.Frequency];
    let steps = home > 0 && now > 0 && now !== home ? logsLog2(now / home) * 12 : 0;
    if (this.quirks.bits[Quirk.OldMidiPitchBends] !== 0) steps = steps * 208 / 255;
    let bend = (Math.min(16383.0, Math.max(0.0, Math.floor(8192 + steps * 8192 / depth + 0.5))) | 0);
    if (bend === this.vi[v + V.PlugBend]) return;
    this.vi[v + V.PlugBend] = bend;
    this.plugins.bend(slot, this.vi[v + V.PlugChannel], bend);
  }

  // The volume that a cell writes, 0 to 128; -1 when it writes none.
  volumeInCell(v) {
    if (this.vi[v + V.RowVolCmd] === VolumeCommand.Volume) return Math.min(this.vi[v + V.RowVol], 64) * 2;
    return this.vi[v + V.RowCmd] === TrackerEffect.Volume ? Math.min(this.vi[v + V.RowParam], 64) * 2 : -1;
  }

  // The volume that a cell writes, or that a note brings, for the plugin of the instrument.
  plugVolume(c) {
    let v = c * V.Size, ins = this.vi[v + V.Instr], slot = this.playerOf(c), note = this.vi[v + V.RowNote];
    if (this.plugins === null || slot === 0 || this.vi[v + V.Muted] !== 0 || this.score.silent[ins & 255] !== 0) return;
    let source = this.score.instruments[ins].source;
    let channel = Engine.midiChannelOf(c, source), volume = Math.min(127, this.volumeInCell(v));
    let written = volume >= 0;
    if (this.quirks.bits[Quirk.MidiCcBugEmulation] !== 0) {
      // controller 39, the fine volume, with its number and its value the wrong way round
      if (written && note === TrackerNote.None) {
        this.plugins.send(slot, TrackerPluginEventKind.Controller, channel, Math.trunc(volume / 2), 39, 0);
      }
      return;
    }

    let strikes = Engine.isNote(note) || (note !== TrackerNote.None && this.quirks.bits[Quirk.MidiVolumeOnNoteOffBug] !== 0);
    if (strikes ? source.velocityStyle !== PluginVelocity.NoteVolume : !written) return;
    if (!written) volume = Math.min(127, source.globalVolume);
    if (source.volumeStyle === PluginVolume.MidiVolume) this.plugins.send(slot, TrackerPluginEventKind.Controller, channel, 7, volume, 0);
    else if (source.volumeStyle === PluginVolume.DryWet) this.plugins.setDry(slot, 1 - volume / 127.0);
  }

  // The notes PC and PCs: a parameter of a slot, at once or on a line over the row.
  moveParameter(slot, parameter, value, smooth) {
    if (this.plugins === null || (!smooth && this.tick !== 0)) return;
    let goal = Math.min(value, 999) / 999.0, now = this.plugins.get(slot, parameter);
    this.plugins.set(slot, parameter, this.onTheWay(now < 0 ? goal : now, goal, smooth));
  }

  // One tick of a cell. For IT the first tick of a cell is the one its delay ends at, for all that the cell does.
  runChannel(c) {
    let row = this.first;
    this.runCell(c);
    this.first = row;
  }

  runCell(c) {
    let v = c * V.Size;
    let volCmd = this.vi[v + V.RowVolCmd], vol = this.vi[v + V.RowVol], cmd = this.vi[v + V.RowCmd], param = this.vi[v + V.RowParam];
    let note = this.vi[v + V.RowNote], instr = this.vi[v + V.RowInstr], start = 0;
    this.vi[v + V.Trigger] = 0;
    if (trackerNoteIsParameter((note & 255))) {
      this.moveParameter(instr, vol, param, note === TrackerNote.ParameterSmooth);
      return;
    }

    if (this.quirks.bits[Quirk.ItEmptyMapIgnoresCell] !== 0 && instr > 0
      && instr < this.score.instruments.length && !this.score.instruments[instr].midi) {
      // the cell does nothing at all, but its note and its number stay for the cells after it
      let seek = note !== 0 ? note : this.vi[v + V.NewNote];
      if (Engine.isNote(seek) && this.score.sampleOf(instr, seek) === 0) {
        this.vi[v + V.NewNote] = seek;
        this.vi[v + V.LastNote] = seek;
        this.vi[v + V.NewInstr] = instr;
        this.clearCell(v);
        return;
      }
    }

    if (!this.first) this.turnLoop(c);
    else if (instr !== 0) this.vi[v + V.EfxOffset] = 0;
    let extended = cmd === TrackerEffect.ModExtended || cmd === TrackerEffect.S3mExtended;
    if (cmd === TrackerEffect.DelayCut) {
      start = param >> 4;
      this.cutNote(c, start + (param & 15), this.quirks.bits[Quirk.ItCutStops] !== 0);
    } else if (extended) {
      if (param === 0 && (this.score.isS3m || this.score.isIt)) param = this.vi[v + V.Extended];
      else this.vi[v + V.Extended] = param;
      if ((param & 0xF0) === 0xD0) {
        start = param & 15;
        if (start === 0) {
          if (this.score.isIt) start = 1;
          else if (this.score.isS3m) return;
        } else if (start >= this.gi[G.Speed] + this.gi[G.TickDelay] && this.quirks.bits[Quirk.ItOutOfRangeDelay] !== 0) {
          if (instr !== 0) this.vi[v + V.NewInstr] = instr;
          return;
        }
      } else if (this.first && (param & 0xF0) === 0xE0) this.delayRow(cmd, param & 15);
    }

    let inRow = this.tick % this.span;
    let strike = this.tick === start;
    if (this.quirks.bits[Quirk.Ft2OutOfRangeDelay] !== 0 && start >= this.gi[G.Speed]) strike = false;
    else if (this.quirks.bits[Quirk.RowDelayWithNoteDelay] !== 0 && start > 0 && inRow === start) strike = true;
    if (this.quirks.bits[Quirk.ItFirstTickHandling] !== 0) this.first = inRow === start;
    this.vi[v + V.Trigger] = strike ? 1 : 0;
    let porta = this.rowGlides(v);
    if (this.quirks.bits[Quirk.Ft2PortaDelay] !== 0 && start !== 0) porta = false;
    if (this.score.isPt && instr !== 0 && this.tick === 0) {
      this.vi[v + V.NoteOffset] = 0;
      if (!strike && this.steps(v)) {
        this.vi[v + V.NewInstr] = instr;
        if (instr < this.score.samples.length) {
          this.waitFor(v, instr);
          this.vi[v + V.Volume] = this.score.samples[instr].source.volume * 4;
          this.vi[v + V.Fine] = this.score.samples[instr].source.finetune;
        }
      }
    }

    if (start !== 0 && note === TrackerNote.Off && volCmd === VolumeCommand.Panning
      && this.quirks.bits[Quirk.Ft2PanWithDelayedNoteOff] !== 0) volCmd = 0;
    if (strike && porta && this.vi[v + V.Fading] !== 0 && this.vi[v + V.Fade] === 0 && this.quirks.bits[Quirk.ItPortaNoNote] !== 0) {
      // a note that ended in the tick before is no note to glide from; in FT2 a faded note still runs on, and a glide picks it up
      this.standStill(c);
    }

    if (strike) porta = this.strikeCell(c, note, instr, porta, volCmd, vol, cmd, param);
    if (this.quirks.bits[Quirk.St3NoMutedChannels] !== 0 && c < this.score.channels && this.score.module.channels[c].muted) return;
    let column = this.tick >= start;
    if (this.quirks.bits[Quirk.Ft2VolColDelay] !== 0 && start !== 0) {
      column = this.tick !== 0 && (this.tick !== start || (instr === 0 && volCmd !== VolumeCommand.TonePortamento));
    }

    if (this.first && this.readBefore(c)) this.prepareSlides(v, volCmd, vol, cmd, param);
    if (volCmd > VolumeCommand.Panning && volCmd !== VolumeCommand.Raw && column) {
      if (this.volumeEffect(c, volCmd, vol, cmd, start, strike)) cmd = 0;
    }

    if (cmd !== 0) this.runEffect(c, cmd, param, volCmd, vol, strike, porta);
    if (this.quirks.bits[Quirk.St3EffectMemory] !== 0 && param !== 0) this.rememberSt3(v, param);
    if (instr !== 0) this.vi[v + V.OldInstr] = instr;
  }

  // EEx and SEx.
  delayRow(cmd, times) {
    if (cmd === TrackerEffect.S3mExtended && (this.score.isS3m || this.score.isIt)) {
      if (this.gi[G.RowDelay] !== 0 || (this.score.isS3m && times === 0)) return;
    }

    this.gi[G.RowDelay] = 1 + times;
  }

  rememberSt3(v, param) {
    this.vi[v + V.Extended] = param;
    this.vi[v + V.VolumeSlide] = param;
    this.vi[v + V.Up] = param;
    this.vi[v + V.Down] = param;
    this.vi[v + V.Tremor] = param;
    this.vi[v + V.Arpeggio] = param;
    this.vi[v + V.Retrigger] = param;
    this.vi[v + V.TremoloDepth] = (param & 15) * 4;
    this.vi[v + V.TremoloSpeed] = param >> 4 & 15;
  }

  // The note, the instrument and the set values of a cell. Gives back whether the note still glides.
  strikeCell(c, rowNote, rowInstr, rowPorta, volCmd, vol, cmd, param) {
    let v = c * V.Size, note = rowNote, instr = rowInstr;
    let porta = rowPorta;
    let goesOn = !porta && instr === 0 && this.vi[v + V.Loop] !== 0
      && this.plays(v) && this.quirks.bits[Quirk.ContinueSampleWithoutInstr] !== 0;
    if (goesOn) porta = true;
    if (instr !== 0) {
      // the number waits until something takes it
      this.vi[v + V.NewInstr] = instr;
      this.waitFor(v, this.score.sampleOf(instr, Engine.isNote(note) ? note : this.vi[v + V.LastNote]));
    }

    if (Engine.isNote(note) && this.quirks.bits[Quirk.Ft2Transpose] !== 0) {
      // the sample that the cell brings counts, not the one before it
      let moved = note + this.vi[v + V.Transpose], brought = instr !== 0 && !porta ? this.score.sampleOf(instr, note) : 0;
      if (brought !== 0) moved = note + this.score.samples[brought].source.relativeNote;
      if (moved < 12 || moved > 131) note = 0;
    } else if ((note === 0 || Engine.isNote(note)) && this.score.byInstruments && this.score.isIt) {
      let check = instr !== 0 ? instr : this.vi[v + V.OldInstr];
      if (check >= this.score.instruments.length) {
        note = 0;
        instr = 0;
      }
    }

    if (cmd === TrackerEffect.KeyOff && param === 0 && this.quirks.bits[Quirk.Ft2KeyOff] !== 0) {
      note = 0;
      instr = 0;
    }

    let fresh = note === 0 && instr !== 0, reload = this.quirks.bits[Quirk.Ft2ReloadSampleSettings] !== 0 && instr !== 0;
    let keep = this.score.isIt || this.quirks.bits[Quirk.St3SampleSwap] !== 0;

    // a sample that was stopped starts again with its number alone, when it has a loop
    if (this.quirks.bits[Quirk.ModSampleSwap] !== 0 && !this.steps(v)
      && instr < this.score.samples.length && this.score.samples[instr].loopEnd > 0) keep = true;
    if (this.score.isXm) {
      let sets = volCmd === VolumeCommand.Volume || cmd === TrackerEffect.Volume, sharp = this.quirks.bits[Quirk.Ft2KeyOff] !== 0;
      if (note === TrackerNote.Off && ((instr === 0 && !sets) || !sharp) && !this.score.instruments[this.vi[v + V.Instr]].volume.on) {
        this.vi[v + V.Quick] = 1;
        this.vi[v + V.Volume] = 0;
        note = 0;
        instr = 0;
        fresh = false;
        if (this.gi[G.First] !== 0 && this.quirks.bits[Quirk.Ft2NoteOffFlags] !== 0) this.vi[v + V.Fading] = 1;
      } else if (this.quirks.bits[Quirk.Ft2RetrigWithNoteDelay] !== 0 && this.gi[G.First] === 0) {
        fresh = true;
        porta = false;
        if (note === 0) note = Math.min(120, Math.max(0, this.vi[v + V.Note] - this.vi[v + V.Transpose]));
        else if (!Engine.isNote(note)) {
          note = 0;
          keep = false;
          reload = true;
        } else if (instr !== 0 || !(this.quirks.bits[Quirk.Ft2NoteDelayWithoutInstr] !== 0)) {
          keep = true;
          reload = true;
        }
      }
    }

    if ((fresh && !(this.quirks.bits[Quirk.Ft2ReloadSampleSettings] !== 0)) || reload) {
      let old = this.score.byInstruments ? this.vi[v + V.Sample] : instr < this.score.samples.length ? instr : 0;
      if (old !== 0) {
        let sample = this.score.samples[old];
        if (!this.score.isS3m || sample.hasSound) {
          this.vi[v + V.Volume] = sample.source.volume * 4;
          this.vi[v + V.Quick] = 1;
        }

        if (reload) this.setOwnPan(v, sample.source.pan ?? 128);
      }
    }

    if (this.quirks.bits[Quirk.Ft2Tremor] !== 0 && instr !== 0) this.vi[v + V.TremorCount] = 0x20;
    if (this.score.byInstruments && this.quirks.bits[Quirk.ItOffInstrOldFx] !== 0
      && instr !== 0 && !Engine.isNote(note) && (porta ? this.score.profile.compatibleGxx : this.score.profile.oldEffects)) {
      this.resetEnvelopes(v);
      this.vi[v + V.Quick] = 1;
      this.vi[v + V.Fade] = Engine.fullFade;
    }

    if (fresh) {
      if (this.quirks.bits[Quirk.ItInstrWithoutNoteCut] !== 0) {
        let again = this.quirks.bits[Quirk.ItMultisampleNumber] !== 0 && !this.steps(v);
        let other = this.score.byInstruments ? instr < this.score.instruments.length
          && this.vi[v + V.Instr] !== instr : this.vi[v + V.Sample] !== instr;
        if (other || again) note = this.vi[v + V.Note];
      }

      if (this.score.byInstruments && this.score.isXm) {
        this.resetEnvelopes(v);
        this.vi[v + V.Quick] = 1;
        this.vi[v + V.Fading] = 0;
        this.vi[v + V.AutoDepth] = 0;
        this.vi[v + V.AutoPos] = 0;
        this.vi[v + V.Fade] = Engine.fullFade;
        if (this.quirks.bits[Quirk.Ft2NoteOffFlags] !== 0) this.vi[v + V.KeyOff] = 0;
      }

      if (!keep) instr = 0;
    }

    if (note !== 0 && !Engine.isNote(note)) {
      if (this.quirks.bits[Quirk.ItInstrWithOff] !== 0 && instr !== 0) {
        let old = this.score.sampleOf(instr, this.vi[v + V.LastNote]);
        if (old !== 0) this.vi[v + V.Volume] = this.score.samples[old].source.volume * 4;
      }

      if (!(this.quirks.bits[Quirk.ItOffInstrOldFx] !== 0) || !this.score.profile.oldEffects) instr = 0;
    }

    let previous = this.vi[v + V.NewNote];
    if (Engine.isNote(note)) {
      this.vi[v + V.NewNote] = note;
      this.vi[v + V.LastNote] = note;
      if (!porta) this.leaveOldNote(c, instr, note, false);
      this.takeBackPan(v);
    }

    if (instr !== 0) porta = this.takeInstrument(c, instr, note, porta);
    if (note !== 0) {
      this.takeNote(c, note, instr, porta, previous);

      // the looped sample goes on at the pitch of the new note
      if (goesOn) this.vi[v + V.Period] = this.vi[v + V.PortaTarget];
    }

    if (volCmd === VolumeCommand.Volume) {
      this.vi[v + V.Volume] = Math.min(vol, 64) * 4;
      this.vi[v + V.Quick] = 1;
    } else if (volCmd === VolumeCommand.Panning) this.setPan(v, Math.min(vol, 64) * 4, false);

    return porta;
  }

  // ProTracker: the sample that takes over at the end of the loop or the sample that sounds.
  waitFor(v, sample) {
    if (this.quirks.bits[Quirk.ModSampleSwap] !== 0) this.vi[v + V.Swap] = sample === this.vi[v + V.Sample] ? 0 : sample;
  }

  takeInstrument(c, instr, note, rowPorta) {
    let v = c * V.Size, old = this.vi[v + V.Sample];
    let porta = rowPorta;
    this.changeInstrument(c, instr, porta, true, true);
    let now = this.vi[v + V.Sample];

    // another sample in a voice that no note took away: what sounded dies out (Snd_fx.cpp 3144-3152 of OpenMPT)
    if (old !== now) this.leaveRest(c, 0);

    // the chip gets the sound of the sample that is there now, also when the number itself did nothing: without the two bits of its sides, so a note that rings on
    // is silent until a tick of its voice gives it a side (Snd_fx.cpp 3129-3132 and OPL::Patch of OpenMPT)
    if (this.score.samples[now].isOpl) this.patchOpl(c, this.score.samples[now]);
    if (this.score.isMod) {
      if (!porta || !(this.quirks.bits[Quirk.ModSampleSwap] !== 0)) this.vi[v + V.NewInstr] = 0;
    } else if (!(this.quirks.bits[Quirk.ItInstrWithOff] !== 0) || Engine.isNote(note)) this.vi[v + V.NewInstr] = 0;

    if (this.quirks.bits[Quirk.ItPortamentoSwapResetsPos] !== 0) {
      if (Engine.isNote(note) && old !== now) this.goTo(v, 0);
    } else if (this.score.isIt && old !== now && Engine.isNote(note)) porta = false;
    else if (this.quirks.bits[Quirk.St3SampleSwap] !== 0 && old !== now
      && (porta || !Engine.isNote(note)) && this.vi[v + V.Pos] > this.vi[v + V.Length]) {
      this.vi[v + V.Length] = 0;
    } else if (this.quirks.bits[Quirk.ModSampleSwap] !== 0 && !this.steps(v)) this.goTo(v, 0);

    return porta;
  }

  takeNote(c, note, instr, porta, previous) {
    let v = c * V.Size;
    if (instr === 0 && this.vi[v + V.NewInstr] !== 0 && Engine.isNote(note)) {
      // the number that waited goes with the note before this one
      if (this.quirks.bits[Quirk.ItEmptyMapIgnoresCell] !== 0 && Engine.isNote(previous)) this.vi[v + V.NewNote] = previous;
      this.changeInstrument(c, this.vi[v + V.NewInstr], porta, this.score.noSample(this.vi[v + V.Sample]) && this.vi[v + V.Instr] === 0,
        !this.score.isXm);
      this.vi[v + V.NewNote] = note;
      this.vi[v + V.NewInstr] = 0;
      this.vi[v + V.Swap] = 0;
    }

    this.changeNote(c, note, porta, !this.score.isXm);
    if (porta && this.score.isXm && instr !== 0) {
      this.vi[v + V.Quick] = 1;
      this.resetEnvelopes(v);
      this.vi[v + V.AutoDepth] = 0;
      this.vi[v + V.AutoPos] = 0;
    }

    if (this.vi[v + V.Opl] !== 0 && (note === TrackerNote.Cut
      || note === TrackerNote.Off || (note === TrackerNote.Fade && !(this.quirks.bits[Quirk.OplFlexibleNoteOff] !== 0)))) {
      if (this.quirks.bits[Quirk.OplStop0hz] !== 0) this.opl?.frequency(c, 0, true);
      this.opl?.off(c);
    }

    if (Engine.isNote(note)) this.plugOn(c, note, porta);
    else if (this.vi[v + V.PlugNote] !== 0) this.plugOff(c);
  }

  // The volume column from slides on. True: the effect column has nothing more to do.
  volumeEffect(c, volCmd, value, cmd, start, strike) {
    let v = c * V.Size, vol = value;
    if (volCmd === VolumeCommand.TonePortamento) {
      if (this.score.isIt) {
        this.glideTo(c, Tables.ItVolumePorta[Math.min(vol, 9)]);
        return false;
      }

      let clear = this.score.isXm && cmd === TrackerEffect.TonePortamento;
      if (clear) vol *= 2;
      this.glideTo(c, this.quirks.bits[Quirk.Ft2PortaDelay] !== 0 && start !== 0 ? 0 : vol * 16);
      return clear;
    }

    let apart = this.quirks.bits[Quirk.ItVolColMemory] !== 0;
    if (this.quirks.bits[Quirk.Ft2VolColMemory] !== 0 && vol === 0) {
      if (volCmd === VolumeCommand.PanLeft && this.gi[G.First] === 0) this.vi[v + V.Pan] = 0;
      if (volCmd !== VolumeCommand.VibratoDepth) return false;
    } else if (!apart) {
      // one memory for all that the column does
      if (vol !== 0) this.vi[v + V.VolumeColumn] = vol;
      else vol = this.vi[v + V.VolumeColumn];
    }

    if (volCmd === VolumeCommand.SlideUp || volCmd === VolumeCommand.SlideDown) {
      if (vol === 0 && apart) {
        vol = this.vi[v + V.VolumeColumn];
        if (vol === 0) return false;
      } else this.vi[v + V.VolumeColumn] = vol;
    }

    switch (volCmd) {
      case VolumeCommand.SlideUp:
        this.slideVolume(v, vol << 4, !(this.quirks.bits[Quirk.ItVolColNoSlidePropagation] !== 0));
        break;
      case VolumeCommand.SlideDown:
        this.slideVolume(v, vol, !(this.quirks.bits[Quirk.ItVolColNoSlidePropagation] !== 0));
        break;
      case VolumeCommand.FineUp:
        if (this.tick === start || !apart) this.fineVolume(v, vol, 1, apart);
        break;
      case VolumeCommand.FineDown:
        if (this.tick === start || !apart) this.fineVolume(v, vol, -1, apart);
        break;
      case VolumeCommand.VibratoSpeed:
        if (this.quirks.bits[Quirk.Ft2VolColVibrato] !== 0) this.vi[v + V.VibratoSpeed] = vol & 15;
        else this.swingPitch(v, vol << 4, false);
        break;
      case VolumeCommand.VibratoDepth:
        this.swingPitch(v, vol, false);
        break;
      case VolumeCommand.PanLeft:
        this.slidePan(v, vol, !(this.quirks.bits[Quirk.Ft2VolColMemory] !== 0));
        break;
      case VolumeCommand.PanRight:
        this.slidePan(v, vol << 4, !(this.quirks.bits[Quirk.Ft2VolColMemory] !== 0));
        break;
      case VolumeCommand.PortamentoUp:
        this.slideUp(c, vol << 2, this.quirks.bits[Quirk.ItVolColFinePortamento] !== 0);
        break;
      case VolumeCommand.PortamentoDown:
        this.slideDown(c, vol << 2, this.quirks.bits[Quirk.ItVolColFinePortamento] !== 0);
        break;
      case VolumeCommand.Cue:
        if (strike && this.hasCue(v, vol)) {
          let cue = vol === 0 ? this.vi[v + V.Offset] : this.cueOf(this.vi[v + V.Sample], vol);
          this.vi[v + V.Offset] = cue;
          this.startAt(c, cue);
        }

        break;
    }

    return false;
  }

  // Whether the sample of a voice has the cue; 0 is the last offset. The FM chip has none.
  hasCue(v, number) { return number <= 9 && this.vi[v + V.Sample] !== 0 && this.vi[v + V.Opl] === 0; }

  cueOf(sample, number) {
    let source = this.score.samples[sample].source;
    return number <= source.cues.length ? source.cues[number - 1] : source.cues.length === 0 ? number * 2048 : 0;
  }

  runEffect(c, cmd, param, volCmd, vol, strike, porta) {
    let v = c * V.Size;
    switch (cmd) {
      case TrackerEffect.Arpeggio:
        if (this.tick !== 0 || (param === 0 && (this.score.isXm || this.score.isMod))) break;
        if ((this.vi[v + V.Period] === 0 || this.vi[v + V.Note] === 0)
          && this.score.isIt && !(this.quirks.bits[Quirk.ItArpeggio] !== 0)) break;
        this.vi[v + V.Command] = Engine.arpeggiates;
        if (param !== 0) this.vi[v + V.Arpeggio] = param;
        break;
      case TrackerEffect.PortamentoUp:
        if (param !== 0 || !this.score.isMod) this.slideUp(c, param, false);
        break;
      case TrackerEffect.PortamentoDown:
        if (param !== 0 || !this.score.isMod) this.slideDown(c, param, false);
        break;
      case TrackerEffect.TonePortamento:
        this.glideTo(c, param);
        break;
      case TrackerEffect.Vibrato:
        this.swingPitch(v, param, false);
        break;
      case TrackerEffect.TonePortamentoVolumeSlide:
        if (param !== 0 || !this.score.isMod) this.slideCombined(v, param);
        this.glideTo(c, 0);
        break;
      case TrackerEffect.VibratoVolumeSlide:
        if (param !== 0 || !this.score.isMod) this.slideCombined(v, param);
        this.swingPitch(v, 0, false);
        break;
      case TrackerEffect.Tremolo:
        this.vi[v + V.Tremolo] = 1;
        if ((param & 15) !== 0) this.vi[v + V.TremoloDepth] = (param & 15) * 4;
        if ((param & 0xF0) !== 0) this.vi[v + V.TremoloSpeed] = param >> 4;
        break;
      case TrackerEffect.Panning8:
        if (this.first) this.panTo(v, param);
        break;
      case TrackerEffect.Offset:
        if (strike && !(porta && this.score.isXm)) this.offsetTo(c, param, volCmd, vol);
        break;
      case TrackerEffect.VolumeSlide:
        if (param !== 0 || !this.score.isMod) this.slideVolume(v, param, true);
        break;
      case TrackerEffect.PositionJump:
        if (this.first) this.jumpTo(c, param);
        break;
      case TrackerEffect.Volume:
        if (!this.first) break;
        this.vi[v + V.Volume] = param < 64 ? param * 4 : 256;
        this.vi[v + V.Quick] = 1;
        break;
      case TrackerEffect.PatternBreak:
        if (this.first) this.breakTo(c, param);
        break;
      case TrackerEffect.Retrigger:
        this.runRetrigger(c, param, volCmd, vol);
        break;
      case TrackerEffect.Speed:
        if (this.first && (param !== 0 || !this.score.isS3m)) this.setSpeed(param);
        break;
      case TrackerEffect.Tempo:
        this.tempoTo(c, param);
        break;
      case TrackerEffect.Tremor:
        this.tremorOf(v, param);
        break;
      case TrackerEffect.ModExtended:
        this.runModExtended(c, param);
        break;
      case TrackerEffect.S3mExtended:
        this.runS3mExtended(c, param);
        break;
      case TrackerEffect.ChannelVolume:
        if (!this.first || param > 64) break;
        this.vi[v + V.ChanVolume] = param;
        this.vi[v + V.Quick] = 1;
        break;
      case TrackerEffect.ChannelVolumeSlide:
        this.slideChannel(v, param);
        break;
      case TrackerEffect.GlobalVolume:
        if (this.first) this.globalTo(param);
        break;
      case TrackerEffect.GlobalVolumeSlide:
        this.slideGlobal(v, param);
        break;
      case TrackerEffect.KeyOff:
        this.releaseAt(c, param);
        break;
      case TrackerEffect.FineVibrato:
        this.swingPitch(v, param, true);
        break;
      case TrackerEffect.Panbrello:
        this.vi[v + V.Panbrello] = 1;
        if ((param & 15) !== 0) this.vi[v + V.PanbrelloDepth] = param & 15;
        if ((param & 0xF0) !== 0) this.vi[v + V.PanbrelloSpeed] = param >> 4;
        break;
      case TrackerEffect.ExtraFinePortamento:
        if ((param & 0xF0) === 0x10) this.extraFine(v, param & 15, 1);
        else if ((param & 0xF0) === 0x20) this.extraFine(v, param & 15, -1);
        else if (!(this.quirks.bits[Quirk.Ft2RestrictXCommand] !== 0)
          && ((param >> 4) === 5 || (param >> 4) === 6 || (param >> 4) === 7
          || (param >> 4) === 9 || (param >> 4) === 10)) this.runS3mExtended(c, param);
        break;
      case TrackerEffect.PanningSlide:
        this.slidePan(v, param, true);
        break;
      case TrackerEffect.EnvelopePosition:
        if (!this.first) break;
        this.vi[v + V.VolPos] = param;
        if (this.quirks.bits[Quirk.Ft2SetPanPosition] !== 0 && this.score.instruments[this.vi[v + V.Instr]].volume.holdEnd < 0) break;
        this.vi[v + V.PanPos] = param;
        this.vi[v + V.PitchPos] = param;
        break;
      case TrackerEffect.Finetune:
        if (this.first) this.tuneTo(c, param, false);
        break;
      case TrackerEffect.FinetuneSmooth:
        this.tuneTo(c, param, true);
        break;
    }
  }

  tempoTo(c, param) {
    let v = c * V.Size;
    if (this.score.profile.vBlank || this.quirks.bits[Quirk.ModVblank] !== 0) {
      if (this.first && param !== 0) this.setSpeed(param);
      return;
    }

    let value = Math.min(this.extended(c, param, 1) % 1099511627776, 65535);
    if (this.score.isS3m || this.score.isIt) {
      if (value !== 0) this.vi[v + V.TempoSlide] = value;
      else value = this.vi[v + V.TempoSlide];
    }

    this.setTempo(value);
  }

  tremorOf(v, value) {
    if (!this.first) return;
    let param = value;
    if (this.quirks.bits[Quirk.ItTremor] !== 0) {
      if (param !== 0 && !this.score.profile.oldEffects) {
        if ((param & 0xF0) !== 0) param -= 0x10;
        if ((param & 0x0F) !== 0) param -= 1;
        this.vi[v + V.Tremor] = param;
      }

      this.vi[v + V.TremorCount] |= 0x80;
    } else if (this.quirks.bits[Quirk.Ft2Tremor] !== 0) this.vi[v + V.TremorCount] |= 0x80;

    this.vi[v + V.Command] = Engine.tremors;
    if (param !== 0) this.vi[v + V.Tremor] = param;
  }

  releaseAt(c, param) {
    let v = c * V.Size;
    if (!(this.quirks.bits[Quirk.Ft2KeyOff] !== 0)) {
      if (this.first) this.keyUp(c);
      return;
    }

    if (this.tick !== param) return;
    if (!this.score.instruments[this.vi[v + V.Instr]].volume.on) {
      if (param === 0 && (this.vi[v + V.RowInstr] !== 0 || this.vi[v + V.RowVolCmd] !== 0)) this.vi[v + V.Fading] = 1;
      else {
        this.vi[v + V.Quick] = 1;
        this.vi[v + V.Volume] = 0;
      }
    }

    this.keyUp(c);
    if (this.vi[v + V.PlugNote] !== 0) this.plugOff(c);
  }

  cutNote(c, at, stops) {
    let v = c * V.Size, now = this.tick;
    let sharp = this.quirks.bits[Quirk.ItNoteCutWithPorta] !== 0;
    if (sharp && Engine.isNote(this.vi[v + V.RowNote]) && this.rowGlides(v)) {
      // next to a note that is glided to nothing is cut, except when the row plays again
      if (this.tick < this.span) return;
      if (this.gi[G.RowDelay] !== 0) now = this.tick % this.span;
    }

    if (now !== at) return;
    if (stops) {
      // an instrument number that wakes the voice gives it the pitch of its note again
      if (sharp) this.vi[v + V.Period] = 0;
      this.standStill(c);
      this.vi[v + V.Fade] = 0;
      this.vi[v + V.Fading] = 1;
    } else this.vi[v + V.Volume] = 0;

    this.vi[v + V.Quick] = 1;
    if (this.vi[v + V.PlugNote] !== 0) this.plugOff(c);
    if (this.vi[v + V.Opl] !== 0) this.opl?.cut(c);
  }

  // Whether a slide that skips the first tick moves now.
  get moves() { return !this.first || (this.gi[G.Speed] === 1 && this.quirks.bits[Quirk.SlidesAtSpeed1] !== 0); }

  tuned(v) { return this.score.tuningOf(this.vi[v + V.Instr]) !== null; }

  slideUp(c, param, regular) { this.slidePitch(c, param, regular, 1); }

  slideDown(c, param, regular) { this.slidePitch(c, param, regular, -1); }

  slidePitch(c, written, regular, way) {
    let v = c * V.Size, param = this.readBefore(c) ? 0 : written;
    if (param !== 0) {
      if (way > 0 || !(this.quirks.bits[Quirk.Ft2PortaMemory] !== 0)) this.vi[v + V.Up] = param;
      if (way < 0 || !(this.quirks.bits[Quirk.Ft2PortaMemory] !== 0)) this.vi[v + V.Down] = param;
    } else param = way > 0 ? this.vi[v + V.Up] : this.vi[v + V.Down];

    if (this.tuned(v)) {
      this.slideTuned(v, param, regular, way);
      return;
    }

    let fine = !regular && !this.score.isMod && !this.score.isXm;
    if (fine && param >= 0xE0 && (param & 15) !== 0) {
      if (this.first) this.slideFine(v, (param >= 0xF0 ? 4 : 1) * (param & 15) * way);
      return;
    }

    if (fine && param >= 0xE0) return;
    if (this.moves) this.slide(v, param * 4 * way, false);
  }

  // A slide in steps of a tuning: each tick, spread over the row (Fx), or once (Ex).
  slideTuned(v, param, regular, way) {
    if (param >= 0xF0 && !regular) {
      if (this.tick === 0) this.vi[v + V.TuneSlide] = 0;
      let now = Math.trunc((this.tick + 1) * (param - 0xF0) / Math.max(1, this.gi[G.Speed]));
      this.vi[v + V.TuneSteps] += (now - this.vi[v + V.TuneSlide]) * way;
      this.vi[v + V.TuneSlide] = now;
    } else if (param >= 0xE0 && !regular) {
      if (this.first) this.vi[v + V.TuneSteps] += (param - 0xE0) * way;
    } else this.vi[v + V.TuneSteps] += param * way;
  }

  // E1x and E2x.
  fineSlide(v, written, way) {
    let param = written;
    if (this.score.isXm) {
      let at = v + (way > 0 ? V.FineUp : V.FineDown);
      if (param !== 0) this.vi[at] = param;
      else param = this.vi[at];
    }

    if (this.first) this.slideFine(v, param * 4 * way);
  }

  // X1x and X2x.
  extraFine(v, written, way) {
    let param = written;
    if (this.score.isXm) {
      let at = v + (way > 0 ? V.ExtraUp : V.ExtraDown);
      if (param !== 0) this.vi[at] = param;
      else param = this.vi[at];
    }

    if (this.first) this.slideFine(v, param * way);
  }

  // A slide that is done once in a row. Down it stops at the longest period that 16 bits hold.
  slideFine(v, amount) {
    this.slide(v, amount, false);
    if (amount < 0 && this.vi[v + V.Period] > 0xFFFF && !this.score.hertz
      && (!this.score.linear || this.score.isXm)) this.vi[v + V.Period] = 0xFFFF;
  }

  // IT reads the parameters of slides once per row, before any of them moves: two slides that share a memory both take the last one.
  prepareSlides(v, volCmd, vol, cmd, param) {
    let glides = cmd === TrackerEffect.TonePortamento || cmd === TrackerEffect.TonePortamentoVolumeSlide;
    if (glides) this.keepGlide(v, cmd === TrackerEffect.TonePortamento ? param : 0);
    if (volCmd === VolumeCommand.TonePortamento) this.keepGlide(v, Tables.ItVolumePorta[Math.min(vol, 9)]);
    if (vol !== 0 && (volCmd === VolumeCommand.PortamentoUp || volCmd === VolumeCommand.PortamentoDown)) this.keepSlide(v, vol << 2,
      !glides);
    if (param !== 0 && (cmd === TrackerEffect.PortamentoUp || cmd === TrackerEffect.PortamentoDown)) this.keepSlide(v, param, true);
  }

  // Whether a tone portamento and the slides up and down remember one parameter.
  get oneMemory() { return !this.score.profile.compatibleGxx && this.quirks.bits[Quirk.ItPortaMemoryShare] !== 0; }

  keepSlide(v, param, alsoGlide) {
    this.vi[v + V.Up] = param;
    this.vi[v + V.Down] = param;
    if (alsoGlide && this.oneMemory) this.vi[v + V.PortaSlide] = param;
  }

  keepGlide(v, param) {
    let value = param;
    if (this.oneMemory) {
      if (value === 0) value = this.vi[v + V.Up];
      this.vi[v + V.Up] = value & 255;
      this.vi[v + V.Down] = value & 255;
    }

    if (value !== 0) this.vi[v + V.PortaSlide] = value;
  }

  // Whether the parameters of slides were read before the row began.
  readBefore(c) { return c < this.score.channels && this.quirks.bits[Quirk.ItDoublePortamentoSlides] !== 0; }

  // Tone portamento.
  glideTo(c, written) {
    let v = c * V.Size;
    this.vi[v + V.Porta] = 1;
    if (!this.readBefore(c)) this.keepGlide(v, written);
    let speed = this.vi[v + V.PortaSlide];
    if (this.tuned(v)) {
      this.glideTuned(v, speed);
      return;
    }

    if (this.vi[v + V.Opl] !== 0 && Engine.isNote(this.vi[v + V.RowNote])
      && this.quirks.bits[Quirk.St3TonePortaWithAdlibNote] !== 0) return;
    let period = this.vi[v + V.Period], target = this.vi[v + V.PortaTarget];
    if (period !== 0 && target !== 0 && this.moves) {
      let rise = this.score.hertz ? speed * 4 : -speed * 4;
      if (speed === 0 && this.vi[v + V.RowCmd] === TrackerEffect.TonePortamentoVolumeSlide
        && this.quirks.bits[Quirk.ItDoublePortamentoSlides] !== 0) {
        // Lxx of IT without a speed: a pitch below its goal is there at once, one above it falls 1 Hz a tick with linear slides
        if (period > 1 && this.score.linear) period--;
        if (period < target) period = target;
      } else if (period < target || this.vi[v + V.PortaReached] !== 0) {
        period = Math.min(this.slidePeriod(period, rise, true), target);
      } else if (period > target) {
        period = this.slidePeriod(period, -rise, true);
        if (period < target) period = target;
        if (period === target && this.quirks.bits[Quirk.Ft2PortaDirection] !== 0) this.vi[v + V.PortaReached] = 1;
      }

      this.vi[v + V.Period] = period;
    }

    if (this.vi[v + V.Period] === target && (this.quirks.bits[Quirk.ItPortaTargetReached] !== 0
      || this.score.isMod)) this.vi[v + V.PortaTarget] = 0;
  }

  // The parameter is the number of fine steps in a row, or of notes with glissando.
  glideTuned(v, speed) {
    let left = this.vi[v + V.PortaTarget];
    if (speed === 0 || left === 0) return;
    if (this.tick === 0) this.vi[v + V.TuneSlide] = 0;
    let now = Math.trunc((this.tick + 1) * speed / Math.max(1, this.gi[G.Speed]));
    if (this.vi[v + V.Glissando] !== 0) now *= this.score.tuningOf(this.vi[v + V.Instr]).fineSteps + 1;
    let step = now - this.vi[v + V.TuneSlide];
    this.vi[v + V.TuneSlide] = now;
    step = Math.min(step, Math.abs(left));
    if (left < 0) step = -step;
    this.vi[v + V.TuneSteps] += step;
    this.vi[v + V.PortaTarget] = left - step;
  }

  // Vibrato: speed and depth in one parameter.
  swingPitch(v, param, fine) {
    this.vi[v + V.Vibrato] = 1;
    if ((param & 15) !== 0) {
      this.vi[v + V.VibratoDepth] = (param & 15) * (fine && !(this.quirks.bits[Quirk.St3VibratoMemory] !== 0) ? 1 : 4);
    }
    if ((param & 0xF0) !== 0) this.vi[v + V.VibratoSpeed] = param >> 4;
  }

  // A volume slide. One of the volume column that keeps its parameter to itself takes nothing from the memory either.
  slideVolume(v, written, remember) {
    let param = written;
    if (remember) {
      if (param === 0) param = this.vi[v + V.VolumeSlide];
      else this.vi[v + V.VolumeSlide] = param;
    }

    let volume = this.vi[v + V.Volume];
    if (this.score.isMod || this.score.isXm) param = (param & 0xF0) !== 0 ? param & 0xF0 : param & 15;
    else if ((param & 15) === 15) {
      if ((param & 0xF0) !== 0) {
        this.fineVolume(v, param >> 4, 1, false);
        return;
      }

      if (this.first && !this.score.profile.fastVolumeSlides) volume -= 60;
    } else if ((param & 0xF0) === 0xF0) {
      if ((param & 15) !== 0) {
        this.fineVolume(v, param & 15, -1, false);
        return;
      }

      if (this.first && !this.score.profile.fastVolumeSlides) volume += 60;
    }

    if (!this.first || this.score.profile.fastVolumeSlides) {
      if ((param & 15) === 0) volume += param >> 2;
      else if (!this.score.isIt || (param & 0xF0) === 0) volume -= (param & 15) * 4;
      if (this.score.isMod) this.vi[v + V.Quick] = 1;
    }

    this.vi[v + V.Volume] = Math.min(256, Math.max(0, volume));
  }

  // The volume part of Kxy and Lxy.
  slideCombined(v, param) {
    if (this.first && this.quirks.bits[Quirk.S3mIgnoreCombinedFineSlides] !== 0) return;
    this.slideVolume(v, param, true);
  }

  fineVolume(v, written, way, column) {
    // only FT2 has a memory for each way
    let param = written, at = v + (way > 0 || !this.score.isXm ? V.FineVolUp : V.FineVolDown);
    if (column && !this.score.isXm) at = v + V.VolumeColumn;
    if (param !== 0) this.vi[at] = param;
    else param = this.vi[at];
    if (!this.first) return;
    this.vi[v + V.Volume] = Math.min(256, Math.max(0, this.vi[v + V.Volume] + param * 4 * way));
    if (this.score.isMod) this.vi[v + V.Quick] = 1;
  }

  slidePan(v, written, remember) {
    let param = written, step = 0;
    if (param === 0 && remember) param = this.vi[v + V.PanSlide];
    else if (remember) this.vi[v + V.PanSlide] = param;
    let left = param >> 4, right = param & 15;
    if (this.score.isXm) {
      // FT2 turns it round: the first digit goes right, and goes first
      if (this.first) return;
      step = left !== 0 ? left * 4 : -right * 4;
      if (this.quirks.bits[Quirk.Ft2PanSlide] !== 0) step = Math.trunc(step / 4);
    } else if (right === 15 && left !== 0) {
      if (this.first) step = -left * 4;
    } else if (left === 15 && right !== 0) {
      if (this.first) step = right * 4;
    } else if (!this.first) {
      if (right === 0) step = -left * 4;
      else if (!this.score.isIt || left === 0) step = right * 4;
    }

    if (step === 0) return;
    this.vi[v + V.Pan] = Math.min(256, Math.max(0, this.vi[v + V.Pan] + step));
    this.vi[v + V.KeepPan] = 0;
  }

  // The step of a slide with fine forms: x up, y down, both at the ticks that are theirs.
  stepOf(param) {
    let up = param >> 4, down = param & 15;
    if (down === 15 && up !== 0) return this.first ? up : 0;
    if (up === 15 && down !== 0) return this.first ? -down : 0;
    if (this.first) return 0;
    if (this.score.isIt && up !== 0 && down !== 0) return 0;
    return up !== 0 && !(down !== 0 && this.score.isS3m) ? up : -down;
  }

  slideChannel(v, written) {
    let param = written;
    if (param !== 0) this.vi[v + V.ChanSlide] = param;
    else param = this.vi[v + V.ChanSlide];
    let step = this.stepOf(param);
    if (step === 0) return;
    this.vi[v + V.ChanVolume] = Math.min(64, Math.max(0, this.vi[v + V.ChanVolume] + step));
  }

  slideGlobal(v, written) {
    let param = written;
    let own = this.quirks.bits[Quirk.PerChannelGlobalVolSlide] !== 0;
    if (param === 0) param = own ? this.vi[v + V.GlobalSlide] : this.gi[G.GlobalSlide];
    else if (own) this.vi[v + V.GlobalSlide] = param;
    else this.gi[G.GlobalSlide] = param;
    if (this.score.isXm) param = (param & 0xF0) !== 0 ? param & 0xF0 : param & 15;
    let step = this.score.isXm ? this.first ? 0 : (param & 0xF0) !== 0 ? param >> 4 : -(param & 15) : this.stepOf(param);
    if (this.score.isS3m && !this.first && (param & 0xF0) !== 0) step = (param & 15) === 15
      || (param >> 4 === 15 && (param & 15) !== 0) ? 0 : param >> 4;
    this.gi[G.GlobalVolume] = Math.min(256, Math.max(0, this.gi[G.GlobalVolume] + step * (this.score.isIt ? 2 : 4)));
  }

  globalTo(param) {
    let value = this.score.isIt ? param : param * 2;
    if (value <= 128) this.gi[G.GlobalVolume] = value * 2;
    else if (!this.score.isIt && !this.score.isS3m) this.gi[G.GlobalVolume] = 256;
  }

  // 8xx and Xxx.
  panTo(v, param) {
    if (!this.score.isS3m) {
      this.setPan(v, param, true);
      return;
    }

    if (param <= 0x80) this.setPan(v, param * 2, true);
    else if (param === 0xA4) {
      this.setPan(v, 128, true);
      if (!(this.quirks.bits[Quirk.ModIgnorePanning] !== 0)) this.vi[v + V.Surround] = 1;
    } else this.setPan(v, this.vi[v + V.Pan], true);
  }

  // Sets the pan, 0 to 256; wide is true for a pan of 8 bits, which always ends surround.
  setPan(v, pan, wide) {
    if (this.quirks.bits[Quirk.ModIgnorePanning] !== 0) return;
    if (this.gi[G.SurroundAll] === 0 && (wide || this.quirks.bits[Quirk.PanOverride] !== 0)) this.vi[v + V.Surround] = 0;
    this.vi[v + V.Pan] = Math.min(256, Math.max(0, pan));
    this.vi[v + V.Quick] = 1;
    this.vi[v + V.KeepPan] = 0;
    if (!(this.quirks.bits[Quirk.PanOverride] !== 0)) return;
    this.vi[v + V.PanSwing] = 0;
    this.vi[v + V.PanbrelloOffset] = 0;
  }

  // +xx and *xx: the fine tune of the channel, 0x8000 in the middle.
  tuneTo(c, param, smooth) {
    let v = c * V.Size;
    let all = this.extended(c, param, 1), value = all % 1099511627776;
    let goal = Math.min(65535, all >= 1099511627776 ? value : value * 256);
    if (smooth) {
      // the ticks that S6x and SEx add count as well (SetFinetune, Snd_fx.cpp 4477-4494 of OpenMPT)
      let left = this.ticksOnRow - this.tick;
      if (left > 1) goal = this.vi[v + V.Finetune] + Math.trunc((goal - this.vi[v + V.Finetune]) / left);
    }

    this.vi[v + V.Finetune] = goal;
  }

  isKept(c) {
    if (c < this.score.ear) return true;
    if (c < this.score.spare) return false;
    let v = c * V.Size, owner = this.vi[v + V.Owner];
    return owner <= this.score.ear && (this.vi[v + V.Length] !== 0 || owner !== 0 || this.vi[v + V.PlugNote] !== 0);
  }

  // Writes the engine.
  save(to) {
    to.put(this.frame);
    to.put(this.lost);
    to.putInts(this.clock.state);
    if (this.outer.runs) to.put(this.outer.steady);
    to.putInts(this.gi);
    let count = 0;
    for (let c = 0; c < this.score.voices; c++) count += this.isKept(c) ? 1 : 0;
    to.put(count);
    for (let c = 0; c < this.score.voices; c++) {
      if (!this.isKept(c)) continue;
      to.put(c);
      for (let i = 0; i < V.Size; i++) to.put(i === V.Muted || i === V.MuteLeft ? 0 : this.vi[c * V.Size + i]);
      for (let i = 0; i < W.Size; i++) to.putDouble(this.vd[c * W.Size + i]);
    }

    this.saveTurned(to);
    this.rests.save(to);
    if (this.paula !== null) {
      count = 0;
      for (let c = 0; c < this.score.voices; c++) count += this.isKept(c) && this.paula.isUsed(c) ? 1 : 0;
      to.put(count);
      for (let c = 0; c < this.score.voices; c++) {
        if (!this.isKept(c) || !this.paula.isUsed(c)) continue;
        to.put(c);
        let at = to.room(PaulaBank.words);
        if (at + PaulaBank.words <= to.words.length) this.paula.save(c, to.words, at);
      }
    }

    if (this.opl === null) return;
    let from = to.room(this.opl.stateWords);
    if (from + this.opl.stateWords <= to.words.length) this.opl.save(to.words, from);
  }

  // The frames that EFx turned: sample, word of 32 frames, marks.
  saveTurned(to) {
    let count = 0;
    for (let i = 0; i < this.turned.marks.length; i++) {
      for (const marks of this.turned.marks[i]) count += marks !== 0 ? 1 : 0;
    }

    to.put(count);
    for (let i = 0; i < this.turned.marks.length; i++) {
      for (let word = 0; word < this.turned.marks[i].length; word++) {
        if (this.turned.marks[i][word] === 0) continue;
        to.put(i);
        to.put(word);
        to.put(this.turned.marks[i][word]);
      }
    }
  }

  // Reads the engine into one that is new.
  load(from) {
    this.frame = from.take(0, 1 * 2 ** 52);
    this.lost = from.takeInt(0, 2147483647);
    from.takeInts(this.clock.state);
    if (!this.clock.isPossible) from.good = false;
    if (this.outer.runs) this.outer.steady = from.take(0, 1 * 2 ** 52);
    from.takeInts(this.gi);
    if (this.gi[G.Left] < 0 || this.gi[G.Outside] < 0 || this.gi[G.Outside] > this.options.notes.length
      || this.gi[G.Speed] < 1 || this.gi[G.Tempo] < 1) from.good = false;
    if (this.gi[G.Pattern] < -1 || this.gi[G.Pattern] >= this.score.module.patterns.length
      || this.gi[G.Row] < 0 || this.gi[G.Order] < 0) from.good = false;
    if (this.gi[G.NextOrder] < 0 || this.gi[G.NextRow] < 0 || this.gi[G.Pass] < 0 || this.gi[G.Random] === 0) from.good = false;
    if (!Engine.within(this.gi[G.LastMoved], this.score.voices - 1) || !Engine.within(this.gi[G.OldFilter],
      1) || !this.isMasterPossible()) from.good = false;
    let count = from.takeInt(0, this.score.voices), last = -1;
    for (let n = 0; n < count && from.good; n++) {
      let c = from.takeInt(last + 1, this.score.voices - 1), v = c * V.Size;
      last = c;
      for (let i = 0; i < V.Size; i++) this.vi[v + i] = from.takeInt(-2147483648, 2147483647);
      for (let i = 0; i < W.Size; i++) this.vd[c * W.Size + i] = from.takeDouble();
      if (!this.isPossible(v)) from.good = false;
    }

    count = from.takeInt(0, Math.max(0, this.turned.words));
    for (let n = 0; n < count && from.good; n++) {
      let sample = from.takeInt(0, this.turned.marks.length - 1);
      let word = from.takeInt(0, Math.max(0, this.turned.marks[sample].length - 1)), marks = from.takeInt(-2147483648, 2147483647);
      if (word < this.turned.marks[sample].length) this.turned.set(sample, word, marks);
      else from.good = false;
    }

    this.rests.load(from, this.frame, this.score.voices, this.score.channels);
    if (this.paula !== null) {
      count = from.takeInt(0, this.score.voices);
      for (let n = 0; n < count && from.good; n++) {
        let c = from.takeInt(0, this.score.voices - 1);
        if (!from.fits(PaulaBank.words)) return;
        if (!this.paula.load(c, from.words, from.at)) from.good = false;
        from.at += PaulaBank.words;
      }
    }

    if (this.opl === null || !from.fits(this.opl.stateWords)) return;
    if (!this.opl.load(from.words, from.at)) from.good = false;
    from.at += this.opl.stateWords;
  }

  // Whether the glide of the global volume can be as it was read.
  isMasterPossible() { return Engine.within(this.gi[G.MasterFrom],
    Engine.whole) && this.gi[G.MasterGoal] >= -1 && this.gi[G.MasterGoal] <= Engine.whole && Engine.within(this.gi[G.MasterLeft],
    this.gi[G.MasterFrames]) && (this.gi[G.MasterLeft] === 0 || this.gi[G.MasterFrames] > 0); }

  static within(value, most) { return value >= 0 && value <= most; }

  // Whether the numbers of a voice point at things that are there.
  isPossible(v) {
    let sample = this.vi[v + V.Sample], length = this.vi[v + V.Length], start = this.vi[v + V.LoopStart], end = this.vi[v + V.LoopEnd];
    if (!Engine.within(sample, this.score.samples.length - 1) || !Engine.within(this.vi[v + V.Swap],
      this.score.samples.length - 1)) return false;
    if (!Engine.within(this.vi[v + V.Instr], this.score.instruments.length - 1) || !Engine.within(this.vi[v + V.Owner],
      this.score.spare)) return false;
    // a voice that is over keeps the loop of the sound it had: nobody reads it before the next sound brings its own
    let longest = length === 0 ? 2147483647 : Math.max(1, Engine.framesOf(this.score.samples[sample]));
    if (!Engine.within(length, Math.max(1, Engine.framesOf(this.score.samples[sample]))) || start < 0 || !Engine.within(end, longest)) return false;
    if (this.vi[v + V.Loop] !== 0 && start >= end) return false;
    if (Math.abs(this.vi[v + V.Bent]) > Score.mostCents || !Engine.within(this.vi[v + V.Finetune], 65535)) return false;
    if (this.vi[v + V.Pos] < -1073741824 || this.vi[v + V.Pos] > 1073741823) return false;
    let part = this.vd[Math.trunc(v / V.Size) * W.Size + W.Frac], step = this.vd[Math.trunc(v / V.Size) * W.Size + W.IncFrac];
    if (part < 0 || part >= 4294967296.0 || step < 0 || step >= 4294967296.0 || this.vi[v + V.Inc] < 0) return false;
    return Engine.within(this.vi[v + V.Kernel], 5) && Engine.within(this.vi[v + V.AutoPos], 255) && Engine.within(this.vi[v + V.Macro],
      15) && Engine.within(this.vi[v + V.PlugNote], 127) && Engine.within(this.vi[v + V.PlugArp],
      127) && Engine.within(this.vi[v + V.PlugChannel], 16) && Engine.within(this.vi[v + V.PlugSlot],
      255) && this.vi[v + V.VolPos] >= 0 && this.vi[v + V.PanPos] >= 0
      && this.vi[v + V.PitchPos] >= 0 && Engine.within(this.vi[v + V.Cutoff], 127) && Engine.within(this.vi[v + V.Resonance],
      127) && Engine.within(this.vi[v + V.RealPan], 256) && this.vi[v + V.Ramp] >= 0 && Engine.within(this.vi[v + V.LoopRow],
      ModelLimits.Rows) && this.vi[v + V.LoopCount] >= 0;
  }

  moveVoice(c) {
    let v = c * V.Size, w = c * W.Size;
    let outside = c >= this.score.channels && c < this.score.spare;
    this.beat = outside ? this.vi[v + V.OwnTick] - 1 : this.tick;
    this.opens = outside ? this.beat === 0 : this.first;
    if (this.plugins !== null && this.vi[v + V.Trigger] !== 0) this.plugVolume(c);
    if (this.vi[v + V.Period] === 0 && this.vi[v + V.PlugNote] === 0
      && this.vd[w + W.GainL] === 0 && this.vd[w + W.GainR] === 0) this.vi[v + V.Length] = 0;
    let sounds = this.vi[v + V.Length] !== 0;
    if (!sounds && this.vi[v + V.PlugNote] === 0) {
      this.leaveRest(c, 0);
      this.vi[v + V.Owner] = 0;
      this.standStill(c);
      this.filterOfNote(c);
      this.runMacros(c);
      // the vibrato of a silent channel goes on, for the note that comes (ReadNote, Sndmix.cpp 2356-2374 of OpenMPT)
      this.pitch = 0;
      if (c < this.score.channels) {
        this.swingVibrato(v);
        // and so do its envelopes, outside IT (Sndmix.cpp 2464-2470)
        let ins = this.vi[v + V.Instr];
        if (ins !== 0 && !(this.quirks.bits[Quirk.ItEnvelopePosition] !== 0)) this.advanceEnvelopes(v, this.score.instruments[ins]);
      }

      this.leaveTick(v);
      return;
    }

    let ins = this.vi[v + V.Instr], inst = this.vi[v + V.InstVolume];
    let mine = this.score.instruments[ins];
    let whole = inst / 8192.0;
    this.swingVolumeAndPan(v);
    if (this.quirks.bits[Quirk.ItSwing] !== 0) {
      whole = Math.min(64, Math.max(0, Math.trunc(inst / 128) + this.vi[v + V.VolSwing])) / 64.0;
    }
    let volume = this.vi[v + V.Volume];
    if (this.quirks.bits[Quirk.MptOldSwingBehaviour] !== 0 && !(this.quirks.bits[Quirk.ItSwing] !== 0)) volume = Math.min(256,
      Math.max(0, volume + this.vi[v + V.VolSwing]));
    volume = Math.min(256, Math.max(0, this.tremoloOf(v, volume)));
    volume = this.tremorNow(v, volume);
    let level = volume / 256.0;
    if (ins !== 0) {
      if (this.quirks.bits[Quirk.ItEnvelopePosition] !== 0) this.advanceEnvelopes(v, mine);
      level *= this.volumeEnvelope(v, mine);
      level *= this.fadeNow(v, mine);
      this.panEnvelope(v, mine);
      let note = this.vi[v + V.Note], separation = mine.source.pitchPanSeparation;
      if (!(this.quirks.bits[Quirk.ItPitchPan] !== 0) && separation !== 0 && note !== 0) {
        this.vi[v + V.RealPan] = Math.min(256, Math.max(0, this.vi[v
          + V.RealPan] + Math.trunc((note - mine.source.pitchPanCenter) * separation / 2)));
      }
    } else if (this.vi[v + V.Fading] !== 0) {
      this.vi[v + V.Fade] = 0;
      level = 0;
    }

    level *= whole * (this.vi[v + V.ChanVolume] / 64.0);
    this.ownLevel = this.score.byMaster ? level : level * (this.gi[G.GlobalVolume] / 256.0);
    this.vd[w + W.Level] = level * (this.gi[G.GlobalVolume] / 256.0);
    this.limitPeriod(v);
    this.pitch = this.vi[v + V.Period];
    this.pitchPart = 0;
    this.sway = 1;
    let pitched = this.pitch !== 0 && (sounds || this.vi[v + V.PlugNote] !== 0);
    if (pitched) this.shapeNote(v);
    this.swingPan(v);
    if (this.vi[v + V.Surround] !== 0 && this.gi[G.SurroundAll] === 0
      && this.quirks.bits[Quirk.ItNoSurroundPan] !== 0) this.vi[v + V.RealPan] = 128;
    this.filterOfNote(c);
    this.runMacros(c);
    if (pitched) {
      this.pitchEnvelope(c, mine);
      this.swingVibrato(v);
      this.swingSample(v);
      this.setStep(c);
    } else {
      if (c < this.score.channels) this.swingVibrato(v);
      this.vi[v + V.Inc] = 0;
      this.vd[w + W.IncFrac] = 0;
    }

    if (this.vi[v + V.PlugNote] !== 0) {
      this.plugTremor(c, volume);
      this.plugArpeggio(c);
      this.movePlug(c);
    }

    if (ins !== 0 && !(this.quirks.bits[Quirk.ItEnvelopePosition] !== 0)) this.advanceEnvelopes(v, mine);
    // an FM note ends in the tick after the one that silences it, as a sample with its glide does
    let chipSounds = this.vi[v + V.Opl] !== 0 && level !== 0;
    if (this.vi[v + V.Opl] !== 0 && pitched) this.moveOpl(c, mine, level);
    let gone = !chipSounds && this.vi[v + V.Fading] !== 0 && this.vi[v + V.Fade] === 0 && this.vd[w + W.GainL] === 0 && this.vd[w + W.GainR] === 0;
    if (gone && (!(this.quirks.bits[Quirk.Ft2ProcessSilent] !== 0) || this.vi[v + V.Owner] !== 0)) this.vi[v + V.Length] = 0;
    // a glide to nothing at the end of a fade ends the note (Fastmix.cpp, MixChannel), and the next tick finds it over
    if (this.vi[v + V.Fading] !== 0 && this.vi[v + V.Fade] === 0 && (this.vd[w + W.GainL] !== 0 || this.vd[w + W.GainR] !== 0)) {
      this.vi[v + V.Fading] = 2;
    }

    if (this.score.isIt && this.score.byInstruments && this.vi[v + V.Sample] === 0) this.vi[v + V.Length] = 0;
    this.setKernel(v, mine);
    this.setGoals(c);

    // a note in the background that can no longer be heard ends, so that its envelopes stand still for a carry
    if (c >= this.score.spare && (this.vi[v + V.Volume] === 0
      || this.vi[v + V.ChanVolume] === 0 || this.vi[v + V.InstVolume] === 0)) this.vi[v + V.Length] = 0;
    this.leaveTick(v);
  }

  // The limits of the period of a channel itself; ST3 has them for the sound only.
  limitPeriod(v) {
    let period = this.vi[v + V.Period];
    if (this.score.hertz || period === 0) return;
    if (period < this.score.minPeriod && !this.score.isS3m) this.vi[v + V.Period] = this.score.minPeriod;
    else if (period >= this.score.maxPeriod && this.quirks.bits[Quirk.ApplyUpperPeriodLimit] !== 0) this.vi[v
      + V.Period] = this.score.maxPeriod;
  }

  // What holds for one tick only.
  leaveTick(v) {
    this.vi[v + V.WasOff] = this.vi[v + V.KeyOff];
    this.vi[v + V.Quick] = 0;
    if (this.vi[v + V.Length] === 0) this.vi[v + V.Sounding] = 0;
    this.vi[v + V.FilterFresh] = 0;
  }

  // The random part of volume and pan: added to the channel itself except in the ways of IT and of older OpenMPT.
  swingVolumeAndPan(v) {
    let apart = this.quirks.bits[Quirk.ItSwing] !== 0 || this.quirks.bits[Quirk.MptOldSwingBehaviour] !== 0;
    if (!apart && this.vi[v + V.VolSwing] !== 0) {
      this.vi[v + V.Volume] = Math.min(256, Math.max(0, this.vi[v + V.Volume] + this.vi[v + V.VolSwing]));
      this.vi[v + V.VolSwing] = 0;
    }

    let pan = Math.min(256, Math.max(0, this.vi[v + V.Pan] + this.vi[v + V.PanSwing]));
    if (!apart) {
      this.vi[v + V.Pan] = pan;
      this.vi[v + V.PanSwing] = 0;
    }

    this.vi[v + V.RealPan] = pan;
  }

  // One value of a wave.
  waveAt(wave, position) {
    let kind = wave & 3;
    if (this.quirks.bits[Quirk.ItWaves] !== 0) {
      let at = position & 255;
      return (kind === 1 ? 64 - Math.trunc((at + 1) / 2) : kind === 2
        ? (at < 128 ? 64 : 0) : kind === 3 ? this.randomWave() : Tables.ItSine[at]);
    }

    let place = position & 63;
    return (kind === 1 ? (place < 32 ? 0 : 255) - place * 4 : kind === 2
      ? (place < 32 ? 127 : -127) : kind === 3 ? Tables.ModRandom[place] : Tables.ModSine[place]);
  }

  // Whether a swing goes on at this tick.
  get swingsOn() { return !this.opens || (this.score.isIt && !this.score.profile.oldEffects); }

  tremoloOf(v, volume) {
    if (this.vi[v + V.Tremolo] === 0 || (this.opens && this.score.isPt)) return volume;
    let result = volume, position = this.vi[v + V.TremoloPos];
    if (volume > 0 || this.quirks.bits[Quirk.ItWaves] !== 0) {
      let delta = this.waveAt(this.vi[v + V.TremoloWave], position);
      if ((this.vi[v + V.TremoloWave] & 3) === 1 && this.quirks.bits[Quirk.Ft2ModTremoloRampWaveform] !== 0) {
        // FT2 looks at the vibrato here, and we do as it does
        let ramp = position * 4 & 127, other = this.vi[v + V.VibratoPos];
        if (!this.opens && this.vi[v + V.Vibrato] !== 0) other += this.vi[v + V.VibratoSpeed];
        if ((other & 63) >= 32) ramp ^= 127;
        delta = (position & 63) >= 32 ? -ramp : ramp;
      }

      result += Math.trunc(delta * this.vi[v + V.TremoloDepth] / (this.score.isXm
        || this.score.isMod || this.quirks.bits[Quirk.ItWaves] !== 0 ? 32 : 64));
    }

    if (this.swingsOn) {
      this.vi[v + V.TremoloPos] = (position + this.vi[v + V.TremoloSpeed] * (this.quirks.bits[Quirk.ItWaves] !== 0 ? 4 : 1)) & 255;
    }
    return result;
  }

  tremorNow(v, volume) {
    let count = this.vi[v + V.TremorCount], param = this.vi[v + V.Tremor], on = param >> 4, off = param & 15;
    let runs = this.vi[v + V.Command] === Engine.tremors, silent = false;
    if (this.quirks.bits[Quirk.Ft2Tremor] !== 0) {
      if ((count & 0x80) === 0) return volume;
      if (!this.opens && runs) {
        count &= ~0x20;
        count = count === 0x80 ? on | 0xC0 : count === 0xC0 ? off | 0x80 : count - 1;
        this.vi[v + V.TremorCount] = count;
        this.vi[v + V.Quick] = 1;
      }

      return (count & 0xE0) === 0x80 ? 0 : volume;
    }

    if (!runs) return volume;
    this.vi[v + V.Quick] = 1;
    if (this.quirks.bits[Quirk.ItTremor] !== 0) {
      if ((count & 0x80) !== 0 && this.vi[v + V.Length] !== 0) {
        count = count === 0x80 ? on | 0xC0 : count === 0xC0 ? off | 0x80 : count - 1;
        this.vi[v + V.TremorCount] = count;
      }

      return (count & 0xC0) === 0x80 ? 0 : volume;
    }

    let all = on + off;
    if (!this.score.isIt || this.score.profile.oldEffects) {
      all += 2;
      on++;
    }

    if (this.score.isXm) {
      if (this.opens) count = Math.max(0, count - 1);
      else this.vi[v + V.TremorCount] = (count + 1) & 255;
      silent = count % Math.max(1, all) >= on;
    } else {
      if (count >= all) count = 0;
      silent = count >= on;
      this.vi[v + V.TremorCount] = count + 1;
    }

    return silent ? 0 : volume;
  }

  // Whether an envelope counts: S77 and its like only hold it still in IT, and so does the held pan of FT2.
  envelopeCounts(v, envelope, on) { return envelope.ticks.length > 0
    && (this.vi[v + on] !== 0 || (envelope.on && (this.quirks.bits[Quirk.ItEnvelopePosition] !== 0
    || this.quirks.bits[Quirk.Ft2PanSustainRelease] !== 0))); }

  volumeEnvelope(v, mine) {
    let envelope = mine.volume;
    let early = this.quirks.bits[Quirk.ItEnvelopePosition] !== 0;
    if (!this.envelopeCounts(v, envelope, V.VolOn) || (early && this.vi[v + V.VolPos] === 0)) return 1;
    let at = this.vi[v + V.VolPos] - (early ? 1 : 0), saved = this.vi[v + V.VolRelease];
    let value = envelope.at(at, 4);
    if (envelope.releaseTick >= 0 && saved >= 0) {
      let node = envelope.releaseValue;
      if (at === envelope.releaseTick) value = node;
      if (this.quirks.bits[Quirk.LegacyReleaseNode] !== 0) value = saved / 4.0 + (value - node) * 2;
      else value = node > 0 ? Math.floor(saved * value / node) / 4 : 0;
    }

    return Math.min(128.0, Math.max(0.0, value)) / 64;
  }

  fadeNow(v, mine) {
    if (this.vi[v + V.Fading] === 0) return 1;
    let speed = mine.source.fadeout;
    if (speed !== 0) this.vi[v + V.Fade] = Math.max(0, this.vi[v + V.Fade] - speed * 2);
    else if (this.vi[v + V.Fade] !== 0) return 1;
    return this.vi[v + V.Fade] / 65536.0;
  }

  panEnvelope(v, mine) {
    let early = this.quirks.bits[Quirk.ItEnvelopePosition] !== 0;
    if (!this.envelopeCounts(v, mine.pan, V.PanOn) || (early && this.vi[v + V.PanPos] === 0)) return;
    let value = mine.pan.at(this.vi[v + V.PanPos] - (early ? 1 : 0), 1);
    let pan = this.vi[v + V.RealPan], room = pan >= 128 ? 256 - pan : pan;
    this.vi[v + V.RealPan] = Math.min(256, Math.max(0, pan + ((value * room / 32) | 0)));
  }

  // The pitch envelope moves the pitch, or the filter when it is one for that.
  pitchEnvelope(c, mine) {
    let v = c * V.Size, w = c * W.Size, value = 0;
    let early = this.quirks.bits[Quirk.ItEnvelopePosition] !== 0, filter = this.vi[v + V.PitchFilter] !== 0;
    let counts = this.vi[v + V.Instr] !== 0 && this.envelopeCounts(v, mine.pitch, V.PitchOn);
    if (counts && early && this.vi[v + V.PitchPos] === 0) {
      // IT sets the filter as if the envelope was halfway
      counts = filter && this.quirks.bits[Quirk.ItStoppedFilterEnvAtStart] !== 0;
    } else if (counts) {
      value = (mine.pitch.at(this.vi[v + V.PitchPos] - (early ? 1 : 0), 8) * 8 | 0);
    }

    if (!counts || !filter) {
      if (this.steered(c)) this.setFilter(v, w, 256, this.vi[v + V.Filter] === 0);
      if (!counts) return;
      let size = Math.min(255, Math.abs(value));
      let tuning = this.score.tuningOf(this.vi[v + V.Instr]);
      if (tuning === null) {
        this.pitch = this.scaled((value > 0) === this.score.hertz ? Tables.SlideUp[size] : Tables.SlideDown[size]);
      } else {
        // in a tuning the envelope counts in fine steps of it
        let at = this.vi[v + V.Note] - 61, steps = this.vi[v + V.TuneSteps];
        this.sway *= tuningRatiosOf(tuning, at, steps + value) / tuningRatiosOf(tuning, at, steps);
      }

      return;
    }

    let open = this.setFilter(v, w, value, this.vi[v + V.Filter] === 0);
    if (open >= 0 && this.vi[v + V.Opl] !== 0) this.opl?.modulation(c, Math.trunc(open / 4));
  }

  // Whether a curve from outside moves the cutoff of a voice.
  steered(c) {
    if (this.controls === null) return false;
    let channel = this.channelOf(c);
    return this.controls.has(0, TrackerControl.Cutoff) || (channel >= 1 && this.controls.has(channel, TrackerControl.Cutoff));
  }

  // The filter that a struck note starts with: that of its instrument, or what its channel has.
  filterOfNote(c) {
    let v = c * V.Size, ins = this.vi[v + V.Instr];
    if (this.vi[v + V.FilterFresh] === 0) return;
    let uses = this.gi[G.OldFilter] === 0;
    if (ins !== 0) {
      let source = this.score.instruments[ins].source;
      if (source.cutoff !== null || source.resonance !== null) uses = true;
      this.takeFilter(v, source);
      if (uses && source.filter !== FilterMode.Unchanged) this.vi[v + V.HighPass] = source.filter === FilterMode.HighPass ? 1 : 0;
    } else {
      this.vi[v + V.VolSwing] = 0;
      this.vi[v + V.PanSwing] = 0;
      this.vi[v + V.CutSwing] = 0;
      this.vi[v + V.ResSwing] = 0;
    }

    if (!uses || (this.vi[v + V.Cutoff] >= 127 && !(this.quirks.bits[Quirk.ItFilter] !== 0))) return;
    if (this.setFilter(v, c * W.Size, 256, true) >= 0 && this.vi[v + V.Opl] !== 0) this.opl?.modulation(c,
      Math.trunc(this.vi[v + V.Cutoff] / 2));
  }

  // The pitch times a factor of 1/65536.
  scaled(factor) { return Math.min(0x3FFFFFFF, Math.max(1, Math.trunc(this.pitch * factor / 65536))); }

  advanceEnvelopes(v, mine) {
    this.advanceEnvelope(v, mine.volume, V.VolOn, V.VolPos, 0);
    this.advanceEnvelope(v, mine.pan, V.PanOn, V.PanPos, 1);
    this.advanceEnvelope(v, mine.pitch, V.PitchOn, V.PitchPos, 2);
  }

  advanceEnvelope(v, envelope, on, place, kind) {
    if (this.vi[v + on] === 0 || this.vi[v + on] === Engine.stuck || envelope.ticks.length === 0) return;
    let early = this.quirks.bits[Quirk.ItEnvelopePosition] !== 0, ended = false;
    let position = this.vi[v + place], last = envelope.lastTick;
    let holds = envelope.holdEnd >= 0;
    if (!early) {
      position++;
      if (envelope.loopEnd >= 0) {
        let escapes = holds && envelope.loopEnd === envelope.holdEnd
          && this.vi[v + V.KeyOff] !== 0 && this.quirks.bits[Quirk.Ft2EnvelopeEscape] !== 0;
        if (position === envelope.loopEnd + (this.score.isXm ? 0 : 1) && !escapes) position = envelope.loopStart;
      }

      if (holds && this.vi[v + V.KeyOff] === 0) {
        if (position === envelope.holdEnd + 1) {
          position = envelope.holdStart;
          if (kind === 1 && this.quirks.bits[Quirk.Ft2PanSustainRelease] !== 0) this.vi[v + on] = Engine.stuck;
        }
      } else if (position > last) {
        position = last;
        ended = true;
      }
    } else {
      let released = kind === 0 && this.vi[v + V.VolRelease] >= 0 && !(this.quirks.bits[Quirk.ReleaseNodePastSustainBug] !== 0);
      let start = last, end = last;
      if (holds && this.vi[v + V.WasOff] === 0 && !released) {
        start = envelope.holdStart;
        end = envelope.holdEnd + 1;
      } else if (envelope.loopEnd >= 0) {
        start = envelope.loopStart;
        end = envelope.loopEnd + 1;
      } else ended = position > end;

      if (position >= end) position = start;
      position++;
    }

    if (kind === 0 && ended) {
      if (this.score.isIt || this.vi[v + V.KeyOff] !== 0) this.vi[v + V.Fading] = 1;
      if (envelope.lastValue === 0 && (this.vi[v + V.Owner] !== 0 || this.score.isIt)) this.stopVoice(v);
    }

    this.vi[v + place] = position;
  }

  // Glissando, arpeggio and the limits of an Amiga.
  shapeNote(v) {
    let fine = this.vi[v + V.Fine], c5 = this.vi[v + V.C5];
    let steps = this.vi[v + V.Glissando] !== 0 && this.vi[v + V.Porta] !== 0
      && !this.tuned(v) && (!this.score.isPt || (this.rowGlides(v) && !this.opens));
    if (steps) {
      // rounded again only when the period changed, not when the rate of the sample did (cachedPeriod, Sndmix.cpp 2344-2350 of OpenMPT)
      if (this.vi[v + V.StepFrom] !== this.pitch) {
        this.vi[v + V.StepFrom] = this.pitch;
        this.vi[v + V.StepTo] = this.periodOf(this.noteFrom(this.pitch, fine, c5), fine, c5);
      }

      this.pitch = this.vi[v + V.StepTo];
    }

    if (this.vi[v + V.Command] === Engine.arpeggiates) this.arpeggiate(v);
    if (!this.score.profile.amigaLimits || this.pitch === Engine.noPeriod) return;
    let low = 452, high = 3424;
    if (this.score.isMod) {
      low = Math.max(low, Math.trunc(Tables.TunedPeriods[(fine & 15) * 12 + 11] / 2));
      high = Tables.TunedPeriods[(fine & 15) * 12] * 2;
    }

    this.pitch = Math.min(high, Math.max(low, this.pitch));
    this.vi[v + V.Period] = Math.min(high, Math.max(low, this.vi[v + V.Period]));
  }

  arpeggiate(v) {
    let both = this.vi[v + V.Arpeggio], fine = this.vi[v + V.Fine], c5 = this.vi[v + V.C5], speed = Math.max(1, this.gi[G.Speed]);
    if (this.tuned(v)) {
      let go = this.beat % 3 === 1 ? both >> 4 : this.beat % 3 === 2 ? both & 15 : 0;
      let tuning = this.score.tuningOf(this.vi[v + V.Instr]);
      let at = this.vi[v + V.Note] - 61;
      if (go !== 0) {
        this.sway *= tuningRatiosOf(tuning, at + go, this.vi[v + V.TuneSteps]) / tuningRatiosOf(tuning, at, this.vi[v + V.TuneSteps]);
      }
      return;
    }

    if (this.quirks.bits[Quirk.ItArpeggio] !== 0) {
      let now = this.beat % this.span % 3, steps = now === 1 ? both >> 4 : now === 2 ? both & 15 : 0;
      if (steps === 0) return;
      let factor = Tables.SlideUp[steps * 16];
      let moved = this.score.hertz ? this.pitch * factor / 65536 : this.pitch * 65536.0 / factor;
      this.pitch = (Math.min(1073741823.0, Math.max(1.0, Math.floor(moved + 0.5))) | 0);
      return;
    }

    if (this.quirks.bits[Quirk.Ft2Arpeggio] !== 0) {
      if (this.opens) return;
      let place = speed - this.beat % speed;
      place = place > 16 ? 2 : place === 16 ? 0 : place % 3;
      if (place === 0) return;
      let up = place === 1 ? both >> 4 : both & 15;
      let goal = this.noteFrom(this.pitch, fine, c5) + up;
      this.pitch = this.periodOf(goal, fine, c5);
      if (goal >= 109) this.pitch = Math.max(this.pitch, this.periodOf(109, 0, c5));
      return;
    }

    let note = this.score.isMod ? this.noteFrom(this.pitch, fine, c5) : this.vi[v + V.Note];
    note += this.beat % 3 === 1 ? both >> 4 : this.beat % 3 === 2 ? both & 15 : 0;
    if (note === this.vi[v + V.Note] && !(this.quirks.bits[Quirk.St3PortaAfterArpeggio] !== 0)) return;
    if (this.quirks.bits[Quirk.PtArpeggioWrap] !== 0) {
      if (note === 85) {
        this.pitch = Engine.noPeriod;
        return;
      }

      if (note > 85) note -= 37;
    }

    this.pitch = this.periodOf(note, fine, c5);
    if (this.quirks.bits[Quirk.St3PortaAfterArpeggio] !== 0) this.vi[v + V.ArpNote] = note;
  }

  swingPan(v) {
    let delta = this.vi[v + V.PanbrelloOffset];
    if (this.vi[v + V.Panbrello] !== 0) {
      let position = this.vi[v + V.PanbrelloPos];
      delta = this.waveAt(this.vi[v + V.PanbrelloWave], this.quirks.bits[Quirk.ItWaves] !== 0 ? position : (position + 16) >> 2);
      if (this.quirks.bits[Quirk.ItSampleAndHoldPanbrello] !== 0 && (this.vi[v + V.PanbrelloWave] & 3) === 3) {
        if (position === 0 || position >= this.vi[v + V.PanbrelloSpeed]) {
          position = 0;
          this.vi[v + V.PanbrelloRandom] = delta;
        }

        position++;
        delta = this.vi[v + V.PanbrelloRandom];
      } else position += this.vi[v + V.PanbrelloSpeed];

      this.vi[v + V.PanbrelloPos] = position & 255;
      if (this.quirks.bits[Quirk.ItPanbrelloHold] !== 0) this.vi[v + V.PanbrelloOffset] = delta;
    }

    if (delta !== 0) {
      this.vi[v + V.RealPan] = Math.min(256, Math.max(0, Math.trunc((delta * this.vi[v
        + V.PanbrelloDepth] + 2) / 8) + this.vi[v + V.RealPan]));
    }
  }

  swingVibrato(v) {
    if (this.vi[v + V.Vibrato] === 0) return;
    let command = this.vi[v + V.RowCmd];
    let effect = command === TrackerEffect.Vibrato || command === TrackerEffect.FineVibrato
      || command === TrackerEffect.VibratoVolumeSlide;
    let column = this.vi[v + V.RowVolCmd] === VolumeCommand.VibratoDepth;
    if (column && effect) {
      // both columns: FT2 goes on twice, IT swings twice
      if (this.score.isXm && !this.opens) {
        this.vi[v + V.VibratoPos] = (this.vi[v + V.VibratoPos] + this.vi[v + V.VibratoSpeed]) & 255;
      } else if (this.score.isIt) {
        this.swingPitch(v, this.vi[v + V.RowVol], false);
        this.swingOnce(v, command);
      }
    }

    this.swingOnce(v, command);
  }

  swingOnce(v, command) {
    let on = this.swingsOn, it = this.quirks.bits[Quirk.ItWaves] !== 0;
    if (on && it) {
      this.vi[v + V.VibratoPos] = (this.vi[v + V.VibratoPos] + 4 * this.vi[v + V.VibratoSpeed]) & 255;
    }
    let wave = this.vi[v + V.VibratoWave], delta = this.waveAt(wave, this.vi[v + V.VibratoPos]), depth = this.vi[v + V.VibratoDepth];
    if (on && !it) {
      this.vi[v + V.VibratoPos] = (this.vi[v + V.VibratoPos] + this.vi[v + V.VibratoSpeed]) & 255;
    }
    if (this.tuned(v)) {
      this.sway += 0.05 * delta * depth / 7680.0;
      return;
    }

    if (this.opens && this.score.isPt) return;
    if ((this.score.isXm || this.score.isMod) && (wave & 3) === 1) delta = -delta;
    let parts = 64;
    if (it && this.score.profile.oldEffects) parts = 32;
    else if (it) delta = -delta;
    else {
      if (this.score.isIt && !this.score.profile.oldEffects) parts = 128;
      if (this.quirks.bits[Quirk.St2Vibrato] !== 0) parts = 32;
      if (this.quirks.bits[Quirk.St3VibratoMemory] !== 0 && command === TrackerEffect.FineVibrato) parts *= 4;
    }

    this.pitch = this.slideOrStop(v, this.pitch, Math.trunc(-(delta * depth) / parts), false);
  }

  // The vibrato that a sample has itself.
  swingSample(v) {
    let own = this.score.samples[this.vi[v + V.Sample]].source.vibrato;
    if (own.depth === 0) return;
    let depth = this.vi[v + V.AutoDepth], most = own.depth * 256, position = this.vi[v + V.AutoPos];
    let wave = own.wave;
    let tuned = this.tuned(v);
    if (this.quirks.bits[Quirk.ItWaves] !== 0 && !tuned) {
      if (own.speed === 0) return;
      depth = Math.min(depth + own.sweep, most);
      this.vi[v + V.AutoDepth] = depth;
      this.vi[v + V.AutoPos] = (position + own.speed) & 255;
      let at = (wave === VibratoWave.Random ? this.randomWave()
        : wave === VibratoWave.RampDown ? 64 - Math.trunc((position
        + 1) / 2) : wave === VibratoWave.RampUp ? Math.trunc((position
        + 1) / 2) - 64 : wave === VibratoWave.Square ? (position < 128 ? 64 : 0) : Tables.ItSine[position]);
      let size = Math.trunc(at * Math.trunc(depth / 256) / 64), steps = Math.abs(size);
      if (steps === 0) {
        // the highest rate counts when the swing stands still as well (LimitMax, Sndmix.cpp 1886 of OpenMPT)
        this.pitch = Math.min(this.pitch, 8388607);
        return;
      }

      let rises = (size > 0) === this.score.hertz;
      let all = Math.min(this.pitch, 8388607) * 256.0;
      let next = Math.floor(all * (rises ? Tables.SlideUp[Math.trunc(steps / 4)] : Tables.SlideDown[Math.trunc(steps / 4)]) / 65536);
      if ((steps & 3) !== 0) {
        next += Math.floor(all * (rises ? Tables.FineSlideUp[steps & 3] : Tables.FineSlideDown[steps & 3]) / 65536) - all;
      }
      this.pitch = (Math.floor(next / 256) | 0);
      this.pitchPart = ((next - this.pitch * 256.0) | 0);
      return;
    }

    if (this.score.isIt) {
      depth = Math.min(depth + own.sweep * 2, most);
      this.vi[v + V.AutoDepth] = depth;
    } else if (own.sweep === 0) depth = most;
    else {
      let off = this.vi[v + V.KeyOff] !== 0;
      if (!off && depth <= most) {
        depth += Math.trunc(most / own.sweep);
        this.vi[v + V.AutoDepth] = depth;
      }

      // FT2 forgets a sweep that is not done when the key goes up
      if (depth > most) depth = most;
      else if (off && this.quirks.bits[Quirk.Ft2AutovibratoAbort] !== 0) depth = Math.trunc(most / own.sweep);
    }

    position = (position + own.speed) & 255;
    let swing = (wave === VibratoWave.Random ? Tables.ModRandom[position & 63]
      : wave === VibratoWave.RampDown ? ((64 - Math.trunc(position / 2)) & 127) - 64
      : wave === VibratoWave.RampUp ? ((64 + Math.trunc(position / 2)) & 127) - 64
      : wave === VibratoWave.Square ? ((position & 128) !== 0 ? 64 : -64) : -Tables.ItSine[position]);
    if (wave === VibratoWave.Random) position = (position + 1) & 255;
    this.vi[v + V.AutoPos] = position;
    if (tuned) {
      this.sway += 0.05 * own.depth * swing / 4096;
      return;
    }

    let n = Math.trunc(swing * depth / 256);
    if (this.score.isXm) {
      this.pitch = Math.max(1, this.pitch + Math.trunc(n / 64));
      return;
    }

    let higher = (n >= 0) === this.score.hertz;
    let far = Math.abs(n), one = Math.trunc(far / 256);
    let from = higher ? Tables.SlideUp[one] : Tables.SlideDown[one], to = higher ? Tables.SlideUp[one + 1] : Tables.SlideDown[one + 1];
    let moved = Math.floor(this.pitch * (from + Math.trunc((to - from) * (Math.trunc(far / 4) & 63) / 64)) / 256);
    this.pitch = (Math.min(1073741823.0, Math.max(1.0, Math.floor(moved / 256))) | 0);
    this.pitchPart = ((moved - Math.floor(moved / 256) * 256) | 0);
  }

  // The step through the sample for the pitch that all this gives.
  setStep(c) {
    let v = c * V.Size, w = c * W.Size, ins = this.vi[v + V.Instr];
    if (this.pitch <= this.score.minPeriod) {
      if (this.quirks.bits[Quirk.St3LimitPeriod] !== 0) this.vi[v + V.Length] = 0;
      this.pitch = this.score.minPeriod;
    }

    let frequency = this.frequencyOf(this.pitch, this.pitchPart, this.vi[v + V.C5]) / 16, factor = this.score.pitchFactor * this.sway;
    if (this.options.tempoMapMovesPitch) factor *= this.outer.ratioAt(this.frame);
    let tuning = this.score.tuningOf(ins);
    if (tuning !== null) {
      // a sixteenth of a Hz counts (ModChannel.cpp, UpdatePeriodFromTuning)
      let exact = this.vi[v + V.C5] * tuningRatiosOf(tuning, this.vi[v + V.Note] - 61, 0);
      if (Math.floor(exact) === this.pitch) frequency = Math.floor(exact * 16 + 0.5) / 16;
    }

    if (tuning !== null && this.vi[v + V.TuneSteps] !== 0) {
      let at = this.vi[v + V.Note] - 61, steps = this.vi[v + V.TuneSteps], notes = tuning.fineSteps + 1;
      if (this.vi[v + V.Glissando] !== 0 && this.vi[v + V.Porta] !== 0) steps -= steps % notes;
      factor *= tuningRatiosOf(tuning, at, steps) / tuningRatiosOf(tuning, at, 0);
    }

    let tune = this.vi[v + V.Finetune] - 0x8000;
    if (tune !== 0) {
      factor *= Engine.centsToRatio(tune * 100.0 * (ins === 0 ? 1 : this.score.instruments[ins].source.pitchWheelDepth) / 32768);
    }
    let locked = ins === 0 ? 0 : this.score.instruments[ins].source.lockTempo;
    if (locked !== 0) factor *= this.gi[G.Tempo] / locked;
    let cents = this.controlAt(c, TrackerControl.Pitch) + this.vi[v + V.Bent];
    if (cents !== 0) factor *= Engine.centsToRatio(cents);
    frequency *= factor;
    this.vd[w + W.Frequency] = frequency;
    let step = Math.min(frequency / this.score.rate, 1048576.0), whole = Math.floor(step);
    this.vi[v + V.Inc] = (whole | 0);
    this.vd[w + W.IncFrac] = Math.floor((step - whole) * 4294967296.0);
  }

  // The value of the curves from outside for a voice, at the frame of this tick: that of the module and that of its channel.
  controlAt(c, what) {
    if (this.controls === null) return 0;
    let channel = this.channelOf(c);
    let value = 0;
    if (this.controls.has(0, what)) {
      this.controls.fill(0, what, this.frame, this.curve);
      value = this.curve[0];
    }

    if (channel < 1 || !this.controls.has(channel, what)) return value;
    this.controls.fill(channel, what, this.frame, this.curve);
    return value + this.curve[0];
  }

  // The coefficients of the filter. The envelope is -256 to 256; 256 is none. Gives the cutoff that counts, 0 to 254, or -1 when the
  // filter stays as it is.
  setFilter(v, w, envelope, reset) {
    let cutoff = Math.min(127, Math.max(0, this.vi[v + V.Cutoff] + this.vi[v + V.CutSwing])), resonance = Math.min(127, Math.max(0,
      this.vi[v + V.Resonance] + this.vi[v + V.ResSwing]));
    if (!(this.quirks.bits[Quirk.MptOldSwingBehaviour] !== 0)) {
      this.vi[v + V.Cutoff] = cutoff;
      this.vi[v + V.Resonance] = resonance;
      this.vi[v + V.CutSwing] = 0;
      this.vi[v + V.ResSwing] = 0;
    }

    let moved = (this.controlAt(Math.trunc(v / V.Size), TrackerControl.Cutoff) | 0);
    if (moved !== 0) cutoff = Math.min(127, Math.max(0, cutoff + moved));
    let open = Math.trunc(cutoff * (envelope + 256) / 256);
    if (this.quirks.bits[Quirk.ItFilter] !== 0 && resonance === 0 && open >= 254) {
      // IT keeps a filter that is open at its last setting until the next note
      if (this.vi[v + V.FilterFresh] !== 0) this.vi[v + V.Filter] = 0;
      return -1;
    }

    this.vi[v + V.Filter] = 1;
    let wide = this.score.profile.extendedFilterRange;
    let turn = 2 * Math.PI * filterFrequency(cutoff, envelope, wide, this.score.rate), damp = Filter.Damping[resonance], d = 0, e = 0;
    if (this.quirks.bits[Quirk.ItFilter] !== 0 && !wide) {
      let r = this.score.rate / turn;
      d = damp * r + damp - 1;
      e = r * r;
    } else {
      let r = turn / this.score.rate;
      d = Math.min((1 - 2 * damp) * r, 2.0);
      d = (2 * damp - d) / r;
      e = 1 / (r * r);
    }

    let gain = 1 / (1 + d + e);
    this.vd[w + W.A0] = this.vi[v + V.HighPass] !== 0 ? 1 - gain : gain;
    this.vd[w + W.B0] = (d + e + e) * gain;
    this.vd[w + W.B1] = -e * gain;
    if (!reset) return open;
    this.vd[w + W.Y1L] = 0;
    this.vd[w + W.Y2L] = 0;
    this.vd[w + W.Y1R] = 0;
    this.vd[w + W.Y2R] = 0;
    return open;
  }

  setKernel(v, mine) {
    let kernel = this.score.kernelForAll ? this.score.kernel : Score.kernelNumber(mine.source.resampling, this.score.kernel);

    // a step of exactly one frame needs no reading between frames; a swing would click if it went in and out of that
    let even = this.vi[v + V.Inc] === 1 && this.vd[Math.trunc(v / V.Size) * W.Size
      + W.IncFrac] === 0 && this.vi[v + V.Vibrato] === 0 && this.vi[v + V.AutoDepth] === 0;
    this.vi[v + V.Kernel] = even && kernel !== 5 ? 0 : kernel;
  }

  // The number that lanes and silent instruments go by: the instrument, or the sample in a module without instruments.
  soundNumber(v) { return this.score.byInstruments ? this.vi[v + V.Instr] : this.vi[v + V.Sample]; }

  // Whether the instrument of a voice has to be silent. Such a voice keeps its level and lives as any other; only the mixer leaves it out, so that the
  // notes after it find the same voice as in the whole song.
  leavesOut(v) { return this.score.silent[this.soundNumber(v) & 255] !== 0; }

  // Lets the last value of a voice die out from a frame of this piece on; the voice itself has none any more.
  leaveRest(c, from) {
    let v = c * V.Size, w = c * W.Size;
    let left = this.vd[w + W.LastL], right = this.vd[w + W.LastR];
    if (left === 0 && right === 0) return;
    this.vd[w + W.LastL] = 0;
    this.vd[w + W.LastR] = 0;
    let ear = c < this.score.spare ? c >= this.score.ear : this.vi[v + V.Owner] > this.score.ear;
    this.rests.add(this.frame + from, c, ear ? -1 : this.channelOf(c), this.vi[v + V.LastSound], this.vi[v + V.LastEffect], left, right);
  }

  // The channel that a voice belongs to, from 1; 0 for a note from outside.
  channelOf(c) {
    let channel = c >= this.score.spare ? this.vi[c * V.Size + V.Owner] : c + 1;
    return channel <= this.score.channels ? channel : 0;
  }

  // Gives a voice its sound on the FM chip. One that has to be silent takes no place there.
  patchOpl(c, sound) {
    let v = c * V.Size, number = this.score.byInstruments ? this.vi[v + V.Instr] : this.vi[v + V.Sample];
    if (this.score.silent[number & 255] !== 0) return;
    this.opl?.patch(c, sound.source.opl);
    this.vi[v + V.OplSound] = number;
  }

  // Tells the FM chip what this tick is. The global volume reaches it with the whole mix, or in the oldest mix laws not at all.
  moveOpl(c, mine, level) {
    let v = c * V.Size, w = c * W.Size;
    if (this.opl === null) return;
    let off = this.vi[v + V.KeyOff] !== 0, faded = this.vi[v + V.Fading] !== 0 && this.vi[v + V.Fade] === 0;
    let goes = this.quirks.bits[Quirk.OplFlexibleNoteOff] !== 0 || this.vi[v + V.Fading] === 0 || this.score.isS3m;
    if (goes && !(this.score.isS3m && off)) {
      let silent = off || faded;
      if (!(this.quirks.bits[Quirk.OplStop0hz] !== 0) || !silent) this.opl.frequency(c, this.vd[w + W.Frequency] * 261.625 / 8363,
        silent);
    }

    if (goes) {
      this.opl.volume(c, (Math.floor(level * 63 + 0.5) | 0));
      this.opl.pan(c, this.vi[v + V.RealPan]);
      // the chip knows left, the middle and right (OPL::Pan), and that is where the voice is from now on
      this.vi[v + V.RealPan] = this.vi[v + V.RealPan] < 85 ? 0 : this.vi[v + V.RealPan] > 170 ? 256 : 128;
    }

    let volume = mine.volume;
    let ended = this.vi[v + V.Instr] !== 0 && volume.on && volume.ticks.length > 0
      && volume.loopEnd < 0 && volume.holdEnd < 0 && this.vi[v + V.VolPos] >= volume.lastTick && volume.lastValue === 0;
    if (ended) {
      this.opl.cut(c);
      if (!(this.quirks.bits[Quirk.OplNoResetAtEnvelopeEnd] !== 0)) this.vi[v + V.Opl] = 0;
      this.vi[v + V.Fading] = 1;
      this.vi[v + V.Fade] = 0;
    } else if (faded && this.quirks.bits[Quirk.OplFlexibleNoteOff] !== 0) {
      this.opl.cut(c);
      this.vi[v + V.Opl] = 0;
    }
  }

  // Where the gains of a voice go in this tick, and how fast.
  setGoals(c) {
    let v = c * V.Size, w = c * W.Size;
    let level = this.ownLevel * this.score.loudness, left = 0, right = 0;
    let pan = 128 + Math.trunc((this.vi[v + V.RealPan] - 128) * this.score.profile.panSeparation / 128);
    if (this.vi[v + V.Opl] !== 0 || this.vi[v + V.Period] === 0) level = 0;
    if (this.score.law === 2) {
      left = level * Tables.XmPan[256 - Math.min(pan, 255)] / 65536;
      right = level * Tables.XmPan[Math.min(pan, 255)] / 65536;
    } else if (this.score.law === 1) {
      left = level * Math.min(128, 256 - pan) / 256;
      right = level * Math.min(128, pan) / 256;
    } else {
      left = level * (256 - pan) / 256;
      right = level * pan / 256;
    }

    if (this.vi[v + V.Surround] !== 0) right = -right;
    let nowLeft = this.vd[w + W.GainL], nowRight = this.vd[w + W.GainR];
    this.vd[w + W.GoalL] = left;
    this.vd[w + W.GoalR] = right;
    this.vi[v + V.Sounding] = 1;
    if (left === nowLeft && right === nowRight) {
      this.vi[v + V.Ramp] = 0;
      return;
    }

    let up = Math.abs(left) > Math.abs(nowLeft) || Math.abs(right) > Math.abs(nowRight);
    let frames = up ? this.score.rampUp : this.score.rampDown, own = this.score.instruments[this.vi[v + V.Instr]].source.volumeRamp;
    if (this.score.cutsOnly && (left !== 0 || right !== 0)) frames = 0;
    else if (up && own !== 0) frames = Math.max(1, Math.trunc(this.score.rate * own / 100000));
    else if (this.vi[v + V.Quick] === 0 && (nowLeft !== 0 || nowRight !== 0)
      && (left !== 0 || right !== 0) && frames !== 0) frames = Math.max(frames, this.gi[G.Left]);
    if (frames === 0) {
      this.vd[w + W.GainL] = left;
      this.vd[w + W.GainR] = right;
      this.vi[v + V.Ramp] = 0;
      return;
    }

    this.vd[w + W.StepL] = (left - nowLeft) / frames;
    this.vd[w + W.StepR] = (right - nowRight) / frames;
    this.vi[v + V.Ramp] = frames;
  }

  // the first tick, also of a repetition

  constructor(score, plugins, controls, sounds) {
    this.score = score;
    this.quirks = score.quirks;
    this.options = score.options;
    this.vi = new Int32Array(score.voices * V.Size);
    this.vd = new Float64Array(score.voices * W.Size);
    this.clock = new TickClock(score.rate, score.profile.tempo, this.options.tempoFactor, this.options.ticks);
    this.outer = new OuterClock(this.options.tempoMap);
    this.opl = score.hasOpl ? new OplBank(score.rate, this.quirks.bits[Quirk.OplBeatingOscillators] !== 0, score.voices) : null;
    this.paula = score.hasPaula && sounds ? new PaulaBank(score) : null;
    this.turned = new TurnedLoops(score);
    this.rests = new Rests();
    this.plugins = plugins;
    this.controls = controls;
    this.reset();
  }

  // Everything as before the first row.
  reset() {
    this.vi.fill(0);
    this.vd.fill(0);
    this.gi.fill(0);
    this.clock.reset();
    this.outer.steady = 0;
    this.frame = 0;
    this.rowBegan = false;
    this.songOver = false;
    this.lost = 0;
    this.gi[G.Speed] = this.score.firstSpeed;
    this.gi[G.Tempo] = this.score.firstTempo;
    this.gi[G.GlobalVolume] = this.score.profile.globalVolume;
    this.gi[G.MasterFrom] = Engine.whole;
    this.gi[G.MasterGoal] = -1;
    this.gi[G.Pattern] = -1;
    this.gi[G.Tick] = 0x3FFFFFFF;
    this.gi[G.Turned] = 1;
    this.gi[G.NextOrder] = this.options.startOrder;
    this.gi[G.NextRow] = this.options.startRow;
    this.gi[G.Random] = Engine.seedOf(this.options.seed);
    for (let c = 0; c < this.score.voices; c++) this.resetVoice(c);
    this.opl?.reset();
    this.paula?.reset();
    this.turned.reset();
    this.rests.count = 0;
    this.plugins?.reset();
    this.unplayed.fill(0);
    this.takeChase();
    if (this.score.plugChase !== null) this.plugins?.take(this.score.plugChase);
  }

  // Song values that play up to the first row leaves behind, when the song starts in the middle.
  takeChase() {
    let chase = this.score.chase;
    if (chase.length === 0) return;
    this.gi[G.Speed] = chase[0];
    this.gi[G.Tempo] = chase[1];
    this.gi[G.GlobalVolume] = chase[2];
    for (let c = 0; c < this.score.channels; c++) {
      this.vi[c * V.Size + V.ChanVolume] = chase[c * chasePart + 3];
      this.vi[c * V.Size + V.Pan] = chase[c * chasePart + 4];
      this.vi[c * V.Size + V.Surround] = chase[c * chasePart + 5];
      this.vi[c * V.Size + V.NewInstr] = chase[c * chasePart + 6];
      this.vi[c * V.Size + V.PlugChannel] = chase[c * chasePart + 8];
    }
  }

  // What TakeChase takes, as it is now.
  makeChase() {
    let chase = new Int32Array(this.score.channels * chasePart + 3);
    chase[0] = this.gi[G.Speed];
    chase[1] = this.gi[G.Tempo];
    chase[2] = this.gi[G.GlobalVolume];
    for (let c = 0; c < this.score.channels; c++) {
      let v = c * V.Size;
      chase[c * chasePart + 3] = this.vi[v + V.ChanVolume];
      chase[c * chasePart + 4] = this.vi[v + V.KeepPan] !== 0 ? this.vi[v + V.KeepPan] - 1 : this.vi[v + V.Pan];
      chase[c * chasePart + 5] = this.vi[v + V.KeepPan] !== 0 ? this.vi[v + V.KeepSurround] : this.vi[v + V.Surround];

      // a note without a number takes the last one, as after a jump in OpenMPT (GetLength keeps nNewIns); a macro goes to the plugin of the one that played
      let number = this.score.byInstruments ? this.vi[v + V.Instr] : this.vi[v + V.Sample];
      chase[c * chasePart + 6] = this.vi[v + V.NewInstr] !== 0 ? this.vi[v + V.NewInstr] : number;
      chase[c * chasePart + 7] = this.vi[v + V.Instr];
      chase[c * chasePart + 8] = this.vi[v + V.PlugChannel];
    }

    return chase;
  }

  static seedOf(seed) {
    const all = BigInt.asUintN(64, BigInt(seed)), low = Number(all & 0xFFFFFFFFn), high = Number(all >> 32n);
    const mixed = low ^ ((high << 13) | (high >>> 19)) ^ 0x9E3779B9;
    return mixed === 0 ? 1 : mixed;
  }

  resetVoice(c) {
    let v = c * V.Size;
    this.vi[v + V.C5] = 8363;
    this.vi[v + V.Cutoff] = 127;
    this.vi[v + V.VolRelease] = -1;
    this.vi[v + V.PlugBend] = 8192;
    this.vi[v + V.OwnTick] = -1;
    this.vi[v + V.Pan] = 128;
    this.vi[v + V.ChanVolume] = 64;
    if (this.score.isMod) this.vi[v + V.InstVolume] = 8192;
    this.vi[v + V.Finetune] = 0x8000;
    this.vd[c * W.Size + W.VibratoFactor] = 1;
    if (this.quirks.bits[Quirk.ItInitialNoteMemory] !== 0) {
      this.vi[v + V.Note] = 1;
      this.vi[v + V.NewNote] = 1;
    }

    if (c >= this.score.channels) return;
    let channel = this.score.module.channels[c];
    this.vi[v + V.Pan] = channel.pan;
    this.vi[v + V.ChanVolume] = channel.volume;
    this.vi[v + V.Surround] = channel.surround ? 1 : 0;
    this.vi[v + V.Muted] = this.score.muted[c];
  }

  // A random number of 32 bits (xorshift).
  random() {
    let x = (this.gi[G.Random] >>> 0);
    x = (x ^ ((x << 13) >>> 0)) >>> 0;
    x = (x ^ (x >>> 17)) >>> 0;
    x = (x ^ ((x << 5) >>> 0)) >>> 0;
    this.gi[G.Random] = (x | 0);
    return (x | 0);
  }

  // -64 to 63, the random wave of IT.
  randomWave() { return ((this.random() >> 8) & 127) - 64; }

  // -128 to 127, the size of a random swing.
  randomSwing() { return ((this.random() >> 8) & 255) - 128; }

  // The ticks of a row with its delays.
  get ticksOnRow() { return Math.min(0x3FFFFFFF, (this.gi[G.Speed] + this.gi[G.TickDelay]) * Math.max(1, this.gi[G.RowDelay])); }

  // Works out the next tick: the row, the effects, the voices. Afterwards Left holds its frames.
  beginTick() {
    this.rowBegan = false;
    this.songOver = false;
    while (this.gi[G.Pass] < this.passes.length && this.frame >= this.passes[this.gi[G.Pass]]) this.gi[G.Pass]++;
    if (this.frame >= this.endFrame && this.gi[G.Tail] === 0) this.beginTail();
    let rows = this.options.playPatterns && this.gi[G.Tail] === 0;
    if (rows) {
      this.gi[G.Tick]++;
      if (this.gi[G.Tick] >= this.ticksOnRow) {
        this.nextRow();
        this.rowBegan = this.gi[G.Ended] === 0;
        if (this.gi[G.Ended] !== 0) {
          this.gi[G.Left] = 1;
          return;
        }
      }
    } else if (++this.gi[G.Tick] >= this.gi[G.Speed]) this.gi[G.Tick] = 0;

    this.span = Math.max(1, this.gi[G.Speed] + this.gi[G.TickDelay]);
    this.gi[G.First] = this.firstTick() ? 1 : 0;
    this.gi[G.BreakRow] = -1;
    this.gi[G.JumpOrder] = -1;
    this.gi[G.LoopTarget] = -1;
    for (let c = 0; c < this.score.voices; c++) {
      if (this.vi[c * V.Size + V.Fading] === 2) this.endFaded(c * V.Size);
    }

    if (rows) {
      this.tick = this.gi[G.Tick];
      this.first = this.gi[G.First] !== 0;
      for (let c = 0; c < this.score.channels; c++) this.runChannel(c);
      if (this.first) this.navigate();
    }

    for (let c = this.score.channels; c < this.score.spare; c++) this.runOutside(c);
    this.strikeOutside();
    let frames = this.clock.next(this.gi[G.Tempo], Math.max(1, this.gi[G.Speed]), this.score.beatOf(this.gi[G.Pattern]),
      this.score.weightOf(this.gi[G.Pattern], this.gi[G.Row]));
    frames = this.outer.next(frames, this.frame);
    this.gi[G.Left] = frames;
    this.aimMaster();
    this.plugins?.tick(frames, this.gi[G.Tempo]);
    this.tick = this.gi[G.Tick];
    this.first = this.gi[G.First] !== 0;
    for (let c = 0; c < this.score.voices; c++) {
      if (c < this.score.spare || this.vi[c * V.Size + V.Owner] !== 0) this.moveVoice(c);
    }
  }

  // A voice that glided to nothing at the end of its fade: it is over as a sample that ran out is, and stands at its start again.
  endFaded(v) {
    if (this.vi[v + V.Length] === 0) return;
    this.vi[v + V.Length] = 0;
    this.vi[v + V.Backward] = 0;
    this.goTo(v, 0);
  }

  firstTick() {
    let now = this.gi[G.Tick];
    if (now === 0) return true;
    if (this.score.isXm || (this.score.isMod && !this.score.isPt)) return false;
    return now < this.ticksOnRow && now % this.span === 0;
  }

  // After the last row: keys go up, and what would sound for ever is cut.
  beginTail() {
    this.gi[G.Tail] = 1;
    this.gi[G.Tick] = this.gi[G.Speed];

    // without the patterns there are only notes from outside, and their own ends release them
    if (!this.options.playPatterns) return;
    for (let c = 0; c < this.score.voices; c++) {
      let v = c * V.Size;
      this.clearCell(v);
      this.vi[v + V.Porta] = 0;
      this.vi[v + V.Vibrato] = 0;
      this.vi[v + V.Tremolo] = 0;
      this.vi[v + V.Panbrello] = 0;
      this.vi[v + V.Command] = 0;
      if (this.vi[v + V.PlugNote] !== 0) this.plugOff(c);
      if (this.vi[v + V.Length] === 0 && this.vi[v + V.Opl] === 0) continue;
      this.keyUp(c);
      // it fades now, or when its envelope has run out (S78 can turn one on that has no points: that never ends)
      let mine = this.score.instruments[this.vi[v + V.Instr]], runs = this.vi[v + V.VolOn] !== 0 && mine.volume.ticks.length > 0;
      let ends = (this.vi[v + V.Fading] !== 0 || runs) && this.vi[v + V.Instr] !== 0 && mine.source.fadeout > 0;
      if (this.vi[v + V.Opl] !== 0) this.opl?.off(c);
      else if (!ends && this.vi[v + V.Loop] !== 0) this.stopVoice(v);
    }

    this.plugins?.allNotesOff();
  }

  clearCell(v) {
    this.vi[v + V.RowNote] = 0;
    this.vi[v + V.RowInstr] = 0;
    this.vi[v + V.RowVolCmd] = 0;
    this.vi[v + V.RowVol] = 0;
    this.vi[v + V.RowCmd] = 0;
    this.vi[v + V.RowParam] = 0;
  }

  // Lets a voice glide to silence at this tick and frees it.
  stopVoice(v) {
    this.vi[v + V.Fade] = 0;
    this.vi[v + V.Fading] = 1;
    this.vi[v + V.Quick] = 1;
  }

  // Notes from outside that lie at the frame of this tick or before it.
  strikeOutside() {
    while (this.gi[G.Outside] < this.options.notes.length && this.options.notes[this.gi[G.Outside]].frame <= this.frame) {
      let note = this.options.notes[this.gi[G.Outside]];
      this.gi[G.Outside]++;
      if (!this.bends(note)) this.strike(this.score.channels + note.channel - 1, note.cell, note.off, note.cents);
    }
  }

  // The frame of the next note from outside, or long.MaxValue.
  get nextOutside() { return this.gi[G.Outside] < this.options.notes.length
    ? this.options.notes[this.gi[G.Outside]].frame : Number.MAX_SAFE_INTEGER; }

  // Strikes the notes from outside that are due inside a tick, and works out their voices at once.
  strikeInside() {
    while (this.gi[G.Outside] < this.options.notes.length && this.options.notes[this.gi[G.Outside]].frame <= this.frame) {
      let note = this.options.notes[this.gi[G.Outside]];
      this.gi[G.Outside]++;
      if (!this.bends(note)) this.strikeNow(this.score.channels + note.channel - 1, note.cell, note.off, note.cents);
    }
  }

  // Gives the note on a channel only another bend: the next tick plays it.
  bends(note) {
    let cell = note.cell;
    if (note.off || cell.note !== 0 || cell.instrument !== 0 || cell.volumeCommand !== VolumeCommand.None
      || cell.effect !== TrackerEffect.None || cell.param !== 0) return false;
    this.vi[(this.score.channels + note.channel - 1) * V.Size + V.Bent] = note.cents;
    return true;
  }

  // Strikes one note on a virtual channel between two ticks.
  strikeNow(c, cell, off, cents) {
    // a note for the ear is no strike of the song: a state is the same with and without it
    let strikes = this.gi[G.Strikes], moved = this.gi[G.LastMoved];
    this.strike(c, cell, off, cents);
    if (c >= this.score.ear) {
      this.gi[G.Strikes] = strikes;
      this.gi[G.LastMoved] = moved;
    }

    this.tick = 0;
    this.first = true;
    this.moveVoice(c);
    for (let b = this.score.spare; b < this.score.voices; b++) {
      if (this.vi[b * V.Size + V.Owner] === c + 1 && this.vi[b * V.Size + V.Quick] !== 0) this.moveVoice(b);
    }

    this.tick = this.gi[G.Tick];
    this.first = this.gi[G.First] !== 0;
  }

  strike(c, cell, off, cents) {
    let v = c * V.Size;
    this.resetRow(v);
    if (off) {
      this.clearCell(v);
      this.vi[v + V.RowNote] = TrackerNote.Off;
    } else this.setCell(v, cell);

    this.vi[v + V.OwnTick] = 0;
    this.tick = 0;
    this.first = true;
    this.span = Math.max(1, this.gi[G.Speed]);
    this.runChannel(c);
    this.vi[v + V.OwnTick] = 1;
    // after the row: the note before it may go on as a voice of its own, with its own bend
    if (!off) this.vi[v + V.Bent] = cents;

    // without an instrument nothing ends a sample that repeats, and nobody writes a cut after it
    if (off && this.vi[v + V.Instr] === 0 && this.vi[v + V.Loop] !== 0) this.stopVoice(v);
  }

  // The next tick of a note from outside: its effect lasts one row of the module's speed.
  runOutside(c) {
    let v = c * V.Size;
    if (this.vi[v + V.OwnTick] < 0) return;
    this.tick = this.vi[v + V.OwnTick];
    this.span = Math.max(1, this.gi[G.Speed]);
    if (this.tick >= this.span) {
      this.resetRow(v);
      this.clearCell(v);
      this.vi[v + V.OwnTick] = -1;
      return;
    }

    this.first = false;
    this.vi[v + V.Quick] = 0;
    this.runChannel(c);
    this.vi[v + V.OwnTick] = this.tick + 1;
  }

  setCell(v, cell) {
    this.vi[v + V.RowNote] = cell.note;
    this.vi[v + V.RowInstr] = cell.instrument;
    this.vi[v + V.RowVolCmd] = cell.volumeCommand;
    this.vi[v + V.RowVol] = cell.volume;
    this.vi[v + V.RowCmd] = cell.effect;
    this.vi[v + V.RowParam] = cell.param;
  }

  // What a new row takes away from a channel.
  resetRow(v) {
    this.vi[v + V.Vibrato] = 0;
    this.vi[v + V.Tremolo] = 0;
    this.vi[v + V.Panbrello] = 0;
    this.vi[v + V.Command] = 0;
    this.vi[v + V.TuneSlide] = 0;
    if (!(this.quirks.bits[Quirk.ItWaves] !== 0)) this.vi[v + V.PanbrelloOffset] = 0;
  }

  static isNote(note) { return note >= 1 && note <= 120; }

  hasInstrument(v) { return this.vi[v + V.Instr] !== 0; }

  plays(v) { return this.vi[v + V.Length] !== 0 && this.steps(v); }

  // Whether a voice has a step, also when its sound was moved to the background in this tick.
  steps(v) { return this.vi[v + V.Inc] !== 0 || this.vd[Math.trunc(v / V.Size) * W.Size + W.IncFrac] !== 0; }
}
