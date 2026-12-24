// The twin of src/Ample.Tracker/Playing/BuiltIn/BuiltIn.cs,
// src/Ample.Tracker/Playing/BuiltIn/BuiltIn.Echoes.cs,
// src/Ample.Tracker/Playing/BuiltIn/BuiltIn.Chorus.cs,
// src/Ample.Tracker/Playing/BuiltIn/BuiltIn.Shapers.cs,
// src/Ample.Tracker/Playing/BuiltIn/BuiltIn.Reverbs.cs,
// src/Ample.Tracker/Playing/BuiltIn/BuiltIn.Lfo.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/plugins (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// After OpenMPT soundlib/plugins/dmo/Echo.cpp, DigiBoosterEcho.cpp and SymMODEcho.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// After OpenMPT soundlib/plugins/dmo/Chorus.cpp and Flanger.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// After OpenMPT soundlib/plugins/dmo/Compressor.cpp, Distortion.cpp, Gargle.cpp and ParamEq.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// After OpenMPT soundlib/plugins/dmo/WavesReverb.cpp and I3DL2Reverb.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
// After OpenMPT soundlib/plugins/LFOPlugin.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { cos, exp, exp10, exp2, sin } from '../../deterministic-math.mjs';
import { logsLog2, logsPow } from '../foundations/logs.mjs';
import { TrackerPluginK } from '../model/plugin.mjs';
import { dataWordsFloat, dataWordsInt } from './data-words.mjs';

// Which effect a slot plays itself.
export const BuiltInKind = Object.freeze({
  // None: the slot wants a plugin of the machine.
  None: 0,
  Chorus: 1,
  Compressor: 2,
  Distortion: 3,
  Echo: 4,
  Flanger: 5,
  Gargle: 6,
  Reverb: 7,
  Equalizer: 8,
  WavesReverb: 9,
  DigiBoosterEcho: 10,
  SymModEcho: 11,
  Lfo: 12,
  // MIDI in and out: notes that make no sound here.
  Midi: 13,
});

// One built-in effect. All that it remembers is in four lists, so that every effect is saved in the same way.
export class BuiltIn {
  // The number of the parameter, or of the MIDI controller, that a wave moves; -1 is none.
  moves = -1;
  // True when it moves a controller.
  toController = false;
  // The value of the wave at this tick, 0 to 1.
  waveValue = 0;
  static gold = 0.61803401;
  // WavesReverb: four combs of 4096 frames, then two pairs of all-passes of 1024
  static passStart = 16384;
  // I3DL2: 12 lines of the tail (6 left, 6 right), one that is not there, two of the early echoes, two inputs, two that cross over
  static lineMs = Int32Array.of(67, 62, 53, 43, 32, 22, 75, 69, 60, 48, 36, 25, 0, 3, 3, 407, 400, 10, 10);
  static lineMore = Int32Array.of(5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 0, 0, 0, 1, 1, 0, 0);
  static earlyParts = Float64Array.of(1, 1, 0, 0.1078, 0.1768, 0.2727, 0.3953, 0.5386, 0.6899, 0.8306, 0.94, 0.98);
  // k: 31 to 42 hold the taps of the early echoes, in frames; Taps those of the tail
  taps = new Int32Array(19);
  kind = 0;
  // The parameters, 0 to 1.
  knobs = null;
  // The delay lines.
  line = null;
  // Places and counters.
  marks = null;
  // What filters remember.
  memory = null;
  // worked out from the parameters
  k = new Float64Array(48);
  n = new Int32Array(48);
  start = null;
  rate = 0;
  salt = 0;
  old = false;

  tuneChorus() {
    let flanger = this.kind === BuiltInKind.Flanger;
    let depth = flanger ? 3 : 1, shape = flanger ? 1 : 3;
    let samples = this.knobs[6] * (flanger ? 4 : 20) * this.rate / 1000, turn = this.knobs[2] * 10 / this.rate;
    let square = this.knobs[shape] < 0.5;
    this.k[0] = this.knobs[0];
    this.k[1] = (-99 + this.knobs[5] * 198) / 100;
    this.k[2] = this.knobs[depth] * samples * 2048;
    this.k[3] = square ? turn * 2 : sin(turn * Math.PI) * 2;
    this.n[0] = (Math.floor(4096 * (samples + 2) + 0.5) | 0);
    this.n[1] = BuiltIn.whole(this.knobs[4], 4);
    if (this.n[2] !== (square ? 1 : 0) && this.memory.length > 0) {
      this.memory[0] = 0;
      this.memory[1] = square ? 0.5 : 1;
    }

    this.n[2] = square ? 1 : 0;
  }

  startChorus() {
    this.memory[0] = 0;
    this.memory[1] = this.n[2] !== 0 ? 0.5 : 1;
    this.marks[1] = this.n[0];
    this.marks[2] = this.n[0];
  }

  // The frame of the line at a place in 1/4096 of one.
  static placeOf(position, size) {
    let place = position >> 12;
    return place >= size ? place - size : place;
  }

  runChorus(inL, inR, outL, outR, at, frames) {
    let flanger = this.kind === BuiltInKind.Flanger && !this.old;
    let size = flanger ? Math.trunc(this.line.length / 2) : this.line.length, other = flanger ? size : 0, base0 = this.n[0],
      phase = this.n[1], write = this.marks[0], late = this.marks[1], lateR = this.marks[2];
    let wet = this.k[0], back = this.k[1], depth = this.k[2], step = this.k[3], low = this.memory[0], high = this.memory[1];
    for (let i = at; i < at + frames; i++) {
      let l = inL[i], r = inR[i];
      let read = BuiltIn.placeOf((write << 12) + base0, size);
      if (flanger) {
        this.line[write] = Math.fround(BuiltIn.still(this.line[read] * back + l));
        this.line[size + write] = Math.fround(BuiltIn.still(this.line[size + read] * back + r));
      } else this.line[write] = Math.fround(BuiltIn.still(this.line[read] * back + (l + r) * 0.5));

      let waveLow = 0, waveHigh = 0;
      if (this.n[2] !== 0) {
        low += step;
        high += step;
        if (low > 1) low -= 2;
        if (high > 1) high -= 2;
        waveLow = Math.abs(low) * 2 - 1;
        waveHigh = Math.abs(high) * 2 - 1;
      } else {
        low += high * step;
        high -= low * step;
        waveLow = low;
        waveHigh = high;
      }

      if (flanger) {
        // the dry sound waits two frames
        let dryL = this.memory[4], dryR = this.memory[5];
        this.memory[4] = this.memory[2];
        this.memory[5] = this.memory[3];
        this.memory[2] = l;
        this.memory[3] = r;
        l = dryL;
        r = dryR;
      }

      let one = BuiltIn.placeOf((write << 12) + late, size), two = one + 1 === size ? 0 : one + 1;
      let part = (late & 4095) / 4096.0, wetL = Math.fround(this.line[two] - this.line[one]) * part + this.line[one];
      one = BuiltIn.placeOf((write << 12) + lateR, size);
      two = one + 1 === size ? 0 : one + 1;
      part = (lateR & 4095) / 4096.0;
      let wetR = Math.fround(this.line[other + two] - this.line[other + one]) * part + this.line[other + one];
      outL[i] = l + (wetL - l) * wet;
      outR[i] = r + (wetR - r) * wet;
      let swing = ((waveLow * depth) | 0), swingR = (((phase % 2 !== 0 ? waveHigh : waveLow) * depth) | 0);
      late = base0 + (phase < 4 ? swing : -swing);
      lateR = base0 + (phase < 2 ? -swingR : swingR);
      write = write === 0 ? size - 1 : write - 1;
    }

    this.marks[0] = write;
    this.marks[1] = late;
    this.marks[2] = lateR;
    this.memory[0] = low;
    this.memory[1] = high;
  }

