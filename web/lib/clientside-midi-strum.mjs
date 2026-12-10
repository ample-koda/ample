import { strumDelays } from './note-pipeline.mjs';
import { continuedPieces, keepsTies } from './note-frames.mjs';

const integer = (value, fallback) => Number.isFinite(Number.parseInt(value, 10)) ? Number.parseInt(value, 10) : fallback;
const micro = (beats) => Math.round(Number(beats) * 1_000_000);

/**
 * Applies AMPLE's strum block (twin of MidiEffects.Strum in src/Ample.Audio/Engine/MidiEffects.cs): the notes that start together are spread
 * over a short time by the shared rule strumDelays. The seed is only used when loose is on. A note delayed past the end of its bar (beatsPerBar
 * beats, the song's meter) moves into the next bar. params are the played values (stepParams): ties join (ample 2) leaves a tied piece with the note
 * it continues, restrike (an ample 1 block without the word, as 0.1.32) strums the pieces at the bar line again.
 */
export function strumMidiEvents(input, params, seed, beatsPerBar = 4) {
  const barMicro = micro(beatsPerBar) > 0 ? micro(beatsPerBar) : 4_000_000;
  const root = JSON.parse(JSON.stringify(typeof input === 'string' ? JSON.parse(input) : input));
  if (params.enabled === 'off') return root;
  const spread = Math.max(0, Math.min(4000, integer(params.spread, 120))) * 1000, direction = params.direction || 'down';
  const key = params.loose === 'on' ? BigInt.asUintN(64, BigInt(seed)) ^ 0x5354525553484C4Fn : null;
  const chords = new Map(), pieces = keepsTies(params) ? continuedPieces(root.notes || [], beatsPerBar) : new Map();
  // the piece that goes on from each note (the first one in the order of the notes when two would): a tied chain is one note for the strum
  const next = new Map(), dropped = new Set();
  for (const note of root.notes || []) if (pieces.has(note) && !next.has(pieces.get(note))) next.set(pieces.get(note), note);
  for (const note of root.notes || []) {
    if (pieces.has(note)) continue;
    const id = `${note.bar ?? 1}:${micro(note.beat ?? 0)}`;
    if (!chords.has(id)) chords.set(id, { bar: note.bar ?? 1, beat: micro(note.beat ?? 0), notes: [] });
    chords.get(id).notes.push(note);
  }
  let chordIndex = 0;
  for (const chord of [...chords.values()].sort((a, b) => a.bar - b.bar || a.beat - b.beat)) {
    const ranked = chord.notes.map((note, i) => ({ note, i })).sort((a, b) => (a.note.pitch ?? 60) - (b.note.pitch ?? 60) || a.i - b.i).map((x) => x.note);
    const lowFirst = direction === 'down' || (direction === 'alternate' && chordIndex % 2 === 0);
    const delays = strumDelays(ranked.length, spread, lowFirst, key, `c:${chord.bar}:${chord.beat}`);
    ranked.forEach((note, i) => {
      if (delays[i] === 0) return;
      // ties join: a piece the delay passes completely is dropped, the piece it lands in is the attack (no longer a tie), so the note keeps its end
      let delay = delays[i];
      while (next.has(note) && delay >= micro(note.beats ?? 4)) {
        delay -= micro(note.beats ?? 4);
        dropped.add(note);
        note = next.get(note);
        delete note.tie;
      }
      const bar = note.bar ?? 1, length = micro(note.beats ?? 1);
      const at = micro(note.beat ?? 0) + delay;
      if (at >= barMicro) note.bar = bar + Math.floor(at / barMicro);
      note.beat = (at % barMicro) / 1_000_000;
      note.beats = Math.max(1, length - delay) / 1_000_000;
      delete note.tick;
      delete note.ticks;
    });
    if (ranked.length > 1) chordIndex++;
  }
  if (dropped.size) root.notes = root.notes.filter((note) => !dropped.has(note));
  return root;
}
