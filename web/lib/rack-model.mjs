// The channel rack of a whole song: one row for every instrument, in the order of the Playlist, so that both show the same instruments. A drums block gives a row per voice, a sequencer
// a row per channel, any other instrument a row with a small picture of its notes. AMPLE has no patterns over the whole song: a block has its own pattern, and the head of the block says
// which. Pure: no DOM; the Studio has the same rows in ChannelRackSong.cs (spec-tests/nectar/rack-rows.json). @ample:rack

import { gridWidth, parseDrums } from './stepseq-model.js';
import { MAIN, parsePatterns, parseSong } from './pattern-model.mjs';
import { noSound } from './seq-channel-model.mjs';
import { rowsOf, barsOfRow } from './seq-model.mjs';

/** The most rows one block gives: a kit of hundreds of voices keeps its rest behind the Patterns view. */
export const MOST_ROWS = 64;

/**
 * @param {object} model what derivePlaylist gives (lines, loose)
 * @param {{ typeOf: (block: string) => string | null, paramsOf: (block: string) => Record<string, string>, isSound: (block: string) => boolean, sequenceOf: (block: string) => object | null,
 *   stepsOf: (block: string) => number, versionOf: (block: string) => number, patternOf?: (block: string) => string | null,
 *   trackOf?: (block: string) => { mixer: string, track: number } | null }} song
 *   sequenceOf: the parsed sequence of a sequencer block; stepsOf: the steps of one bar; patternOf: the pattern of a sequencer that is chosen;
 *   trackOf: the strip a sound lands on (route-targets.mjs)
 * @returns {object[]} the rows: { kind: 'block' | 'voice' | 'channel' | 'notes' | 'sound', block, name, line, mixer: { id, lane } | null, ... }
 */
export function rackRows(model, song) {
  const rows = [];
  const add = (block, line) => {
    const type = song.typeOf(block);
    if (!type) return;
    // the Playlist ends a line at a mixer with two sounds or more; a mixer with one sound is a step of its line there, and has a strip all the same
    const track = line && !line.terminal ? song.trackOf?.(block) : null;
    const mixer = line?.terminal && line.port > 0 ? { id: line.terminal, lane: line.port - 1 } : track ? { id: track.mixer, lane: track.track - 1 } : null;
    const base = { block, line: line?.id ?? null, mixer };
    if (type === 'drums') { rows.push({ ...base, kind: 'block', type, name: block }, ...voices(block, base, song)); return; }
    if (type === 'sequencer') { rows.push({ ...base, kind: 'block', type, name: block }, ...channels(block, base, song)); return; }
    const clip = line?.noteSides.find((s) => s.instrument === block)?.steps.find((s) => song.typeOf(s) === 'midi-clip') ?? null;
    rows.push({ ...base, kind: clip ? 'notes' : 'sound', type, name: block, clip });
  };
  const seen = new Set();
  for (const line of model.lines) for (const s of line.sources) if (s.block && !seen.has(s.block)) { seen.add(s.block); add(s.block, line); }
  for (const { block } of model.loose) if (!seen.has(block) && song.isSound(block)) { seen.add(block); add(block, null); }
  return rows;
}

const swingNumber = (text) => { const n = Number(plain(text).replace('%', '')); return plain(text) === '' || !Number.isFinite(n) ? null : Math.max(0, Math.min(60, n)); };
const plain = (text) => String(text ?? '').trim().replace(/^"|"$/g, '').trim();
/**
 * The pattern of a drums block that the rack shows: { name, grid }. The chosen one; else the first of its song of patterns, because the plain pattern may not play at all; else the plain one, which is
 * called `pattern`.
 */
export function drumPattern(params, chosen = null) {
  const { patterns } = parsePatterns(plain(params.patterns)), first = parseSong(plain(params.song)).entries[0]?.name;
  for (const name of [chosen, first]) {
    if (name === MAIN) break;
    const own = patterns.find((p) => p.name === name);
    if (own) return { name: own.name, grid: own.grid };
  }
  return { name: MAIN, grid: plain(params.pattern) || 'beat-A' };
}

function voices(block, base, song) {
  const params = song.paramsOf(block), width = song.stepsOf(block);
  // a voice line (hat = every(4)) is worked out by the build: the rack shows the grid below it only when there is none
  const lines = Object.entries(params).filter(([, value]) => String(value).trimStart().startsWith('=')).map(([name]) => name);
  if (lines.length) return [{ ...base, kind: 'closed', name: lines.join(', '), why: 'These voices are written as formulas. Open the Patterns view to bake them to steps.' }];
  const open = drumPattern(params, song.patternOf?.(block)), text = open.grid, version = song.versionOf(block);
  const wide = gridWidth(text, width, version), parsed = parseDrums(text, wide, version);   // every bar of the pattern
  if (parsed.error) return [{ ...base, kind: 'closed', name: 'pattern', why: `The pattern cannot be shown as steps: ${parsed.error}.` }];
  const rows = parsed.voices.map((v, index) => ({ ...base, kind: 'voice', name: v.name, index, steps: [...v.steps].slice(0, wide),
    mute: !!v.mute, swing: v.swing >= 0 ? v.swing : null, width: wide, bar: width, pattern: open.name }));
  return rows.length > MOST_ROWS ? [...rows.slice(0, MOST_ROWS), { ...base, kind: 'closed', name: `${rows.length - MOST_ROWS} more`, why: 'The Patterns view shows every voice.' }] : rows;
}

