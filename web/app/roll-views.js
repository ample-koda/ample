// How a midi-clip, a MIDI file and a sequencer channel open in AMPLE Jam, the only piano roll. The Jam view memory (window place, zoom, scroll) lives in the browser's storage per
// project and song (the same per-project, per-song scope as the block groups in store.js), keyed by block id. @ample:pianoroll-lite

import { hiddenBars } from '../lib/clip-window.mjs';
import { helperBarsInMeter } from '../lib/helper-bars.mjs';
import { frame } from './phone-frame.js';
import { S, applyText, edit, flat, readOnly, songClock } from './store.js';
import { songChanges } from './song-time.js';
import { api } from './api.js';
import { ask, showMenu, toast } from './ui.js';
import { readViews, writeViews } from '../lib/lite-flow.mjs';
import { exactNoteSteps } from '../lib/sound-words.mjs';
import { gapBarList } from '../lib/played-notes.mjs';
import { editables, evaluate, isExpression } from '../lib/note-pipeline.mjs';
import { assertionsForSong, helpersOfText } from './song-helpers.js';
import { barBeats } from '../lib/meter.mjs';
import { rollTargetOf } from '../lib/roll-target.mjs';
import { blockVersion, songVersion } from '../lib/drum-grid.mjs';

const storeKey = () => `ample.rollview:${S.project ? S.project.id : ''}:${S.path}`;

/** The remembered record of a block ({ lite }) or undefined; storage that is blocked reads as nothing remembered. */
export function rememberedView(blockId) {
  try { return readViews(localStorage.getItem(storeKey()) || '')[blockId]; } catch { return undefined; }
}

/** Remembers part of a block's record ({ lite }). */
export function rememberView(blockId, patch) {
  try { localStorage.setItem(storeKey(), writeViews(localStorage.getItem(storeKey()) || '', blockId, patch)); } catch { /* storage may be blocked or full */ }
}

/** Whether a block can be opened in the roll: a midi-clip whose notes are written in the compact form (or has none yet). */
/** Whether the notes of a clip are a note pipeline (take.notes |> ...) and not a literal: the roll shows what it makes, read-only, and never writes into it. */
export const isPipeline = (node) => node?.tpl === 'midi-clip' && isExpression(node.params.notes ?? '');

/**
 * Opens one hand-written editable { } piece of a pipeline in the roll: an ordinary, editable clip of just those notes. Every change is written back into that piece of the song
 * (the server rewrites only that piece); the rest of the pipeline is not touched.
 */
export async function openEditablePiece(node, index) {
  const piece = editables(node.params.notes ?? '')[index];
  if (!piece) { toast('There is no hand-written piece number ' + (index + 1) + ' in this pipeline.'); return null; }
  const jam = await import('./pianoroll-lite.js');
  const write = async (text) => {
    try {
      const result = await api.post('/api/notes/editable', { path: S.path, block: node.id, index, notes: String(text).replace(/^"|"$/g, '') });
      return Boolean(await applyText(result.text));
    } catch (error) { toast(error.message); return false; }
  };
  return jam.openPianoRollLite(`${node.id}\u00b7piece${index + 1}`, { pseudo: { id: `${node.id}\u00b7piece${index + 1}`, title: `${node.title} (hand-written piece ${index + 1})`, params: {}, flags: [], tpl: 'midi-clip', parts: [] }, text: `"${piece.entries}"`, ppq: 1_000_000, write });
}

