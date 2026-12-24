// The twin of src/Ample.Tracker/Formats/EffectLetters.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/mod_specifications.cpp and Load_s3m.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { TrackerEffect, VolumeCommand } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';

// The one table of effect numbers and letters per format: readers, writers, the text form and the editors ask it.
export const EffectLetters = {
  XmLetters: '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ\\:#',
  ItLetters: '@ABCDEFGHIJKLMNOPQRSTUVWXYZ#\\:+*',
  // BeRoTracker wrote 37 where OpenMPT writes 36; it has no letter
  SecondSmooth: 37,
  XmEffects: [TrackerEffect.Arpeggio, TrackerEffect.PortamentoUp, TrackerEffect.PortamentoDown, TrackerEffect.TonePortamento,
    TrackerEffect.Vibrato, TrackerEffect.TonePortamentoVolumeSlide, TrackerEffect.VibratoVolumeSlide, TrackerEffect.Tremolo,
    TrackerEffect.Panning8, TrackerEffect.Offset, TrackerEffect.VolumeSlide, TrackerEffect.PositionJump, TrackerEffect.Volume,
    TrackerEffect.PatternBreak, TrackerEffect.ModExtended, TrackerEffect.Speed, TrackerEffect.GlobalVolume,
    TrackerEffect.GlobalVolumeSlide, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.KeyOff, TrackerEffect.EnvelopePosition,
    TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.PanningSlide, TrackerEffect.Raw, TrackerEffect.Retrigger,
    TrackerEffect.Raw, TrackerEffect.Tremor, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.Raw, TrackerEffect.ExtraFinePortamento,
    TrackerEffect.Panbrello, TrackerEffect.Macro, TrackerEffect.MacroSmooth, TrackerEffect.MacroSmooth, TrackerEffect.ParameterExtension],
  ItEffects: [TrackerEffect.None, TrackerEffect.Speed, TrackerEffect.PositionJump, TrackerEffect.PatternBreak,
    TrackerEffect.VolumeSlide, TrackerEffect.PortamentoDown, TrackerEffect.PortamentoUp, TrackerEffect.TonePortamento,
    TrackerEffect.Vibrato, TrackerEffect.Tremor, TrackerEffect.Arpeggio, TrackerEffect.VibratoVolumeSlide,
    TrackerEffect.TonePortamentoVolumeSlide, TrackerEffect.ChannelVolume, TrackerEffect.ChannelVolumeSlide, TrackerEffect.Offset,
    TrackerEffect.PanningSlide, TrackerEffect.Retrigger, TrackerEffect.Tremolo, TrackerEffect.S3mExtended, TrackerEffect.Tempo,
    TrackerEffect.FineVibrato, TrackerEffect.GlobalVolume, TrackerEffect.GlobalVolumeSlide, TrackerEffect.Panning8,
    TrackerEffect.Panbrello, TrackerEffect.Macro, TrackerEffect.ParameterExtension, TrackerEffect.MacroSmooth, TrackerEffect.DelayCut,
    TrackerEffect.Finetune, TrackerEffect.FinetuneSmooth],
  VolumeLetters: '.vpcdabuhlrgfeo?',
};

// Whether a format has the effects of FastTracker (numbers) and not those of ScreamTracker (letters).
export function effectLettersIsNumbered(format) { return format === TrackerFormat.Mod || format === TrackerFormat.Xm; }

// The effect of a command number in a MOD or XM file.
export function effectLettersOfXm(command, param) {
  if (command < 0 || command >= EffectLetters.XmEffects.length) return TrackerEffect.Raw;
  if (command === 0 && param === 0) return TrackerEffect.None;
  if (command === 15 && param >= 32) return TrackerEffect.Tempo;
  return EffectLetters.XmEffects[command];
}

// The effect of a command number in an S3M or IT file; command 0 is no effect.
export function effectLettersOfIt(command) { return command < 0
  || command >= EffectLetters.ItEffects.length ? TrackerEffect.Raw : EffectLetters.ItEffects[command]; }

// The command number of an effect in a MOD or XM file, -1 when it has none.
export function effectLettersXmNumber(effect) {
  if (effect === TrackerEffect.Raw) return -1;
  return effect === TrackerEffect.Tempo ? 15 : EffectLetters.XmEffects.indexOf(effect);
}

