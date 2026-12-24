// The twin of src/Ample.Tracker/Foundations/Contract/Opl.cs,
// src/Ample.Tracker/Foundations/Opl3Chip.cs,
// src/Ample.Tracker/Foundations/OplVoice.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/OPL.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { exp2, sin } from '../../deterministic-math.mjs';
import { needRange } from '../base.mjs';
import { logsLog2 } from './logs.mjs';

// An OPL3 chip: registers in, sound out. Integers only, so every machine gives the same bits.
export class Opl3Chip {
  static channels = 18;
  static operators = 36;
  static off = 0;
  static attacks = 1;
  static decays = 2;
  static holds = 3;
  static releases = 4;
  static levelOff = 511;
  static registers = 512;
  // what an operator remembers: phase, level, stage, its last two results, whether its key is down
  static fields = 6;
  static globals = 10;
  static sines = Opl3Chip.makeSines();
  static powers = Opl3Chip.makePowers();
  static multipliers = Int32Array.of(1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30);
  static scaleRom = Int32Array.of(0, 32, 40, 45, 48, 51, 53, 55, 56, 58, 59, 60, 61, 62, 63, 64);
  static scaleShifts = Int32Array.of(15, 1, 2, 0);
  static rateSteps = Int32Array.of(1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 0, 0, 1, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0);
  rate = 0;
  registersField = new Uint8Array(Opl3Chip.registers);
  phase = new Int32Array(Opl3Chip.operators);
  level = new Int32Array(Opl3Chip.operators);
  stage = new Int32Array(Opl3Chip.operators);
  out0 = new Int32Array(Opl3Chip.operators);
  out1 = new Int32Array(Opl3Chip.operators);
  key = new Int32Array(Opl3Chip.operators);
  // worked out from the registers
  shifts = new Int32Array(Opl3Chip.operators * 3);
  adds = new Int32Array(Opl3Chip.operators * 3);
  lows = new Int32Array(Opl3Chip.operators * 3);
  quietField = new Int32Array(Opl3Chip.operators);
  hold = new Int32Array(Opl3Chip.operators);
  pairOfField = new Int32Array(Opl3Chip.channels);
  // the last two samples of each channel, left and right
  lastOf = new Int32Array(Opl3Chip.channels * 2);
  nowOf = new Int32Array(Opl3Chip.channels * 2);
  clock = 0;
  tremoloClock = 0;
  tremolo = 0;
  vibratoTick = 0;
  vibratoClock = 0;
  saved = 0;
  lastLeft = 0;
  lastRight = 0;
  nowLeft = 0;
  nowRight = 0;
  static words = Opl3Chip.registers + Opl3Chip.operators * Opl3Chip.fields + Opl3Chip.globals + Opl3Chip.channels * 4;
  // The rate of the chip itself.
  static nativeRate = 49716;
  // Its channels of two operators.

  // A silent chip.
  constructor(sampleRate) {
    needRange(sampleRate >= 8000, 'sampleRate');
    needRange(sampleRate <= 192000, 'sampleRate');
    this.rate = sampleRate;
    this.reset();
  }

  static makeSines() {
    let table = new Int32Array(256);
    for (let i = 0; i < 256; i++) table[i] = (Math.floor(-logsLog2(sin((i + 0.5) * Math.PI / 512)) * 256 + 0.5) | 0);
    return table;
  }

  static makePowers() {
    let table = new Int32Array(256);
    for (let i = 0; i < 256; i++) table[i] = (Math.floor((exp2((255 - i) / 256.0) - 1) * 1024 + 0.5) | 0);
    return table;
  }

  reset() {
    this.registersField.fill(0);
    this.phase.fill(0);
    this.stage.fill(0);
    this.out0.fill(0);
    this.out1.fill(0);
    this.key.fill(0);
    this.lastOf.fill(0);
    this.nowOf.fill(0);
    this.level.fill(Opl3Chip.levelOff);
    this.clock = 0;
    this.tremoloClock = 0;
    this.tremolo = 0;
    this.vibratoTick = 0;
    this.vibratoClock = 0;
    this.saved = 0;
    this.lastLeft = 0;
    this.lastRight = 0;
    this.nowLeft = 0;
    this.nowRight = 0;
    this.workOutAll();
  }