  tuneEcho() {
    let back = this.knobs[1];
    this.k[0] = this.knobs[0];
    this.k[1] = back;
    this.k[2] = Math.sqrt(1 - back * back);
    this.n[2] = this.knobs[4] > 0.5 ? 1 : 0;

    // sounds that cross over take the delay of the side they come from
    this.n[0] = (Math.min(this.rate * 2, (1 + this.knobs[2 + this.n[2]] * 1999) * this.rate / 1000) | 0);
    this.n[1] = (Math.min(this.rate * 2, (1 + this.knobs[3 - this.n[2]] * 1999) * this.rate / 1000) | 0);
  }

  runEcho(inL, inR, outL, outR, at, frames) {
    let size = this.rate * 2, write = this.marks[0], cross = this.n[2];
    let wet = this.k[0], back = this.k[1], first = this.k[2];
    for (let i = at; i < at + frames; i++) {
      let left = write - this.n[0], right = write - this.n[1];
      if (left < 0) left += size;
      if (right < 0) right += size;
      let l = inL[i], r = inR[i], lateL = this.line[left * 2 + cross], lateR = this.line[right * 2 + 1 - cross];
      this.line[write * 2] = Math.fround(BuiltIn.still(l * first + lateL * back));
      this.line[write * 2 + 1] = Math.fround(BuiltIn.still(r * first + lateR * back));
      outL[i] = l * (1 - wet) + lateL * wet;
      outR[i] = r * (1 - wet) + lateR * wet;
      write++;
      if (write === size) write = 0;
    }

    this.marks[0] = write;
  }

  static whole(value, most) { return (Math.floor(value * most + 0.5) | 0); }

  tuneDigiBooster() {
    let delay = BuiltIn.whole(this.knobs[0], 255), back = BuiltIn.whole(this.knobs[1], 255), mix = BuiltIn.whole(this.knobs[2], 255),
      cross = BuiltIn.whole(this.knobs[3], 255);
    this.n[0] = Math.min(Math.trunc(this.line.length / 2) - 1, Math.trunc(((delay !== 0 ? delay : 167) * this.rate + 250) / 500));
    this.k[0] = mix / 256.0;
    this.k[1] = (256 - mix) / 256.0;
    this.k[2] = cross * back / 65536.0;
    this.k[3] = cross * (256 - back) / 65536.0;
    this.k[4] = (cross - 256) * back / 65536.0;
    this.k[5] = (cross - 256) * (back - 256) / 65536.0;
  }

  runDigiBooster(inL, inR, outL, outR, at, frames) {
    let size = Math.trunc(this.line.length / 2), write = this.marks[0];
    for (let i = at; i < at + frames; i++) {
      let read = write - this.n[0];
      if (read < 0) read += size;
      let l = inL[i], r = inR[i], lateL = this.line[read * 2], lateR = this.line[read * 2 + 1];
      this.line[write * 2] = Math.fround(BuiltIn.still(l * this.k[5] + r * this.k[3] + lateL * this.k[4] + lateR * this.k[2]));
      this.line[write * 2 + 1] = Math.fround(BuiltIn.still(r * this.k[5] + l * this.k[3] + lateR * this.k[4] + lateL * this.k[2]));
      outL[i] = l * this.k[1] + lateL * this.k[0];
      outR[i] = r * this.k[1] + lateR * this.k[0];
      write++;
      if (write === size) write = 0;
    }

    this.marks[0] = write;
  }

  // The frames of 127 ticks at 32 BPM: the longest echo.
  symTicks() { return 127 * (Math.trunc(this.rate * 5 / 64) + 1) + 1; }

  tuneSymMod() {
    let kind = BuiltIn.whole(this.knobs[0], 127), back = BuiltIn.whole(this.knobs[2], 127);
    if (kind > 4) kind = 0;
    this.n[0] = kind;
    this.n[1] = BuiltIn.whole(this.knobs[1], 127);
    this.k[0] = kind === 3 ? 1 - exp2(-(back + 1.0)) : exp2(-back);
  }

  runSymMod(inL, inR, outL, outR, at, frames) {
    let size = Math.trunc(this.line.length / 2), write = this.marks[0], kind = this.n[0];
    let delay = Math.min(size - 1, Math.max(1, this.n[1] * this.marks[1]));
    let back = this.k[0];
    for (let i = at; i < at + frames; i++) {
      let l = inL[i], r = inR[i];
      if (kind === 0) {
        // an echo that is off keeps what is in its line
        outL[i] = l;
        outR[i] = r;
        continue;
      }

      let read = write - delay;
      if (read < 0) read += size;
      let lateL = this.line[read * 2], lateR = this.line[read * 2 + 1], allL = l + lateL, allR = r + lateR,
        middle = lateL + (l + r) * 0.5;
      this.line[write * 2] = Math.fround(BuiltIn.still((kind === 1 ? allL : kind === 4 ? middle : allR) * back));
      this.line[write * 2 + 1] = Math.fround(BuiltIn.still((kind === 1 ? allR : kind === 4 ? middle : allL) * back));
      outL[i] = allL;
      outR[i] = allR;
      write++;
      if (write === size) write = 0;
    }

    this.marks[0] = write;
  }

