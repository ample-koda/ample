// The twin of src/Ample.Tracker/Formats/CellConverter.cs: the same names, the same order of work, the same bits.
import { exp2 } from '../../deterministic-math.mjs';
import { effectLettersHas, effectLettersHasVolume, effectLettersIsNumbered, effectLettersLetterOf, effectLettersVolumeLetterOf, effectLettersVolumeMax } from './effect-letters.mjs';
import { FormatRules } from './format-rules.mjs';
import { numToHex } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerCell, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerFormat, TrackerPlaceK } from '../model/enums.mjs';
import { PitchLaw } from '../model/profile.mjs';
import { Quirk } from '../model/quirk.mjs';
import { Tables } from '../playing/tables.mjs';
import { cellTextNoteName } from '../text/cell-text.mjs';

// Writes a cell of one format as a cell of another. Effects with values are expected to have them written out (EffectMemory); a value of 0
// then means that nothing was remembered.
export class CellConverter {
  from = 0;
  to = 0;
  name = null;
  stepsField = false;
  timedByScreen = false;
  losses = null;
  place = TrackerPlaceK.None;
  rate = 8363;
  cues = Int32Array.of();

  // For the cells of a module that become another format.
  constructor(profile, to, losses) {
    this.from = profile.format;
    this.to = to;
    this.name = FormatRules.of(to).name;
    this.stepsField = profile.pitch !== PitchLaw.AmigaPeriods
      && profile.pitch !== PitchLaw.St3Periods && profile.pitch !== PitchLaw.Ft2Amiga
      && profile.pitch !== PitchLaw.ItPeriods && (to === TrackerFormat.Mod || to === TrackerFormat.S3m);
    this.timedByScreen = profile.quirks.bits[Quirk.ModVblank] !== 0;
    this.losses = losses;
  }

  // The cell in the other format.
  convert(cell, at, playing, points) {
    this.place = at;
    this.rate = playing;
    this.cues = points;
    let c = cell;
    if (trackerNoteIsParameter(c.note)) {
      this.losses.add(`Notes that move a parameter of a plugin (PC, PCs): ${this.name} does not have them.`, this.place, true);
      return trackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.None, 0);
    }

    if (c.effect === TrackerEffect.Raw || c.volumeCommand === VolumeCommand.Raw) {
      this.losses.add('Commands that no program defines are left out.', this.place, false);
      if (c.effect === TrackerEffect.Raw) c = CellConverter.without(c);
      if (c.volumeCommand === VolumeCommand.Raw) c = ({ ...c, volumeCommand: VolumeCommand.None, volume: 0 });
    }