  // The first operator of a channel; the second is 3 further.
  static firstOperator(channel) { return Math.trunc(channel / 3) * 6 + channel % 3; }

  static channelOf(op) { return Math.trunc(op / 6) * 3 + op % 3; }

  static registerOfOperator(op) { return (op >= 18 ? 256 : 0) + Math.trunc(op % 18 / 6) * 8 + op % 6; }

  static registerOfChannel(channel) { return (channel >= 9 ? 256 : 0) + channel % 9; }

  workOutAll() {
    for (let c = 0; c < Opl3Chip.channels; c++) this.pairOfField[c] = this.pairOf(c);
    for (let op = 0; op < Opl3Chip.operators; op++) this.workOut(op);
  }

  // 0 is a channel of two operators, 1 the first of a pair of four, 2 the second.
  pairOf(channel) {
    let place = channel % 9, bit = channel >= 9 ? 3 : 0;
    if (place >= 6 || ((this.registersField[0x104] >> (bit + place % 3)) & 1) === 0) return 0;
    return place < 3 ? 1 : 2;
  }

  workOut(op) {
    let at = Opl3Chip.registerOfOperator(op), channel = Opl3Chip.channelOf(op);
    let home = Opl3Chip.registerOfChannel(this.pairOfField[channel] === 2 ? channel - 3 : channel);
    let number = this.registersField[0xA0 + home] | ((this.registersField[0xB0 + home] & 3) << 8),
      octave = (this.registersField[0xB0 + home] >> 2) & 7;
    let half = (this.registersField[8] & 0x40) !== 0 ? number >> 9 : (number >> 8) & 1;
    let scale = ((octave << 1) | half) >> ((this.registersField[0x20 + at] & 0x10) !== 0 ? 0 : 2);
    this.setRate(op * 3, this.registersField[0x60 + at] >> 4, scale);
    this.setRate(op * 3 + 1, this.registersField[0x60 + at] & 15, scale);
    this.setRate(op * 3 + 2, this.registersField[0x80 + at] & 15, scale);
    if (this.registersField[0x60 + at] >> 4 === 15) this.adds[op * 3] = 0xFFF;
    let held = this.registersField[0x80 + at] >> 4;
    this.hold[op] = (held < 15 ? held : 31) * 16;
    let down = Math.max(0, Opl3Chip.scaleRom[number >> 6] * 4 - (8 - octave) * 32);
    this.quietField[op] = (this.registersField[0x40 + at] & 63) * 4 + (down >> Opl3Chip.scaleShifts[this.registersField[0x40 + at] >> 6]);
  }

  setRate(at, value, scale) {
    let both = value * 4 + scale, high = both >> 2;
    this.shifts[at] = high < 12 ? 12 - high : 0;
    this.adds[at] = value === 0 ? 0 : high < 12 ? 1 : 1 << (high - 12);
    this.lows[at] = (both & 3) * 8;
  }

  write(register, value) {
    if (register < 0 || register >= Opl3Chip.registers) return;
    this.registersField[register] = value;
    let low = register & 255, bank = register >> 8;
    if (register === 8 || register === 0x104) {
      this.workOutAll();
      return;
    }

    if (low >= 0xA0 && low < 0xC9) {
      let channel = low & 15;
      if (channel > 8 || low >= 0xC0) return;
      channel += bank * 9;
      let first = Opl3Chip.firstOperator(channel);
      this.workOut(first);
      this.workOut(first + 3);
      if (this.pairOfField[channel] === 1) {
        this.workOut(first + 6);
        this.workOut(first + 9);
      }

      if (low >= 0xB0) this.setKey(channel, (value & 0x20) !== 0 ? 1 : 0);
      return;
    }

    let place = low & 31;
    if (low < 0x20 || place > 21 || place % 8 > 5) return;
    this.workOut(bank * 18 + Math.trunc(place / 8) * 6 + place % 8);
  }

