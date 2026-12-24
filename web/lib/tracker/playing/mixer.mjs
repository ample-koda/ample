// The twin of src/Ample.Tracker/Playing/Mixer.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Sndmix.cpp and Fastmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { V, W } from './layout.g.mjs';
import { levelsOfOpl } from './levels.mjs';
import { OplBank } from './opl-bank.mjs';
import { TrackerControl } from './options.mjs';
import { Rests } from './rests.mjs';
import { VoiceReader } from './voice-reader.mjs';

// Adds the voices of a piece of a tick together: into the sum, into the slots of the plugins and into the lanes. The sum never depends on
// the lanes.
export class Mixer {
  // The longest piece.
  static mostFrames = VoiceReader.mostFrames;
  // The lanes.
  static lanes = 8;
  // All voices, without those that go through a plugin.
  sumL = new Float64Array(Mixer.mostFrames);
  sumR = new Float64Array(Mixer.mostFrames);
  // The voices of each lane, left and right.
  laneL = new Array(Mixer.lanes).fill(null);
  laneR = new Array(Mixer.lanes).fill(null);
  // 1 for each lane that has a voice in this piece.
  laneUsed = new Uint8Array(Mixer.lanes);
  // The highest level of each channel of the module.
  peaks = null;
  // Where the piece starts in the slots of the plugins.
  busAt = 0;
  engine = null;
  score = null;
  reader = null;
  rack = null;
  controls = null;
  vi = null;
  vd = null;
  glide = 0;
  // the factor of a channel over the piece: its mute and its curve from outside
  factor = new Float64Array(Mixer.mostFrames);
  curve = new Float32Array(Mixer.mostFrames);
  pans = new Float32Array(Mixer.mostFrames);
  shaped = false;
  turned = false;
  // a voice as it was before it moved on, and the two gains that a pan from outside gave
  keptWhole = new Int32Array(V.Size);
  keptParts = new Float64Array(W.Size);
  movedL = 0;
  movedR = 0;
  fm = null;
  parts = null;

  constructor(engine) {
    this.engine = engine;
    this.score = engine.score;
    this.rack = engine.plugins;
    this.controls = engine.controls;
    this.vi = engine.vi;
    this.vd = engine.vd;
    this.reader = new VoiceReader(engine);
    this.glide = Math.max(1, Math.trunc(this.score.rate / 100));
    this.peaks = new Float64Array(this.score.channels);
    for (let i = 0; i < Mixer.lanes; i++) {
      this.laneL[i] = new Float64Array(Mixer.mostFrames);
      this.laneR[i] = new Float64Array(Mixer.mostFrames);
    }

    this.fm = new Float32Array(engine.opl === null ? 0 : Mixer.mostFrames * 2);
    this.parts = new Float64Array(engine.opl === null ? 0 : Mixer.mostFrames * OplBank.channels * 2);
  }

  // Mutes a channel or lets it sound again, from the next frame on.
  setMute(c, muted) {
    let v = c * V.Size, now = muted ? 1 : 0;
    if (this.vi[v + V.Muted] === now) return;
    this.vi[v + V.Muted] = now;
    this.vi[v + V.MuteLeft] = this.glide - this.vi[v + V.MuteLeft];
  }

  // The lane of a channel and a sound, both from 1, or 0.
  laneOf(from, sound) {
    let number = sound - 1, channel = from - 1, lane = 0;
    let options = this.score.options;
    if (number >= 0 && number < options.laneOfInstrument.length) lane = options.laneOfInstrument[number];
    if (lane === 0 && channel >= 0 && channel < options.laneOfChannel.length) lane = options.laneOfChannel[channel];
    return lane;
  }

  // Works out what a channel from 1 does to its voices over the piece.
  shape(channel, frames) {
    this.shaped = false;
    this.turned = false;
    if (channel === 0) return;
    let v = (channel - 1) * V.Size, muted = this.vi[v + V.Muted], left = this.vi[v + V.MuteLeft];
    if (muted !== 0 || left > 0) {
      this.shaped = true;
      for (let i = 0; i < frames; i++) {
        let still = Math.max(0, left - 1 - i);
        this.factor[i] = (muted !== 0 ? still : this.glide - still) / this.glide;
      }
    }

    if (this.controls === null) return;
    if (this.controls.has(channel, TrackerControl.Gain)) {
      this.controls.fill(channel, TrackerControl.Gain, this.engine.frame, this.curve.subarray(0, frames));
      for (let i = 0; i < frames; i++) {
        let gain = Math.min(8.0, Math.max(0.0, this.curve[i]));
        this.factor[i] = this.shaped ? this.factor[i] * gain : gain;
      }

      this.shaped = true;
    }

    if (!this.controls.has(channel, TrackerControl.Pan)) return;
    this.controls.fill(channel, TrackerControl.Pan, this.engine.frame, this.pans.subarray(0, frames));
    this.turned = true;
  }

