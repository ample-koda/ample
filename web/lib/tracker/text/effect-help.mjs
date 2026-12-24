// The twin of src/Ample.Tracker/Text/EffectHelp.cs: the same names, the same order of work, the same bits.
import { effectLettersHas, effectLettersIsNumbered, effectLettersLetterOf } from '../formats/effect-letters.mjs';
import { numHex } from '../foundations/num.mjs';
import { TrackerEffect } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { trackerEffectInfo } from '../model/notes.mjs';

// The words about an effect that hold for a family of formats.
export class EffectWords {
  // The effect.
  effect = 0;
  // What stands behind the letter: xx, xy, or a digit and x.
  form = null;
  // Its name.
  name = null;
  // What it does.
  help = null;
  // What the parameter can be.
  range = null;
  // What 00 repeats.
  memory = null;

  // Makes it.
  constructor(effect, form, name, help, range, memory) {
    this.effect = effect;
    this.form = form;
    this.name = name;
    this.help = help;
    this.range = range;
    this.memory = memory;
  }
}

// The help texts of the effects of every format.
export const EffectHelp = {
  Own: '00 repeats its own last parameter.',
  Each: 'A digit 0 repeats the last one of that place.',
  None: '00 does nothing.',
  Slot: '00 repeats the last parameter of any effect in this channel.',
};
  // MOD and XM.