  setKey(channel, down) {
    if (this.pairOfField[channel] === 2) return;
    let first = Opl3Chip.firstOperator(channel);
    this.keyOperator(first, down);
    this.keyOperator(first + 3, down);
    if (this.pairOfField[channel] !== 1) return;
    this.keyOperator(first + 6, down);
    this.keyOperator(first + 9, down);
  }

  keyOperator(op, down) {
    if (this.key[op] === down) return;
    this.key[op] = down;
    if (down !== 0) {
      let atOnce = this.registersField[0x60 + Opl3Chip.registerOfOperator(op)] >> 4 === 15;
      this.stage[op] = atOnce ? Opl3Chip.decays : Opl3Chip.attacks;
      if (atOnce) this.level[op] = 0;
      this.phase[op] = 0;
    } else if (this.stage[op] !== Opl3Chip.off && this.stage[op] !== Opl3Chip.releases) this.stage[op] = Opl3Chip.releases;
  }

  get isSilent() { return this.quiet() && this.lastLeft === 0 && this.lastRight === 0 && this.nowLeft === 0 && this.nowRight === 0; }

  quiet() {
    for (let op = 0; op < Opl3Chip.operators; op++) {
      if (this.stage[op] !== Opl3Chip.off) return false;
    }

    return true;
  }

  // The next frames, and those of each channel: per frame left and right of channel 0, then of channel 1, and so on.
  render(stereo, parts, frames) {
    let runs = !this.quiet();
    for (let i = 0; i < frames; i++) {
      while (this.saved >= this.rate) {
        this.lastLeft = this.nowLeft;
        this.lastRight = this.nowRight;
        for (let c = 0; c < Opl3Chip.channels * 2; c++) this.lastOf[c] = this.nowOf[c];
        this.step(runs);
        this.saved -= this.rate;
      }

      stereo[i * 2] = Math.fround(((this.lastLeft * (this.rate - this.saved) + this.nowLeft * this.saved) / this.rate / 32768));
      stereo[i * 2 + 1] = Math.fround(((this.lastRight * (this.rate - this.saved) + this.nowRight * this.saved) / this.rate / 32768));
      for (let c = 0; parts !== null && c < Opl3Chip.channels * 2; c++) {
        parts[i * Opl3Chip.channels * 2 + c] = (this.lastOf[c] * (this.rate - this.saved)
          + this.nowOf[c] * this.saved) / this.rate / 32768;
      }

      this.saved += Opl3Chip.nativeRate;
    }
  }

  // One sample at the rate of the chip.
  step(runs) {
    let left = 0, right = 0;
    for (let c = 0; c < Opl3Chip.channels * 2; c++) this.nowOf[c] = 0;
    if (runs) {
      for (let c = 0; c < Opl3Chip.channels; c++) {
        if (this.pairOfField[c] === 2) continue;
        let first = Opl3Chip.firstOperator(c), feedback = this.registersField[0xC0 + Opl3Chip.registerOfChannel(c)];
        if (this.stage[first] === Opl3Chip.off && this.stage[first
          + 3] === Opl3Chip.off && (this.pairOfField[c] === 0
          || (this.stage[first + 6] === Opl3Chip.off && this.stage[first + 9] === Opl3Chip.off))) {
          this.out0[first] = 0;
          this.out1[first] = 0;
          continue;
        }

        let value = this.pairOfField[c] === 0 ? this.two(c, first, feedback) : this.four(c, first, feedback);
        this.nowOf[c * 2] = (feedback & 0x10) !== 0 ? value : 0;
        this.nowOf[c * 2 + 1] = (feedback & 0x20) !== 0 ? value : 0;
        left += this.nowOf[c * 2];
        right += this.nowOf[c * 2 + 1];
      }
    }

    this.nowLeft = Math.min(32767, Math.max(-32768, left));
    this.nowRight = Math.min(32767, Math.max(-32768, right));
    this.clock = (this.clock + 1) & 0xFFFF;
    this.tremoloClock = this.tremoloClock === 13439 ? 0 : this.tremoloClock + 1;
    this.tremolo = (this.tremoloClock < 6720 ? this.tremoloClock
      : 13440 - this.tremoloClock) >> ((this.registersField[0xBD] & 0x80) !== 0 ? 8 : 10);
    this.vibratoTick++;
    if (this.vibratoTick < 1024) return;
    this.vibratoTick = 0;
    this.vibratoClock = (this.vibratoClock + 1) & 7;
  }