  readLfo(data) {
    for (let i = 0; i < 3; i++) this.start[i] = BuiltIn.tidy(BuiltIn.floatAt(data, 8 + i * 4), this.start[i]);
    this.start[4] = Math.min(5, Math.max(0, dataWordsInt(data, 20))) / 32.0;
    let target = dataWordsInt(data, 24);
    this.moves = target >= 0 && target < 0x10000 ? target : -1;
    this.start[3] = data[28] !== 0 ? 1 : 0;
    this.start[5] = data[29] !== 0 ? 1 : 0;
    this.start[6] = data[30] !== 0 ? 1 : 0;
    this.toController = data[31] !== 0;
    this.start[7] = data[32] !== 0 ? 1 : 0;
  }

  tuneLfo() {
    let hertz = 0.25 * exp2(this.knobs[2] * 8) - 0.25;
    if (this.knobs[3] >= 0.5) {
      if (hertz > 0.00045) {
        let log = logsLog2(hertz), whole = Math.floor(log), part = log - whole;
        part = part < 0.20751874963942191 ? 0 : part < 0.5 ? 0.41503749927884382 : part < 0.79248125036057809 ? 0.58496250072115618 : 1;
        hertz = exp2(whole + part) * 0.5;
      } else hertz = 0;
    }

    this.k[0] = hertz;
    this.n[0] = Math.min(5, Math.max(0, BuiltIn.whole(this.knobs[4], 32)));
  }

  startLfo() {
    this.marks[0] = this.salt === 0 ? 1 : this.salt;
    this.memory[1] = this.nextNoise();
    this.memory[2] = this.nextNoise();
  }

  // The next value of the noise becomes the one of now.
  draw() {
    this.memory[1] = this.memory[2];
    this.memory[2] = this.nextNoise();
  }

  nextNoise() {
    let x = (this.marks[0] >>> 0);
    x = (x ^ ((x << 13) >>> 0)) >>> 0;
    x = (x ^ (x >>> 17)) >>> 0;
    x = (x ^ ((x << 5) >>> 0)) >>> 0;
    this.marks[0] = (x | 0);
    return (x | 0) / 2147483648.0;
  }

  // The wave at the start of a tick, which then goes on for its frames. False when it rests.
  moveLfo(frames, tempo) {
    if (this.knobs[6] >= 0.5) return false;
    let phase = this.memory[0], value = 0;
    if (phase >= 1) {
      if (this.knobs[7] >= 0.5) phase = 1;
      else {
        phase -= Math.floor(phase);
        if (this.n[0] >= 4) this.draw();
      }
    }

    switch (this.n[0]) {
      case 1:
        value = 1 - 4 * Math.abs(phase - 0.5);
        break;
      case 2:
        value = 2 * phase - 1;
        break;
      case 3:
        value = phase < 0.5 ? -1 : 1;
        break;
      case 4:
        value = this.memory[1];
        break;
      case 5:
        value = this.memory[1] + (this.memory[2] - this.memory[1]) * phase * phase * phase * (phase * (phase * 6 - 15) + 10);
        break;
      default:
        value = sin(phase * 2 * Math.PI);
        break;
    }

    if (this.knobs[5] >= 0.5) value = -value;
    this.waveValue = Math.min(1.0, Math.max(0.0, value * this.knobs[0] + this.knobs[1]));
    let step = this.k[0] / this.rate;
    if (this.knobs[3] >= 0.5) step *= tempo / 600000.0;
    this.memory[0] = phase + step * frames;
    return true;
  }

  static rounded(value) { return (Math.floor(value + 0.5) | 0); }

  tuneWaves() {
    let d0 = BuiltIn.rounded(this.rate * 0.045), d1 = BuiltIn.rounded(d0 * 1.18920707), d2 = BuiltIn.rounded(d1 * 1.18920707),
      d3 = BuiltIn.rounded(d2 * 1.18920707);
    let d4 = BuiltIn.rounded((d0 + d2) * 0.11546667), d5 = BuiltIn.rounded((d1 + d3) * 0.11546667);
    this.n[0] = d0 - d4;
    this.n[1] = d2 - d4;
    this.n[2] = d1 - d5;
    this.n[3] = d3 - d5;
    this.n[4] = d4;
    this.n[5] = d5;
    let slow = -3000 / (this.rate * (0.001 + this.knobs[2] * 2999.999)), high = slow * (1 / (0.001 + this.knobs[3] * 0.998) - 1), sum = 0;
    this.k[0] = BuiltIn.faded(d4 * slow);
    this.k[1] = BuiltIn.faded(d5 * slow);
    for (let pair = 0; pair < 4; pair++) {
      let one = BuiltIn.faded(this.n[pair] * slow), two = (1 - BuiltIn.faded((this.n[pair] + this.n[4 + Math.trunc(pair / 2)]) * high)) * 0.5,
        three = one * this.k[Math.trunc(pair / 2)];
      let four = three * (((three + 1) * three + 1) * three + 1) + 1;
      this.k[2 + pair * 2] = one * (1 - two);
      this.k[3 + pair * 2] = one * two;
      sum += four * four;
    }

    let gain = BuiltIn.decibels(-96 + this.knobs[0] * 96), mix = exp10((-96 + this.knobs[1] * 96) / 10);
    this.k[10] = Math.sqrt(Math.max(0, 1 - mix)) * gain;
    this.k[11] = Math.sqrt(mix) * (4 / Math.sqrt(sum) * gain);
  }