  // Makes a piece of at most MostFrames frames inside a tick. A quiet piece only moves what has to move: the voices, the filters, the
  // chips.
  mix(frames, lanes, quiet) {
    this.sumL.fill(0, 0, frames);
    this.sumR.fill(0, 0, frames);
    for (let i = 0; lanes && i < Mixer.lanes; i++) {
      this.laneUsed[i] = 0;
      this.laneL[i].fill(0, 0, frames);
      this.laneR[i].fill(0, 0, frames);
    }

    for (let c = 0; c < this.score.voices; c++) {
      let v = c * V.Size;
      if (this.vi[v + V.Sounding] !== 0 && this.vi[v + V.Length] !== 0 && this.vi[v + V.Opl] === 0) this.mixVoice(c, frames, lanes,
        quiet);
      else this.engine.leaveRest(c, 0);
    }

    if (this.engine.opl !== null && this.engine.opl.active) {
      this.engine.opl.render(this.fm, quiet ? null : this.parts, frames);
      if (!quiet) this.addOpl(frames, lanes);
    }

    this.addRests(frames, lanes, quiet);
    for (let c = 0; c < this.score.channels; c++) {
      this.vi[c * V.Size + V.MuteLeft] = Math.max(0, this.vi[c * V.Size + V.MuteLeft] - frames);
    }
  }

  mixVoice(c, frames, lanes, quiet) {
    let v = c * V.Size, w = c * W.Size, ramp = this.vi[v + V.Ramp], played = 0, last = 0, number = this.vi[v + V.Sample];
    let goalL = this.vd[w + W.GoalL], goalR = this.vd[w + W.GoalR], stepL = this.vd[w + W.StepL], stepR = this.vd[w + W.StepR];
    let filters = this.vi[v + V.Filter] !== 0, silent = goalL === 0
      && goalR === 0 && (ramp === 0 || (this.vd[w + W.GainL] === 0 && this.vd[w + W.GainR] === 0));
    let chip = this.vi[v + V.Kernel] === 5 && this.engine.paula !== null;
    let counts = !silent && !this.engine.leavesOut(v);
    if (!counts && !filters && !chip) played = this.reader.skip(c, frames);
    else if (quiet && !filters && !chip) played = this.skipToLast(c, frames);
    else {
      // a voice whose sample ends is over at once, with its filter and its glide, so that the length of a piece changes nothing
      played = this.reader.read(c, frames);
      let stereo = this.score.samples[number].stereo;
      if (filters) {
        this.filter(this.reader.left, v, w, W.Y1L, W.Y2L, played);
        if (stereo) this.filter(this.reader.right, v, w, W.Y1R, W.Y2R, played);
      }

      last = Math.max(0, played - 1);
      if (counts && !quiet) {
        this.add(c, played, stereo ? this.reader.right : this.reader.left, lanes, ramp, goalL, goalR, stepL, stepR);
      }
    }

    if (!counts || played > 0) {
      let left = ramp - played;
      let right = this.score.samples[number].stereo ? this.reader.right : this.reader.left;
      this.vd[w + W.LastL] = counts ? (left > 0 ? goalL - stepL * left : goalL) * this.reader.left[last] : 0;
      this.vd[w + W.LastR] = counts ? (left > 0 ? goalR - stepR * left : goalR) * right[last] : 0;
      this.vi[v + V.LastSound] = this.engine.soundNumber(v);
      this.vi[v + V.LastEffect] = this.engine.effectOf(c);
    }

    if (this.vi[v + V.Length] === 0) this.engine.leaveRest(c, played);
    let after = Math.max(0, ramp - played);
    this.vd[w + W.GainL] = goalL - stepL * after;
    this.vd[w + W.GainR] = goalR - stepR * after;
    this.vi[v + V.Ramp] = after;
    if (after > 0) return;
    this.vd[w + W.GainL] = goalL;
    this.vd[w + W.GainR] = goalR;
  }

