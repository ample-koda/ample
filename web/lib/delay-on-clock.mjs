// The delay on the clock of a song with later tempos or meters (OD-11): Effects.Delay / DelayD with the time of SyncedDelay (the echo follows the tempo as a tape does, or `sync 1/8 step`
// changes only at a bar line). 16 bit is the integer line of DelayCurved (a moving pointer between two samples), float the line of DelayD in doubles. Only a plain delay: its time is a note
// value or a fixed time, no curve, no sections. Node-safe.
import { floatAll } from './float-all.mjs';
import { hundredths } from './fixed-math.mjs';

/** Note values per whole note, a d after it dotted and a t a triplet (twin of AudioEffects.DelayCycles). */
export const DELAY_CYCLES = {
  '1/1': 1, '1/2': 2, '1/4': 4, '1/8': 8, '1/16': 16, '1/32': 32, '1/2d': 2 / 1.5, '1/4d': 4 / 1.5, '1/8d': 8 / 1.5, '1/16d': 16 / 1.5, '1/4t': 6, '1/8t': 12, '1/16t': 24,
};
const word = (value, fallback) => { const text = String(value ?? '').trim().replace(/^"|"$/g, '').trim(); return text === '' ? fallback : text; };
const KNOWN = new Set(['enabled', 'sync', 'time', 'feedback', 'mix']);
const roundEven = (x) => { const f = Math.floor(x), d = x - f; return d < 0.5 ? f : d > 0.5 ? f + 1 : (f % 2 === 0 ? f : f + 1); };

/** The sync of a delay: its note value and whether it holds for a bar (DelaySync). */
function syncOf(text) {
  const t = word(text, 'off'), step = t.endsWith(' step');
  return { note: step ? t.slice(0, -5).trimEnd() : t, step };
}

/** Whether the delay plays on the clock: only known plain words, no curve. */
export function delayOnClock(params) {
  for (const [name, value] of Object.entries(params ?? {})) {
    if (!KNOWN.has(name) || typeof value !== 'string' || value.includes('(')) return false;
  }
  const { note } = syncOf(params?.sync);
  return note === 'off' || note === '' || DELAY_CYCLES[note] !== undefined;
}

/** The echo time of a note value on a clock, per frame (SyncedDelay). clock: from the bar where the block starts. */
export class SyncedDelayTwin {
  constructor(clock, quarters, step, rate) {
    this.clock = clock; this.quarters = quarters; this.step = step; this.scale = rate / clock.rate;
  }

  #any(quarter) { return Math.max(1, quarter * this.quarters * this.scale); }

  #whole(quarter) { return roundEven(this.#any(quarter)); }

  #slide(from, to, passed, seconds) {
    const length = seconds * this.clock.rate;
    return from === to || passed >= length ? to : from + ((to - from) * Math.max(0, passed) / length);
  }

  #piece(frame) {   // SongClock.TempoPieceAt
    const clock = this.clock;
    if (!clock.map) return { since: -Infinity, before: clock.framesPerQuarterAt(0), moved: false, moves: false };
    const stretches = clock.stretches, target = frame + clock.zero;
    let low = 0, high = stretches.length - 1;
    while (low < high) { const middle = (low + high + 1) >> 1; if (stretches[middle].frame <= target) low = middle; else high = middle - 1; }
    const s = stretches[low];
    if (low === 0) return { since: -Infinity, before: 1 / s.perFrame, moved: s.growth !== 0, moves: s.growth !== 0 };
    const before = stretches[low - 1];
    return { since: s.frame - clock.zero, before: 1 / (before.perFrame + (2 * before.growth * (s.frame - before.frame))), moved: before.growth !== 0, moves: s.growth !== 0 };
  }

  at(frame) {
    const clock = this.clock, at = Math.max(0, this.scale === 1 ? frame : Math.trunc(frame / this.scale));
    if (this.step) {
      // the values of a bar do not change inside it: kept per bar, and the frames come in order, so the bar is searched on from the last one
      const cache = (this.bars ??= new Map());
      let bar = this.lastBar ?? 1;
      const startOf = (b) => { let v = cache.get(`s${b}`); if (v === undefined) { v = clock.barStart(b); cache.set(`s${b}`, v); } return v; };
      if (startOf(bar) > at) bar = 1;
      while (startOf(bar + 1) <= at) bar++;
      this.lastBar = bar;
      let info = cache.get(bar);
      if (!info) {
        const line = startOf(bar), now = this.#whole(clock.framesPerQuarterAt(line));
        info = { line, now, prev: bar === 1 ? now : this.#whole(clock.framesPerQuarterAt(startOf(bar - 1))) };
        cache.set(bar, info);
      }
      return bar === 1 ? info.now : this.#slide(info.prev, info.now, at - info.line, 0.01);
    }
    const { since, before, moved, moves } = this.#piece(at), quarter = clock.framesPerQuarterAt(at);
    return this.#slide(moved ? this.#any(before) : this.#whole(before), moves ? this.#any(quarter) : this.#whole(quarter), at - since, 0.05);
  }
}