  runWaves(inL, inR, outL, outR, at, frames) {
    let comb = this.marks[0], pass = this.marks[1];
    for (let i = at; i < at + frames; i++) {
      let l = inL[i], r = inR[i];
      let c0 = ((this.n[0] + comb) & 4095) * 4, c1 = ((this.n[1] + comb) & 4095) * 4 + 1, c2 = ((this.n[2] + comb) & 4095) * 4 + 2,
        c3 = ((this.n[3] + comb) & 4095) * 4 + 3;
      let old0 = this.line[((this.n[0] + comb + 1) & 4095) * 4], old1 = this.line[((this.n[1] + comb + 1) & 4095) * 4 + 1];
      let old2 = this.line[((this.n[2] + comb + 1) & 4095) * 4 + 2], old3 = this.line[((this.n[3] + comb + 1) & 4095) * 4 + 3];
      let a0 = this.line[c0], a1 = this.line[c1], a2 = this.line[c2], a3 = this.line[c3];
      let p = BuiltIn.passStart + pass * 4, q = BuiltIn.passStart + ((this.n[4] + pass) & 1023) * 4,
        s = BuiltIn.passStart + ((this.n[5] + pass) & 1023) * 4;
      let one = a1 * BuiltIn.gold + this.line[q] * this.k[0], two = this.line[q + 1] * this.k[0] - a0 * BuiltIn.gold;
      let three = a3 * BuiltIn.gold + this.line[s + 2] * this.k[1], four = this.line[s + 3] * this.k[1] - a2 * BuiltIn.gold;
      this.line[p] = Math.fround(BuiltIn.still(two * BuiltIn.gold + a0));
      this.line[p + 1] = Math.fround(BuiltIn.still(a1 - one * BuiltIn.gold));
      this.line[p + 2] = Math.fround(BuiltIn.still(four * BuiltIn.gold + a2));
      this.line[p + 3] = Math.fround(BuiltIn.still(a3 - three * BuiltIn.gold));
      this.line[c0] = Math.fround(one);
      this.line[c1] = Math.fround(two);
      this.line[c2] = Math.fround(three);
      this.line[c3] = Math.fround(four);
      outL[i] = l * this.k[10] + one + three;
      outR[i] = r * this.k[10] + two + four;
      let w = comb * 4;
      this.line[w] = Math.fround(BuiltIn.still(one * this.k[2] + old0 * this.k[3] + l * this.k[11]));
      this.line[w + 1] = Math.fround(BuiltIn.still(two * this.k[4] + old1 * this.k[5] + r * this.k[11]));
      this.line[w + 2] = Math.fround(BuiltIn.still(three * this.k[6] + old2 * this.k[7] - r * this.k[11]));
      this.line[w + 3] = Math.fround(BuiltIn.still(four * this.k[8] + old3 * this.k[9] + l * this.k[11]));
      comb = (comb - 1) & 4095;
      pass = (pass - 1) & 1023;
    }

    this.marks[0] = comb;
    this.marks[1] = pass;
  }

  // The frames of all lines at the full rate, and a table of where each begins.
  reverbLength() {
    let all = 0;
    for (let i = 0; i < 19; i++) {
      this.n[i] = all;
      all += Math.trunc(this.rate * BuiltIn.lineMs[i] / 1000) + BuiltIn.lineMore[i] + 1;
    }

    return all;
  }

  // k: 0 to 12 decay, 13 to 25 damping, then room filter, early level, tail left, tail right, diffusion. n: 0 to 18 the start of each
  // line, 19 to 37 its length, 38 and 39 whether there are more lines and the full rate.
  tuneReverb() {
    let quality = BuiltIn.whole(this.knobs[12], 3);
    let full = (quality & 2) !== 0;
    let own = full ? this.rate : Math.trunc(this.rate / 2), room = -10000 + this.knobs[0] * 10000;
    this.n[38] = quality & 1;
    this.n[39] = full ? 1 : 0;
    for (let i = 0; i < 19; i++) {
      this.n[19 + i] = Math.trunc((Math.trunc(own) + 0) * BuiltIn.lineMs[i] / 1000) + BuiltIn.lineMore[i];
    }

    this.k[30] = this.knobs[9] * 0.618034;
    this.k[27] = Math.min(1, exp10((room - 10000 + this.knobs[5] * 11000) / 2000)) * 0.761;
    let high = exp10((-10000 + this.knobs[1] * 10000) / 1000), turn = (20 + this.knobs[11] * 19980) * 2 * Math.PI / own;
    this.k[26] = 0;
    if (high !== 1) {
      let w = Math.min(0.9999, cos(turn)), under = w * high * high * w * 4 + high * 8 - high * high * 4 - high * w * 8;
      this.k[26] = Math.min(1.0, Math.max(0.0, (w * high * 2 - 2 + Math.sqrt(Math.max(0, under))) / (high * 2 - 2)));
    }

    this.tapReverb(own);
    let left = 1, right = 1, sumLeft = 0, sumRight = 0;
    for (let step = 0; step < 6; step++) {
      let at = 5 - step;
      if ((step === 2 || step === 3) && this.n[38] === 0) continue;
      if (step === 4) {
        this.decay(12, own, turn);
        left *= this.k[12] * this.k[12];
        right *= this.k[12] * this.k[12];
      }

      left *= this.decay(at, own, turn);
      right *= this.decay(at + 6, own, turn);
      let part = step === 0 ? 0.0225 : step === 1 ? 0.04 : step === 2 ? 0.1225 : 0.1444;
      sumLeft += (step === 4 ? right : left) * part;
      sumRight += (step === 4 ? left : right) * part;
    }

    let level = Math.min(1, exp10((room - 10000 + this.knobs[7] * 12000) / 2000)), rest = Math.max(0, 1 - (left + right) * 0.5);
    this.k[28] = level * Math.sqrt(rest / sumLeft);
    this.k[29] = level * Math.sqrt(rest / sumRight);
  }

  tapReverb(own) {
    let first = this.knobs[6] * 0.3, tail = Math.max(this.knobs[8] * 0.1, 0.005), dense = Math.min((this.knobs[10] + 0.1) * 0.9091, 1);
    for (let i = 0; i < 12; i++) {
      this.k[31 + i] = Math.floor((tail * BuiltIn.earlyParts[i] + first + (i === 0 ? 0.007 : 0)) * own);
    }
    let far = 1, less = 1;
    for (let i = 0; i < 6; i++) {
      far *= less;
      less *= 0.93;
      this.taps[i] = ((dense * 0.067 * own * far) | 0);
      this.taps[i + 6] = ((dense * 0.075 * own * far) | 0);
    }

    this.taps[12] = ((0.01 * own) | 0);
    this.taps[13] = ((0.00325 * own) | 0);
    this.taps[14] = ((0.00353 * own) | 0);
    this.taps[17] = this.n[36] - 1;
    this.taps[18] = this.n[37] - 1;
  }

