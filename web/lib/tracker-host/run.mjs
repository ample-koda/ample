// One tracker block that plays in the browser: the twin of src/Ample.Audio/Tracker/TrackerRun.cs and TrackerPlaces.cs, sample for sample.
import { TrackerPlayer } from '../tracker/index.mjs';
import { gainFactor, TrackerControls, TrackerCurve } from './controls.mjs';
import { LEAST_GAIN, MOST_GAIN } from './settings.mjs';

export const RUN_REVISION = 1;
/** The frames over which a sound that is cut goes to nothing. */
export const CUT_FRAMES = 64;
export const OUTPUTS = 9;
const CHUNK = 1024;
const LIMIT_REACHED = 3;   // TrackerEnd.LimitReached

/**
 * Where a block sounds, in frames of its own time (frame 0 is the first bar of its first placement): { parts: [{ start, end }], restart, frames, longest }.
 * parts: [{ at, length }] in bars of the song; bars: the bars of a block without a placement; restart: whether the module begins again at every placement.
 */
export function trackerPlaces(parts, samplesPerBar, bars, restart) {
  if (!parts || parts.length === 0) {
    const whole = Math.max(1, bars) * samplesPerBar;
    return { parts: [{ start: 0, end: whole }], restart, frames: whole, longest: whole };
  }
  const origin = Math.min(...parts.map((p) => p.at)), out = [];
  for (const part of parts.filter((p) => p.length > 0).map((p, i) => ({ ...p, i })).sort((a, b) => a.at - b.at || a.i - b.i)) {
    const start = (part.at - origin) * samplesPerBar, end = start + part.length * samplesPerBar, last = out[out.length - 1];
    if (last && start < last.end && restart) {
      last.end = start;
      if (last.start === start) out.pop();
    } else if (last && start <= last.end && !restart) {
      last.end = Math.max(last.end, end);
      continue;
    }
    out.push({ start, end });
  }
  const frames = out.length === 0 ? samplesPerBar : Math.max(...out.map((p) => p.end));
  return { parts: out, restart, frames, longest: restart && out.length > 0 ? Math.max(...out.map((p) => p.end - p.start)) : frames };
}

const gainOf = (settings) => (settings.gainText === null ? new TrackerCurve(settings.gain) : TrackerCurve.of(settings.gainText, settings.clock, LEAST_GAIN, MOST_GAIN));

/** Whether a block mutes a channel, or solos others. */
export function silentChannel(settings, channel) {
  const has = (words) => ((words[Math.trunc((channel - 1) / 64)] ?? 0n) >> BigInt((channel - 1) % 64) & 1n) === 1n;
  const { mutedChannels, soloChannels } = settings.options;
  return has(mutedChannels) || (soloChannels.length > 0 && !has(soloChannels));
}

/** prepared: { module, settings, plan, places }, as prepareTracker of prepared.mjs makes it. */
export class TrackerRun {
  #player; #parts; #restart; #mix = new Float32Array(2 * CHUNK); #lanes = new Array(OUTPUTS - 1).fill(null); #whole = new Array(OUTPUTS).fill(false);
  #controls; #gain; #fixed; #lastDb = NaN; #lastFactor = 1; #state = Float64Array.of(1, 1);
  // a gain that was replaced while it played glides to the new one over glide frames from glideAt
  #glide; #oldGain = null; #oldFactor = 1; #glideAt = -1;