// The command number of an effect in an S3M or IT file, -1 when it has none; 0 is no effect.
export function effectLettersItNumber(effect) { return effect === TrackerEffect.Raw ? -1 : EffectLetters.ItEffects.indexOf(effect); }

// Whether a format has an effect.
export function effectLettersHas(format, effect) {
  if (effect === TrackerEffect.None || effect === TrackerEffect.Raw) return true;
  if (effectLettersIsNumbered(format)) {
    let n = effectLettersXmNumber(effect);
    return n >= 0 && (format === TrackerFormat.Xm || n < 16);
  }

  let i = effectLettersItNumber(effect);
  if (i < 0) return false;
  return format === TrackerFormat.Mptm || (format === TrackerFormat.It ? i < 30 : i < 27);
}

// The letter of an effect in the notation of a format; a full stop when it has none.
export function effectLettersLetterOf(format, effect) {
  if (effect === TrackerEffect.None || effect === TrackerEffect.Raw) return '.';
  if (effect === TrackerEffect.S3mExtended && format === TrackerFormat.Mod) return 'S';
  let n = effectLettersIsNumbered(format) ? effectLettersXmNumber(effect) : effectLettersItNumber(effect);
  return n < 0 ? '.' : effectLettersIsNumbered(format) ? EffectLetters.XmLetters[n] : EffectLetters.ItLetters[n];
}

// The effect that a letter has in a format; Raw when the format does not have the letter.
export function effectLettersEffectOf(format, letter, param) {
  // a MOD with a pan of 7 bits has surround (8A4 in the file); MOD has no letter for it, so it is written as in an S3M: S91
  if (format === TrackerFormat.Mod && letter === 'S' && param === 0x91) return TrackerEffect.S3mExtended;
  let effect = TrackerEffect.Raw;
  if (effectLettersIsNumbered(format)) {
    let n = EffectLetters.XmLetters.indexOf(letter);
    if (n >= 0 && n !== EffectLetters.SecondSmooth) effect = n === 0 ? TrackerEffect.Arpeggio : effectLettersOfXm(n, param);
  } else {
    let n = EffectLetters.ItLetters.indexOf(letter);
    if (n > 0) effect = effectLettersOfIt(n);
  }

  return effect !== TrackerEffect.Raw && effectLettersHas(format, effect) ? effect : TrackerEffect.Raw;
}

// Every letter that a format has.
export function effectLettersAll(format) {
  let all = effectLettersIsNumbered(format) ? EffectLetters.XmLetters : EffectLetters.ItLetters, own = '';
  for (let i = 0; i < all.length; i++) {
    if (effectLettersEffectOf(format, all[i], 1) !== TrackerEffect.Raw) own += all[i];
  }

  return own;
}

// The letter of a command of the volume column.
export function effectLettersVolumeLetterOf(command) { return EffectLetters.VolumeLetters[command]; }

// The command of a letter in the volume column; None when the format does not have it.
export function effectLettersVolumeCommandOf(format, letter) {
  let n = EffectLetters.VolumeLetters.indexOf(letter);
  if (n < 1 || n === VolumeCommand.Raw) return VolumeCommand.None;
  let command = n;
  return effectLettersHasVolume(format, command) ? command : VolumeCommand.None;
}

// Whether a format has a command in the volume column.
export function effectLettersHasVolume(format, command) {
  if (command === VolumeCommand.None || command === VolumeCommand.Raw) return true;
  if (format === TrackerFormat.Mod) return false;
  if (command === VolumeCommand.Volume || command === VolumeCommand.Panning) return true;
  if (format === TrackerFormat.S3m) return false;
  let xmOnly = command === VolumeCommand.VibratoSpeed || command === VolumeCommand.PanLeft || command === VolumeCommand.PanRight;
  let itOnly = command === VolumeCommand.PortamentoUp || command === VolumeCommand.PortamentoDown;
  if (format === TrackerFormat.Xm) return !itOnly && command !== VolumeCommand.Cue;
  return !xmOnly && (command !== VolumeCommand.Cue || format === TrackerFormat.Mptm);
}

// The highest number that a command of the volume column takes in a format.
export function effectLettersVolumeMax(format, command) {
  if (command === VolumeCommand.Volume || command === VolumeCommand.Panning) return 64;
  if (command === VolumeCommand.Raw) return 255;
  return format === TrackerFormat.Xm ? 15 : 9;
}
