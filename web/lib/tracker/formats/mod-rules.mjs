// The twin of src/Ample.Tracker/Formats/ModRules.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { same } from '../base.mjs';
import { FlavourRules } from './flavour-rules.mjs';
import { modReaderGain } from './mod-reader.mjs';
import { numText } from '../foundations/num.mjs';
import { TrackerEffect } from '../model/cell.mjs';
import { trackerPlace } from '../model/enums.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { RampLaw, ResamplingChoice } from '../model/profile.mjs';
import { profilesOf, profilesWith } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';

// What the cells and the samples of a MOD say about the program that made it. The mark in the file says little: most programs write that
// of ProTracker.
export class ModFacts {
  // Whether every note is one that the Amiga plays: C-4 to B-6.
  amigaNotes = true;
  // The place furthest to the right that a pan effect names, 0 to 255.
  highestPan = 0;
  // Whether pan effects go from 0 to 127 and not to 255.
  sevenBit = false;
  // Whether a pattern changes the sample of a sounding note four times or more.
  swaps = false;
  // How often the filter of the Amiga goes on or off.
  filterMoves = 0;
  // Whether the cells have no effect that NoiseTracker does not know.
  simple = true;
  // The slowest tempo, 255 when there is none.
  slowest = 255;
  // Whether one row sets both the speed and the tempo.
  both = false;
  // Whether a sample has a loop of no length, on which ProTracker hangs.
  noLength = false;
  // Whether a slot without a sample has the full volume.
  emptyLoud = false;
  // Whether a sample is longer than 65,535 bytes.
  long = false;

  // Looks at a sample as its head has it.
  sample(words, loopWords, volume) {
    if (words > 0 && loopWords === 0) this.noLength = true;
    if (words === 0 && volume === 64) this.emptyLoud = true;
    if (words * 2 > 65535) this.long = true;
  }

  // Looks at all cells, as they stand in the file.
  cells(patterns, halves) {
    let left = false, wide = false, filter = false;
    for (const p of patterns) {
      let last = new Int32Array(p.channels), changes = new Int32Array(p.channels);
      let breaks = 0;
      for (let row = 0; row < p.rows; row++) {
        let speed = false, tempo = false;
        for (let c = 0; c < p.channels; c++) {
          let cell = p.cells[row * p.channels + c];
          let param = cell.param;
          if (cell.note !== 0 && (cell.note < FlavourRules.lowPaula
            || cell.note > FlavourRules.highPaula)) this.amigaNotes = this.simple = false;
          if (cell.effect === TrackerEffect.Tremolo || cell.effect === TrackerEffect.Panning8
            || cell.effect === TrackerEffect.Offset || cell.effect === TrackerEffect.Tempo) this.simple = false;
          if (cell.effect === TrackerEffect.PatternBreak && ++breaks > 1) this.simple = false;
          if (cell.effect === TrackerEffect.Panning8) {
            this.highestPan = Math.max(this.highestPan, param);
            left |= param < 0x80;
            wide |= param > 0x8F && param !== 0xA4;
          } else if (cell.effect === TrackerEffect.ModExtended) {
            if (param > 1) this.simple = false;
            if (param >> 4 === 8) this.highestPan = Math.max(this.highestPan, (param & 15) << 4);
            let on = (param & 1) === 0;
            if (param < 16 && on !== filter) {
              filter = on;
              this.filterMoves++;
            }
          } else if (cell.effect === TrackerEffect.Tempo) {
            tempo = true;
            this.slowest = Math.min(this.slowest, param);
          }

          speed |= cell.effect === TrackerEffect.Speed;
          if (cell.note !== 0) changes[c] = 0;
          else if (cell.instrument !== 0 && !halves && last[c] !== 0
            && last[c] !== cell.instrument && ++changes[c] >= 4) this.swaps = true;
          if (cell.instrument !== 0) last[c] = cell.instrument;
        }

        if (speed && tempo) this.both = true;
      }
    }

    this.sevenBit = left && !wide && this.highestPan >= ModRules.Panned;
  }
}

// Which rules hold for a MOD, and what they make of its cells. The reader and the writer ask the same: a MOD has no place for a name of
// its rules, so a file gets those that a reader finds.
export const ModRules = {
  // From this place on the pan effects are meant; below it they are marks in the time of a demo.
  Panned: 0x30,
  // The restart byte of ScreamTracker, for which loops do not play the sample whole first.
  NoRestart: 127,
};

// The mark of a file with 31 samples.
export function modRulesMark(profile, channels, patterns) {
  if (profile === 'startrekker' && channels === 8 && patterns <= 64) return 'FLT8';
  if (profile === 'startrekker' && channels === 4) return 'FLT4';
  if (channels === 4 && profile !== 'mod-pc') return patterns > 64 ? 'M!K!' : 'M.K.';
  return numText(channels) + (channels < 10 ? 'CHN' : 'CH');
}

// The restart byte that says the same as a song.
export function modRulesRestart(order, channels, wholeFirst) { return order > 0
  ? order : channels === 4 && !wholeFirst ? ModRules.NoRestart : 0; }

export function modRulesIsNoise(mark) { return mark === 'N.T.' || mark === 'M&K!' || mark === 'FEST'; }

export function modRulesIsNumbered(mark, channels) { return mark === 'WARD'
  || (mark.length > 0 && (mark[0] >= '1' && mark[0] <= '9') && mark.indexOf('C') > 0) || (mark === 'M.K.' && channels === 8); }

