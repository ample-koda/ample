// Where a clip of an instrument gets no notes because of a gap in what gives them, for the Playlist: the browser twin of NoteGaps (src/Ample.Language). Only what the text says for
// certain: with several sources (`a.notes |> merge(b.notes)`) all of them have a gap there, and a formula that moves notes is not read. spec-tests/clip-placements/note-gaps.json holds
// both to it. No DOM. @ample:note-gaps
import { readLoop } from './clip-loop.mjs';
import { restarts } from './clip-places.mjs';
import { hiddenBars } from './clip-window.mjs';
import { GIVING_TYPES, gapBarList, gapsOf } from './played-notes.mjs';

const TOGETHER = /^\s*[\w-]+\.notes(\s*\|>\s*(merge\(\s*[\w-]+\.notes\s*\)|transpose\([^()]*\)))*\s*$/;
const NONE = new Map();
const valueOf = (block, name) => String((block.parameters ?? []).findLast((p) => p.name === name)?.value ?? '').trim().replace(/^"|"$/g, '').trim();
const auto = (block) => (block.parts ?? []).some((p) => !(Number(p.length) > 0));

/** A block that has something of its own to play next to the notes: a drum voice with a pattern, a tracker that plays its patterns. */
const soundsWithoutNotes = (b) => (b.type === 'drum-voice' && valueOf(b, 'pattern') !== '') || (b.type === 'tracker' && ['patterns', 'both'].includes(valueOf(b, 'play')));

/** The bars, counted in the time of the notes, in which the one notes input of a block gets nothing: Map of bar to the names of the blocks with the gap. */
function feedOf(block, blocks, version, seen) {
  const feeds = (block.froms ?? []).filter((f) => !f.disabled && f.input === 'notes');
  const giver = feeds.length === 1 && feeds[0].output === 'notes' ? blocks.get(feeds[0].block) : null;
  return giver ? givenBy(giver, blocks, version, seen) : NONE;
}

function givenBy(giver, blocks, version, seen) {
  if (!GIVING_TYPES.has(giver.type) || seen.size > 1000 || auto(giver) || (giver.flags ?? []).includes('disabled') || seen.has(giver.name)) return NONE;
  seen.add(giver.name);
  const params = Object.fromEntries((giver.parameters ?? []).map((p) => [p.name, p.value]));
  const silent = new Map(giver.type === 'midi-clip' ? behind(sourcesOf(giver, blocks, version, seen), hiddenBars(params)) : feedOf(giver, blocks, version, seen));
  const node = { tpl: giver.type, parts: giver.parts, params, ampleVersion: giver.ampleVersion, hasSections: (giver.sections ?? []).length > 0 };
  // a clip whose notes begin again at every placement has none in between, in every version
  const again = giver.type === 'midi-clip' && restarts(params);
  for (const bar of again ? gapsOf(giver.parts) : gapBarList(node, version)) silent.set(bar, [...(silent.get(bar) ?? []), giver.name]);
  seen.delete(giver.name);
  return silent;
}

/** A clip that hides bars at its start hears what comes in that many bars earlier; what falls before bar 1 is not heard. Its own gaps stay where they are. */
const behind = (silent, hidden) => (hidden ? [...silent].filter(([bar]) => bar > hidden).map(([bar, by]) => [bar - hidden, by]) : silent);

/** The clips a formula takes together without moving a note: silent where every one of them is. */
function sourcesOf(clip, blocks, version, seen) {
  const text = String((clip.parameters ?? []).findLast((p) => p.name === 'notes')?.value ?? '');
  // notes that begin again (loop, placements restart) do not stay in the bar of the clip they come from
  if (!TOGETHER.test(text) || valueOf(clip, 'placements') === 'restart' || readLoop(valueOf(clip, 'loop'))?.plays > 1) return NONE;
  let all = null;
  for (const [, name] of text.matchAll(/([\w-]+)\.notes/g)) {
    const source = blocks.get(name), one = source ? givenBy(source, blocks, version, seen) : NONE;
    all = all === null ? one : new Map([...all].filter(([bar]) => one.has(bar)).map(([bar, by]) => [bar, [...new Set([...by, ...one.get(bar)])]]));
  }
  return all ?? NONE;
}

/**
 * NoteGaps.SilentBars: the bars in which a block gets no notes because of a gap in what gives them, counted from its first clip as the notes are. A guitar stops its last strum there
 * (PlayedNotes.StrumStops); a bar without a chord in a clip that is placed there is none of them. blocks: Map of name to a block of the document.
 */
export function silentBars(blocks, version, instrument) {
  const block = blocks.get(instrument);
  return block ? [...feedOf(block, blocks, version, new Set()).keys()].sort((a, b) => a - b) : [];
}

/**
 * NoteGaps.Of: the bars of a clip in which its instrument gets no notes, [{ at, length, by }] in bars of the song, joined where they follow each other with the same blocks.
 * blocks: Map of name to a block of the document; version: that of the song; instrument: the name of the block that plays; at, length: its clip in whole bars.
 */
export function noteGaps(blocks, version, instrument, at, length) {
  const block = blocks.get(instrument);
  if (!block || GIVING_TYPES.has(block.type) || soundsWithoutNotes(block) || auto(block)) return [];
  const silent = feedOf(block, blocks, version, new Set());
  if (!silent.size) return [];
  // the notes count from the first clip of the block; a tracker that begins again reads them from their first bar in every clip
  const again = block.type === 'tracker' && valueOf(block, 'placements') === 'restart';
  const origin = again ? at : block.parts?.length ? Math.min(...block.parts.map((p) => p.at)) : 1;
  const gaps = [];
  for (let bar = at; bar < at + length; bar++) {
    const by = silent.get(bar - origin + 1), last = gaps.at(-1);
    if (!by) continue;
    if (last && last.at + last.length === bar && last.by.join('\n') === by.join('\n')) last.length++;
    else gaps.push({ at: bar, length: 1, by });
  }
  return gaps;
}
