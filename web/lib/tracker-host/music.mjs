// What the tracker editor plays: the song from any place, one pattern again and again, or only the keys. The twin of src/Ample.Serendipity/Tracker/TrackerMusicMaker.cs
// (without plugins: a browser has none, so their slots are silent) and of TrackerLiveEdit.PlaceOf.
import { TrackerPlayer, trackerTimeline } from '../tracker/index.mjs';
import { trackerCell } from '../tracker/model/cell.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { trackerPattern, trackerSequence } from '../tracker/model/pattern.mjs';
import { samenessUntil } from '../tracker/playing/sameness.mjs';
import { TrackerTail, trackerPlayOptions } from '../tracker/playing/options.mjs';
import { rowIndexAt } from './follow.mjs';
import { SongClock } from '../song-clock.mjs';
import { readTrackerSettings } from './settings.mjs';

const TEMPO = 1_250_000, SPEED = 6, QUIET_ROWS = 64;
const LIMITS = TrackerLimitsK.Server;

/**
 * A maker for one sound output. loaded: { module, names, missing }; block: the block of the song ({ params, sections, notes }) or null for a file by itself;
 * clock: { rate, samplesPerBar, beatsPerBar, tempoMilli } of that block. said collects what a person should know.
 */
export class TrackerMusicMaker {
  /** prepare(module, options, limits, signal) gives the plan: from the song itself, or from a walk that another thread did (walked.mjs). */
  constructor(rate, prepare = TrackerPlayer.prepare) {
    this.rate = rate;
    this.prepare = prepare;
    this.said = [];
  }

  #options(loaded, block, clock, signal) {
    const plain = trackerPlayOptions({ sampleRate: this.rate });
    if (!block) return plain;
    const own = { ...clock, rate: this.rate, samplesPerBar: Math.max(1, Math.floor(clock.samplesPerBar * this.rate / clock.rate)) };
    if (clock.song) own.song = SongClock.of(clock.song.project, this.rate).from(clock.song.first + 1);
    const settings = readTrackerSettings(block, loaded, own, 0, LIMITS, signal);
    if (settings.problems.length > 0) {
      this.said.push(settings.problems[0].message);
      return plain;
    }
    if (loaded.module.plugins.length > 0 && settings.pluginsOn) this.#noPlugins(loaded.module);
    return { ...settings.options, sampleRate: this.rate, laneOfChannel: [], laneOfInstrument: [], maxFrames: 2 ** 28 };
  }

  #noPlugins(module) {
    if (module.plugins.some((p) => p.library !== '')) this.said.push('A browser has no plugins, so their part is only heard after a build. The native Studio also plays them live, approximate.');
  }

  /** The order list from its start or from a place [order, row]. */
  song(loaded, block, clock, sequence, start = null, signal = null) {
    let options = this.#options(loaded, block, clock, signal);
    if (sequence >= 0 && sequence !== options.sequence) options = { ...options, sequence, startOrder: 0, startRow: 0, endOrder: -1, endRow: 0 };
    if (start) options = { ...options, startOrder: start[0], startRow: start[1], endOrder: -1, endRow: 0 };
    return this.#made(this.prepare(loaded.module, options, LIMITS, signal), -1, signal);
  }

  /** what the editor plays: { sequence, start: [order, row], pattern, near }; state: { loaded, block, clock }. */
  of({ loaded, block, clock }, what, signal = null) {
    return what.pattern >= 0 ? this.pattern(loaded, block, clock, what.pattern, what.near ?? null, signal)
      : this.song(loaded, block, clock, what.sequence, what.start ?? null, signal);
  }

  /** One pattern by itself, at the tempo and speed that near (a row of the song) has. */
  pattern(loaded, block, clock, pattern, near = null, signal = null) {
    const first = loaded.module.sequences[0];
    const alone = trackerSequence('', Uint16Array.of(pattern), 0, near?.tempoTenThousandths ?? first?.tempo ?? TEMPO, near?.speed ?? first?.speed ?? SPEED);
    const options = {
      ...this.#options(loaded, block, clock, signal), sequence: 0, startOrder: 0, startRow: 0, endOrder: -1, endRow: 0, repeats: 0, tail: TrackerTail.Cut,
    };
    return this.#made(this.prepare({ ...loaded.module, sequences: [alone] }, options, LIMITS, signal), pattern, signal);
  }

  /** The module without music, so that only what the keys play is heard. */
  keys(loaded, block, clock, signal = null) {
    const { module } = loaded, channels = Math.max(1, module.channels.length), empty = trackerCell(0, 0, 0, 0, 0, 0);
    const quiet = trackerPattern(QUIET_ROWS, channels, new Array(QUIET_ROWS * channels).fill(empty));
    const first = module.sequences[0] ?? trackerSequence('', Uint16Array.of(), 0, TEMPO, SPEED);
    const silent = { ...module, patterns: [...module.patterns, quiet], sequences: [{ ...first, orders: Uint16Array.of(module.patterns.length), restart: 0 }] };
    const options = {
      ...this.#options(loaded, block, clock, signal), sequence: 0, startOrder: 0, startRow: 0, endOrder: -1, endRow: 0, repeats: -1, mutedChannels: [], soloChannels: [],
      notes: [], playPatterns: true, maxFrames: 2 ** 25,
    };
    return this.#made(this.prepare(silent, options, LIMITS, signal), -1, signal);
  }

  #made(plan, pattern, signal) {
    return { plan, rows: plan.options.repeats < 0 ? [] : plan.open?.rows ?? trackerTimeline.rows(plan, signal), pattern };
  }
}

const ordersOf = (plan) => plan.module.sequences[plan.options.sequence]?.orders ?? [];

// where an order of one list is in another. The same pattern several times in a row: a copy that was put in cannot be told from the others, so the place moves with the back
function orderIn(before, after, order) {
  const least = Math.min(before.length, after.length);
  let head = 0, tail = 0;
  while (head < least && before[head] === after[head]) head++;
  while (tail < least - head && before[before.length - tail - 1] === after[after.length - tail - 1]) tail++;
  if (order < 0 || order >= before.length) return -1;
  if (order >= before.length - tail) return order + after.length - before.length;
  if (order < head) return order;
  return after.length === before.length ? order : -1;
}

/** Where the music goes on in another version of it: the same visit of the same row, as far into it. rows: the time lines of both plans. */
export function placeInNew(before, after, frame, beforeRows, afterRows) {
  if (frame <= samenessUntil(before, after) || !before.options.playPatterns || !after.options.playPatterns) return frame;
  const at = rowIndexAt(beforeRows, frame);
  if (at < 0 || frame >= before.lengthFrames) return frame;
  const row = beforeRows[at], order = orderIn(ordersOf(before), ordersOf(after), row.order);
  if (order < 0) return frame;
  let visit = 0, found = -1;
  for (let i = 0; i < at; i++) if (beforeRows[i].order === row.order && beforeRows[i].row === row.row) visit++;
  for (let i = 0; i < afterRows.length; i++) {
    if (afterRows[i].order !== order || afterRows[i].row !== row.row) continue;
    found = i;
    if (visit-- === 0) break;
  }
  if (found < 0) return frame;
  const start = afterRows[found].frame, end = found + 1 < afterRows.length ? afterRows[found + 1].frame : after.lengthFrames;
  return start + Math.max(0, Math.min(frame - row.frame, end - start - 1));
}