  two(channel, first, feedback) {
    let shift = (feedback >> 1) & 7, one = this.operate(channel, first, 0, shift);
    return (feedback & 1) === 0 ? this.operate(channel, first + 3, one, 0) : one + this.operate(channel, first + 3, 0, 0);
  }

  four(channel, first, feedback) {
    let shift = (feedback >> 1) & 7, one = this.operate(channel, first, 0, shift);
    let apart = (feedback & 1) !== 0, second = (this.registersField[0xC0 + Opl3Chip.registerOfChannel(channel + 3)] & 1) !== 0;
    if (!second) {
      if (!apart) {
        let chain = this.operate(channel, first + 3, one, 0);
        chain = this.operate(channel, first + 6, chain, 0);
        return this.operate(channel, first + 9, chain, 0);
      }

      let three = this.operate(channel, first + 3, 0, 0);
      three = this.operate(channel, first + 6, three, 0);
      return one + this.operate(channel, first + 9, three, 0);
    }

    if (!apart) {
      let pair = this.operate(channel, first + 3, one, 0), other = this.operate(channel, first + 6, 0, 0);
      return pair + this.operate(channel, first + 9, other, 0);
    }

    let middle = this.operate(channel, first + 3, 0, 0);
    let sum = one + this.operate(channel, first + 6, middle, 0);
    return sum + this.operate(channel, first + 9, 0, 0);
  }

  // One operator: its phase, its envelope, its wave.
  operate(channel, op, modulation, feedback) {
    let at = Opl3Chip.registerOfOperator(op), home = Opl3Chip.registerOfChannel(channel), flags = this.registersField[0x20 + at];
    let number = this.registersField[0xA0 + home] | ((this.registersField[0xB0 + home] & 3) << 8),
      octave = (this.registersField[0xB0 + home] >> 2) & 7;
    let step = number << octave;
    if ((flags & 0x40) !== 0) step += this.vibrato(number) << octave;
    this.phase[op] = (this.phase[op] + Math.trunc(step * Opl3Chip.multipliers[flags & 15] / 2)) & 0xFFFFF;
    let loud = (this.level[op] + this.quietField[op] + ((flags & 0x80) !== 0 ? this.tremolo : 0)) << 3;
    if (!this.envelope(op, (flags & 0x20) !== 0)) {
      this.out0[op] = 0;
      this.out1[op] = 0;
      return 0;
    }

    let turn = modulation;
    if (feedback !== 0) turn += (this.out0[op] + this.out1[op]) >> (9 - feedback);
    let value = Opl3Chip.wave(this.registersField[0xE0 + at] & 7, (this.phase[op] >> 10) + turn, loud);
    this.out1[op] = this.out0[op];
    this.out0[op] = value;
    return value;
  }

  vibrato(number) {
    if ((this.vibratoClock & 3) === 0) return 0;
    let size = (number >> 7) & 7;
    if ((this.registersField[0xBD] & 0x40) === 0) size >>= 1;
    if ((this.vibratoClock & 1) !== 0) size >>= 1;
    return (this.vibratoClock & 4) !== 0 ? -size : size;
  }

  // The next step of the envelope; false when the operator is off.
  envelope(op, held) {
    let now = this.stage[op];
    if (now === Opl3Chip.off) return false;
    if (now === Opl3Chip.holds && held) return true;
    let at = op * 3 + (now === Opl3Chip.attacks ? 0 : now === Opl3Chip.decays ? 1 : 2), shift = this.shifts[at], add = 0;
    if ((this.clock & ((1 << shift) - 1)) === 0) add = this.adds[at] >> Opl3Chip.rateSteps[this.lows[at] + ((this.clock >> shift) & 7)];
    if (now === Opl3Chip.attacks) {
      this.level[op] += (add * ~this.level[op]) >> 3;
      if (this.level[op] > 0) return true;
      this.level[op] = 0;
      this.stage[op] = Opl3Chip.decays;
      return true;
    }

    this.level[op] += add;
    if (now === Opl3Chip.decays) {
      if (this.level[op] < this.hold[op]) return true;
      this.level[op] = this.hold[op];
      this.stage[op] = Opl3Chip.holds;
      return true;
    }

    if (this.level[op] < Opl3Chip.levelOff) return true;
    this.level[op] = Opl3Chip.levelOff;
    this.stage[op] = Opl3Chip.off;
    return false;
  }

