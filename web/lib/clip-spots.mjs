// Where a clip of the Playlist begins: a bar and a part of it. The language places a block on whole bars, so a clip that begins inside a bar is written as its bar and a shift marked
// `of=clip` (notes) or `of clip` (a shift block behind a block of sound); see src/Ample.Language/PlacedClips.cs, the twin of the reading half. spec-tests/clip-places/cases.json holds both to
// it. Every view reads the place of a clip here (placedClips) and writes it as the whole list of clips of the block (clipLayout, the edit clip.layout). When the language gets `at 9.3`, only
// this file and its twin change (plan/nectar/followups/clip-places.md). Pure: no DOM. @ample:clip-spots
import { LAST_BAR } from './part-editing.mjs';

const TERM = new RegExp(String.raw`( \|> merge\()?([\w-]+|"[^"]+")\.notes \|> (?:bars\(([1-9]\d{0,3})\.\.=([1-9]\d{0,3})\)|beats\((\d{1,5}(?:\.\d{1,6})?)\.\.(\d{1,5}(?:\.\d{1,6})?)\))`
  + String.raw` \|> shift\((\d{1,4})bars, of=clip\)(?: \|> shift\((\d{1,5}(?:\.\d{1,6})?)beats, of=clip\))?(\))?`, 'y');
const six = (value) => Math.round(value * 1e6) / 1e6;
const valueOf = (block, name) => String((block?.parameters ?? []).findLast((p) => p.name === name)?.value ?? '').trim().replace(/^"|"$/g, '').trim();
const firstBar = (block) => (block?.parts?.length ? Math.min(...block.parts.map((p) => p.at)) : null);

/** The clips a midi-clip holds: { pattern, clips: [{ bar, beat, beats, from }] } in quarter notes, or null when a person wrote its notes. */
export function readHolder(holder, beatsPerBar) {
  const notes = valueOf(holder, 'notes');
  if (!notes.includes('of=clip')) return null;
  const origin = firstBar(holder) ?? 1, clips = [];
  let pattern = null;
  for (let at = 0; at < notes.length;) {
    TERM.lastIndex = at;
    const m = TERM.exec(notes);
    if (!m || !!m[1] !== clips.length > 0 || !!m[1] !== !!m[9]) return null;
    const name = m[2].replace(/^"|"$/g, '');
    if (pattern !== null && pattern !== name) return null;
    pattern = name;
    const from = m[3] ? (Number(m[3]) - 1) * beatsPerBar : six(Number(m[5]) - 1);
    const beats = m[3] ? Number(m[4]) * beatsPerBar - from : six(Number(m[6]) - 1 - from), beat = Number(m[8] ?? 0);
    if (from < 0 || beats <= 0 || beat >= beatsPerBar) return null;
    clips.push({ bar: origin + Number(m[7]), beat, beats, from });
    at += m[0].length;
  }
  return pattern === null ? null : { pattern, clips };
}

/**
 * The clips of a block that is heard, when they do not all lie on whole bars: { holder, pattern, clips: [{ bar, beat, beats, from }] }; null when its header says them.
 * @param {Map<string, object>} blocks the blocks of the song by name @param {string} player @param {{ beatsPerBar?: number, tempo?: number, even?: boolean }} song even: every bar is as long
 */
export function placedClips(blocks, player, { beatsPerBar = 4, tempo = 120, even = true } = {}) {
  const own = blocks.get(player);
  if (!own || !even) return null;
  let holder = own;
  for (let guard = 0; guard < 16 && holder && (holder === own || holder.type !== 'midi-clip'); guard++) {
    const next = holder.froms?.find((f) => !f.disabled && f.input === 'notes');
    holder = next ? blocks.get(next.block) : null;
  }
  if (holder?.type === 'midi-clip' && holder !== own) {
    const read = readHolder(holder, beatsPerBar);
    if (!read) return null;
    const moved = own.parts?.length ? firstBar(own) - (firstBar(holder) ?? 1) : 0;
    return { holder: holder.name, pattern: read.pattern, clips: read.clips.map((c) => ({ ...c, bar: c.bar + moved })) };
  }
  if (own.parts?.length !== 1) return null;
  const shift = [...blocks.values()].find((b) => b.type === 'shift' && valueOf(b, 'of') === 'clip' && b.froms?.some((f) => !f.disabled && f.block === player));
  if (!shift) return null;
  const whole = own.parts[0].length * beatsPerBar, end = valueOf(own, 'end').replace(/s$/, '');
  const cut = own.type === 'import-audio' && end !== '' && Number.isFinite(Number(end))
    ? Math.round((Number(end) - (Number(valueOf(own, 'start').replace(/s$/, '')) || 0)) * tempo / 60 * 1000) / 1000 : whole;
  return { holder: shift.name, pattern: player, clips: [{ bar: own.parts[0].at, beat: Number(valueOf(shift, 'beats')) || 0, beats: cut > whole - beatsPerBar && cut < whole ? cut : whole, from: 0 }] };
}