EffectHelp.Numbered = [new EffectWords(TrackerEffect.Arpeggio, 'xy', 'Arpeggio',
  'Plays the note, x and y semitones above it in turn, one per tick.', 'x and y 0 to F.', EffectHelp.None),
  new EffectWords(TrackerEffect.PortamentoUp, 'xx', 'Portamento up', 'The pitch rises on every tick but the first.', '',
  EffectHelp.Own), new EffectWords(TrackerEffect.PortamentoDown, 'xx', 'Portamento down',
  'The pitch falls on every tick but the first.', '', EffectHelp.Own), new EffectWords(TrackerEffect.TonePortamento, 'xx',
  'Tone portamento', 'The pitch glides to the note of this cell, which is not struck.', '', EffectHelp.Own),
  new EffectWords(TrackerEffect.Vibrato, 'xy', 'Vibrato', 'The pitch swings with speed x and depth y.', '', EffectHelp.Each),
  new EffectWords(TrackerEffect.TonePortamentoVolumeSlide, 'xy', 'Tone portamento and volume slide',
  'Goes on with the glide of 3 and slides the volume as A does.', 'x up, y down.',
  '00 goes on without a slide in MOD, and repeats the last slide in XM.'), new EffectWords(TrackerEffect.VibratoVolumeSlide, 'xy',
  'Vibrato and volume slide', 'Goes on with the vibrato of 4 and slides the volume as A does.', 'x up, y down.',
  '00 goes on without a slide in MOD, and repeats the last slide in XM.'), new EffectWords(TrackerEffect.Tremolo, 'xy', 'Tremolo',
  'The volume swings with speed x and depth y.', '', EffectHelp.Each), new EffectWords(TrackerEffect.Panning8, 'xx', 'Pan',
  'Sets the pan.', '00 left, 80 the middle, FF right.', ''), new EffectWords(TrackerEffect.Offset, 'xx', 'Sample offset',
  'The note starts xx times 256 frames further in the sample.', '', EffectHelp.Own), new EffectWords(TrackerEffect.VolumeSlide, 'xy',
  'Volume slide', 'The volume goes up by x or down by y on every tick but the first.', 'x up, y down.',
  '00 does nothing in MOD, and repeats the last slide in XM.'), new EffectWords(TrackerEffect.PositionJump, 'xx', 'Jump to order',
  'After this row the song goes on at order xx.', '', ''), new EffectWords(TrackerEffect.Volume, 'xx', 'Volume', 'Sets the volume.',
  '00 to 40.', ''), new EffectWords(TrackerEffect.PatternBreak, 'xx', 'Pattern break',
  'After this row the song goes on at row xx of the next order.', 'The row in decimal digits, 00 to 63.', ''),
  new EffectWords(TrackerEffect.ModExtended, 'xy', 'Extended effects', 'The first digit chooses the effect.', '', ''),
  new EffectWords(TrackerEffect.Speed, 'xx', 'Speed', 'Sets the ticks per row.', '01 to 1F.', ''), new EffectWords(TrackerEffect.Tempo,
  'xx', 'Tempo', 'Sets the tempo.', '20 to FF: 32 to 255 beats per minute.', ''), new EffectWords(TrackerEffect.GlobalVolume, 'xx',
  'Global volume', 'Sets the volume of the whole song.', '00 to 40.', ''), new EffectWords(TrackerEffect.GlobalVolumeSlide, 'xy',
  'Global volume slide', 'The volume of the whole song goes up by x or down by y.', 'x up, y down.', EffectHelp.Own),
  new EffectWords(TrackerEffect.KeyOff, 'xx', 'Key off', 'Releases the key at tick xx.', '', ''),
  new EffectWords(TrackerEffect.EnvelopePosition, 'xx', 'Envelope position', 'The volume envelope goes on at tick xx.', '', ''),
  new EffectWords(TrackerEffect.PanningSlide, 'xy', 'Pan slide',
  'The pan goes to the right by x or to the left by y on every tick but the first.', 'x right, y left.', EffectHelp.Own),
  new EffectWords(TrackerEffect.Retrigger, 'xy', 'Retrigger', 'Strikes the note again every y ticks; x changes the volume each time.',
  'x: 1 to 5 softer by 1, 2, 4, 8, 16; 6 two thirds; 7 half; 9 to D louder; E one and a half; F double.', EffectHelp.Each),
  new EffectWords(TrackerEffect.Tremor, 'xy', 'Tremor', 'The sound is on for x + 1 ticks and off for y + 1 ticks.', '', EffectHelp.Own),
  new EffectWords(TrackerEffect.ExtraFinePortamento, 'xy', 'Extra fine portamento',
  'X1y raises and X2y lowers the pitch by a quarter of a fine step, once.', 'x is 1 or 2.',
  'y 0 repeats the last one of that direction.'), new EffectWords(TrackerEffect.Panbrello, 'xy', 'Panbrello',
  'The pan swings with speed x and depth y.', 'OpenMPT only.', EffectHelp.Each), new EffectWords(TrackerEffect.Macro, 'xx',
  'MIDI macro', 'Plays a macro: 00 to 7F the chosen one with xx as its value (cutoff at first), 80 to FF one of its own.',
  'OpenMPT only.', ''), new EffectWords(TrackerEffect.MacroSmooth, 'xx', 'Smooth MIDI macro',
  'The same as Z, but the value glides over the row.', 'OpenMPT only.', ''), new EffectWords(TrackerEffect.ParameterExtension, 'xx',
  'Parameter extension', 'Gives the effect in the row above two more digits.', 'OpenMPT only.', ''),
  new EffectWords(TrackerEffect.ModExtended, '0x', 'Amiga filter', 'E00 switches the filter of the Amiga on, E01 off.', '0 or 1.', ''),
  new EffectWords(TrackerEffect.ModExtended, '1x', 'Fine portamento up', 'The pitch rises once.', '', 'In XM 0 repeats the last one.'),
  new EffectWords(TrackerEffect.ModExtended, '2x', 'Fine portamento down', 'The pitch falls once.', '',
  'In XM 0 repeats the last one.'), new EffectWords(TrackerEffect.ModExtended, '3x', 'Glissando',
  'With 1 a tone portamento goes in semitones.', '0 or 1.', ''), new EffectWords(TrackerEffect.ModExtended, '4x', 'Vibrato wave',
  '0 sine, 1 ramp down, 2 square; 4 more keeps the wave going over a new note.', '0 to 7.', ''),
  new EffectWords(TrackerEffect.ModExtended, '5x', 'Fine tune', 'Sets the fine tune of the note.',
  'In MOD 0 to 7 up, 8 to F are -8 to -1; in XM 8 is the middle.', ''), new EffectWords(TrackerEffect.ModExtended, '6x', 'Pattern loop',
  'E60 sets the start; E6x plays from there x more times.', '', ''), new EffectWords(TrackerEffect.ModExtended, '7x', 'Tremolo wave',
  '0 sine, 1 ramp down, 2 square; 4 more keeps the wave going over a new note.', '0 to 7.', ''),
  new EffectWords(TrackerEffect.ModExtended, '8x', 'Coarse pan', 'Sets the pan in 16 steps.', '0 left, F right.', ''),
  new EffectWords(TrackerEffect.ModExtended, '9x', 'Retrigger', 'Strikes the note again every x ticks.', '', ''),
  new EffectWords(TrackerEffect.ModExtended, 'Ax', 'Fine volume up', 'The volume goes up by x once.', '',
  'In XM 0 repeats the last one.'), new EffectWords(TrackerEffect.ModExtended, 'Bx', 'Fine volume down',
  'The volume goes down by x once.', '', 'In XM 0 repeats the last one.'), new EffectWords(TrackerEffect.ModExtended, 'Cx', 'Note cut',
  'The volume becomes 0 at tick x.', '', ''), new EffectWords(TrackerEffect.ModExtended, 'Dx', 'Note delay',
  'The note starts at tick x.', '', ''), new EffectWords(TrackerEffect.ModExtended, 'Ex', 'Pattern delay',
  'This row lasts x rows longer.', '', ''), new EffectWords(TrackerEffect.ModExtended, 'Fx', 'Invert loop',
  'In MOD the loop of the sample is turned over bit by bit; in XM it chooses the macro of Z.', '', '')];
  // S3M, IT and MPTM.