  // The decay and the damping of a line; gives the energy that comes through it.
  decay(line, own, turn) {
    let ratio = 0.1 + this.knobs[4] * 1.9, edge = ratio > 1 ? Math.PI : turn;
    let one = BuiltIn.decibels(this.taps[line] / own * -60 / (0.1 + this.knobs[3] * 19.9)), two = 0;
    let a = (logsPow(one, 2 - 2 / ratio) - 1) / (1 - cos(edge));
    if (a !== 0 && Number.isFinite(a)) {
      let b = -2 * a - 2, under = b * b - a * a * 4, root = under > 0 ? Math.sqrt(under) : 0;
      two = (root - b) / (a + a);
      if (Math.abs(two) > 1) two = (-b - root) / (a + a);
      if (!Number.isFinite(two)) two = 0;
    }

    this.k[line] = one;
    this.k[13 + line] = two;
    let energy = one * one, spread = this.k[30] * this.k[30];
    return spread + energy / (1 - spread * energy) * (1 - spread) * (1 - spread);
  }

  at(line, tap) {
    let place = (this.marks[line] + tap) % Math.max(1, this.n[19 + line]);
    return this.line[this.n[line] + place];
  }

  put(line, value) { this.line[this.n[line] + this.marks[line]] = Math.fround(BuiltIn.still(value)); }

  // One line of the tail: it decays, loses its highs and spreads the sound.
  pass(line, value) {
    let late = this.at(line, this.taps[line]);
    late += (this.memory[line] - late) * this.k[13 + line];
    this.memory[line] = BuiltIn.still(late);
    let result = late * this.k[line] + value * this.k[30];
    this.put(line, value - result * this.k[30]);
    return result;
  }

  // Memory: 0 to 11 the damping of the lines, 12 and 13 that of the room, 14 and 15 what goes round, 16 and 17 the last result, 18 and 19
  // the one before, 20 and 21 the input that waits at half the rate, 22 and 23 the damping of the lines that cross over. Marks[20] is 1
  // between two frames at half the rate.
  runReverb(inL, inR, outL, outR, at, frames) {
    for (let i = at; i < at + frames; i++) {
      let l = inL[i], r = inR[i];
      if (this.n[39] !== 0) {
        this.stepReverb(l, r);
        outL[i] = this.memory[16];
        outR[i] = this.memory[17];
        continue;
      }

      if (this.marks[20] === 0) {
        this.memory[20] = l;
        this.memory[21] = r;
        this.marks[20] = 1;
        outL[i] = (this.memory[18] + this.memory[16]) * 0.5;
        outR[i] = (this.memory[19] + this.memory[17]) * 0.5;
        continue;
      }

      this.marks[20] = 0;
      outL[i] = this.memory[16];
      outR[i] = this.memory[17];
      this.stepReverb((this.memory[20] + l) * 0.5, (this.memory[21] + r) * 0.5);
    }
  }

  stepReverb(inL, inR) {
    let left = (this.memory[12] - inL) * this.k[26] + inL, right = (this.memory[13] - inR) * this.k[26] + inR;
    this.memory[12] = BuiltIn.still(left);
    this.memory[13] = BuiltIn.still(right);
    this.put(15, left);
    this.put(16, right);
    let early = this.at(15, (this.k[33] | 0)) * 0.68 - this.at(15, (this.k[35] | 0)) * 0.5 - this.at(15,
      (this.k[37] | 0)) * 0.62 - this.at(15, (this.k[39] | 0)) * 0.5 - this.at(15, (this.k[41] | 0)) * 0.62;
    let other = this.at(16, (this.k[34] | 0)) * 0.707 - this.at(16, (this.k[36] | 0)) * 0.6 - this.at(16,
      (this.k[38] | 0)) * 0.5 - this.at(16, (this.k[40] | 0)) * 0.6 - this.at(16, (this.k[42] | 0)) * 0.5;
    if (this.n[38] !== 0) {
      let was = early;
      early = this.at(13, this.taps[13]) + was * 0.618034;
      this.put(13, was - early * 0.618034);
      was = other;
      other = this.at(14, this.taps[14]) + was * 0.618034;
      this.put(14, was - other * 0.618034);
    }

    let roundL = this.at(15, (this.k[31] | 0)) + this.memory[14], roundR = this.at(16, (this.k[32] | 0)) + this.memory[15], sumL = 0,
      sumR = 0;
    let goL = (roundR - roundL) * 0.707, goR = (roundL + roundR) * -0.707;
    for (let step = 0; step < 6; step++) {
      let line = 5 - step;
      if ((step === 2 || step === 3) && this.n[38] === 0) continue;
      if (step === 4) {
        let lateL = this.at(17, this.taps[17]) * this.k[12], lateR = this.at(18, this.taps[18]) * this.k[12];
        this.put(17, goL);
        this.put(18, goR);
        goL = BuiltIn.still((this.memory[22] - lateL) * this.k[25] + lateL);
        goR = BuiltIn.still((this.memory[23] - lateR) * this.k[25] + lateR);
        this.memory[22] = goL;
        this.memory[23] = goR;
      }

      goL = this.pass(line, goL);
      goR = this.pass(line + 6, goR);
      let part = step === 0 ? -0.15 : step === 1 ? -0.2 : step === 2 ? 0.35 : step === 4 ? 0.38 : -0.38;
      sumL += (step === 4 ? goR : goL) * part;
      sumR += (step === 4 ? goL : goR) * part;
    }

    this.memory[14] = BuiltIn.still(goL);
    this.memory[15] = BuiltIn.still(goR);
    this.memory[18] = this.memory[16];
    this.memory[19] = this.memory[17];
    this.memory[16] = early * this.k[27] + sumL * this.k[28];
    this.memory[17] = other * this.k[27] + sumR * this.k[29];
    for (let i = 0; i < 19; i++) {
      if (this.n[19 + i] > 0) this.marks[i] = this.marks[i] === 0 ? this.n[19 + i] - 1 : this.marks[i] - 1;
    }
  }

  tuneCompressor() {
    let each = this.rate / 1000.0;
    this.k[0] = BuiltIn.decibels(-60 + this.knobs[0] * 120);
    this.k[1] = exp10(-1 / ((0.01 + this.knobs[1] * 499.99) * each));
    this.k[2] = exp10(-1 / ((50 + this.knobs[2] * 2950) * each));
    this.k[3] = Math.min(1, ((-60 + this.knobs[3] * 60) * 0.16609640474436813 + 32) / 32);
    this.k[4] = 1 - 1 / (1 + this.knobs[4] * 99);
    this.n[0] = ((this.knobs[5] * 4 * each + 2) | 0);
  }

