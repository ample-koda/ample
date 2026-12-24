// The voices of the opl block: the twin of OplEngine in src/Ample.Audio/Engine/OplEngine.cs, step by step. An OPL3 chip whose channels play the notes of the song: 18
// voices, or six of four operators per chip and two chips above six. The key goes to the lowest channel that is silent, else to the one that was released first, else to
// the oldest note. The build of the browser and the live worklet (opl-worklet.mjs) run this class; its state is in typed arrays, so playing makes no garbage. @ample:opl
import { curveAt } from '../note-curves.mjs';
import { exp10, exp2 } from '../deterministic-math.mjs';
import { glideCents } from '../fixed-math.mjs';
import { Opl3Chip, OplVoice } from '../tracker/foundations/opl3-chip.mjs';
import { tuningCents } from '../voice-tuning.mjs';

/** What the module mixer does to the sound of the chip in an S3M, the format of the FM sounds (its synth-gain is 36 of 48), so a note is as loud here as there. */
export const OPL_LEVEL = 6169 / 4096 * 36 / 48;

const BLOCK = 64;     // a pitch that moves is worked out again at these frames, counted from the start of the take
const FADE = 96;      // the frames over which the jump of a note that is taken over is spread
const NOBODY = -1;
const PLAYED = -2;    // a note of a keyboard, not of the song
const QUEUE = 64;
// the slots of the register of doubles
const LAST_L = 0, LAST_R = 1, JUMP_L = 2, JUMP_R = 3;
const clamp = (v, low, high) => Math.max(low, Math.min(high, v));

/** The volume of the chip for a note, 0 to 63: what a module gives a note of the same level (gain in tenths of a dB). */
export function oplLevelOf(velocity, gainTenths = 0) {
  let level = clamp(velocity, 0, 127) / 127;
  if (gainTenths !== 0) level *= exp10(gainTenths / 200);
  return Math.floor(Math.min(1, level) * 63 + 0.5);
}

/** The pan of a note (-100 to 100) as the chip takes it: 0 left, 128 the middle, 256 right. */
export const oplPanOf = (pan) => 128 + Math.trunc(clamp(pan, -100, 100) * 128 / 100);

export class OplEngine {
  /**
   * sound: { bytes, voices, deepTremolo, deepVibrato, cents }, cents the 128 keys of a tuning or null. notes: { start, held, pitch, velocity, pan, fine, gain, path, curve }
   * in frames of the take; path [[start, end, pitch]], curve [[micro-beats, cents]]. length: a note that starts at or after it does not play.
   */
  constructor(sound, notes, rate, bpm = 120, length = Infinity) {
    this.patch = { bytes: Uint8Array.from(sound.bytes) };
    this.cents = sound.cents ?? null;
    this.deep = (sound.deepTremolo ? 0x80 : 0) | (sound.deepVibrato ? 0x40 : 0);
    this.notes = notes ?? [];
    this.microPerFrame = 1e6 * bpm / (60 * rate);
    const events = [];
    this.notes.forEach((n, i) => {
      if (n.start >= length) return;
      const start = Math.max(0, n.start);
      events.push([start, i, 1], [start + Math.max(1, n.held), i, 0]);
    });
    // in time order; at one frame the keys go up before others go down, then in the order of the notes
    events.sort((a, b) => a[0] - b[0] || a[2] - b[2] || a[1] - b[1]);
    this.at = Float64Array.from(events, (e) => e[0]);
    this.who = Int32Array.from(events, (e) => e[1]);
    this.on = Uint8Array.from(events, (e) => e[2]);
    const frames = OplVoice.releaseFrames(this.patch);
    this.ring = frames >= 2 ** 40 ? Infinity : Math.trunc(frames * rate / Opl3Chip.nativeRate) + 1;
    this.settle = Math.trunc(2 * rate / Opl3Chip.nativeRate) + 1;
    this.four = this.patch.bytes.length >= 24;
    this.count = sound.voices;
    this.chips = Array.from({ length: this.four && this.count > 6 ? 2 : 1 }, () => new Opl3Chip(rate));
    this.voices = Array.from({ length: this.count }, (_, v) => (this.four
      ? new OplVoice(this.chips[Math.trunc(v / 6)], Math.trunc(v % 6 / 3) * 9 + v % 3, true) : new OplVoice(this.chips[0], v, false)));
    this.note = new Int32Array(this.count);
    this.pitch = new Int32Array(this.count);
    this.down = new Uint8Array(this.count);
    this.released = new Float64Array(this.count);
    this.hertz = new Float64Array(this.count);
    this.order = new Float64Array(this.count);
    this.queue = new Int32Array(QUEUE * 2);
    this.f = new Float64Array(4);
    this.one = new Float32Array(BLOCK * 2);
    this.two = new Float32Array(BLOCK * 2);
    this.seek(0);
  }

  /** Silence at a frame. */
  seek(frame) {
    this.queued = 0;
    for (const chip of this.chips) chip.reset();
    for (const voice of this.voices) voice.setPatch(this.patch);
    for (const chip of this.chips) {
      // a voice of the chip knows only its own pair of channels: all six are set here
      if (this.four) chip.write(0x104, 0x3F);
      chip.write(0xBD, this.deep);
    }
    this.note.fill(NOBODY);
    for (const list of [this.pitch, this.down, this.released, this.hertz, this.order, this.f]) list.fill(0);
    this.orders = 0;
    this.waiting = 0;       // frames in which the last value stands still while the chip changes notes
    this.measure = false;
    this.faded = FADE;
    this.next = 0;
    while (this.next < this.at.length && this.at[this.next] < frame) this.next++;
    this.position = frame;
  }

