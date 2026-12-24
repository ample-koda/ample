// The twin of src/Ample.Tracker/Formats/EffectMemory.cs: the same names, the same order of work, the same bits.
import { effectLettersIsNumbered } from './effect-letters.mjs';
import { TrackerEffect } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';

// The values that effects remember per channel. An effect without a value repeats the last one, and which effects share that memory
// differs per format; a cell that goes to another format therefore gets the value written out.
export class EffectMemory {
  static slots = 24;
  static shared = 0;
  format = 0;
  glideApart = false;
  values = null;

  // An empty memory for the channels of a module.
  constructor(profile, channels) {
    this.format = profile.format;
    this.glideApart = profile.compatibleGxx;
    this.values = new Int32Array(channels * EffectMemory.slots);
  }

  slotOf(effect) {
    let s3m = this.format === TrackerFormat.S3m, letters = !effectLettersIsNumbered(this.format);
    if (this.format === TrackerFormat.Mod && (effect !== TrackerEffect.TonePortamento
      && effect !== TrackerEffect.Vibrato && effect !== TrackerEffect.Tremolo && effect !== TrackerEffect.Offset)) return -1;
    return (effect === TrackerEffect.PortamentoUp ? (s3m ? EffectMemory.shared
      : 1) : effect === TrackerEffect.PortamentoDown ? (s3m ? EffectMemory.shared
      : letters ? 1 : 2) : effect === TrackerEffect.TonePortamento
      ? (letters && !s3m && !this.glideApart ? 1 : 3) : effect === TrackerEffect.Vibrato
      || effect === TrackerEffect.FineVibrato ? 4 : effect === TrackerEffect.Tremolo
      ? (s3m ? EffectMemory.shared : 5) : effect === TrackerEffect.Offset
      ? 6 : effect === TrackerEffect.VolumeSlide || effect === TrackerEffect.TonePortamentoVolumeSlide
      || effect === TrackerEffect.VibratoVolumeSlide ? (s3m ? EffectMemory.shared
      : 7) : effect === TrackerEffect.GlobalVolumeSlide ? 8 : effect === TrackerEffect.PanningSlide
      ? 9 : effect === TrackerEffect.Retrigger ? (s3m ? EffectMemory.shared
      : 10) : effect === TrackerEffect.Tremor ? (s3m ? EffectMemory.shared
      : 11) : effect === TrackerEffect.Arpeggio ? (s3m ? EffectMemory.shared
      : letters ? 12 : -1) : effect === TrackerEffect.ChannelVolumeSlide
      ? 13 : effect === TrackerEffect.S3mExtended ? (s3m ? EffectMemory.shared : 14) : effect === TrackerEffect.Panbrello ? 15 : -1);
  }

  // The effects whose two digits are remembered apart.
  halves(effect) { return effect === TrackerEffect.Vibrato || effect === TrackerEffect.FineVibrato
    || effect === TrackerEffect.Panbrello || (this.format !== TrackerFormat.S3m
    && effect === TrackerEffect.Tremolo) || (effectLettersIsNumbered(this.format) && effect === TrackerEffect.Retrigger); }

  // The value that an effect works with, and remembers it. 0 when nothing was remembered.
  fill(channel, effect, param) {
    if (this.format === TrackerFormat.Xm && (effect === TrackerEffect.ModExtended
      || effect === TrackerEffect.ExtraFinePortamento)) return this.fillFine(channel, effect, param);
    let slot = this.slotOf(effect);
    if (slot < 0 || param > 255) return param;
    let at = channel * EffectMemory.slots + slot, old = this.values[at], now = param;
    if (this.halves(effect)) {
      if ((now & 15) === 0) now |= old & 15;
      if ((now & 0xF0) === 0) now |= old & 0xF0;
    } else if (now === 0) {
      now = old;
    }

    this.values[at] = now;
    return now;
  }

  // FT2 remembers E1x, E2x, EAx, EBx, X1x and X2x each by itself.
  fillFine(channel, effect, param) {
    let kind = param >> 4, slot = effect === TrackerEffect.ExtraFinePortamento
      ? kind === 1 ? 16 : kind === 2 ? 17 : -1 : kind === 1 ? 18 : kind === 2 ? 19 : kind === 10 ? 20 : kind === 11 ? 21 : -1;
    if (slot < 0) return param;
    let at = channel * EffectMemory.slots + slot;
    if ((param & 15) === 0) return (param & 0xF0) | this.values[at];
    this.values[at] = param & 15;
    return param;
  }
}
