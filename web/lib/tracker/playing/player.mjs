// The twin of src/Ample.Tracker/Contract/TrackerPlayer.cs,
// src/Ample.Tracker/Playing/TrackerPlayer.cs: the same names, the same order of work, the same bits.
import { TrackerFailure, checkToken, needRange } from '../base.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { Deck } from './deck.mjs';
import { optionRulesCheck } from './option-rules.mjs';
import { TrackerControl } from './options.mjs';
import { PluginRack } from './plugin-rack.mjs';
import { samenessUntil } from './sameness.mjs';
import { Scan } from './scan.mjs';
import { Score } from './score.mjs';
import { StateWriter } from './state-io.mjs';

// The public surface of the player; the constructor and everything private are in Playing/TrackerPlayer.*.cs:
//   public TrackerPlayer(TrackerPlan plan, ITrackerPlugins? plugins = null, ITrackerEvents? events = null, ITrackerControls? controls = null)

// Plays one plan. Belongs to one thread at a time.
export class TrackerPlayer {
  plan = null;
  score = null;
  plugins = null;
  events = null;
  controls = null;
  curve = new Float32Array(PluginRack.quantum);
  deck = null;
  // Goes up when any sample of any module changes; part of a cache key.
  static engineRevision = Score.revision;

  // A player at frame 0. It keeps the plan and changes nothing in it.
  constructor(plan, plugins = null, events = null, controls = null) {
    let own = plan;
    if (plan.score === null || !(plan.score.module === plan.module) || !(plan.score.options === plan.options)) {
      own = TrackerPlayer.prepare(plan.module, plan.options, TrackerLimitsK.Default, null);
    }

    this.plan = own;
    this.plugins = plugins;
    this.events = events;
    this.controls = controls;
    this.score = own.score;
    this.deck = this.newDeck();
  }

  newDeck() { return new Deck(this.plan, this.score, this.plugins, this.events, this.controls); }

  get lengthFrames() { return this.plan.lengthFrames; }

  get position() { return this.deck.position; }

  // Only here: the plan of a song that was still walked while it plays knows its end now (tracker-host/open-plan.mjs).
  planGrew() {
    this.deck.engine.endFrame = this.plan.songFrames;
    this.deck.engine.passes = this.plan.passes;
  }

  static prepare(module, options, limits, token) {
    optionRulesCheck(module, options);
    return new Scan(new Score(module, options, limits), token).run();
  }

  static prepareFrom(whole, frame, options, limits, token) {
    if (!(frame >= 0)) throw new RangeError('The frame is before the start.');
    optionRulesCheck(whole.module, options);
    return new Scan(new Score(whole.module, options, limits), token, whole, frame).run();
  }

  /** The next frames, interleaved; lanes is a list of up to 8 outputs, or null for none. */
  render(stereo, lanes, frames) {
    const count = lanes === null || lanes === undefined ? 0 : Math.min(lanes.length, 8);
    let any = false, done = 0;
    for (let i = 0; i < count; i++) any = any || !!lanes[i];
    if (stereo.length < frames * 2) throw new RangeError('The output is shorter than its frames.');
    while (done < frames) {
      const made = this.next(frames - done, any);
      if (made === 0) break;
      this.give(stereo, done, made);
      for (let i = 0; any && i < count; i++) {
        const lane = lanes[i];
        if (!lane) continue;
        const left = this.deck.laneL[i], right = this.deck.laneR[i];
        for (let f = 0; f < made; f++) {
          lane[(done + f) * 2] = left[f];
          lane[(done + f) * 2 + 1] = right[f];
        }
      }
      done += made;
    }
    if (done === frames) return;
    for (let i = done * 2; i < frames * 2; i++) stereo[i] = 0;
    for (let i = 0; i < count; i++) if (lanes[i]) for (let f = done * 2; f < frames * 2; f++) lanes[i][f] = 0;
    this.deck.position += frames - done;
  }

  // Makes the next piece; 0 after the end.
  next(most, lanes) {
    let left = this.plan.lengthFrames - this.deck.position;
    return left <= 0 ? 0 : this.deck.make(Math.min(left, Math.min(most, PluginRack.quantum)), lanes, false);
  }