  static wave(wave, place, loud) {
    let offset = place & 255, sine = 0;
    let negative = false;
    switch (wave) {
      case 1:
        if ((place & 0x200) !== 0) offset = 0;
        else if ((place & 0x100) !== 0) offset ^= 255;
        sine = Opl3Chip.sines[offset];
        break;
      case 2:
        if ((place & 0x100) !== 0) offset ^= 255;
        sine = Opl3Chip.sines[offset];
        break;
      case 3:
        if ((place & 0x100) !== 0) offset = 0;
        sine = Opl3Chip.sines[offset];
        break;
      case 4:
      case 5:
        if ((place & 0x200) !== 0) offset = 0;
        else {
          // the two halves are mirrored before and after the doubling, so they are one step apart
          if (wave === 4 && (place & 0x80) !== 0) offset ^= 255;
          offset = (offset + offset) & 255;
          if (wave === 5 && (place & 0x80) !== 0) offset ^= 255;
          negative = wave === 4 && (place & 0x100) !== 0;
        }

        sine = Opl3Chip.sines[offset];
        break;
      case 6:
        sine = 0;
        negative = (place & 0x200) !== 0;
        break;
      case 7:
        sine = place & 0x1FF;
        if ((place & 0x200) !== 0) {
          sine ^= 0x1FF;
          negative = true;
        }

        sine <<= 3;
        break;
      default:
        if ((place & 0x100) !== 0) offset ^= 255;
        sine = Opl3Chip.sines[offset];
        negative = (place & 0x200) !== 0;
        break;
    }

    let mix = Math.min(sine + loud, 0x1FFF);
    let value = ((Opl3Chip.powers[mix & 255] + 1024) >> (mix >> 8)) * 2;
    return negative ? ~value : value;
  }

  static get stateWords() { return Opl3Chip.words; }

  save(words) {
    let at = 0;
    for (let i = 0; i < Opl3Chip.registers; i++) words[at++] = this.registersField[i];
    for (let op = 0; op < Opl3Chip.operators; op++) {
      words[at++] = this.phase[op];
      words[at++] = this.level[op];
      words[at++] = this.stage[op];
      words[at++] = this.out0[op];
      words[at++] = this.out1[op];
      words[at++] = this.key[op];
    }

    words[at++] = this.clock;
    words[at++] = this.tremoloClock;
    words[at++] = this.tremolo;
    words[at++] = this.vibratoTick;
    words[at++] = this.vibratoClock;
    words[at++] = this.saved;
    words[at++] = this.lastLeft;
    words[at++] = this.lastRight;
    words[at++] = this.nowLeft;
    words[at++] = this.nowRight;
    for (let c = 0; c < Opl3Chip.channels * 2; c++) {
      words[at++] = this.lastOf[c];
      words[at++] = this.nowOf[c];
    }
  }

  static within(value, low, high) { return value >= low && value <= high; }