  runCompressor(inL, inR, outL, outR, at, frames) {
    let size = Math.trunc(this.line.length / 2), write = this.marks[0], ahead = Math.trunc((this.n[0] + size - 1) / 4096);
    let peak = this.memory[0], floor = this.k[3];
    for (let i = at; i < at + frames; i++) {
      let l = inL[i], r = inR[i];
      this.line[write * 2] = Math.fround(l);
      this.line[write * 2 + 1] = Math.fround(r);
      let loud = Math.abs(BuiltIn.logGain((Math.abs(l) + Math.abs(r)) * 536870912.0, 31, 5)) / 2147483648.0;
      peak = loud + (peak - loud) * (peak <= loud ? this.k[1] : this.k[2]);
      let gain = Math.min(0.9999999, Math.max(0.0, (floor - Math.max(peak, floor)) * this.k[4] + 0.9999999));
      let read = (ahead + write) % size;
      let all = BuiltIn.powerOf(gain) * this.k[0];
      outL[i] = this.line[read * 2] * all;
      outR[i] = this.line[read * 2 + 1] * all;
      write = write === 0 ? size - 1 : write - 1;
    }

    this.marks[0] = write;
    this.memory[0] = peak;
  }

  // The way back from the logarithm: 0 to 1 becomes 2 to the power of 32 times that less 32, in straight pieces.
  static powerOf(gain) {
    let all = Math.floor(gain * 2147483648.0), size = all % 67108864 * 32;
    let exponent = (Math.floor(all / 67108864) | 0);
    if (exponent !== 0) {
      size += 2147483648.0;
      exponent--;
    }

    return Math.floor(size / (1 * 2 ** (31 - exponent))) / 2147483648.0;
  }

  tuneDistortion() {
    let b = Math.sqrt((2 * cos(this.turnOf(this.knobs[2])) + 3) / 5);
    this.k[0] = Math.sqrt(1 - b * b);
    this.k[1] = b;
    let edge = ((2 + this.knobs[1] * 29) | 0), width = 0;
    while (edge >> width !== 0) width++;
    this.n[0] = edge;
    this.n[1] = width;
    let middle = -cos(this.turnOf(this.knobs[3])), half = this.turnOf(this.knobs[4]) / 2;
    let sine = sin(half), cosine = cos(half), narrow = (cosine - sine) / (cosine + sine);

    // what makes every edge as loud, rounded to hundredths; that of 9 stands out in OpenMPT, and so it does here
    let even = edge === 9 ? 1.76 : Math.floor(((1 << width) - 1) * 100.0 / edge + 0.5) / 100;
    this.k[2] = BuiltIn.decibels(-60 + this.knobs[0] * 60) * Math.sqrt(1 - middle * middle) * Math.sqrt(1 - narrow * narrow) * even;
    this.k[3] = middle * (1 + narrow);
    this.k[4] = narrow;
  }

  // A frequency of the distortion as an angle per frame, at most half a turn.
  turnOf(knob) { return 2 * Math.PI * Math.min(0.5, (100 + knob * 7900) / this.rate); }

  runDistortion(inL, inR, outL, outR, at, frames) {
    for (let side = 0; side < 2; side++) {
      let from = side === 0 ? inL : inR, to = side === 0 ? outL : outR;
      let before = this.memory[side * 3], one = this.memory[side * 3 + 1], two = this.memory[side * 3 + 2];
      for (let i = at; i < at + frames; i++) {
        before = BuiltIn.still(from[i] * this.k[0] + before * this.k[1]);
        let y = BuiltIn.logGain(before * 1073741824.0, this.n[0],
          this.n[1]) / 1073741824.0 * this.k[2] - one * this.k[3] - two * this.k[4];
        two = one;
        one = BuiltIn.still(y);
        to[i] = y;
      }

      this.memory[side * 3] = before;
      this.memory[side * 3 + 1] = one;
      this.memory[side * 3 + 2] = two;
    }
  }

  tuneGargle() {
    this.n[0] = Math.max(2, Math.trunc(this.rate / (BuiltIn.whole(this.knobs[0], 999) + 1)));
    this.n[1] = this.knobs[1] < 0.5 ? 1 : 0;
    if (this.marks.length > 0 && this.marks[0] >= this.n[0]) this.marks[0] = 0;
  }

  runGargle(inL, inR, outL, outR, at, frames) {
    let count = this.marks[0], period = this.n[0], half = Math.trunc(period / 2);
    for (let i = at; i < at + frames; i++) {
      let gain = this.n[1] !== 0 ? (count < half ? count : period - count) / half : count < half ? 1 : 0;
      outL[i] = inL[i] * gain;
      outR[i] = inR[i] * gain;
      count++;
      if (count >= period) count = 0;
    }

    this.marks[0] = count;
  }

  tuneEqualizer() {
    let hertz = Math.min(80 + this.knobs[0] * 15920, Math.max(80, this.rate / 3.0)), a = exp10((this.knobs[2] - 0.5) * 30 / 40);
    let turn = 2 * Math.PI * hertz / this.rate, sine = sin(turn), cosine = cos(turn);
    let wide = (1 + this.knobs[1] * 35) * 0.028881132523331052 * turn / sine;
    let alpha = sine * (exp(wide) - exp(-wide)) / 2, all = 1 + alpha / a;
    this.k[0] = (1 + alpha * a) / all;
    this.k[1] = -2 * cosine / all;
    this.k[2] = (1 - alpha * a) / all;
    this.k[3] = (1 - alpha / a) / all;
    this.n[0] = this.knobs[2] === 0.5 ? 1 : 0;
  }

  runEqualizer(inL, inR, outL, outR, at, frames) {
    for (let side = 0; side < 2; side++) {
      let from = side === 0 ? inL : inR, to = side === 0 ? outL : outR;
      let m = side * 4;
      for (let i = at; i < at + frames; i++) {
        let x = from[i], y = x;
        if (this.n[0] === 0) {
          y = BuiltIn.still(this.k[0] * x + this.k[1] * this.memory[m]
            + this.k[2] * this.memory[m + 1] - this.k[1] * this.memory[m + 2] - this.k[3] * this.memory[m + 3]);
          this.memory[m + 1] = this.memory[m];
          this.memory[m] = x;
          this.memory[m + 3] = this.memory[m + 2];
          this.memory[m + 2] = y;
        }

        to[i] = y;
      }
    }
  }

  constructor(kind, plugin, rate, salt) {
    this.kind = kind;
    this.rate = rate;
    this.salt = salt;
    this.old = kind === BuiltInKind.Flanger && plugin.library === TrackerPluginK.OldFlanger;
    this.start = BuiltIn.defaults(kind);
    this.readData(plugin.data.slice());
    this.knobs = new Float64Array(this.start.length);
    this.line = new Float32Array(this.lineLength());
    this.marks = new Int32Array(this.markCount());
    this.memory = new Float64Array(this.memoryCount());
    this.reset();
  }