  // Moves a voice on and reads only the last frame that it gives, as the first one of the reader.
  skipToLast(c, frames) {
    let v = c * V.Size, w = c * W.Size;
    for (let i = 0; i < V.Size; i++) this.keptWhole[i] = this.vi[v + i];
    for (let i = 0; i < W.Size; i++) this.keptParts[i] = this.vd[w + i];
    let played = this.reader.skip(c, frames);
    if (played === 0) return 0;
    for (let i = 0; i < V.Size; i++) this.vi[v + i] = this.keptWhole[i];
    for (let i = 0; i < W.Size; i++) this.vd[w + i] = this.keptParts[i];
    if (played > 1) this.reader.skip(c, played - 1);
    this.reader.read(c, 1);
    if (played < frames) this.reader.skip(c, frames - played);
    return played;
  }

  // What is left of voices that ended, after everything that sounds.
  addRests(frames, lanes, quiet) {
    let rests = this.engine.rests;
    for (let n = 0; n < rests.count; n++) {
      let channel = Math.max(0, rests.channel[n]), place = this.rack === null ? -1 : this.rack.busOf(rests.effect[n]);
      let lane = lanes ? this.laneOf(channel, rests.sound[n]) : 0, shift = place >= 0 ? this.busAt : 0;
      let outL = place >= 0 ? this.rack.busL[place] : this.sumL, outR = place >= 0 ? this.rack.busR[place] : this.sumR;
      let left = rests.left[n], right = rests.right[n], peak = channel > 0 ? this.peaks[channel - 1] : 0;
      if (!quiet) this.shape(channel, frames);
      for (let i = Math.max(0, rests.frame[n] - this.engine.frame); i < frames; i++) {
        left *= Rests.keep;
        right *= Rests.keep;
        if (Math.abs(left) < Rests.least && Math.abs(right) < Rests.least) {
          left = 0;
          right = 0;
          break;
        }

        if (quiet) continue;
        let l = left, r = right;
        if (this.turned) {
          this.turn(l, r, this.pans[i]);
          l = l < 0 ? -this.movedL : this.movedL;
          r = r < 0 ? -this.movedR : this.movedR;
        }

        if (this.shaped) {
          l *= this.factor[i];
          r *= this.factor[i];
        }

        outL[i + shift] += l;
        outR[i + shift] += r;
        peak = Math.max(peak, Math.max(Math.abs(l), Math.abs(r)));
        if (lane === 0) continue;
        this.laneL[lane - 1][i] += l;
        this.laneR[lane - 1][i] += r;
      }

      rests.left[n] = left;
      rests.right[n] = right;
      if (channel > 0) this.peaks[channel - 1] = peak;
      if (lane > 0) this.laneUsed[lane - 1] = 1;
    }

    rests.sweep();
  }

  // The level and the pan that two gains stand for, the pan moved, and the law once more.
  turn(l, r, by) {
    let a = Math.abs(l), b = Math.abs(r), all = 0, pan = 0;
    if (this.score.law === 1) {
      all = 2 * Math.max(a, b);
      pan = all === 0 ? 0.5 : a >= b ? b / all : 1 - a / all;
      pan = Math.min(1.0, Math.max(0.0, pan + by / 2.0));
      a = all * Math.min(0.5, 1 - pan);
      b = all * Math.min(0.5, pan);
    } else if (this.score.law === 2) {
      all = a * a + b * b;
      pan = all === 0 ? 0.5 : b * b / all;
      pan = Math.min(1.0, Math.max(0.0, pan + by / 2.0));
      a = Math.sqrt(all * (1 - pan));
      b = Math.sqrt(all * pan);
    } else {
      all = a + b;
      pan = all === 0 ? 0.5 : b / all;
      pan = Math.min(1.0, Math.max(0.0, pan + by / 2.0));
      a = all * (1 - pan);
      b = all * pan;
    }

    this.movedL = a;
    this.movedR = b;
  }

  // The resonant filter; its memory stays within twice full scale, as in IT.
  filter(sound, v, w, one, two, frames) {
    let a0 = this.vd[w + W.A0], b0 = this.vd[w + W.B0], b1 = this.vd[w + W.B1], y1 = this.vd[w + one], y2 = this.vd[w + two];
    let high = this.vi[v + V.HighPass] !== 0;
    for (let i = 0; i < frames; i++) {
      let x = sound[i];
      let y = x * a0 + (y1 > 2 ? 2 : y1 < -2 ? -2 : y1) * b0 + (y2 > 2 ? 2 : y2 < -2 ? -2 : y2) * b1;
      y2 = y1;
      y1 = high ? y - x : y;
      sound[i] = y;
    }

    this.vd[w + one] = y1;
    this.vd[w + two] = y2;
  }