  fits(words) {
    if (words.length !== Opl3Chip.stateWords) return false;
    let at = 0;
    for (let i = 0; i < Opl3Chip.registers; i++) {
      if (!Opl3Chip.within(words[at++], 0, 255)) return false;
    }

    for (let op = 0; op < Opl3Chip.operators; op++) {
      let good = Opl3Chip.within(words[at], 0, 0xFFFFF) && Opl3Chip.within(words[at + 1], 0,
        Opl3Chip.levelOff) && Opl3Chip.within(words[at + 2], Opl3Chip.off, Opl3Chip.releases) && Opl3Chip.within(words[at + 3], -32768,
        32767) && Opl3Chip.within(words[at + 4], -32768, 32767) && Opl3Chip.within(words[at + 5], 0, 1);
      if (!good) return false;
      at += Opl3Chip.fields;
    }

    for (let c = 0; c < Opl3Chip.channels * 4; c++) {
      if (!Opl3Chip.within(words[at + Opl3Chip.globals + c], -65536, 65535)) return false;
    }

    return Opl3Chip.within(words[at], 0, 0xFFFF) && Opl3Chip.within(words[at + 1], 0, 13439) && Opl3Chip.within(words[at + 2], 0,
      26) && Opl3Chip.within(words[at + 3], 0, 1023) && Opl3Chip.within(words[at + 4], 0, 7) && Opl3Chip.within(words[at + 5], 0,
      this.rate + Opl3Chip.nativeRate) && Opl3Chip.within(words[at + 6], -32768, 32767) && Opl3Chip.within(words[at + 7], -32768,
      32767) && Opl3Chip.within(words[at + 8], -32768, 32767) && Opl3Chip.within(words[at + 9], -32768, 32767);
  }

  restore(words) {
    if (!this.fits(words)) return false;
    let at = 0;
    for (let i = 0; i < Opl3Chip.registers; i++) this.registersField[i] = (words[at++] & 255);
    for (let op = 0; op < Opl3Chip.operators; op++) {
      this.phase[op] = words[at++];
      this.level[op] = words[at++];
      this.stage[op] = words[at++];
      this.out0[op] = words[at++];
      this.out1[op] = words[at++];
      this.key[op] = words[at++];
    }

    this.clock = words[at++];
    this.tremoloClock = words[at++];
    this.tremolo = words[at++];
    this.vibratoTick = words[at++];
    this.vibratoClock = words[at++];
    this.saved = words[at++];
    this.lastLeft = words[at++];
    this.lastRight = words[at++];
    this.nowLeft = words[at++];
    this.nowRight = words[at++];
    for (let c = 0; c < Opl3Chip.channels * 2; c++) {
      this.lastOf[c] = words[at++];
      this.nowOf[c] = words[at++];
    }

    this.workOutAll();
    return true;
  }
}

// One note of a chip: an own channel, or a pair of channels for four operators.
export class OplVoice {
  chip = null;
  channelField = 0;
  four = false;
  bytes = new Uint8Array(24);
  volume = 64;
  pan = 128;
  block = 0;
  // which pairs of channels have four operators: this voice knows only its own
  pairs = 0;
  sounds = false;

  // A voice on a channel of a chip.
  constructor(chip, channel, fourOperators) {
    needRange(channel >= 0, 'channel');
    needRange(channel <= fourOperators ? 11 : 17, 'channel');
    if (fourOperators && channel % 9 > 2) throw new RangeError('Four operators need channel 0, 1, 2, 9, 10 or 11.');
    this.chip = chip;
    this.channelField = channel;
    this.four = fourOperators;
  }

  static operator(channel) { return (channel >= 9 ? 256 : 0) + Math.trunc(channel % 9 / 3) * 8 + channel % 3; }

  static channel(channel) { return (channel >= 9 ? 256 : 0) + channel % 9; }

  // The level register of an operator for a volume from 0 to 63; a volume of 0 still leaves -48 dB.
  static levelFor(volume, register) {
    if (volume >= 63) return (register & 255);
    let loud = volume > 0 ? volume + 1 : 0;
    return (((register & 0xC0) | (63 - Math.trunc((63 - (register & 63)) * loud / 64))) & 255);
  }

  // The F-number and the block of a pitch, as one number: the block from bit 10.
  static numberFor(hertz) {
    if (!(hertz > 0)) return 0;
    let at = 0;
    let limit = 48.503;
    while (at < 7 && hertz > limit) {
      at++;
      limit *= 2;
    }

    let number = (Math.min(1023, Math.floor(hertz * (1 << (20 - at)) / Opl3Chip.nativeRate + 0.5)) | 0);
    return number | (at << 10);
  }