const clampInt = (v) => Math.max(-2147483648, Math.min(2147483647, v));
const idiv = (a, b) => Math.trunc(a / b);   // C# long division

/** The delay applied to a sound that starts where the block does, or null when it is not written plainly. */
export function applyDelayOnClock(audio, params, clock) {
  if (!delayOnClock(params)) return null;
  if (word(params.enabled, 'on') === 'off') return audio;
  const rate = audio.sampleRate, frames = audio.channels[0].length, float = floatAll();
  const feedback = Math.max(0, Math.min(9000, hundredths(word(params.feedback, '35'), 3500))), mix = Math.max(0, Math.min(10000, hundredths(word(params.mix, '30'), 3000)));
  const { note, step } = syncOf(params.sync), cycles = DELAY_CYCLES[note] ?? 0;
  const follows = cycles > 0 ? new SyncedDelayTwin(clock, 4 / cycles, step, rate) : null;
  const fixedLength = Math.max(1, Math.trunc(Math.max(100, Math.min(200000, hundredths(word(params.time, '250 ms'), 25000))) * rate / 100000));
  const channels = audio.channels.map((source) => {
    const x = float ? Float64Array.from(source, (v) => v * 32768) : Int32Array.from(source, (v) => Math.round(v * 32768));
    const echo = float ? new Float64Array(frames) : new Float64Array(frames), out = new Float32Array(frames);
    if (follows) {
      const between = (s, a, frac) => (float ? s[a] + (((a > 0 ? s[a - 1] : 0) - s[a]) * frac / 65536) : s[a] + Math.floor(((a > 0 ? s[a - 1] : 0) - s[a]) * frac / 65536));
      for (let i = 0; i < frames; i++) {
        const q16 = Math.trunc(follows.at(i) * 65536), at = i - Math.floor(q16 / 65536), frac = q16 % 65536;
        if (at >= 0) {
          echo[i] = float ? between(x, at, frac) + (between(echo, at, frac) * feedback / 10000.0)
            : clampInt(between(x, at, frac) + idiv(between(echo, at, frac) * feedback, 10000));
        }
      }
    } else {
      for (let i = fixedLength; i < frames; i++) echo[i] = float ? x[i - fixedLength] + (echo[i - fixedLength] * feedback / 10000.0) : x[i - fixedLength]
        + idiv(echo[i - fixedLength] * feedback, 10000);
    }
    for (let i = 0; i < frames; i++) {
      if (float) out[i] = Math.fround((x[i] + (echo[i] * mix / 10000.0)) / 32768);
      else out[i] = Math.max(-32768, Math.min(32767, clampInt(x[i] + idiv(echo[i] * mix, 10000)))) / 32768;
    }
    return out;
  });
  return { sampleRate: rate, channels };
}