function channels(block, base, song) {
  const seq = song.sequenceOf(block);
  if (!seq) return [{ ...base, kind: 'closed', name: 'sequence', why: 'This sequence cannot be read here. Open the sequencer to see what is wrong.' }];
  const chosen = song.patternOf?.(block), pattern = seq.patterns.find((p) => p.name === chosen) ?? seq.patterns[0];
  if (!seq.channels.length || !pattern) return [{ ...base, kind: 'closed', name: 'empty', why: 'This sequencer has no channel or no pattern yet. Open it to add one.' }];
  const written = rowsOf(seq, pattern), width = song.stepsOf(block);
  return seq.channels.slice(0, MOST_ROWS).map((c, index) => ({
    ...base, kind: 'channel', name: c.name, index, type: c.type, pattern: pattern.name, bars: pattern.bars, mute: c.settings.mute === 'on',
    swing: c.type === 'loop' ? undefined : swingNumber(c.settings.swing), width,
    noSound: noSound(c)?.tip,
    steps: c.type === 'drum' ? barsOfRow(written[c.name] ?? '', pattern.bars, width).flatMap((bar, at) => [...bar].map((value, step) => ({ bar: at, step, value }))) : null,
    text: c.type === 'drum' ? null : written[c.name] ?? '',
  }));
}

/**
 * The voices of a pattern with other steps for one of them. A voice of fewer steps than a bar (x... repeats) is written out over the bar first, as it plays, so that one step can differ. The
 * options of every voice, and the steps that did not change, keep what they say.
 */
export function withSteps(voicesNow, index, cells, value) {
  return voicesNow.map((v, i) => {
    if (i !== index) return v;
    const steps = [...v.steps];
    for (const at of cells) if (at >= 0 && at < steps.length) steps[at] = value;
    return { ...v, steps: steps.join(''), length: steps.length };
  });
}

/** The voices of a pattern of `from` steps with `to` steps: new ones are empty, and what lies behind the end goes. lost: how many hits went. */
export function withLength(voices, from, to) {
  let lost = 0;
  const next = voices.map((v) => {
    const steps = [...v.steps].slice(0, from);
    lost += steps.slice(to).filter((c) => c !== '.').length;
    return { ...v, steps: steps.slice(0, to).join('').padEnd(to, '.'), length: to, rest: '' };
  });
  return { voices: next, lost };
}

/**
 * Where the pattern that is open in the rack plays in the song: its first bar (null when the song never plays it) and its bars.
 * @param {{ type: string, start: number, pattern: string, seq?: object | null, sections?: { name: string, bars: number }[], bars: number }} open start: the bar the block begins at; seq: the
 *   sequence of a sequencer; sections: the order of the patterns of a drums block; bars: how long the pattern is
 */
export function patternPlace({ type, start, pattern, seq = null, sections = [], bars }) {
  if (type === 'sequencer') {
    const clips = (seq?.clips ?? []).filter((c) => c.pattern === pattern).map((c) => c.at);
    return { at: clips.length ? start + Math.min(...clips) - 1 : null, bars };
  }
  if (!sections.length) return { at: pattern === 'main' ? start : null, bars };
  let at = start;
  for (const s of sections) { if (s.name === pattern || (pattern === 'main' && s.name === MAIN)) return { at, bars }; at += s.bars; }
  return { at: null, bars };
}

/**
 * What a sound becomes that is dropped on the rack: { kind: 'replace', block } for what the row under it plays, { kind: 'add', block } for a new channel in a sequencer (null: a new one), or { why }.
 * @param {object[]} rows the rows of the rack @param {object | null} row the row under the sound @param {string} path the file, a path of the project or pack:...
 */
export function rackDrop(rows, row, path) {
  if (row?.kind === 'channel' && row.type === 'drum') return { kind: 'replace', block: row.block };
  if (row?.kind === 'voice') {
    if (!path.startsWith('pack:')) return { kind: 'replace', block: row.block };
    return { why: `${row.name} is a voice of a drum kit and plays files of the project: drop this sound on the empty place below, then it is a channel` };
  }
  const isSequencer = (r) => (r.kind === 'block' && r.type === 'sequencer') || r.kind === 'channel';
  return { kind: 'add', block: (row && isSequencer(row) ? row : rows.find(isSequencer))?.block ?? null };
}

/**
 * How high a row of the rack is, by the frame of the page (lib/screens.mjs): a mouse has rows of 30; a phone lying down has rows a finger can hit; standing
 * up a row has two parts, the name with its knobs and under it the steps in lines of eight (or the notes, or the tools of a pattern) over the whole width.
 */
export function rowHeightIn(frame, row) {
  if (frame === 'rail') return 46;
  if (frame === 'touch') return 40;
  if (frame === 'narrow') return row.steps ? 84 : 40;
  if (frame !== 'bar') return 30;
  return 48 + (row.steps ? Math.ceil(row.steps.length / 8) * 44 : 48) + 4;
}

/** visibleRows for rows of their own heights: tops[i] is where row i starts, total is where the last one ends. */
export function visibleByTop(tops, total, top, room, spare = 8) {
  let first = 0;
  while (first < tops.length - 1 && tops[first + 1] <= top) first++;
  let last = first;
  while (last < tops.length && tops[last] < Math.min(total, top + room)) last++;
  return { first: Math.max(0, first - spare), last: Math.min(tops.length, last + spare) };
}

/** What the row of a sound without a clip of its own says: short, for the width of the row (twin of ChannelRackSong.WithoutClip). */
export function withoutClip(node, template, links) {
  if (!template?.inputs?.some((p) => p.name === 'notes')) return 'Makes its own sound';
  const from = links.find((l) => l.to === node.id && l.inName === 'notes' && !l.disabled);
  return from ? `Notes from ${from.from}` : 'No notes yet';
}