EffectHelp.Lettered = [new EffectWords(TrackerEffect.Speed, 'xx', 'Speed', 'Sets the ticks per row.', '01 to FF.', ''),
  new EffectWords(TrackerEffect.PositionJump, 'xx', 'Jump to order', 'After this row the song goes on at order xx.', '', ''),
  new EffectWords(TrackerEffect.PatternBreak, 'xx', 'Pattern break', 'After this row the song goes on at row xx of the next order.',
  'In S3M the row in decimal digits, 00 to 63; in IT and MPTM in hex.', ''), new EffectWords(TrackerEffect.VolumeSlide, 'xy',
  'Volume slide', 'Dx0 raises and D0y lowers the volume on every tick but the first; DxF and DFy do it once.',
  'x up, y down; F makes it fine.', EffectHelp.Own), new EffectWords(TrackerEffect.PortamentoDown, 'xx', 'Portamento down',
  'The pitch falls on every tick but the first; EFx once, EEx once and a quarter as far.', '00 to DF; Ex and Fx are fine.',
  EffectHelp.Own), new EffectWords(TrackerEffect.PortamentoUp, 'xx', 'Portamento up',
  'The pitch rises on every tick but the first; FFx once, FEx once and a quarter as far.', '00 to DF; Ex and Fx are fine.',
  EffectHelp.Own), new EffectWords(TrackerEffect.TonePortamento, 'xx', 'Tone portamento',
  'The pitch glides to the note of this cell, which is not struck.', '', EffectHelp.Own), new EffectWords(TrackerEffect.Vibrato, 'xy',
  'Vibrato', 'The pitch swings with speed x and depth y.', '', EffectHelp.Each), new EffectWords(TrackerEffect.Tremor, 'xy', 'Tremor',
  'The sound is on for x ticks and off for y ticks.', '', EffectHelp.Own), new EffectWords(TrackerEffect.Arpeggio, 'xy', 'Arpeggio',
  'Plays the note, x and y semitones above it in turn, one per tick.', 'x and y 0 to F.', EffectHelp.Own),
  new EffectWords(TrackerEffect.VibratoVolumeSlide, 'xy', 'Vibrato and volume slide',
  'Goes on with the vibrato of H and slides the volume as D does.', 'x up, y down.', '00 repeats the last slide of D, K or L.'),
  new EffectWords(TrackerEffect.TonePortamentoVolumeSlide, 'xy', 'Tone portamento and volume slide',
  'Goes on with the glide of G and slides the volume as D does.', 'x up, y down.', '00 repeats the last slide of D, K or L.'),
  new EffectWords(TrackerEffect.ChannelVolume, 'xx', 'Channel volume', 'Sets the volume of the channel, on top of that of its notes.',
  '00 to 40.', ''), new EffectWords(TrackerEffect.ChannelVolumeSlide, 'xy', 'Channel volume slide',
  'Slides the volume of the channel as D does with that of the note.', 'x up, y down; F makes it fine.', EffectHelp.Own),
  new EffectWords(TrackerEffect.Offset, 'xx', 'Sample offset', 'The note starts xx times 256 frames further in the sample.', '',
  EffectHelp.Own), new EffectWords(TrackerEffect.PanningSlide, 'xy', 'Pan slide',
  'Px0 moves the pan to the left, P0y to the right, on every tick but the first; with F once.', 'x left, y right; F makes it fine.',
  EffectHelp.Own), new EffectWords(TrackerEffect.Retrigger, 'xy', 'Retrigger',
  'Strikes the note again every y ticks; x changes the volume each time.',
  'x: 1 to 5 softer by 1, 2, 4, 8, 16; 6 two thirds; 7 half; 9 to D louder; E one and a half; F double.', EffectHelp.Own),
  new EffectWords(TrackerEffect.Tremolo, 'xy', 'Tremolo', 'The volume swings with speed x and depth y.', '', EffectHelp.Each),
  new EffectWords(TrackerEffect.S3mExtended, 'xy', 'Extended effects', 'The first digit chooses the effect.', '',
  'S00 repeats the last S effect.'), new EffectWords(TrackerEffect.Tempo, 'xx', 'Tempo',
  'Sets the tempo; in IT and MPTM T0x slides it down and T1x up.', '20 to FF: 32 to 255 beats per minute.',
  'In IT and MPTM 00 repeats the last slide.'), new EffectWords(TrackerEffect.FineVibrato, 'xy', 'Fine vibrato',
  'A vibrato of a quarter of the depth of H.', '', 'It shares its memory with H.'), new EffectWords(TrackerEffect.GlobalVolume, 'xx',
  'Global volume', 'Sets the volume of the whole song.', '00 to 40 in S3M, 00 to 80 in IT and MPTM.', ''),
  new EffectWords(TrackerEffect.GlobalVolumeSlide, 'xy', 'Global volume slide',
  'Slides the volume of the whole song as D does with that of the note.', 'x up, y down; F makes it fine.', EffectHelp.Own),
  new EffectWords(TrackerEffect.Panning8, 'xx', 'Pan', 'Sets the pan.',
  '00 left, 80 the middle, FF right; in S3M 80 is right and A4 surround.', ''), new EffectWords(TrackerEffect.Panbrello, 'xy',
  'Panbrello', 'The pan swings with speed x and depth y.', '', EffectHelp.Each), new EffectWords(TrackerEffect.Macro, 'xx',
  'MIDI macro', 'Plays a macro: 00 to 7F the chosen one with xx as its value (cutoff at first), 80 to FF one of its own.', '', ''),
  new EffectWords(TrackerEffect.ParameterExtension, 'xx', 'Parameter extension', 'Gives the effect in the row above two more digits.',
  '', ''), new EffectWords(TrackerEffect.MacroSmooth, 'xx', 'Smooth MIDI macro', 'The same as Z, but the value glides over the row.',
  '', ''), new EffectWords(TrackerEffect.DelayCut, 'xy', 'Delay and cut', 'The note starts at tick x and is cut y ticks later.', '',
  ''), new EffectWords(TrackerEffect.Finetune, 'xx', 'Fine tune',
  'Sets the fine tune of the channel; a parameter extension below it makes it finer.', '80 is the middle.', ''),
  new EffectWords(TrackerEffect.FinetuneSmooth, 'xx', 'Smooth fine tune', 'The same as +, but it glides over the row.',
  '80 is the middle.', ''), new EffectWords(TrackerEffect.S3mExtended, '0x', 'Amiga filter', 'Has no sound here; it is kept.',
  '0 or 1.', ''), new EffectWords(TrackerEffect.S3mExtended, '1x', 'Glissando', 'With 1 a tone portamento goes in semitones.',
  '0 or 1.', ''), new EffectWords(TrackerEffect.S3mExtended, '2x', 'Fine tune', 'Sets the fine tune of the note.',
  '0 to F; 8 is the middle.', ''), new EffectWords(TrackerEffect.S3mExtended, '3x', 'Vibrato wave',
  '0 sine, 1 ramp down, 2 square, 3 random; 4 more keeps the wave going over a new note.', '0 to 7.', ''),
  new EffectWords(TrackerEffect.S3mExtended, '4x', 'Tremolo wave',
  '0 sine, 1 ramp down, 2 square, 3 random; 4 more keeps the wave going over a new note.', '0 to 7.', ''),
  new EffectWords(TrackerEffect.S3mExtended, '5x', 'Panbrello wave',
  '0 sine, 1 ramp down, 2 square, 3 random; 4 more keeps the wave going over a new note.', '0 to 7.', ''),
  new EffectWords(TrackerEffect.S3mExtended, '6x', 'Fine pattern delay', 'This row lasts x ticks longer.', '', ''),
  new EffectWords(TrackerEffect.S3mExtended, '7x', 'Notes and envelopes',
  '0 to 2 cut, release or fade the older notes; 3 to 6 choose what the next note does to this one; 7 to C switch the envelopes off and on.',
  '0 to E.', ''), new EffectWords(TrackerEffect.S3mExtended, '8x', 'Coarse pan', 'Sets the pan in 16 steps.', '0 left, F right.', ''),
  new EffectWords(TrackerEffect.S3mExtended, '9x', 'Sound control',
  'S91 surround, S90 off; S9E plays the sample forward, S9F backward.', '0, 1, E, F.', ''), new EffectWords(TrackerEffect.S3mExtended,
  'Ax', 'High offset', 'Adds x times 65536 frames to the next O.', '', ''), new EffectWords(TrackerEffect.S3mExtended, 'Bx',
  'Pattern loop', 'SB0 sets the start; SBx plays from there x more times.', '', ''), new EffectWords(TrackerEffect.S3mExtended, 'Cx',
  'Note cut', 'Cuts the note at tick x.', '', ''), new EffectWords(TrackerEffect.S3mExtended, 'Dx', 'Note delay',
  'The note starts at tick x.', '', ''), new EffectWords(TrackerEffect.S3mExtended, 'Ex', 'Pattern delay',
  'This row is played x more times.', '', ''), new EffectWords(TrackerEffect.S3mExtended, 'Fx', 'Choose macro',
  'Chooses the macro that Z00 to Z7F play.', '', '')];