  constructor(prepared, plugins = null, events = null) {
    this.prepared = prepared;
    const s = prepared.settings;
    this.#controls = new TrackerControls(s.controls, prepared.module.channels.length, s.clock);
    this.#gain = gainOf(s);
    this.#fixed = this.#gain.moves ? 1 : gainFactor(this.#gain.at(0));
    this.#glide = Math.max(1, Math.trunc(s.clock.rate / 100));
    this.#player = new TrackerPlayer(prepared.plan, plugins, events, this.#controls);
    this.#parts = prepared.places.parts;
    this.#restart = prepared.places.restart;
    for (const lane of s.routing.lanes.keys()) {
      this.#whole[lane] = s.routing.isWhole(lane);
      if (!this.#whole[lane]) this.#lanes[lane - 1] = new Float32Array(2 * CHUNK);
    }
    this.position = 0;
  }

  get player() { return this.#player; }
  get #goesOn() { return this.prepared.plan.end === LIMIT_REACHED; }   // asked when it plays: the plan may still be open (open-plan.mjs)
  get lengthFrames() { return this.prepared.places.frames; }

  /** Writes the next frames. outputs: [mix, lane 1 … 8], interleaved stereo Float32Array or null. It makes no garbage. */
  render(outputs, frames) {
    for (let done = 0; done < frames;) {
      const most = Math.min(CHUNK, frames - done), part = this.#partAt(this.position), count = this.#stretch(most, part);
      if (part >= 0) this.#play(outputs, done, count, part);
      else this.#silence(outputs, done, count);
      this.position += count;
      done += count;
    }
  }

  skipTo(frame) {
    if (frame === this.position) return true;
    if (frame === 0) { this.#begin(this.#restart ? this.#partAt(0) : -1); this.position = 0; return true; }
    if (!this.#restart || frame < 0) return false;
    const part = this.#partAt(frame);
    if (part >= 0 && this.#parts[part].start !== frame) return false;
    this.position = frame;
    return true;
  }

  /** { revision, position, player }: never in the audio callback. */
  saveState() { return { revision: RUN_REVISION, position: this.position, player: this.#player.saveState() }; }

  restoreState(state) {
    this.#check(state);
    this.#player.restoreState(state.player);
    this.#stand(state.position);
  }

  adoptState(state, from) {
    this.#check(state);
    const parts = from.places.parts;
    if (from.places.restart !== this.#restart || parts.length !== this.#parts.length || parts.some((p, i) => p.start !== this.#parts[i].start || p.end !== this.#parts[i].end)) {
      throw new Error('The block sounds in other bars than the state it is given (AMP5802).');
    }
    this.#player.adoptState(state.player, from.plan);
    this.#stand(state.position);
  }

  /** Plays on without output, exactly. */
  advance(frames, signal = null) {
    if (frames <= 0) return;
    const target = this.position + frames;
    if (!this.#restart) { this.#player.advance(frames, signal); this.position = target; return; }
    const part = this.#partAt(target);
    if (part >= 0) {
      const { start } = this.#parts[part];
      if (this.position <= start || this.#partAt(this.position) !== part) { this.#begin(part); this.position = start; }
      this.#player.advance(target - this.position, signal);
    }
    this.position = target;
  }

  /** Goes on with other values of what may change while it sounds, over 10 ms; false when that needs a new player (TrackerRun.TakeValues). */
  takeValues(next) {
    if (!this.#controls.tryReplace(next.settings.controls)) return false;
    this.#oldGain = this.#gain;
    this.#oldFactor = this.#fixed;
    this.#glideAt = this.position;
    this.#gain = gainOf(next.settings);
    this.#fixed = this.#gain.moves ? 1 : gainFactor(this.#gain.at(0));
    for (let channel = 1; channel <= this.prepared.module.channels.length; channel++) this.#player.setMute(channel, silentChannel(next.settings, channel));
    this.prepared = { ...next, plan: this.prepared.plan };
    return true;
  }

  #check(state) {
    if (!state || state.revision !== RUN_REVISION || !(state.position >= 0)) throw new Error('This is not a state of a tracker block (AMP5801).');
  }

  #stand(position) {
    this.position = position;
    const part = this.#restart ? this.#partAt(position) : -1;
    this.#controls.offset = part >= 0 ? this.#parts[part].start : 0;
  }

  #begin(part) {
    this.#player.restart();
    this.#controls.offset = part >= 0 && this.#restart ? this.#parts[part].start : 0;
  }

  #partAt(frame) {
    for (let i = 0; i < this.#parts.length; i++) if (frame >= this.#parts[i].start && frame < this.#parts[i].end) return i;
    return -1;
  }

  #stretch(most, part) {
    if (part >= 0) return Math.min(most, this.#parts[part].end - this.position);
    for (let i = 0; i < this.#parts.length; i++) if (this.#parts[i].start > this.position) return Math.min(most, this.#parts[i].start - this.position);
    return most;
  }

  #play(outputs, at, count, part) {
    const { start, end } = this.#parts[part];
    if (this.#restart && this.position === start) this.#begin(part);
    this.#player.render(this.#mix, this.#lanes, count);
    if (this.#glideAt >= 0 && (this.position < this.#glideAt || this.position >= this.#glideAt + this.#glide)) this.#glideAt = -1;
    const cut = this.#goesOn || end - (this.#restart ? start : 0) < this.#player.lengthFrames, from = !this.#restart && start > 0;
    if (outputs[0]) this.#write(this.#mix, outputs[0], at, count, start, end, cut, from);
    for (let o = 1; o < outputs.length; o++) {
      const output = outputs[o];
      if (!output) continue;
      if (this.#whole[o]) this.#write(this.#mix, output, at, count, start, end, cut, from);
      else if (this.#lanes[o - 1]) this.#write(this.#lanes[o - 1], output, at, count, start, end, cut, from);
      else output.fill(0, 2 * at, 2 * (at + count));
    }
  }

  #write(source, output, offset, length, start, end, cut, from) {
    const moves = this.#gain.moves, position = this.position, state = this.#state;
    if (!moves && this.#fixed === 1 && this.#glideAt < 0 && (!cut || position + length <= end - CUT_FRAMES) && (!from || position >= start + CUT_FRAMES)) {
      for (let i = 0; i < 2 * length; i++) output[2 * offset + i] = source[i];
      return;
    }
    state[0] = this.#fixed;
    for (let i = 0; i < length; i++) {
      const frame = position + i;
      if (moves) {
        const db = this.#gain.at(frame);
        if (db !== this.#lastDb) { this.#lastDb = db; this.#lastFactor = gainFactor(db); }
        state[0] = this.#lastFactor;
      }
      let factor = state[0];
      if (this.#glideAt >= 0 && frame - this.#glideAt < this.#glide) {
        state[1] = this.#oldGain.moves ? gainFactor(this.#oldGain.at(frame)) : this.#oldFactor;
        factor = state[1] + ((factor - state[1]) * (frame - this.#glideAt)) / this.#glide;
      }
      if (cut && end - frame < CUT_FRAMES) factor *= (end - frame) / CUT_FRAMES;
      if (from && frame - start < CUT_FRAMES) factor *= (frame - start) / CUT_FRAMES;
      output[2 * (offset + i)] = source[2 * i] * factor;
      output[2 * (offset + i) + 1] = source[2 * i + 1] * factor;
    }
  }

  #silence(outputs, at, count) {
    if (!this.#restart) this.#player.render(this.#mix, null, count);
    for (let o = 0; o < outputs.length; o++) if (outputs[o]) outputs[o].fill(0, 2 * at, 2 * (at + count));
  }
}