    if (this.timedByScreen && c.effect === TrackerEffect.Tempo) c = ({ ...c, effect: TrackerEffect.Speed });
    let numbers = effectLettersIsNumbered(this.from), wanted = effectLettersIsNumbered(this.to);
    if (this.stepsField) c = this.steps(c);
    if (numbers && !wanted) c = this.letters(c);
    else if (!numbers && wanted) c = this.numbers(c);
    else if (numbers) c = this.otherNumbers(c);
    else c = this.otherLetters(c);
    if (!effectLettersHas(this.to, c.effect)) c = this.lose(c);
    return this.notes(this.column(c));
  }

  static without(c) { return ({ ...c, effect: TrackerEffect.None, param: 0 }); }

  static with(c, effect, param) { return ({ ...c, effect, param: (param & 65535) }); }

  static isFree(c) { return c.effect === TrackerEffect.None; }

  letter(c) {
    let letter = `${effectLettersLetterOf(this.from, c.effect)}`;
    let split = c.effect === TrackerEffect.ModExtended || c.effect === TrackerEffect.S3mExtended
      || c.effect === TrackerEffect.ExtraFinePortamento;
    return split ? `${letter}${numToHex(c.param >> 4 & 15, 1)}x` : `${letter}xx`;
  }

  // The effect as it was in the source, for the sentence: a converter method calls this before it changes the cell.
  lose(c) {
    this.losses.add(`Effect ${this.letter(c)}: ${this.name} has nothing like it, so it is left out.`, this.place, true);
    return CellConverter.without(c);
  }

  near(c, how) { this.losses.add(`Effect ${this.letter(c)}: ${how}`, this.place, true); }

  // Slides in steps of a sixteenth of a half tone, as periods for the pitch that the channel has here.
  steps(c) {
    let p = c.param;
    let letters = !effectLettersIsNumbered(this.from);
    let up = c.effect === TrackerEffect.PortamentoUp;
    if (!up && (c.effect !== TrackerEffect.PortamentoDown && c.effect !== TrackerEffect.TonePortamento
      && c.effect !== TrackerEffect.ModExtended && c.effect !== TrackerEffect.ExtraFinePortamento)) return c;
    if (p === 0 || p > 255) return c;
    let slide = c.effect !== TrackerEffect.TonePortamento;
    let mark = 0, amount = p, most = 255;
    let unit = 1;
    if (c.effect === TrackerEffect.ModExtended || c.effect === TrackerEffect.ExtraFinePortamento) {
      let kind = p >> 4;
      if (kind !== 1 && kind !== 2) return c;
      up = kind === 1;
      mark = p & 0xF0;
      amount = p & 15;
      most = 15;
      if (c.effect === TrackerEffect.ExtraFinePortamento) unit = 0.25;
    } else if (letters && slide && p >= 0xE0) {
      mark = p & 0xF0;
      amount = p & 15;
      most = 15;
      if (p < 0xF0) unit = 0.25;
    } else if (letters && slide) {
      most = 0xDF;
    }

    let period = 428 * 8363 / Math.max(this.rate, 1), moved = exp2(amount * unit / 192);
    let size = up ? period * (1 - 1 / moved) : period * (moved - 1);
    let value = Math.min(most, Math.max(1, (Math.floor(size / unit + 0.5) | 0)));
    this.near(c,
      `${this.name} counts this slide in periods and not in parts of a half tone: the nearest size for the note at that place is written.`);
    return ({ ...c, param: ((mark | value) & 65535) });
  }

  // MOD and XM to S3M, IT and MPTM.
  letters(c) {
    let p = c.param;
    let toIt = this.to !== TrackerFormat.S3m;
    switch (c.effect) {
      case TrackerEffect.PortamentoUp:
      case TrackerEffect.PortamentoDown:
        if (p === 0) return CellConverter.without(c);
        if (p > 0xDF) this.near(c, 'a slide over DF is written as DF.');
        return CellConverter.with(c, c.effect, Math.min(p, 0xDF));
      case TrackerEffect.VolumeSlide:
      case TrackerEffect.TonePortamentoVolumeSlide:
      case TrackerEffect.VibratoVolumeSlide:
        if (p === 0 && c.effect === TrackerEffect.VolumeSlide) return CellConverter.without(c);
        if (p === 0) {
          return CellConverter.with(c, c.effect === TrackerEffect.VibratoVolumeSlide
            ? TrackerEffect.Vibrato : TrackerEffect.TonePortamento, 0);
        }
        return CellConverter.with(c, c.effect, p >= 16 ? p & 0xF0 : p);
      case TrackerEffect.Panning8:
        return CellConverter.with(c, c.effect, toIt ? p : Math.trunc((p + 1) / 2));
      case TrackerEffect.PatternBreak:
        return toIt ? CellConverter.with(c, c.effect, (p >> 4) * 10 + (p & 15)) : c;
      case TrackerEffect.Speed:
        if (p !== 0) return c;
        if (this.from === TrackerFormat.Mod) this.near(c, 'speed 0 ends the song in ProTracker; it is left out.');
        return CellConverter.without(c);
      case TrackerEffect.Volume:
        return this.volumeEffect(c, Math.min(p, 64));
      case TrackerEffect.GlobalVolume:
        return CellConverter.with(c, c.effect, Math.min(p, 64) * (toIt ? 2 : 1));
      case TrackerEffect.GlobalVolumeSlide:
        return this.globalSlide(c, toIt);
      case TrackerEffect.KeyOff:
        return this.keyOff(c, p);
      case TrackerEffect.ExtraFinePortamento:
        return this.extraFine(c, p);
      case TrackerEffect.PanningSlide:
        return p === 0 ? CellConverter.without(c) : p >= 16 ? CellConverter.with(c, c.effect, p >> 4) : CellConverter.with(c, c.effect,
          (p & 15) << 4);
      case TrackerEffect.EnvelopePosition:
        return this.lose(c);
      case TrackerEffect.ModExtended:
        return this.extended(c, p >> 4, p & 15);
      default:
        return c;
    }
  }

  // Cxx has no place among the effects of S3M and IT: the volume column takes it, and what stood there takes the effect column.
  volumeEffect(c, volume) {
    let old = c;
    let made = ({ ...CellConverter.without(c), volumeCommand: VolumeCommand.Volume, volume: (volume & 65535) });
    if (old.volumeCommand === VolumeCommand.None || old.volumeCommand === VolumeCommand.Volume) return made;
    let moved = this.moved(CellConverter.without(old));
    return moved.volumeCommand === VolumeCommand.None ? ({ ...made, effect: moved.effect, param: moved.param }) : this.loseColumn(old,
      made);
  }

  loseColumn(c, made) {
    this.losses.add(`The volume column has ${effectLettersVolumeLetterOf(c.volumeCommand)}, which ${this.name} has no place for in that cell.`,
      this.place, true);
    return made;
  }

  globalSlide(c, toIt) {
    let p = c.param;
    if (p === 0) return CellConverter.without(c);
    let one = p >= 16 ? p >> 4 : p & 15;
    if (toIt && one > 7) {
      this.near(c, `${this.name} counts the global volume in halves; the slide is written as large as it can be.`);
    }
    if (toIt) one = Math.min(15, one * 2);
    return CellConverter.with(c, c.effect, p >= 16 ? one << 4 : one);
  }

  keyOff(c, tick) {
    if (c.note === TrackerNote.None && tick < 16) {
      let off = ({ ...CellConverter.without(c), note: TrackerNote.Off });
      return tick === 0 ? off : CellConverter.with(off, TrackerEffect.S3mExtended, 0xD0 | tick);
    }

    return this.lose(c);
  }

  extraFine(c, p) {
    let kind = p >> 4, low = p & 15;
    if (kind === 1 || kind === 2) {
      return low === 0 ? CellConverter.without(c) : CellConverter.with(c,
        kind === 1 ? TrackerEffect.PortamentoUp : TrackerEffect.PortamentoDown, 0xE0 | low);
    }
    return kind === 5 || kind === 6 || kind === 7 || kind === 9 || kind === 10 ? CellConverter.with(c, TrackerEffect.S3mExtended,
      p) : CellConverter.without(c);
  }

  extended(c, kind, low) {
    switch (kind) {
      case 1:
      case 2:
        return low === 0 ? CellConverter.without(c) : CellConverter.with(c,
          kind === 1 ? TrackerEffect.PortamentoUp : TrackerEffect.PortamentoDown, 0xF0 | low);
      case 3:
        return CellConverter.with(c, TrackerEffect.S3mExtended, 0x10 | low);
      case 4:
        return CellConverter.with(c, TrackerEffect.S3mExtended, 0x30 | low);
      case 5:
        return CellConverter.with(c, TrackerEffect.S3mExtended, 0x20 | (this.from === TrackerFormat.Mod ? low ^ 8 : low));
      case 6:
        return CellConverter.with(c, TrackerEffect.S3mExtended, 0xB0 | low);
      case 7:
        return CellConverter.with(c, TrackerEffect.S3mExtended, 0x40 | low);
      case 9:
        return low === 0 ? CellConverter.without(c) : CellConverter.with(c, TrackerEffect.Retrigger, low);
      case 10:
        return low === 0 ? CellConverter.without(c) : CellConverter.with(c, TrackerEffect.VolumeSlide, (low << 4) | 15);
      case 11:
        if (low === 0) return CellConverter.without(c);
        if (low === 15) this.near(c, 'a fine slide of 15 down is written as 14.');
        return CellConverter.with(c, TrackerEffect.VolumeSlide, 0xF0 | Math.min(low, 14));
      case 12:
        return low === 0 ? this.cutAtOnce(c) : CellConverter.with(c, TrackerEffect.S3mExtended, 0xC0 | low);
      case 13:
        return low === 0 ? CellConverter.without(c) : CellConverter.with(c, TrackerEffect.S3mExtended, 0xD0 | low);
      case 15:
        if (this.from === TrackerFormat.Mod) return low === 0 ? CellConverter.without(c) : this.lose(c);
        return CellConverter.with(c, TrackerEffect.S3mExtended, 0xF0 | low);
      default:
        return CellConverter.with(c, TrackerEffect.S3mExtended, (kind << 4) | low);
    }
  }

  // EC0 silences the note on its first tick, which SC0 does not do.
  cutAtOnce(c) {
    if (c.volumeCommand === VolumeCommand.None || c.volumeCommand === VolumeCommand.Volume) return ({ ...CellConverter.without(c),
      volumeCommand: VolumeCommand.Volume, volume: 0 });
    this.near(c, 'the cut comes one tick later.');
    return CellConverter.with(c, TrackerEffect.S3mExtended, 0xC1);
  }

  // S3M, IT and MPTM to MOD and XM.
  numbers(c) {
    let p = c.param;
    let s3m = this.from === TrackerFormat.S3m, xm = this.to === TrackerFormat.Xm;
    switch (c.effect) {
      case TrackerEffect.Speed:
        if (p === 0) return CellConverter.without(c);
        if (p > 31) this.near(c, 'a speed over 1F is written as 1F.');
        return CellConverter.with(c, c.effect, Math.min(p, 31));
      case TrackerEffect.Tempo:
        if (p >= 32) return c;
        return s3m ? CellConverter.without(c) : this.lose(c);
      case TrackerEffect.PortamentoUp:
      case TrackerEffect.PortamentoDown:
        return this.finePitch(c, p, xm);
      case TrackerEffect.VolumeSlide:
        return this.fineVolume(c, p, s3m);
      case TrackerEffect.TonePortamentoVolumeSlide:
      case TrackerEffect.VibratoVolumeSlide:
        if (p === 0) {
          return CellConverter.with(c, c.effect === TrackerEffect.VibratoVolumeSlide
            ? TrackerEffect.Vibrato : TrackerEffect.TonePortamento, 0);
        }
        return CellConverter.with(c, c.effect, (p & 15) === 0 ? p : p & 15);
      case TrackerEffect.PatternBreak:
        return s3m ? c : CellConverter.with(c, c.effect, (Math.trunc(Math.min(p, 99) / 10) << 4) | (Math.min(p, 99) % 10));
      case TrackerEffect.Panning8:
        if (s3m && p === 0xA4) {
          return xm ? CellConverter.with(c, TrackerEffect.ExtraFinePortamento, 0x91) : this.lose(c);
        }
        return CellConverter.with(c, c.effect, Math.min(255, s3m ? p * 2 : p));
      case TrackerEffect.GlobalVolume:
        if (!s3m && (p & 1) !== 0) {
          this.near(c, `${this.name} counts the global volume in 64 steps; the nearest is written.`);
        }
        return CellConverter.with(c, c.effect, Math.min(64, s3m ? p : Math.trunc((p + 1) / 2)));
      case TrackerEffect.GlobalVolumeSlide:
        return this.slowerSlide(c, p, s3m);
      case TrackerEffect.FineVibrato:
        this.near(c, 'it is written as a vibrato with a quarter of the depth, at least 1.');
        return CellConverter.with(c, TrackerEffect.Vibrato, (p & 0xF0) | ((p & 15) === 0 ? 0 : Math.max(1,
          Math.trunc(((p & 15) + 2) / 4))));
      case TrackerEffect.Retrigger:
        return this.again(c, p, xm);
      case TrackerEffect.Arpeggio:
        return p === 0 ? CellConverter.without(c) : c;
      case TrackerEffect.PanningSlide:
        return this.slidePan(c, p);
      case TrackerEffect.S3mExtended:
        return this.numbered(c, p >> 4, p & 15, xm);
      default:
        return c;
    }
  }

  finePitch(c, p, xm) {
    if (p === 0) return CellConverter.without(c);
    if (p < 0xE0) return c;
    let low = p & 15, kind = c.effect === TrackerEffect.PortamentoUp ? 1 : 2;
    if (low === 0) return CellConverter.without(c);
    if (p >= 0xF0) return CellConverter.with(c, TrackerEffect.ModExtended, (kind << 4) | low);
    if (xm) return CellConverter.with(c, TrackerEffect.ExtraFinePortamento, (kind << 4) | low);
    this.near(c, 'an extra fine slide is written as the nearest fine slide, at least 1.');
    return CellConverter.with(c, TrackerEffect.ModExtended, (kind << 4) | Math.max(1, Math.trunc((low + 2) / 4)));
  }

  fineVolume(c, p, s3m) {
    let up = p >> 4, down = p & 15;
    if (p === 0) return CellConverter.without(c);
    if (down === 15 && up !== 0) return CellConverter.with(c, TrackerEffect.ModExtended, 0xA0 | up);
    if (up === 15 && down !== 0) return CellConverter.with(c, TrackerEffect.ModExtended, 0xB0 | down);
    if (up !== 0 && down !== 0) return s3m ? CellConverter.with(c, c.effect, down) : CellConverter.without(c);
    return c;
  }

  slowerSlide(c, p, s3m) {
    let up = p >> 4, down = p & 15;
    if (p === 0) return CellConverter.without(c);
    if (up !== 0 && down !== 0) {
      this.near(c, `${this.name} has no fine slide of the global volume; it is written as a slide of 1.`);
    } else if (!s3m && ((up + down) & 1) !== 0) {
      this.near(c, `${this.name} counts the global volume in 64 steps; the nearest slide is written.`);
    }
    if (up !== 0 && down !== 0) return CellConverter.with(c, c.effect, down === 15 ? 0x10 : 0x01);
    let one = up + down;
    if (!s3m) one = Math.trunc((one + 1) / 2);
    return CellConverter.with(c, c.effect, up !== 0 ? one << 4 : one);
  }

  again(c, p, xm) {
    if (xm) return c;
    if ((p & 15) === 0) return CellConverter.without(c);
    if ((p >> 4) !== 0 && (p >> 4) !== 8) this.near(c, `${this.name} repeats a note without a change of its volume.`);
    return CellConverter.with(c, TrackerEffect.ModExtended, 0x90 | (p & 15));
  }

  slidePan(c, p) {
    if (p === 0) return CellConverter.without(c);
    if (this.to === TrackerFormat.Mod) return this.lose(c);
    let left = p >> 4, right = p & 15;
    if (left === 0) return CellConverter.with(c, c.effect, right << 4);
    if (right === 0) return CellConverter.with(c, c.effect, left);
    this.near(c, `${this.name} has no fine slide of the pan; it is written as a slide of 1.`);
    return CellConverter.with(c, c.effect, right === 15 ? 0x01 : 0x10);
  }

  numbered(c, kind, low, xm) {
    switch (kind) {
      case 0:
        return CellConverter.with(c, TrackerEffect.ModExtended, low);
      case 1:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0x30 | low);
      case 2:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0x50 | (xm ? low : low ^ 8));
      case 3:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0x40 | low);
      case 4:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0x70 | low);
      case 8:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0x80 | low);
      case 11:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0x60 | low);
      case 12:
        return low === 0 && this.from === TrackerFormat.S3m ? CellConverter.without(c) : CellConverter.with(c,
          TrackerEffect.ModExtended, 0xC0 | Math.max(1, low));
      case 13:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0xD0 | Math.max(1, low));
      case 14:
        return CellConverter.with(c, TrackerEffect.ModExtended, 0xE0 | low);
      case 15:
        return xm ? CellConverter.with(c, TrackerEffect.ModExtended, 0xF0 | low) : this.lose(c);
      default:
        return xm ? CellConverter.with(c, TrackerEffect.ExtraFinePortamento, (kind << 4) | low) : this.lose(c);
    }
  }

  // Between MOD and XM.
  otherNumbers(c) {
    let p = c.param, kind = p >> 4, low = p & 15;
    if (this.to === TrackerFormat.Xm) {
      // MOD does nothing with a 0 here, FT2 repeats the last value
      let still = p === 0 && (c.effect === TrackerEffect.PortamentoUp
        || c.effect === TrackerEffect.PortamentoDown || c.effect === TrackerEffect.VolumeSlide);
      if (p === 0 && still) return CellConverter.without(c);
      if (p === 0 && c.effect === TrackerEffect.TonePortamentoVolumeSlide) return CellConverter.with(c, TrackerEffect.TonePortamento, 0);
      if (p === 0 && c.effect === TrackerEffect.VibratoVolumeSlide) return CellConverter.with(c, TrackerEffect.Vibrato, 0);
      if (p === 0 && c.effect === TrackerEffect.Speed) return this.lose(c);
      if (c.effect !== TrackerEffect.ModExtended) return c;
      if (low === 0 && (kind === 1 || kind === 2 || kind === 9
        || kind === 10 || kind === 11 || kind === 13)) return CellConverter.without(c);
      if (kind === 5) return CellConverter.with(c, c.effect, 0x50 | (low ^ 8));
      return kind === 15 ? low === 0 ? CellConverter.without(c) : this.lose(c) : c;
    }

    switch (c.effect) {
      case TrackerEffect.Retrigger:
        return this.again(c, p, false);
      case TrackerEffect.ExtraFinePortamento:
        if (kind !== 1 && kind !== 2) return this.lose(c);
        if (low === 0) return CellConverter.without(c);
        this.near(c, 'an extra fine slide is written as the nearest fine slide, at least 1.');
        return CellConverter.with(c, TrackerEffect.ModExtended, (kind << 4) | Math.max(1, Math.trunc((low + 2) / 4)));
      case TrackerEffect.KeyOff:
        if (c.note !== TrackerNote.None || p > 15) return this.lose(c);
        this.near(c, `${this.name} has no note-off; the note is cut there.`);
        return p === 0 ? CellConverter.with(c, TrackerEffect.Volume, 0) : CellConverter.with(c, TrackerEffect.ModExtended, 0xC0 | p);
      case TrackerEffect.ModExtended:
        if (kind === 5) return CellConverter.with(c, c.effect, 0x50 | (low ^ 8));
        return kind === 15 ? this.lose(c) : c;
      default:
        return c;
    }
  }

  // Between S3M, IT and MPTM.
  otherLetters(c) {
    let p = c.param;
    if (this.from === TrackerFormat.S3m) {
      switch (c.effect) {
        case TrackerEffect.PatternBreak:
          return CellConverter.with(c, c.effect, (p >> 4) * 10 + (p & 15));
        case TrackerEffect.Panning8:
          return p === 0xA4 ? CellConverter.with(c, TrackerEffect.S3mExtended, 0x91) : CellConverter.with(c, c.effect, Math.min(255,
            p * 2));
        case TrackerEffect.GlobalVolume:
          return CellConverter.with(c, c.effect, Math.min(p, 64) * 2);
        case TrackerEffect.GlobalVolumeSlide:
          return (p & 15) === 0 || p < 16 ? this.globalSlide(c, true) : c;
        case TrackerEffect.Tempo:
          return p < 33 ? CellConverter.without(c) : c;
        case TrackerEffect.VolumeSlide:
          return (p >> 4) !== 0 && (p >> 4) !== 15 && ((p & 15) !== 0 && (p & 15) !== 15) ? CellConverter.with(c, c.effect, p & 15) : c;
        case TrackerEffect.S3mExtended:
          return p === 0xC0 ? CellConverter.without(c) : c;
        default:
          return c;
      }
    }

    if (this.to !== TrackerFormat.S3m) return c;
    switch (c.effect) {
      case TrackerEffect.PatternBreak:
        return CellConverter.with(c, c.effect, (Math.trunc(Math.min(p, 99) / 10) << 4) | (Math.min(p, 99) % 10));
      case TrackerEffect.Panning8:
        return CellConverter.with(c, c.effect, Math.trunc((Math.min(p, 255) + 1) / 2));
      case TrackerEffect.GlobalVolume:
        if ((p & 1) !== 0) {
          this.near(c, `${this.name} counts the global volume in 64 steps; the nearest is written.`);
        }
        return CellConverter.with(c, c.effect, Math.min(64, Math.trunc((p + 1) / 2)));
      case TrackerEffect.GlobalVolumeSlide:
        return (p & 15) === 0 || p < 16 ? this.slowerSlide(c, p, false) : c;
      case TrackerEffect.Tempo:
        return p < 33 ? this.lose(c) : c;
      case TrackerEffect.VolumeSlide:
        return (p >> 4) !== 0 && (p >> 4) !== 15 && ((p & 15) !== 0 && (p & 15) !== 15) ? CellConverter.without(c) : c;
      case TrackerEffect.S3mExtended:
        return p === 0xC0 ? CellConverter.with(c, c.effect, 0xC1) : p === 0xD0 ? CellConverter.with(c, c.effect, 0xD1) : c;
      default:
        return c;
    }
  }

  // The volume column as an effect of the target, when the effect column is free.
  moved(c) {
    if (!CellConverter.isFree(c)) return c;
    let v = c.volume;
    let bare = ({ ...c, volumeCommand: VolumeCommand.None, volume: 0 });
    let numbers = effectLettersIsNumbered(this.to), mod = this.to === TrackerFormat.Mod;
    let fine = numbers ? TrackerEffect.ModExtended : TrackerEffect.VolumeSlide;
    switch (c.volumeCommand) {
      case VolumeCommand.Volume:
        return numbers ? CellConverter.with(bare, TrackerEffect.Volume, v) : c;
      case VolumeCommand.Panning:
        return CellConverter.with(bare, TrackerEffect.Panning8, this.to === TrackerFormat.S3m ? v * 2 : Math.min(v * 4, 255));
      case VolumeCommand.SlideUp:
        return v === 0 ? bare : CellConverter.with(bare, TrackerEffect.VolumeSlide, Math.min(v, 15) << 4);
      case VolumeCommand.SlideDown:
        return v === 0 ? bare : CellConverter.with(bare, TrackerEffect.VolumeSlide, Math.min(v, 15));
      case VolumeCommand.FineUp:
        return v === 0 ? bare : CellConverter.with(bare, fine, numbers ? 0xA0 | v : (v << 4) | 15);
      case VolumeCommand.FineDown:
        return v === 0 ? bare : CellConverter.with(bare, fine, numbers ? 0xB0 | v : 0xF0 | Math.min(v, 14));
      case VolumeCommand.PortamentoUp:
        return v === 0 ? bare : this.stepsField ? this.steps(CellConverter.with(bare, TrackerEffect.PortamentoUp,
          v * 4)) : CellConverter.with(bare, TrackerEffect.PortamentoUp, v * 4);
      case VolumeCommand.PortamentoDown:
        return v === 0 ? bare : this.stepsField ? this.steps(CellConverter.with(bare, TrackerEffect.PortamentoDown,
          v * 4)) : CellConverter.with(bare, TrackerEffect.PortamentoDown, v * 4);
      case VolumeCommand.TonePortamento:
        let glide = CellConverter.with(bare, TrackerEffect.TonePortamento, this.from === TrackerFormat.Xm ? Math.min(v * 16,
          255) : Tables.ItVolumePorta[Math.min(v, 9)]);
        return this.stepsField ? this.steps(glide) : glide;
      case VolumeCommand.VibratoDepth:
        return CellConverter.with(bare, TrackerEffect.Vibrato, v & 15);
      case VolumeCommand.PanLeft:
        return mod ? c : v === 0 ? bare : CellConverter.with(bare, TrackerEffect.PanningSlide, numbers ? v : v << 4);
      case VolumeCommand.PanRight:
        return mod ? c : v === 0 ? bare : CellConverter.with(bare, TrackerEffect.PanningSlide, numbers ? v << 4 : v);
      case VolumeCommand.Cue:
        return this.cueOffset(c, bare);
      default:
        return c;
    }
  }

  // o0 repeats the last offset; every other number is a place in frames, and an offset counts in 256.
  cueOffset(c, bare) {
    let n = c.volume, frame = n === 0 ? 0 : n <= this.cues.length ? this.cues[n - 1] : this.cues.length === 0 ? n * 2048 : 0,
      offset = Math.trunc((frame + 128) / 256);
    if (frame === 0) return n === 0 ? CellConverter.with(bare, TrackerEffect.Offset, 0) : bare;
    if (offset > 255 || offset * 256 !== frame) {
      this.losses.add('A cue point lies between the places that an offset effect can reach; the nearest is written.', this.place, true);
    }

    return CellConverter.with(bare, TrackerEffect.Offset, Math.min(offset, 255));
  }

  // The volume column of the target.
  column(c) {
    let command = c.volumeCommand;
    if (command === VolumeCommand.None) return c;
    let has = effectLettersHasVolume(this.to, command);
    let most = has ? effectLettersVolumeMax(this.to, command) : 0, value = c.volume;
    let glides = command === VolumeCommand.TonePortamento && this.to !== TrackerFormat.Mod
      && this.to !== TrackerFormat.S3m && (this.from === TrackerFormat.Xm) !== (this.to === TrackerFormat.Xm);
    if (has && glides) {
      let size = this.from === TrackerFormat.Xm ? value * 16 : Tables.ItVolumePorta[Math.min(value, 9)], best = 0;
      for (let i = 1; i <= most; i++) {
        if (Math.abs(this.glideOf(i) - size) < Math.abs(this.glideOf(best) - size)) best = i;
      }

      if (this.glideOf(best) === size) return ({ ...c, volume: (best & 65535) });
      if (CellConverter.isFree(c)) return this.moved(c);
      this.losses.add('The volume column glides (g) at a speed that the other format does not have; the nearest is written.',
        this.place, true);
      return ({ ...c, volume: (best & 65535) });
    }

    if (has && value <= most) return c;
    if (!has || CellConverter.isFree(c)) {
      let moved = this.moved(c);
      if (moved.volumeCommand === VolumeCommand.None) return moved;
    }

    if (!has) return this.loseColumn(c, ({ ...c, volumeCommand: VolumeCommand.None, volume: 0 }));
    this.losses.add(`The volume column has numbers over ${most}, which ${this.name} does not have; ${most} is written.`, this.place,
      true);
    return ({ ...c, volume: (most & 65535) });
  }

  glideOf(n) { return this.to === TrackerFormat.Xm ? n * 16 : Tables.ItVolumePorta[n]; }

  // Notes that are no notes, and notes that the format has no number for.
  notes(c) {
    if (c.note === TrackerNote.None) return c;
    let rules = FormatRules.of(this.to);
    if (trackerNoteIsNote(c.note)) {
      if (c.note >= rules.lowNote && c.note <= rules.highNote) return c;
      this.losses.add(`Notes outside ${cellTextNoteName(rules.lowNote)} to ${cellTextNoteName(rules.highNote)}: ${this.name} cannot write them, so they are left out.`,
        this.place, true);
      return ({ ...c, note: TrackerNote.None, instrument: 0 });
    }

    if (this.to === TrackerFormat.It || this.to === TrackerFormat.Mptm) return c;
    if (this.to === TrackerFormat.Xm && c.note === TrackerNote.Off) return c;
    if (this.to === TrackerFormat.S3m) {
      if (c.note !== TrackerNote.Cut) {
        this.losses.add('A note-off or a fade is written as a cut: S3M has nothing else.', this.place, true);
      }
      return ({ ...c, note: TrackerNote.Cut });
    }

    if (this.to === TrackerFormat.Xm && c.note === TrackerNote.Fade) {
      this.losses.add('A fade is written as a note-off: XM has nothing else.', this.place, true);
      return ({ ...c, note: TrackerNote.Off });
    }

    if (this.to === TrackerFormat.Mod && c.note !== TrackerNote.Cut) {
      this.losses.add('A note-off or a fade is written as a cut: MOD has nothing else.', this.place, true);
    }
    let bare = ({ ...c, note: TrackerNote.None });
    if (CellConverter.isFree(c)) return CellConverter.with(bare, TrackerEffect.ModExtended, 0xC0);
    if (this.to === TrackerFormat.Xm && c.volumeCommand === VolumeCommand.None) return ({ ...bare, volumeCommand: VolumeCommand.Volume,
      volume: 0 });
    this.losses.add(`A cut beside another effect: ${this.name} has no place for both, so it is left out.`, this.place, true);
    return bare;
  }
}