  // The last stage: width, and the curves of the whole module.
  give(stereo, first, frames) {
    let left = this.deck.left, right = this.deck.right;
    let width = this.score.options.stereoSeparation;
    if (width !== 100) {
      for (let i = 0; i < frames; i++) {
        let middle = (left[i] + right[i]) / 2, side = (left[i] - right[i]) / 2 * width / 100;
        left[i] = middle + side;
        right[i] = middle - side;
      }
    }

    let from = this.deck.position - frames;
    if (this.controls !== null && this.controls.has(0, TrackerControl.Gain)) {
      this.controls.fill(0, TrackerControl.Gain, from, this.curve.subarray(0, frames));
      for (let i = 0; i < frames; i++) {
        let gain = Math.min(8.0, Math.max(0.0, this.curve[i]));
        left[i] *= gain;
        right[i] *= gain;
      }
    }

    if (this.controls !== null && this.controls.has(0, TrackerControl.Pan)) {
      this.controls.fill(0, TrackerControl.Pan, from, this.curve.subarray(0, frames));
      for (let i = 0; i < frames; i++) {
        let pan = Math.min(1.0, Math.max(-1.0, this.curve[i]));
        left[i] *= Math.min(1, 1 - pan);
        right[i] *= Math.min(1, 1 + pan);
      }
    }

    for (let i = 0; i < frames; i++) {
      stereo[(first + i) * 2] = Math.fround(left[i]);
      stereo[(first + i) * 2 + 1] = Math.fround(right[i]);
    }
  }

  restart() { this.deck.reset(); }

  skipTo(frame) {
    if (frame === this.deck.position) return true;
    if (frame !== 0) return false;
    this.deck.reset();
    return true;
  }

  // What the plugins of the machine remember.
  hostStates() {
    if (!this.deck.ahead) return [];
    return this.deck.rack.hostStates() ?? (() => { throw new TrackerFailure('AMP5803',
      'A plugin of this module gives no state, so its place cannot be saved.'); })();
  }

  get stateWords() { return this.countWords(this.hostStates()); }

  countWords(host) {
    let count = new StateWriter(0);
    this.deck.save(count, this.score.fingerprint, host);
    return count.count;
  }

  saveState() {
    let host = this.hostStates();
    let words = this.countWords(host);
    if (words * 8 > this.score.limits.maxStateBytes) {
      throw new TrackerFailure('AMP5800',
        `The state of this song needs ${words * 8} bytes; the limit is ${this.score.limits.maxStateBytes}.`);
    }

    let all = new StateWriter(words);
    this.deck.save(all, this.score.fingerprint, host);
    return all.words;
  }

  restoreState(state) {
    this.takeState(state, this.score.fingerprint);
  }

  adoptState(state, from) {
    let other = from.score ?? new Score(from.module, from.options, this.score.limits);
    if (state.length > Deck.head && other.fingerprint !== this.score.fingerprint) {
      let same = samenessUntil(from, this.plan), ahead = this.deck.ahead ? PluginRack.quantum + this.deck.rack.latency : 0;
      if (state[6] + ahead > same) {
        throw new TrackerFailure('AMP5802',
          `The state is of frame ${state[6]}, and the two versions of the song are the same until frame ${same}.`);
      }
    }

    this.takeState(state, other.fingerprint);
  }

  // Reads a state beside the player and only then takes it.
  takeState(state, fingerprint) {
    // a new deck puts the plugins of the machine at their start, so what they remember is kept first
    let before = this.hostStates();
    let next = this.newDeck();
    let host = next.load(state, fingerprint);
    if (host === null || (next.ahead && !next.rack.setHostStates(host))) {
      if (next.ahead) next.rack.setHostStates(before);
      throw new TrackerFailure('AMP5801', 'The state does not belong to this module, these options and this place.');
    }

    next.setMutes(this.deck.mutes());
    this.deck = next;
  }

  channelPeaks(peaks) {
    const own = this.deck.mixer.peaks;
    for (let i = 0; i < peaks.length; i++) peaks[i] = i < own.length ? own[i] : 0;
    own.fill(0);
  }

  restorePoint(frame) {
    let ticks = this.plan.ticks;
    let low = 0, high = ticks.length;
    while (low < high) {
      let middle = Math.trunc((low + high) / 2);
      if (ticks[middle] <= frame) low = middle + 1;
      else high = middle;
    }

    return low === 0 ? 0 : ticks[low - 1];
  }

  advance(frames, token) {
    needRange(frames >= 0, 'frames');
    let left = frames;
    let count = 0;
    while (left > 0) {
      if ((count++ & 63) === 0) checkToken(token);
      let rest = this.plan.lengthFrames - this.deck.position;
      if (rest <= 0) {
        this.deck.position += left;
        return;
      }

      left -= this.deck.make(Math.min(PluginRack.quantum, Math.min(left, rest)), false, true);
    }
  }

  setMute(channel, muted) {
    needRange(channel >= 1, 'channel');
    if (channel <= this.score.channels) this.deck.mixer.setMute(channel - 1, muted);
  }

  get now() { return this.deck.now(); }

  get voicesInUse() { return this.deck.mixer.voicesInUse(); }

  playNote(channel, cell) {
    needRange(channel >= 1, 'channel');
    needRange(channel <= Score.mostOutside, 'channel');
    this.deck.ear(channel, cell, false);
  }

  stopNote(channel) {
    needRange(channel >= 1, 'channel');
    needRange(channel <= Score.mostOutside, 'channel');
    this.deck.ear(channel, null, true);
  }
}