  /** How many voices still sound. */
  get sounding() {
    let n = 0;
    for (let v = 0; v < this.count; v++) if (!this.idle(v)) n++;
    return n;
  }

  /** A key of a keyboard goes down (velocity above 0) or up at the next frame that is rendered; false when too many wait. */
  live(key, velocity) {
    if (this.queued === QUEUE) return false;
    this.queue[this.queued * 2] = key;
    this.queue[this.queued * 2 + 1] = velocity;
    this.queued++;
    return true;
  }

  /** Every key goes up. */
  allOff() {
    this.queued = 0;
    for (let v = 0; v < this.count; v++) if (this.down[v]) this.up(v);
  }

  /** The next frames, from `at` in the two channels. */
  render(left, right, frames, at = 0) {
    let done = 0;
    while (done < frames) {
      this.happen();
      let room = Math.min(frames - done, BLOCK - this.position % BLOCK);
      if (this.next < this.at.length) room = Math.min(room, Math.max(1, this.at[this.next] - this.position));
      this.mix(left, right, at + done, room);
      done += room;
      this.position += room;
    }
  }

  // everything that happens at this frame, before it sounds
  happen() {
    const t = this.position;
    if (t % BLOCK === 0) {
      for (let v = 0; v < this.count; v++) {
        const n = this.note[v];
        if (n < 0 || (!this.notes[n].path && !this.notes[n].curve) || this.idle(v)) continue;
        const now = this.hertzOf(this.notes[n], t);
        if (now === this.hertz[v]) continue;
        this.hertz[v] = now;
        this.voices[v].setPitch(now);
      }
    }
    while (this.next < this.at.length && this.at[this.next] <= t) {
      const n = this.who[this.next], on = this.on[this.next] === 1, it = this.notes[n];
      this.next++;
      if (on) this.strike(n, it.pitch, oplLevelOf(it.velocity, it.gain ?? 0), oplPanOf(it.pan ?? 0), this.hertzOf(it, t));
      else this.release(n, -1);
    }
    for (let i = 0; i < this.queued; i++) {
      const key = this.queue[i * 2], velocity = this.queue[i * 2 + 1];
      if (velocity > 0) this.strike(PLAYED, key, oplLevelOf(velocity), 128, this.hertzOfKey(key, 0));
      else this.release(PLAYED, key);
    }
    this.queued = 0;
  }

  idle(v) { return this.note[v] === NOBODY || (this.down[v] === 0 && this.position - this.released[v] >= this.ring); }

  pick() {
    for (let v = 0; v < this.count; v++) if (this.idle(v)) return v;
    let best = -1;
    for (let v = 0; v < this.count; v++) {
      if (this.down[v]) continue;
      if (best < 0 || this.released[v] < this.released[best] || (this.released[v] === this.released[best] && this.order[v] < this.order[best])) best = v;
    }
    if (best >= 0) return best;
    best = 0;
    for (let v = 1; v < this.count; v++) if (this.order[v] < this.order[best]) best = v;
    return best;
  }

  strike(n, key, loud, side, hertz) {
    const v = this.pick(), voice = this.voices[v];
    if (!this.idle(v)) { this.waiting = this.settle; this.measure = false; this.faded = FADE; }
    this.note[v] = n;
    this.pitch[v] = key;
    this.down[v] = 1;
    this.released[v] = 0;
    this.hertz[v] = hertz;
    this.order[v] = ++this.orders;
    voice.setVolume(loud);
    voice.setPan(side);
    voice.noteOn(hertz);
  }

  // the voice of a note of the song, or every voice that a key of the keyboard holds
  release(n, key) {
    for (let v = 0; v < this.count; v++) {
      if (this.down[v] && this.note[v] === n && (n !== PLAYED || this.pitch[v] === key)) this.up(v);
    }
  }

  up(v) {
    this.down[v] = 0;
    this.released[v] = this.position;
    this.voices[v].noteOff();
  }

  mix(left, right, at, frames) {
    const { one, two, f } = this, both = this.chips.length > 1;
    this.chips[0].render(one, null, frames);
    if (both) this.chips[1].render(two, null, frames);
    for (let i = 0; i < frames; i++) {
      let l = one[i * 2], r = one[i * 2 + 1];
      if (both) { l += two[i * 2]; r += two[i * 2 + 1]; }
      l *= OPL_LEVEL;
      r *= OPL_LEVEL;
      if (this.waiting > 0) {
        l = f[LAST_L];
        r = f[LAST_R];
        this.waiting--;
        this.measure = this.waiting === 0;
      } else {
        if (this.measure) {
          f[JUMP_L] = f[LAST_L] - l;
          f[JUMP_R] = f[LAST_R] - r;
          this.faded = 0;
          this.measure = false;
        }
        if (this.faded < FADE) {
          l += f[JUMP_L] * (FADE - this.faded) / FADE;
          r += f[JUMP_R] * (FADE - this.faded) / FADE;
          this.faded++;
        }
      }
      f[LAST_L] = l;
      f[LAST_R] = r;
      left[at + i] = l;
      if (right) right[at + i] = r;
    }
  }

  hertzOf(n, t) {
    let cents = clamp(n.fine ?? 0, -100, 100);
    if (n.path) cents += glideCents(n.pitch, t, n.path);
    if (n.curve) cents += curveAt(n.curve, (t - n.start) * this.microPerFrame);
    return this.hertzOfKey(n.pitch, cents);
  }

  hertzOfKey(key, cents) { return 440 * exp2(((key - 69) + (cents + tuningCents(this.cents, key)) / 100) / 12); }
}
