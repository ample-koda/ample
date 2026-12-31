// The loop of a midi-clip (off, on, N times, until bar N), for the clips whose notes the browser works out itself: those with a pipeline. The twin of ClipLoop (ClipShorthand.cs) and
// LoopCount.cs: from ample 4 on `loop N` plays N times; older songs played N times N, which `loop-count ample-legacy-v0.3.1` keeps. spec-tests/clip-loop/cases.json holds both to it. No DOM.

import { restarts } from './clip-places.mjs';
import { isExpression } from './note-pipeline.mjs';

/** LoopCount.Legacy: the word of the N times N of ample 3 and older. */
export const LOOP_COUNT_LEGACY = 'ample-legacy-v0.3.1';
const word = (value) => String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();

/** ClipLoop.TryParse: { plays, until }, null for a clip without a loop or with one that cannot be read. */
export function readLoop(value) {
  const text = word(value).toLowerCase();
  if (text === 'off') return { plays: 1, until: Infinity };
  if (text === 'on') return { plays: Infinity, until: Infinity };
  const [, until, digits] = /^(until\s+)?(\d+)$/.exec(text) ?? [];
  const n = Number(digits);
  if (!digits || n < 1 || n > 512) return null;
  return until ? { plays: Infinity, until: n } : { plays: n, until: Infinity };
}

/** The bars of the take of a clip (NoteFlow.LoopTakeBars): from its first placement to the end of its last one, else its bars, else 8. */
export function takeBars(parts, params) {
  if (parts?.length) return Math.max(...parts.map((p) => p.at + p.length)) - Math.min(...parts.map((p) => p.at));
  const said = word(params?.bars);
  return /^\d+$/.test(said) && Number(said) > 0 ? Number(said) : 8;
}

/** ClipLoop.Apply: the notes ({ bar, ... }, bar from 1) up to their last bar, played again as the loop says; what falls behind the clip or behind `until` is left out. */
export function loopNotes(notes, loop, bars, most = 20000) {
  if (!loop || !notes?.length) return notes;
  const period = Math.max(...notes.map((n) => n.bar)), limit = Math.min(bars, loop.until), made = [];
  for (let copy = 0; copy < loop.plays && copy * period < limit; copy++) {
    for (const n of notes) {
      if (n.bar + copy * period > limit) continue;
      if (made.length >= most) return made;
      made.push(copy ? { ...n, bar: n.bar + copy * period, copy } : n);
    }
  }
  return made;
}

/** LoopCount.Times: how often a clip with a pipeline and `loop N` plays, or 0 for a clip the two readings play the same. */
export function loopTimes(type, params) {
  if (type !== 'midi-clip' || restarts(params) || !isExpression(params?.notes ?? '')) return 0;
  const loop = readLoop(params.loop);
  return loop && loop.plays > 1 && Number.isFinite(loop.plays) ? loop.plays : 0;
}

/** LoopCount.KeepLegacy: the step from ample 3. */
export const keepLoopCountLegacy = (type, params) => (params['loop-count'] === undefined && loopTimes(type, params) ? { ...params, 'loop-count': LOOP_COUNT_LEGACY } : params);

/**
 * The notes a pipeline made, with the loop of the clip. params went through the steps of the version of the song (playedParams), so an older clip carries the old word.
 * places: the placements of a clip that begins again at each or hides bars at its start (notePlaces), or null.
 */
export function pipelineLoop(notes, params, parts, places) {
  const loop = readLoop(params.loop), bars = places ? Math.max(...places.map((p) => (p.from ?? 0) + (Number.isFinite(p.bars) ? p.bars : takeBars(parts, params)))) : takeBars(parts, params);
  const once = loopNotes(notes, loop, bars);
  return loopTimes('midi-clip', params) && word(params['loop-count']) === LOOP_COUNT_LEGACY ? loopNotes(once, loop, bars) : once;
}
