// The notes of a bar in which an instrument has no clip (`synth lead at 1 for 1, 3 for 1`): the browser twin of GapNotes and PlayedNotes in the build. No DOM.
import { restarts } from './clip-places.mjs';
import { blockVersion } from './drum-grid.mjs';
import { hasNewReading } from './sound-words.mjs';

/** GapNotes.PlayedOn: the instruments of ample 3 that played such notes; their own word can keep them. A tracker is not one of them: it asks its bars itself. */
export const GAP_TYPES = new Set(['delay-llama', 'drum-voice', 'macro', 'mda-dx10', 'mda-epiano', 'mda-piano', 'modal', 'physical', 'plugin-instrument', 'sampler', 'sequencer', 'synth']);
/** GapNotes.GaveOn: the blocks that give notes; from ample 4 on they give none in a gap of theirs, so whatever reads them is silent there. */
export const GIVING_TYPES = new Set(['arpeggiator', 'chord', 'fire', 'marbles', 'midi-clip', 'midi-humanize', 'quantize', 'strum', 'transpose']);

/** GapNotes.RangOn: a guitar has never strummed there, but up to ample 3 its last strum before a gap rang until the next one (guitar-core.mjs). */
const RINGING_TYPES = new Set(['guitar']);

/**
 * The instruments that have never played them in a build, or that came with ample 4. The preview of a song of ample 1 to 3 stays as it was. The word of a bass, a gm and a piano is about a
 * glide behind the gap only, which no instrument of the browser plays.
 */
const ALWAYS_SILENT = new Set(['bass', 'gm', 'miauw', 'opl', 'piano']);

/** GapNotes.HasGap: whether there is a bar without a clip between two of the clips. */
export function hasGap(parts) {
  let end = Infinity;
  for (const { at, length } of [...(parts ?? [])].sort((a, b) => a.at - b.at)) {
    if (at > end) return true;
    end = Math.max(end === Infinity ? 0 : end, at + length);
  }
  return false;
}

/**
 * GapNotes.Silences: whether a block begins nothing in a gap between its clips. node: { tpl, parts, params, ampleVersion, ... }; version: the version of its song. clock: the song has later
 * tempos or meters: the build puts the notes of the clips on the clock and no other (ClockNotes), whatever the word says; a sequencer reads its word there too.
 */
export function silencesGaps(node, version, clock = false) {
  if (!hasGap(node?.parts)) return false;
  if (GIVING_TYPES.has(node.tpl)) return !(node.tpl === 'midi-clip' && restarts(node.params)) && hasNewReading('gap-notes', node.params, blockVersion(node, version));
  if (clock && node.tpl !== 'sequencer') return true;   // no rule for a tracker: it asks its bars itself
  const own = blockVersion(node, version);
  return GAP_TYPES.has(node.tpl) || RINGING_TYPES.has(node.tpl) ? hasNewReading('gap-notes', node.params, own) : ALWAYS_SILENT.has(node.tpl) && own >= 4;
}

/** GapNotes.GapBars of a block that leaves them out: the bars as numbers, counted from its first clip. */
export function gapBarList(node, version) {
  return silencesGaps(node, version) ? gapsOf(node.parts) : [];
}

/** GapNotes.GapBars: the bars between the clips, counted from the first one. */
export function gapsOf(parts) {
  if (!hasGap(parts)) return [];
  const from = Math.min(...parts.map((p) => p.at)), end = Math.max(...parts.map((p) => p.at + p.length));
  return Array.from({ length: end - from }, (_, i) => i + 1).filter((bar) => !parts.some((p) => bar + from - 1 >= p.at && bar + from - 1 < p.at + p.length));
}

/** The bars that lie in a gap, counted from the first clip (as the notes and a sequence count them), as a test of a bar; null when nothing falls away. */
export function gapBars(node, version, clock = false) {
  if (!silencesGaps(node, version, clock)) return null;
  const { parts } = node, origin = Math.min(...parts.map((p) => p.at)), end = Math.max(...parts.map((p) => p.at + p.length));
  return (bar) => { const at = bar + origin - 1; return at > origin && at < end && !parts.some((p) => at >= p.at && at < p.at + p.length); };
}

/**
 * PlayedNotes.Of and Given: the notes an instrument plays, or a clip or another note block gives; the same list when nothing falls away. A note that is held over the gap begins behind it, so it is no
 * tied piece there. The build also takes the glide (port) off the first note behind a gap; no instrument of the browser
 * reads a port, every note is struck here, so there is nothing to take off.
 */
export function playedNotes(node, notes, version, clock = false) {
  const silent = notes ? gapBars(node, version, clock) : null;
  if (!silent) return notes;
  const begins = (note) => note.tie && !note.beat && silent(note.bar - 1);
  return notes.filter((note) => !silent(note.bar)).map((note) => (begins(note) ? { ...note, tie: false } : note));
}