  // The bits of the pan: 16 is the left, 32 the right.
  static sidesOf(pan) { return (pan <= 170 ? 16 : 0) | (pan >= 85 ? 32 : 0); }

  setPatch(patch) {
    this.bytes = new Uint8Array(24);
    for (let i = 0; i < Math.min(24, patch.bytes.length); i++) this.bytes[i] = patch.bytes[i];
    if (this.four) {
      let bank = this.channelField >= 9 ? 3 : 0;
      this.pairs |= 1 << (bank + this.channelField % 9);
      this.chip.write(0x104, (this.pairs & 255));
    }

    this.writeOperators(this.channelField, 0);
    if (this.four) this.writeOperators(this.channelField + 3, 12);
    this.writeLevels();
    this.writeSides();
  }

  writeOperators(at, from) {
    let register = OplVoice.operator(at);
    for (let op = 0; op < 2; op++) {
      let place = register + op * 3;
      this.chip.write(0x20 + place, this.bytes[from + op]);
      this.chip.write(0x60 + place, this.bytes[from + 4 + op]);
      this.chip.write(0x80 + place, this.bytes[from + 6 + op]);
      this.chip.write(0xE0 + place, this.bytes[from + 8 + op]);
    }
  }

  // Whether an operator is heard itself, and not only through another one.
  heard(op) {
    let one = (this.bytes[10] & 1) !== 0, two = (this.bytes[22] & 1) !== 0;
    if (!this.four) return op === 1 || one;
    return (op === 0 ? one : op === 1 ? two && !one : op === 2 ? one && two : true);
  }

  writeLevels() {
    let loud = Math.min(63, this.volume);
    for (let op = 0; op < (this.four ? 4 : 2); op++) {
      let from = op < 2 ? 0 : 12, register = this.bytes[from + 2 + op % 2];
      this.chip.write(0x40 + OplVoice.operator(op < 2 ? this.channelField : this.channelField + 3) + op % 2 * 3,
        this.heard(op) ? OplVoice.levelFor(loud, register) : (register & 255));
    }
  }

  writeSides() {
    let sides = OplVoice.sidesOf(this.pan);
    this.chip.write(0xC0 + OplVoice.channel(this.channelField), (((this.bytes[10] & 0x0F) | sides) & 255));
    if (this.four) {
      this.chip.write(0xC0 + OplVoice.channel(this.channelField + 3), (((this.bytes[22] & 0x0F) | sides) & 255));
    }
  }

  writePitch(hertz, down) {
    let number = OplVoice.numberFor(hertz);
    this.block = number >> 8;
    this.chip.write(0xA0 + OplVoice.channel(this.channelField), ((number & 255) & 255));
    this.chip.write(0xB0 + OplVoice.channel(this.channelField), ((this.block | (down ? 0x20 : 0)) & 255));
    this.sounds = down;
  }

  noteOn(hertz) {
    if (this.sounds) this.noteOff();
    this.writeLevels();
    this.writePitch(hertz, true);
  }

  setPitch(hertz) { this.writePitch(hertz, this.sounds); }

  noteOff() {
    this.sounds = false;
    this.chip.write(0xB0 + OplVoice.channel(this.channelField), (this.block & 255));
  }

  cut() {
    let before = this.volume;
    this.noteOff();
    this.volume = 0;
    this.writeLevels();
    this.volume = before;
  }

  setVolume(volume) {
    this.volume = Math.min(64, Math.max(0, volume));
    this.writeLevels();
  }

  setPan(pan) {
    this.pan = Math.min(256, Math.max(0, pan));
    this.writeSides();
  }

  static releaseFrames(patch) {
    let longest = 0;
    for (let i = 6; i < patch.bytes.length; i++) {
      if (!(i % 12 === 6 || i % 12 === 7)) continue;
      let rate = patch.bytes[i] & 15;
      if (rate === 0) return Number.MAX_SAFE_INTEGER;
      let shift = rate < 12 ? 12 - rate : 0, add = rate < 12 ? 1 : 1 << (rate - 12);
      longest = Math.max(longest, (Math.trunc(2 * 511 / (add + (add >> 1))) + 8) * (1 << shift));
    }

    return longest;
  }
}