  // The effect that a slot names.
  static kindOf(plugin) {
    if (plugin.magic === TrackerPluginK.Dmo) {
      return (plugin.id === 0xEFE6629C ? BuiltInKind.Chorus : plugin.id === 0xEF011F79
        ? BuiltInKind.Compressor : plugin.id === 0xEF114C90 ? BuiltInKind.Distortion
        : plugin.id === 0xEF3E932C ? BuiltInKind.Echo : plugin.id === 0xEFCA3D92
        ? BuiltInKind.Flanger : plugin.id === 0xDAFD8210 ? BuiltInKind.Gargle
        : plugin.id === 0xEF985E71 ? BuiltInKind.Reverb : plugin.id === 0x120CED89
        ? BuiltInKind.Equalizer : plugin.id === 0x87FC0268 ? BuiltInKind.WavesReverb : BuiltInKind.None);
    }

    // the numbers of "DBM0", "SymM", "OMPT", "Echo", "LFO " and of 'VstP' 'MMID'
    if (plugin.magic === 0x304D4244 && plugin.id === 0x6F686345) return BuiltInKind.DigiBoosterEcho;
    if (plugin.magic === 0x4D6D7953 && plugin.id === 0x6F686345) return BuiltInKind.SymModEcho;
    if (plugin.magic === 0x54504D4F && plugin.id === 0x204F464C) return BuiltInKind.Lfo;
    return plugin.magic === TrackerPluginK.Vst2 && plugin.id === 0x4D4D4944 ? BuiltInKind.Midi : BuiltInKind.None;
  }

  static defaults(kind) {
    switch (kind) {
      case BuiltInKind.Chorus:
        return Float64Array.of(0.5, 0.1, 0.11, 1, 0.75, 124.0 / 198, 0.8);
      case BuiltInKind.Compressor:
        return Float64Array.of(0.5, 0.02, 150.0 / 2950, 2.0 / 3, 0.02, 1);
      case BuiltInKind.Distortion:
        return Float64Array.of(0.7, 0.15, 1, 0.291, 0.291);
      case BuiltInKind.Echo:
        return Float64Array.of(0.5, 0.5, 499.0 / 1999, 499.0 / 1999, 0);
      case BuiltInKind.Flanger:
        return Float64Array.of(0.5, 1, 0.025, 1, 0.5, 49.0 / 198, 0.5);
      case BuiltInKind.Gargle:
        return Float64Array.of(0.02, 0);
      case BuiltInKind.Reverb:
        return Float64Array.of(0.9, 0.99, 0, 0.07, 0.3842105, 0.672545433, 0.233333333, 0.85, 0.11, 1, 1, 4980.0 / 19980, 2.0 / 3);
      case BuiltInKind.Equalizer:
        return Float64Array.of(7920.0 / 15920, 0.314286, 0.5);
      case BuiltInKind.WavesReverb:
        return Float64Array.of(1, 1, 1.0 / 3, 0);
      case BuiltInKind.DigiBoosterEcho:
        return Float64Array.of(80.0 / 255, 150.0 / 255, 80.0 / 255, 1);
      case BuiltInKind.SymModEcho:
        return Float64Array.of(0, 4.0 / 127, 1.0 / 127);
      case BuiltInKind.Lfo:
        return Float64Array.of(0.5, 0.5, 0.290241, 0, 0, 0, 0, 0, 0);
      default:
        return Float64Array.of();
    }
  }

  // The parameters from the data of the slot: floats after a zero, or a piece of the effect itself.
  readData(data) {
    if (data.length < 4) return;
    let tag = dataWordsInt(data, 0);
    if (tag === 0) {
      for (let i = 0; i < this.start.length && i * 4 + 8 <= data.length; i++) this.start[i] = BuiltIn.tidy(BuiltIn.floatAt(data,
        i * 4 + 4), this.start[i]);
      return;
    }

    // the piece itself, without a word before it: "Echo" or "LFO " (RestoreAllParameters in DigiBoosterEcho.cpp and SymMODEcho.cpp, LFOPlugin::SetChunk
    // of OpenMPT). An echo is read only when it is whole.
    if (tag === 0x6F686345) {
      if ((this.kind !== BuiltInKind.DigiBoosterEcho && this.kind !== BuiltInKind.SymModEcho) || data.length !== this.start.length + 4) return;
      let most = this.kind === BuiltInKind.DigiBoosterEcho ? 255 : 127;
      for (let i = 0; i < this.start.length; i++) this.start[i] = Math.min(1, data[i + 4] / most);
    } else if (tag === 0x204F464C && this.kind === BuiltInKind.Lfo && data.length >= 33 && dataWordsInt(data, 4) === 0) this.readLfo(data);
  }

  static floatAt(data, at) { return dataWordsFloat(data, at); }

  static tidy(value, otherwise) { return value >= 0 && value <= 1 ? value : value > 1 && value < 1e30 ? 1 : value < 0 ? 0 : otherwise; }

  // As at the start of the song.
  reset() {
    for (let i = 0; i < this.knobs.length; i++) this.knobs[i] = this.start[i];
    this.line.fill(0);
    this.marks.fill(0);
    this.memory.fill(0);
    this.tune();
    if (this.kind === BuiltInKind.Chorus || this.kind === BuiltInKind.Flanger) this.startChorus();
    else if (this.kind === BuiltInKind.Lfo) this.startLfo();
  }

  get(parameter) { return parameter >= 0 && parameter < this.knobs.length ? this.knobs[parameter] : 0; }

  set(parameter, value) {
    if (parameter < 0 || parameter >= this.knobs.length) return;
    this.knobs[parameter] = Math.min(1.0, Math.max(0.0, value));
    if (this.kind === BuiltInKind.Lfo && parameter === 8) {
      if (this.knobs[8] === 0) this.draw();
      this.memory[0] = this.knobs[8];
    }

    let before = this.n[39];
    this.tune();
    if (this.kind !== BuiltInKind.Reverb || this.n[39] === before) return;

    // at another rate the reverb starts again
    this.line.fill(0);
    this.marks.fill(0);
    this.memory.fill(0);
  }