/** Where a place in the song (a bar with a part) lies in a pattern, in quarter notes, when a midi-clip places its clips; null when none sounds there, undefined when nothing places it. */
export function patternBeatAt(blocks, pattern, bar, beatsPerBar) {
  let placed = false;
  for (const holder of blocks) {
    const read = holder.type === 'midi-clip' ? readHolder(holder, beatsPerBar) : null;
    if (read?.pattern !== pattern) continue;
    placed = true;
    for (const c of read.clips) { const into = (bar - barOfSpot(c, beatsPerBar)) * beatsPerBar; if (into >= 0 && into < c.beats) return c.from + into; }
  }
  return placed ? null : undefined;
}

/** The place of a clip as one number: 9.5 is halfway bar 9. */
export const barOfSpot = (spot, beatsPerBar) => spot.bar + spot.beat / beatsPerBar;

/** The bar and the quarter notes into it of such a number. */
export function spotOfBar(at, beatsPerBar) {
  const quarters = six((at - 1) * beatsPerBar), bar = Math.floor(quarters / beatsPerBar + 1e-9);
  return { bar: bar + 1, beat: six(quarters - bar * beatsPerBar) };
}

/** How a place is said: "bar 9", "bar 9, beat 3", "bar 9, beat 3.5". */
export function saidSpot(at, beatsPerBar) {
  const { bar, beat } = spotOfBar(at, beatsPerBar);
  return beat ? `bar ${bar}, beat ${Math.round((beat + 1) * 1000) / 1000}` : `bar ${bar}`;
}

/** How a length in bars is said: "4 bars", "1 beat". */
export function saidLength(bars, beatsPerBar) {
  const beats = six(bars * beatsPerBar), whole = Math.floor(beats / beatsPerBar + 1e-9), rest = Math.round((beats - whole * beatsPerBar) * 1000) / 1000;
  const text = [whole ? `${whole} bar${whole === 1 ? '' : 's'}` : '', rest ? `${rest} beat${rest === 1 ? '' : 's'}` : ''].filter(Boolean).join(' and ');
  return text || '0 bars';
}

const isWhole = (value) => Math.abs(value - Math.round(value)) < 1e-6;

/** Whether a list of clips needs places inside a bar. */
export const needsSpots = (list) => list.some((c) => !isWhole(c.at) || !isWhole(c.length));

// the list of clips a block should have: [{ clip, at, length, skip }] in bars, `clip` the clip that is there and that this one plays
export const listOf = (clips) => clips.map((c) => ({ clip: c.index, at: c.at, length: c.length, skip: 0 }));
export const moved = (list, indexes, delta) => list.map((c) => (indexes.includes(c.clip) ? { ...c, at: c.at + delta } : c));
export const copied = (list, indexes, delta) => [...list, ...moved(list.filter((c) => indexes.includes(c.clip)), indexes, delta)];
export const without = (list, indexes) => list.filter((c) => !indexes.includes(c.clip));
export const sized = (list, index, length) => list.map((c) => (c.clip === index ? { ...c, length } : c));
/** Cuts a clip in two at a place; null when the place is not inside it. */
export function cut(list, index, at) {
  const clip = list.find((c) => c.clip === index);
  if (!clip || !(at > clip.at + 1e-6 && at < clip.at + clip.length - 1e-6)) return null;
  return [...sized(list, index, at - clip.at), { clip: index, at, length: clip.at + clip.length - at, skip: clip.skip + at - clip.at }];
}

/** Why a list cannot be, or null. The song says the rest. */
export function spotsProblem(list) {
  if (list.some((c) => c.at < 1 - 1e-6)) return 'A clip starts at bar 1 or later.';
  if (list.some((c) => c.length < 1e-6)) return 'A clip has a length.';
  if (list.some((c) => c.at + c.length - 1 > LAST_BAR + 1e-6)) return `A clip ends by bar ${LAST_BAR}.`;
  const sorted = [...list].sort((a, b) => a.at - b.at);
  return sorted.some((c, i) => i > 0 && c.at < sorted[i - 1].at + sorted[i - 1].length - 1e-6) ? 'Two clips of one block may not overlap.' : null;
}

/** The edit that gives a block these clips (docs/song-edits.md). */
export const clipLayout = (block, list, beatsPerBar) => ({
  type: 'clip.layout',
  block,
  clips: list.map((c) => ({ clip: c.clip, ...spotOfBar(c.at, beatsPerBar), beats: six(c.length * beatsPerBar), ...(c.skip ? { skip: six(c.skip * beatsPerBar) } : {}) })),
});

/** Rounds a place or a distance to a grid in bars; the grid of whole bars counts from bar 1. */
export const toGrid = (value, step) => Math.round(value / step) * step;