// The profile of a file with 31 samples.
export function modRulesOf(name, mark, channels, restart, f) {
  let numbered = modRulesIsNumbered(mark, channels), amiga = f.amigaNotes && !numbered && (name === 'startrekker' || f.filterMoves < 7);
  let strict = (mark === 'M.K.' || mark === 'M!K!' || mark === 'PATT') && f.amigaNotes && !f.noLength,
    pans = f.highestPan >= ModRules.Panned;
  let p = profilesOf(name);
  p = ({ ...p, amigaLimits: strict, samplePreAmp: modReaderGain(channels),
    resampling: amiga ? ResamplingChoice.Amiga : ResamplingChoice.Default, ramp: amiga ? RampLaw.None : RampLaw.Standard });
  p = profilesWith(profilesWith(p, Quirk.ModSampleSwap, strict || f.swaps), Quirk.ModOutOfRangeNoteDelay, strict);
  p = profilesWith(profilesWith(p, Quirk.ModTempoSecondTick, strict), Quirk.PtOffset, strict);
  p = profilesWith(profilesWith(p, Quirk.PtArpeggioWrap, strict), Quirk.PtNoTick0Vibrato, strict);
  p = profilesWith(profilesWith(p, Quirk.ModIgnorePanning, (strict && !pans) || mark[1] === '\x00'), Quirk.ModOneShotLoops,
    strict && !pans && restart !== ModRules.NoRestart);
  return profilesWith(p, Quirk.Ft2ModTremoloRampWaveform, numbered || (mark === 'M.K.' || mark === 'M!K!'));
}

// Whether NoiseTracker made the file, by its mark or by what it does not have.
export function modRulesIsNoiseTracker(mark, f) { return modRulesIsNoise(mark)
  || (mark === 'M.K.' && f.simple && !f.emptyLoud && !f.long); }

// A cell as the program that made the file meant it.
export function modRulesMeant(c, profile, mark, f, noise) {
  if (profile === 'startrekker') {
    // E is a program of its own there, and there is no tempo: the slowest speed is 31
    if (c.effect === TrackerEffect.ModExtended) return ({ ...c, effect: TrackerEffect.None, param: 0 });
    if (c.effect === TrackerEffect.Tempo) return ({ ...c, effect: TrackerEffect.Speed, param: 31 });
  }

  // a break of NoiseTracker always goes to the first row
  if (noise && c.effect === TrackerEffect.PatternBreak) return ({ ...c, param: 0 });
  if ((mark === 'M&K!' || mark === 'FEST') && c.effect === TrackerEffect.Tremolo) return ({ ...c, effect: TrackerEffect.Raw,
    param: ((0x700 | c.param) & 65535) });
  if (modRulesIsNoise(mark) || !f.sevenBit || c.effect !== TrackerEffect.Panning8) return c;
  return c.param === 0xA4 ? ({ ...c, effect: TrackerEffect.S3mExtended, param: 0x91 }) : ({ ...c, param: (Math.min(c.param * 2,
    255) & 65535) });
}

// All patterns as the program that made the file meant them.
export function modRulesMean(patterns, profile, mark, f) {
  let first = null;
  let noise = modRulesIsNoiseTracker(mark, f);
  for (let n = 0; n < patterns.length; n++) {
    let p = patterns[n];
    let cells = null;
    for (let i = 0; i < p.cells.length; i++) {
      let made = modRulesMeant(p.cells[i], profile, mark, f, noise);
      if (same(made, p.cells[i])) continue;
      if (cells === null) cells = [...p.cells];
      cells[i] = made;
      if (first === null) {
        first = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, n, Math.trunc(i / p.channels),
          i % p.channels + 1);
      }
    }

    if (cells !== null) patterns[n] = ({ ...p, cells: [...cells] });
  }

  return first;
}

// Whether the tempo effects are speeds, because the song would last over 8 minutes and is shorter that way.
export function modRulesIsByScreen(mark, f, patterns, orders) {
  if (mark !== 'M.K.' && mark !== 'M!K!' || f.slowest >= 100 || f.both || f.long) return false;
  let seconds = modRulesSeconds(patterns, orders, false);
  return seconds >= 480 && modRulesSeconds(patterns, orders, true) < seconds;
}

// The length of the song by its orders, speeds and breaks; loops and jumps back do not count.
export function modRulesSeconds(patterns, orders, screen) {
  let seconds = 0;
  let speed = 6, tempo = 125, start = 0;
  for (const number of orders) {
    if (number === TrackerSequenceK.End) break;
    if (number >= patterns.length) continue;
    let p = patterns[number];
    let next = 0;
    for (let row = start; row < p.rows; row++) {
      let leave = false;
      for (let c = 0; c < p.channels; c++) {
        let cell = p.cells[row * p.channels + c];
        if (cell.effect === TrackerEffect.Speed && cell.param > 0) speed = cell.param;
        if (cell.effect === TrackerEffect.Tempo && screen) speed = cell.param;
        else if (cell.effect === TrackerEffect.Tempo) tempo = cell.param;
        if (cell.effect === TrackerEffect.PatternBreak) {
          leave = true;
          next = Math.min(63, (cell.param >> 4) * 10 + (cell.param & 15));
        }

        if (cell.effect === TrackerEffect.PositionJump) leave = true;
      }

      seconds += speed * 2.5 / tempo;
      if (leave) break;
    }

    start = next;
  }

  return seconds;
}