  // Whether the parameters of a saved state are parameters.
  hasGoodKnobs() {
    for (let i = 0; i < this.knobs.length; i++) {
      if (this.knobs[i] < 0 || this.knobs[i] > 1) return false;
    }

    return true;
  }

  // Whether the places of a saved state lie in the delay lines.
  hasGoodMarks() {
    let half = Math.trunc(this.line.length / 2);
    switch (this.kind) {
      case BuiltInKind.Chorus:
        return BuiltIn.isPlace(this.marks[0], this.line.length) && this.hasGoodWave(this.line.length);
      case BuiltInKind.Flanger:
        return BuiltIn.isPlace(this.marks[0], half) && this.hasGoodWave(half);
      case BuiltInKind.Compressor:
      case BuiltInKind.Echo:
      case BuiltInKind.DigiBoosterEcho:
        return BuiltIn.isPlace(this.marks[0], half);
      case BuiltInKind.SymModEcho:
        return BuiltIn.isPlace(this.marks[0], half) && this.marks[1] >= 0;
      case BuiltInKind.Gargle:
        return BuiltIn.isPlace(this.marks[0], this.n[0]);
      case BuiltInKind.WavesReverb:
        return BuiltIn.isPlace(this.marks[0], 4096) && BuiltIn.isPlace(this.marks[1], 1024);
      case BuiltInKind.Reverb:
        for (let i = 0; i < 19; i++) {
          if (!BuiltIn.isPlace(this.marks[i], Math.max(1, this.n[19 + i]))) return false;
        }

        return true;
      default:
        return true;
    }
  }

  static isPlace(mark, size) { return mark >= 0 && mark < size; }

  hasGoodWave(size) { return BuiltIn.isPlace(this.marks[1] >> 12, size) && BuiltIn.isPlace(this.marks[2] >> 12,
    size) && Math.abs(this.memory[0]) <= 1.1 && Math.abs(this.memory[1]) <= 1.1; }

  lineLength() { return (this.kind === BuiltInKind.Chorus ? Math.trunc(this.rate / 10)
    + 8 : this.kind === BuiltInKind.Flanger ? (Math.trunc(this.rate / 10)
    + 8) * 2 : this.kind === BuiltInKind.Compressor ? Math.trunc(this.rate / 5) * 2
    : this.kind === BuiltInKind.Echo ? this.rate * 4 : this.kind === BuiltInKind.Reverb
    ? this.reverbLength() : this.kind === BuiltInKind.WavesReverb
    ? 4096 * 4 + 1024 * 4 : this.kind === BuiltInKind.DigiBoosterEcho
    ? ((this.rate >> 1) + (this.rate >> 6)) * 2 : this.kind === BuiltInKind.SymModEcho ? this.symTicks() * 2 : 0); }

  markCount() { return (this.kind === BuiltInKind.Reverb ? 24
    : this.kind === BuiltInKind.Lfo ? 4 : this.kind === BuiltInKind.None ? 0 : this.kind === BuiltInKind.Midi ? 0 : 4); }

  memoryCount() { return (this.kind === BuiltInKind.Chorus ? 2
    : this.kind === BuiltInKind.Flanger ? 8 : this.kind === BuiltInKind.Compressor
    ? 1 : this.kind === BuiltInKind.Distortion ? 6 : this.kind === BuiltInKind.Reverb
    ? 24 : this.kind === BuiltInKind.Equalizer ? 8 : this.kind === BuiltInKind.Lfo ? 3 : 0); }

  // Works the parameters out; also after a state was put back.
  tune() {
    switch (this.kind) {
      case BuiltInKind.Chorus:
      case BuiltInKind.Flanger:
        this.tuneChorus();
        break;
      case BuiltInKind.Compressor:
        this.tuneCompressor();
        break;
      case BuiltInKind.Distortion:
        this.tuneDistortion();
        break;
      case BuiltInKind.Echo:
        this.tuneEcho();
        break;
      case BuiltInKind.Gargle:
        this.tuneGargle();
        break;
      case BuiltInKind.Reverb:
        this.tuneReverb();
        break;
      case BuiltInKind.Equalizer:
        this.tuneEqualizer();
        break;
      case BuiltInKind.WavesReverb:
        this.tuneWaves();
        break;
      case BuiltInKind.DigiBoosterEcho:
        this.tuneDigiBooster();
        break;
      case BuiltInKind.SymModEcho:
        this.tuneSymMod();
        break;
      case BuiltInKind.Lfo:
        this.tuneLfo();
        break;
    }
  }

  // Makes frames from inL and inR into outL and outR, from a place on.
  run(inL, inR, outL, outR, at, frames) {
    switch (this.kind) {
      case BuiltInKind.Chorus:
      case BuiltInKind.Flanger:
        this.runChorus(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.Compressor:
        this.runCompressor(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.Distortion:
        this.runDistortion(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.Echo:
        this.runEcho(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.Gargle:
        this.runGargle(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.Reverb:
        this.runReverb(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.Equalizer:
        this.runEqualizer(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.WavesReverb:
        this.runWaves(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.DigiBoosterEcho:
        this.runDigiBooster(inL, inR, outL, outR, at, frames);
        break;
      case BuiltInKind.SymModEcho:
        this.runSymMod(inL, inR, outL, outR, at, frames);
        break;
      default:
        for (let i = at; i < at + frames; i++) {
          outL[i] = 0;
          outR[i] = 0;
        }

        break;
    }
  }

  // The sound that is too soft to matter becomes nothing, so that a line falls silent.
  static still(value) { return Math.abs(value) < 1e-24 ? 0 : value; }

  // 10 to the power of a number of decibels.
  static decibels(value) { return exp10(value / 20); }

  // 10 to a power that can lie far below every number: then it is nothing.
  static faded(power) { return power < -300 ? 0 : exp10(power); }

  // The logarithm that the compressor and the distortion bend a sound with: a whole number whose high bits are the exponent.
  static logGain(value, steps, width) {
    let size = Math.floor(Math.abs(value));
    if (size === 0) return 0;
    let left = steps;
    if (size > 2147483647.0) size = 2147483648.0;
    while (left > 0 && size < 2147483648.0) {
      size *= 2;
      left--;
    }

    if (size >= 2147483648.0) {
      size -= 2147483648.0;
      left++;
    }

    let result = left * (1 * 2 ** (31 - width)) + Math.floor(size / (1 << width));

    // a sound past the range counts as one below it, on both sides
    return value < 0 || value > 2147483648.0 ? -result - 1 : result;
  }
}