// The effects of S3M that share one memory.
export function effectHelpInSlot(e) { return e === TrackerEffect.VolumeSlide
  || e === TrackerEffect.PortamentoDown || e === TrackerEffect.PortamentoUp
  || e === TrackerEffect.Tremor || e === TrackerEffect.Arpeggio
  || e === TrackerEffect.VibratoVolumeSlide || e === TrackerEffect.TonePortamentoVolumeSlide
  || e === TrackerEffect.Retrigger || e === TrackerEffect.Tremolo; }

// Every effect of a format in the order of its letters, the sub-commands behind them.
export function effectHelpFor(format) {
  let found = [];
  for (const w of effectLettersIsNumbered(format) ? EffectHelp.Numbered : EffectHelp.Lettered) {
    if (!effectLettersHas(format, w.effect)) continue;
    let sub = w.form[0] === 'x' ? -1 : numHex(w.form.slice(0, 1));
    let memory = format === TrackerFormat.S3m && effectHelpInSlot(w.effect) ? EffectHelp.Slot : w.memory;
    if (format === TrackerFormat.Mod && (w.effect === TrackerEffect.PortamentoUp
      || w.effect === TrackerEffect.PortamentoDown)) memory = EffectHelp.None;
    found.push(trackerEffectInfo(effectLettersLetterOf(format, w.effect) + w.form, w.name, w.help, w.range, memory, w.effect, sub));
  }

  return found;
}