export const rollable = (node) => node?.tpl === 'midi-clip' && !isPipeline(node) && !node.params.chords && !node.params.melody && !/^\s*notes\s*\{/.test(node.params.notes ?? '');

/** The notes a pipeline makes, as compact text: worked out here (exact, the same corpus as the server), or by the server when the pipeline needs it (a bake kept in a file). */
/** The random-streams a clip declares (random-stream NAME SEED lines): { name: seed text }. */
export const streamsOf = (node) => Object.fromEntries(Object.entries(node?.params || {}).filter(([k]) => k.startsWith('random-stream:')).map(([k, v]) => [k.slice('random-stream:'.length), String(v)]));

/** What the evaluator needs to know about the song: the notes of every clip (with its streams when it is a pipeline), the tempo and the master-seed. */
/** Whether the lengths in bars that a clip works out are in the song's meter (its own word, else its version). */
const helperBarsOf = (node) => helperBarsInMeter(node.params, blockVersion(node, songVersion(S.doc?.project)));

export function pipelineSources() {
  // a clip written with a melody or chords (no notes) is read by the server, with the renderer's own code (ClipShorthand): never as an empty clip here
  const shorthand = (n) => n.params.notes === undefined && Boolean(String(n.params.melody ?? '').trim() || String(n.params.chords ?? '').trim());
  // a clip gives no notes in a gap between its clips (GapNotes): the server reads such a clip too, with the build's own code
  // and none of the bars it hides at its start (ClipWindow)
  const gap = (n) => gapBarList(n, songVersion(S.doc?.project)).length > 0 || hiddenBars(n.params) > 0;
  return Object.fromEntries(flat().nodes.filter((n) => n.tpl === 'midi-clip').map((n) => [n.id, shorthand(n) || gap(n) ? { needsServer: true }
    : isExpression(n.params.notes ?? '')
      ? { notes: n.params.notes ?? '', streams: streamsOf(n), helperBars: helperBarsOf(n), exactSteps: exactNoteSteps(n.params, blockVersion(n, songVersion(S.doc?.project))) }
      : (n.untied && n.untied.of === n.params.notes ? n.untied.notes : n.params.notes ?? '')]));
}
export const masterSeedOfSong = () => { try { return BigInt(String(S.doc?.project?.masterSeed ?? '0').replace(/\D/g, '') || '0'); } catch { return 0n; } };

/** The helpers of the song as a table for the evaluator (built again only when the song text changed). */
export const songHelpers = () => helpersOfText(S.doc?.text ?? '');

/** Whether assertions are on for the block (its notes expression) that is evaluated in the browser. */
export const songAssertions = (node = null) => assertionsForSong(S.doc?.text ?? '', node);

export async function pipelineNotes(node) {
  // in a song with later tempos or meters the server reads the clip: its bars and its seconds follow the clock of the song
  if (songChanges()) return serverNotes(node);
  const sources = pipelineSources();
  const result = evaluate(node.params.notes, {
    sources, tempo: Number(S.doc?.project?.tempo) || 120, beatsPerBar: Number(S.doc?.project?.beatsPerBar) || 4,
    master: masterSeedOfSong(), streams: streamsOf(node), helpers: songHelpers(), assertions: songAssertions(node),
    clock: songClock() ? () => songClock() : null, version: blockVersion(node, songVersion(S.doc?.project)), helperBars: helperBarsOf(node),   // strum and humanize read ties from ample 2 on
    exactSteps: exactNoteSteps(node.params, blockVersion(node, songVersion(S.doc?.project))),
  });
  if (!result.errors.length) return { text: result.notes, problems: result.warnings, steps: result.noteSteps ?? null };   // NT18: the step of every written note
  if (result.errors.every((e) => e.id === 'needs-server')) {
    // NT18: the server also gives the pipeline's own text with the step of every note (its sorted text would not line up with the steps)
    return serverNotes(node);
  }
  return { text: null, problems: result.errors };
}

async function serverNotes(node) {
  const data = await api.post('/api/midi/clip-notes', { path: S.path, block: node.id, steps: true });
  return data.stepsText && Array.isArray(data.steps) ? { text: data.stepsText, problems: [], steps: data.steps } : { text: data.text, problems: [] };
}

/** Whether a clip is written with a line that makes its notes: chords or a melody. */
const writtenLine = (node) => (node?.tpl !== 'midi-clip' || isPipeline(node) || node.params.notes !== undefined ? null
  : node.params.melody !== undefined ? 'melody' : node.params.chords !== undefined ? 'chords' : null);

/**
 * The normal way to open a midi-clip: always AMPLE Jam. A clip written with chords or a melody shows the notes it plays, fixed, with a line that says where they come
 * from and the buttons Write out and Edit melody; the song text changes only after Write out.
 */
export async function openRoll(blockId, options = {}) {
  const node = flat().nodes.find((n) => n.id === blockId);
  if (!node) return null;
  lastRoll = blockId;
  document.dispatchEvent(new CustomEvent('ample:place'));   // a view was asked for: nothing stays over it (phone-frame.js)
  const jam = await import('./pianoroll-lite.js');
  if (rollable(node)) return jam.openPianoRollLite(blockId, options);
  const line = writtenLine(node);
  if (line) return openWrittenRoll(node, line, options);
  if (isPipeline(node)) {
    let made;
    try { made = await pipelineNotes(node); } catch (error) { toast(error.message); return null; }
    if (made.text === null) { toast(`The notes of ${node.title} are a pipeline with a problem: ${made.problems[0]?.message || 'see the source'}.`); const { gotoSource } = await import('./panels.js'); gotoSource(node); return null; }
    // the roll shows what the pipeline makes, read-only (pseudo clip); its menu can bake the pipeline or turn it into plain notes
    const pseudo = { id: blockId, title: node.title, params: {}, flags: ['lock'], tpl: 'midi-clip', parts: node.parts || [] };
    const derived = { block: blockId, pieces: editables(node.params.notes ?? '').length };
    return jam.openPianoRollLite(blockId, { pseudo, text: `"${made.text}"`, ppq: 1_000_000, readOnly: true, steps: made.steps ?? null, derived });
  }
  if (/^\s*notes\s*\{/.test(node.params.notes ?? '')) { toast('This clip uses the expanded notes form; it is edited as text.'); const { gotoSource } = await import('./panels.js'); gotoSource(node); return null; }
  if (writtenBeside(node)) return writeOutRoll(node, options);
  return null;
}

/** A clip with notes and a melody or chords line beside them: the engine plays the line, so the notes cannot be edited before it is gone. */
const writtenBeside = (node) => node.params.melody !== undefined || node.params.chords !== undefined;

// whole: with the bars that the clip hides at its start, for notes that are written beside the word that hides them
const clipNotes = (block, whole = false) => api.post('/api/midi/clip-notes', { path: S.path, block, ...(whole ? { whole } : {}) });

// the notes of a melody or chords line, fixed, with the way to write them out
async function openWrittenRoll(node, line, options) {
  let data;
  try { data = await clipNotes(node.id); } catch (error) { toast(error.message); return null; }
  const jam = await import('./pianoroll-lite.js');
  const pseudo = { id: node.id, title: node.title, params: { scale: node.params.scale }, flags: ['lock'], tpl: 'midi-clip', parts: node.parts || [] };
  const written = {
    block: node.id,
    line,
    text: line === 'melody' ? 'These notes come from the melody line. Write them out to edit them here.'
      : 'These notes are written as chords. Write them out to edit them here.',
    writeOut: () => writeOut(node.id, options),
    editLine: () => import('./melody-editor.js').then((m) => m.openMelodyEditor(node.id)),
  };
  return jam.openPianoRollLite(node.id, { ...options, pseudo, text: `"${data.text}"`, ppq: 1_000_000, readOnly: true, written });
}

/** Writes a clip out as the notes it plays: one edit that adds the notes and removes the melody and the chords; Undo brings the line back. Then the roll edits them. */
export async function writeOut(blockId, options = {}) {
  const node = flat().nodes.find((n) => n.id === blockId);
  if (!node) return null;
  if (readOnly() || node.flags?.includes('lock')) { toast('This song is read-only.'); return null; }
  let data;
  try { data = await clipNotes(blockId, true); } catch (error) { toast(error.message); return null; }
  const lines = ['chords', 'melody'].filter((name) => node.params[name] !== undefined);
  const ops = [{ type: 'setParameter', block: blockId, name: 'notes', value: `"${data.text}"` }, ...lines.map((name) => ({ type: 'removeParameter', block: blockId, name }))];
  if (!await edit(ops)) return null;
  toast(`Written out as ${data.count} notes. The clip no longer follows its ${lines.join(' and ')} line; Undo brings the line back.`);
  const jam = await import('./pianoroll-lite.js');
  return jam.openPianoRollLite(blockId, options);
}

async function writeOutRoll(node, options) {
  if (readOnly()) { toast('This song is read-only.'); return null; }
  let data;
  try { data = await clipNotes(node.id, true); } catch (error) { toast(error.message); return null; }
  const what = node.params.chords ? 'chords' : 'melody';
  const choice = await ask('Write the clip as notes?', `${node.title} is written with ${what}. The roll edits notes, so the clip is written out as ${data.count} notes (${data.bars} bars) and the ${what} line is removed. This is one edit: Undo brings the ${what} back.`, [
    { label: 'Cancel', value: false }, { label: `Write ${data.count} notes and open the roll`, value: true, primary: true },
  ]);
  return choice ? writeOut(node.id, options) : null;
}

let lastRoll = null;   // the clip that was opened last, for the key of the piano roll with nothing chosen

const openPanel = (id) => [...document.querySelectorAll('dialog.mls-panel[open]')].find((panel) => panel.dataset.block === id);

/**
 * The command "Piano roll" (F7): AMPLE Jam of the channel that is chosen in the open sequencer, else of the chosen clip or of the clip that feeds the chosen instrument
 * (a short list when there are more), else of the clip that was open last. When that window is open already it closes.
 */
export async function openRollFor(blockId = null) {
  if (!blockId) {
    const sequencer = await import('./sequencer.js');
    if (sequencer.sequencerInfo?.() && sequencer.openChosenRoll) return sequencer.openChosenRoll();
  }
  const target = rollTargetOf(flat(), blockId ?? S.sel, lastRoll);
  // a phone reaches the roll from its bar with nothing chosen: then the clips of the song are listed
  if (target.kind === 'none') return frame() ? chooseClip(target.why) : (toast(target.why), null);
  if (target.kind === 'file') return openMidiFileRoll(target.id);
  if (target.kind === 'sequencer') { const sequencer = await import('./sequencer.js'); return sequencer.openSequencer(target.id); }
  if (target.kind === 'choose') {
    const spot = document.querySelector('.node.sel, .node.selected')?.getBoundingClientRect();
    const items = target.ids.map((id) => ({ label: flat().nodes.find((n) => n.id === id)?.title || id, fn: () => openRoll(id) }));
    showMenu(spot ? spot.left : innerWidth / 2 - 110, spot ? spot.bottom : innerHeight / 3, [{ head: 'Which clip?' }, ...items]);
    return null;
  }
  const shown = openPanel(target.id);
  if (shown) { shown.querySelector('.mls-close')?.click(); return null; }
  return openRoll(target.id);
}

// the one at the start of the chosen bars, else the first: the title of the roll changes to another one
function chooseClip(why) {
  const clips = flat().nodes.filter((n) => n.tpl === 'midi-clip'), at = S.range?.firstBar || 1;
  if (!clips.length) { toast(why); return null; }
  const here = clips.find((n) => (n.parts ?? []).some((part) => part.at <= at && at < part.at + (Number(part.length) || 1)));
  return openRoll((here ?? clips[0]).id);
}

/** The notes of a MIDI file as compact notes text in ticks of the file (a note over a bar line is cut at the line; channel, bank and program are kept). */
export function compactFromFile(data) {
  const bar = barBeats() * data.ppq, out = [];
  let tie = 0;
  for (const n of data.notes) {
    const first = Math.floor(n.start / bar), last = Math.floor((n.end - 1) / bar);
    const id = last > first ? tie++ : -1;     // the pieces of a note over a bar line share a tie id, so they play as one note
    for (let b = first; b <= last; b++) {
      const from = Math.max(n.start, b * bar) - b * bar, to = Math.min(n.end, (b + 1) * bar) - b * bar;
      if (to > from) out.push([b + 1, from, to - from, n.pitch, Math.max(1, n.velocity), n.channel, n.bank, n.program, ...(id >= 0 ? [id] : [])].join(':'));
    }
  }
  return out.join(' ');
}

/** Opens the read-only roll of a MIDI file block, with an action in the Jam menu that makes an editable copy as a midi-clip. */
export async function openMidiFileRoll(blockId) {
  const node = flat().nodes.find((n) => n.id === blockId);
  if (!node?.params.file) { toast('Choose a MIDI file first.'); return null; }
  let data;
  try { data = await api.get(`/api/midi/notes?file=${encodeURIComponent(node.params.file)}&track=${encodeURIComponent(node.params.track || 'all')}`); } catch (error) { toast(error.message); return null; }
  const jam = await import('./pianoroll-lite.js');
  return jam.openPianoRollLite(blockId, { pseudo: { id: blockId, title: node.title, params: {}, flags: ['lock'], tpl: 'midi-clip', parts: [] }, text: `"${compactFromFile(data)}"`, ppq: data.ppq, readOnly: true, file: data });
}

/** The first free block name starting with base (base, base-2, base-3 ...). */
export const freeName = (base) => {
  const names = new Set(flat().nodes.map((n) => n.id));
  if (!names.has(base)) return base;
  let i = 2;
  while (names.has(`${base}-${i}`)) i++;
  return `${base}-${i}`;
};
