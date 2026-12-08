import { StableRng } from './stable-rng.mjs';
import { continuedPieces, keepsTies } from './note-frames.mjs';

const integer = (value, fallback) => Number.isFinite(Number.parseInt(value, 10)) ? Number.parseInt(value, 10) : fallback;

/** Applies AMPLE's seeded humanize transform using the exact effective block seed returned by the engine.
 *  params are the played values (stepParams): ties join (ample 2) leaves a tied piece in place and the note it continues keeps its end;
 *  restrike (an ample 1 block without the word, as 0.1.32) moves the piece like any other note.
 *  `beatsPerBar`: the song's bar; meter ample-legacy-v0.1.32 (an ample 1 song) keeps four beats, as 0.1.32 did (MidiEffects.LastBeat). */
export function humanizeMidiEvents(input, params, seed, beatsPerBar = 4) {
  const last = (params.meter === 'ample-legacy-v0.1.32' ? 4 : beatsPerBar) - 0.01;
  const root = JSON.parse(JSON.stringify(typeof input === 'string' ? JSON.parse(input) : input));
  if (params.enabled === 'off') return root;
  const velocity = Math.max(0, Math.min(60, integer(params.velocity, 10))), timing = Math.max(0, Math.min(200, integer(params.timing, 20)));
  const rng = new StableRng(BigInt.asUintN(64, BigInt(seed)) ^ 0x48554D414E495A45n);
  const pieces = keepsTies(params) ? continuedPieces(root.notes || [], beatsPerBar) : new Map();
  const heads = new Set(pieces.values());
  for (const note of root.notes || []) {
    const dv = Number(rng.next() >> 40n) % ((2 * velocity) + 1) - velocity;
    const dt = Number(rng.next() >> 40n) % ((2 * timing) + 1) - timing;
    if (pieces.has(note)) continue;
    note.velocity = Math.max(1, Math.min(127, integer(note.velocity, 96) + dv));
    const was = Number(note.beat || 0);
    note.beat = Math.max(0, Math.min(last, was + (dt / 1000)));
    delete note.tick;
    if (heads.has(note)) { note.beats = Number((Number(note.beats ?? 4) - (note.beat - was)).toFixed(9)); delete note.ticks; }
  }
  return root;
}