  add(c, frames, rightSound, lanes, ramp, goalL, goalR, stepL, stepR) {
    let channel = this.engine.channelOf(c), place = this.rack === null ? -1 : this.rack.busOf(this.engine.effectOf(c)),
      lane = lanes ? this.laneOf(channel, this.engine.soundNumber(c * V.Size)) : 0;
    let shift = place >= 0 ? this.busAt : 0;
    this.shape(channel, frames);
    let outL = place >= 0 ? this.rack.busL[place] : this.sumL, outR = place >= 0 ? this.rack.busR[place] : this.sumR,
      leftSound = this.reader.left;
    let peak = channel > 0 ? this.peaks[channel - 1] : 0;
    for (let i = 0; i < frames; i++) {
      let left = ramp - 1 - i;
      let l = left > 0 ? goalL - stepL * left : goalL, r = left > 0 ? goalR - stepR * left : goalR;
      if (this.turned) {
        this.turn(l, r, this.pans[i]);
        l = this.movedL;
        r = this.vi[c * V.Size + V.Surround] !== 0 ? -this.movedR : this.movedR;
      }

      if (this.shaped) {
        l *= this.factor[i];
        r *= this.factor[i];
      }

      l *= leftSound[i];
      r *= rightSound[i];
      outL[i + shift] += l;
      outR[i + shift] += r;
      if (l > peak) peak = l;
      else if (-l > peak) peak = -l;
      if (r > peak) peak = r;
      else if (-r > peak) peak = -r;
      if (lane === 0) continue;
      this.laneL[lane - 1][i] += l;
      this.laneR[lane - 1][i] += r;
    }

    if (channel > 0) this.peaks[channel - 1] = peak;
    if (lane > 0) this.laneUsed[lane - 1] = 1;
  }

  // The FM chip. It has one output for all its channels, limited as the chip does; only when a channel is muted or moved from outside is
  // the sum made again from its parts.
  addOpl(frames, lanes) {
    let bank = this.engine.opl;
    let apart = false;
    let loud = levelsOfOpl(this.score.profile);
    for (let o = 0; o < OplBank.channels; o++) {
      this.shape(this.engine.channelOf(bank.voiceOf(o)), frames);
      apart = apart || this.shaped || this.turned;
    }

    for (let i = 0; i < frames && !apart; i++) {
      this.sumL[i] += this.fm[i * 2] * loud;
      this.sumR[i] += this.fm[i * 2 + 1] * loud;
    }

    for (let o = 0; o < OplBank.channels; o++) {
      let c = bank.voiceOf(o), channel = this.engine.channelOf(c), lane = lanes ? this.laneOf(channel, this.vi[c * V.Size + V.OplSound]) : 0;
      let peak = channel > 0 ? this.peaks[channel - 1] : 0;
      if (apart) this.shape(channel, frames);
      for (let i = 0; i < frames; i++) {
        let at = (i * OplBank.channels + o) * 2;
        let l = this.parts[at] * loud, r = this.parts[at + 1] * loud;
        if (apart && this.turned) {
          let pan = this.pans[i];
          l *= Math.min(1.0, Math.max(0.0, 1 - pan));
          r *= Math.min(1.0, Math.max(0.0, 1 + pan));
        }

        if (apart && this.shaped) {
          l *= this.factor[i];
          r *= this.factor[i];
        }

        if (apart) {
          this.sumL[i] += l;
          this.sumR[i] += r;
        }

        peak = Math.max(peak, Math.max(Math.abs(l), Math.abs(r)));
        if (lane === 0) continue;
        this.laneL[lane - 1][i] += l;
        this.laneR[lane - 1][i] += r;
      }

      if (channel > 0) this.peaks[channel - 1] = peak;
      if (lane > 0) this.laneUsed[lane - 1] = 1;
    }
  }

  // Voices that can be heard in this tick.
  voicesInUse() {
    let count = 0;
    for (let c = 0; c < this.score.voices; c++) {
      let v = c * V.Size, w = c * W.Size;
      if (this.vi[v + V.Length] === 0 || (this.vi[v + V.Opl] === 0 && this.engine.leavesOut(v))) continue;
      if (this.vi[v + V.Opl] !== 0 || this.vd[w + W.GoalL] !== 0 || this.vd[w + W.GoalR] !== 0 || this.vi[v + V.Ramp] !== 0) count++;
    }

    return count;
  }
}
