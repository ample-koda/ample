// The sequencer workspace (plan fl-block FL04 to FL07): a full-screen editor for the .seq file of a `sequencer` block, in the spirit of FL Studio.
// A channel rack, the pattern grid (steps for drums, a piano roll for notes, a switch for loops), a playlist with clips and sections, and the lanes strip that says
// which channels each lane of the block carries. Everything is text: the .seq file (written by Apply and back, or Save) and the `lanes` parameter of the block.
// It is an advanced view, opened from a sequencer block; the node editor and the source stay the main ways to work. @ample:sequencer

import { api } from './api.js';
import { $, ask, el, openThingMenu, toast, wireThingMenu } from './ui.js';
import { markThing, wireOnce } from '../lib/view-menu.mjs';
import { withJamIcon } from './window-chrome.js';
import { songBarNow } from './play-fx.js';
import { openSoundBox } from './sound-box.js';
import { sequencerSwing } from '../lib/sequencer-swing.mjs';
import { clipTickAt } from '../lib/song-follow.mjs';
import { restarts } from '../lib/clip-places.mjs';
import { notesIn, thumbRects } from '../lib/seq-notes.mjs';
import { activeChannels } from '../lib/seq-activity.mjs';
import { gmProgramName } from '../lib/gm-programs.mjs';
import { auditionPitch, channelChanges, dropKey, noSound } from '../lib/seq-channel-model.mjs';
import { afterRestore, afterSavedWrite, afterStagedWrite, mayWrite, needsRestore, playPlan } from '../lib/seq-writes.mjs';
import { S, build, edit, flat, readOnly, refreshInputs, songEdits, subscribe } from './store.js';
import { createQueue, textEdits } from './text-edits.js';
import { createKeeper, openBefore, savedState } from './sequencer-keep.js';
import { clipRightClick, dragClip, follow, hideTag, mouseScheme, showTag, sweepClips, wireSteps } from './sequencer-gestures.js';
import { asWav, barsFor, fileSeconds } from './new-sound.js';
import { takeFromReport } from '../lib/build-report-take.mjs';
import { barBeats, stepsPerBar } from '../lib/meter.mjs';
import { readEmbedded } from '../lib/embedded-seq.mjs';
import { lostAnything, lossText, sequenceLoss } from '../lib/seq-loss.mjs';
import * as views from './views.js';
import { V, registerView, setView } from './views.js';
import { focusKeyOf, findByFocusKey, neighbourKey } from '../lib/focus-restore.mjs';
import { createSaveControl, beforeSave, onRevert, typedProbe, refreshSaveControls } from './savecontrol.js';
import { openProjectFilePicker } from './filepicker.js';
import { playTransient, stop as stopPlayback } from './player.js';
import * as soundPlayer from './sound-player.js';
import { initPlaylistOn } from './playlist-on.js';
import { behaviour } from './workflow.js';
import { attachGmPicker } from './gm-picker.js';
import { dragHasFiles, draggedFile } from './dragfile.js';
import { uploadProjectFiles } from './filepicker.js';
import { registerPlayer } from './transport-bar.js';
import { unlockAudio, startLoopPlayer, stopLoopPlayer, setLoopRange, seekLoopPlayer, swapTake, state as loopState } from './loopplayer.js';
import { createLiveSwap } from '../lib/live-swap.mjs';
import { barAt, barOfClick, rangeSeconds, rangeWhileDragging, secondsOfBar } from '../lib/loop-model.mjs';
import { BarAxis } from '../lib/bar-axis.mjs';
import { originOf, songPlaces } from './song-time.js';
import { createAuditionGuard } from '../lib/audition-guard.mjs';
import { rangeFromFields } from '../lib/range-edit.mjs';
import { scopeText, versionState } from '../lib/seq-scope.mjs';
import {
  MAX_TRACK, TYPES, barInside, barsOfRow, stepClass, check, deletePatternImpact, parseLanes, parseSeq, rowsOf, songBars, trackCount, wholeOf,
} from '../lib/seq-model.mjs';

/** PAT plays the chosen pattern again and again, SONG plays the playlist (what Play did before); remembered in this browser. */
const loadPlayMode = () => { try { return localStorage.getItem('ample.sq.playMode') === 'pattern' ? 'pattern' : 'song'; } catch { return 'song'; } };
const Q = { playMode: loadPlayMode(), blockId: null, embedded: false, path: '', seq: null, snapshot: '', original: '', undo: [], redo: [], pattern: null, clip: -1, barPx: 30, error: '',
  busy: false, range: null, cursor: 1, repeat: true, live: true, stale: true, builtTake: null, status: '', wroteLive: false, liveBusy: false, liveAgain: false,
  version: null, proposal: null, conflict: null, keepError: '' };
const COLORS = ['#e8505b', '#f2994a', '#f2c94c', '#6fcf97', '#56ccf2', '#7c83fd', '#bb6bd9'];
// Q.seq is what the text of the sequence says ({ ...parsed, text, lanes }): the page reads it, and every change is an edit of that text made by the server (docs/song-edits.md).
// `lanes` is the lanes parameter of the block that this state goes with (issue 253). An error is a sequence without channels, over the text as it is.
const EMPTY = { channels: [], patterns: [], clips: [], sections: [], markers: [], loop: null };
const seqOf = (text) => ({ ...(parseSeq(text).seq ?? EMPTY), text });
const queue = createQueue();
const cameOrWent = (a, b) => ['clips', 'sections', 'markers'].some((kind) => a[kind].length !== b[kind].length);
let listChanges = 0;   // raised when a clip, a section or a marker came or went (also by Undo): a place in the list that was asked before it counts no more
const dirty = () => !!Q.seq && Q.seq.text !== Q.snapshot;
/** Differs from the version the editor was opened on (or last saved): staged edits, or text that Play/Build/live-swap already wrote out. */
const changed = () => !!Q.seq && (Q.seq.text !== Q.original || Q.snapshot !== Q.original);
/** The song is read-only, or this block carries the lock flag (also when it was locked after the workspace opened). */
const isLocked = () => readOnly() || !!node()?.flags.includes('lock');
const colorOf = (index) => COLORS[index % COLORS.length];

/** Opens the workspace for a sequencer block; it asks for a file first when the block has none. */
/** The line of the header of a block in the song text (0-based), for the edits that keep a sequence in the song. */
const headerLineOf = (blockId) => S.doc?.blocks.find((b) => b.name === blockId)?.line;

export async function openSequencer(blockId, { pattern = null } = {}) {
  const node = flat().nodes.find((n) => n.id === blockId);
  if (!node || node.tpl !== 'sequencer') { toast('Choose a sequencer block.'); return; }
  // another sequence is open: what was done in it goes where it belongs first
  if (V.mode === 'seq' && Q.seq && !Q.error) {
    await queue.idle();
    if (dirty() && !isLocked()) { try { await writeFile(); } catch (error) { toast(error.message || String(error)); return; } }
  }
  let path = (node.params.file ?? '').replace(/^"|"$/g, '');
  // a sequence kept in the song itself is opened from there
  const embeddedText = headerLineOf(blockId) === undefined || S.moduleStack.length ? null : readEmbedded(S.doc.text, headerLineOf(blockId));
  if (embeddedText !== null) path = '';
  if (!path && embeddedText === null) {
    const name = el('input', { value: node.id, 'aria-label': 'Name of the sequence file' });
    if (!(await ask('A sequence', 'This block has no sequence yet. Make a file in sequences/ (it starts with a lead and a kick channel); you can keep it in the song instead from the sequencer, with Keep in the song.', [{ label: 'Create', value: true, primary: true }, { label: 'Cancel', value: false }], [name]))) return;
    const made = await api.post('/api/project/new', { kind: 'sequence', name: name.value.trim() });
    await edit([{ type: 'setParameter', block: node.id, name: 'file', value: made.path }]);
    path = made.path;
  }
  let text, version = null;
  if (embeddedText !== null) text = `${embeddedText}\n`;   // a file ends with a line end too: without it the sequence counted as changed at once
  else try { ({ text, version = null } = await api.get(`/api/file?path=${encodeURIComponent(path)}`)); } catch (error) { toast(error.message); return; }
  const parsed = parseSeq(text);
  // the text stays as the person wrote it: an edit writes only the lines it changes, so nothing is put in another form because the sequencer was open
  Q.opened = {};   // an edit that is still on its way belongs to the sequence that was open before
  Q.embedded = embeddedText !== null;
  Q.blockId = blockId; Q.path = Q.embedded ? '(kept in the song)' : path; Q.snapshot = text; Q.original = text; Q.undo = []; Q.redo = []; Q.clip = -1; Q.busy = false;
  Q.range = null; Q.cursor = 1; Q.stale = true; Q.builtTake = null; Q.status = ''; Q.wroteLive = false;
  Q.version = version; Q.proposal = null; Q.conflict = null; Q.keepError = '';
  Q.error = parsed.error ?? '';
  Q.seq = seqOf(text);
  Q.pattern = (Q.seq.patterns.find((p) => p.name === pattern) ?? Q.seq.patterns[0])?.name ?? null;
  Q.channel = null;
  setView('seq');
  foldBottom();   // the playlist of the sequencer is the main screen: the Arrangement panel under it folds away while it is open
  requestAnimationFrame(fitIfTooWide);   // and a long song is zoomed out until the whole song is in view (a short one keeps the usual zoom)
  keeper.opened();
  if (!Q.error) await keeper.recover();
}

/** The sequencer editor, when it is open: its block, whether the sequence is kept in the song, and whether it has changes that were not applied. Otherwise null. */
export const sequencerInfo = () => (V.mode === 'seq' && Q.seq ? { blockId: Q.blockId, embedded: Q.embedded, dirty: dirty() || queue.busy() } : null);

/** What the text of a sequence would take away from the sequence in the editor, in words ('' when nothing). */
export function lossOfStaging(text) {
  const parsed = parseSeq(text);
  if (!parsed.seq || !Q.seq) return '';
  const loss = sequenceLoss(Q.seq, parsed.seq);
  return lostAnything(loss) ? lossText(loss) : '';
}

/** Koda's change goes into the open editor as one step (Undo takes it back); nothing is written until the person applies. Gives false when the text is not a sequence. */
export async function stageSequence(text, keepMine = false) {
  if (!parseSeq(text).seq || !Q.seq) return false;
  // an AMPLE Jam window of a row keeps the notes it was opened with: it is closed, so it is opened again with the new ones
  document.querySelectorAll('dialog.mls-panel[data-sequencer] .mls-close').forEach((button) => button.click());
  await queue.idle();   // a step that is on its way is the person's own, not a part of the proposal
  if (!Q.seq) return false;
  const before = Q.proposal?.before ?? null;
  Q.proposal = { before: before ?? Q.seq };   // from here on nothing goes into the song by itself, until the person keeps it or takes it back
  const made = await change((seq) => (keepMine ? [{ type: 'seq.put-back', before: seq.text }] : []), { from: text });
  if (Q.proposal && Q.proposal.before === Q.seq) Q.proposal = null;   // refused, or it changed nothing
  if (Q.seq) paintSaved();
  return !!made;
}

/** The proposal in the editor stays, and goes into the song now. */
function keepProposal() { Q.proposal = null; keeper.soon(); }
/** The editor goes back to what it held before the proposal; the steps made on top of it go too, and Redo brings them back. */
async function takeProposalBack() {
  const before = Q.proposal?.before;
  await queue.idle();
  while (Q.proposal && Q.seq !== before && Q.undo.length) await undoEdit();
}

// where the page goes when the sequencer closes: the lanes in the Nectar layout, the board otherwise
const home = () => views.homeView?.() ?? 'blocks';

/** Closes the editor without applying what was changed in it (Koda's bigger change goes to the song). */
export function leaveSequencerDiscarding() {
  stopNow();
  keeper.stop({ forget: true });
  Q.seq = null; Q.snapshot = ''; Q.opened = null;
  setView(home());
}

/**
 * F6: the channel rack. In the Nectar layout that is the rack of the whole song, made when the song has none; once more closes it. Otherwise it is the sequencer of the chosen block, or the
 * first one, as before; without one the message offers to add a rack, so a key never adds something on its own.
 * `show`: a rack that is open stays open.
 */
export async function openRack({ show = false } = {}) {
  const { hasRack, makeRack, toggleRackWindow, rackWindowOpen } = await import('./rack.js');
  const make = behaviour('rack.open') === 'make';
  const nodes = flat().nodes, node = nodes.find((n) => n.tpl === 'sequencer' && (n.id === S.sel || S.selSet?.has?.(n.id))) ?? nodes.find((n) => n.tpl === 'sequencer');
  if (!make && node) { await openSequencer(node.id); return; }
  if (!hasRack()) {
    const add = async () => { const made = await makeRack(); if (made) toggleRackWindow(); };
    if (!make) { toast('There is no sequencer block in this song.', { label: 'Add a channel rack', run: () => add().catch((error) => toast(error.message || String(error))) }); return; }
    if (readOnly()) { toast('This song has no channel rack yet, and it cannot be edited now.'); return; }
    if (document.querySelector('#nectar-rack .rack')) { await makeRack(); focusRack(); return; }
    await add();
    return;
  }
  // the layout has a place for the rack: the key goes there; else it has a window of its own
  if (document.querySelector('#nectar-rack .rack')) focusRack(); else if (!show || !rackWindowOpen()) toggleRackWindow();
}
const focusRack = () => document.querySelector('#nectar-rack .rack .seqc, #nectar-rack .rack .rack-name, #nectar-rack #rack-add')?.focus();
export { mountRack } from './rack.js';
/** The pattern that is open: { block, pattern, at, bars } (see patternInRack of rack.js); of the sequencer when that is on the screen, else of the rack. */
export async function openPattern() {
  const { patternInRack } = await import('./rack.js');
  const { patternPlace } = await import('../lib/rack-model.mjs');
  if (V.mode !== 'seq' || !Q.seq) return patternInRack();
  const node = flat().nodes.find((n) => n.id === Q.blockId), pattern = Q.seq.patterns.find((p) => p.name === Q.pattern);
  if (!node || !pattern) return null;
  const start = node.parts?.length ? Math.min(...node.parts.map((p) => p.at)) : 1;
  return { block: Q.blockId, pattern: pattern.name, ...patternPlace({ type: 'sequencer', start, pattern: pattern.name, seq: Q.seq, bars: pattern.bars }) };
}
export { mountSounds } from './sound-browser.js';

/** F7 in the sequencer: AMPLE Jam on the chosen channel of the open pattern; without a choice the first channel with notes. Gives false when there is no such channel. */
export function openChosenRoll() {
  if (V.mode !== 'seq' || !Q.seq) return false;
  const rolls = Q.seq.channels.filter((c) => isNoteChannel(c)), rows = Q.seq.patterns.find((p) => p.name === Q.pattern);
  if (!rows) { toast('Make a pattern first: the piano roll shows the notes of a channel in a pattern.'); return false; }
  const chosen = Q.seq.channels.find((c) => c.name === Q.channel), filled = rowsOf(Q.seq, rows);
  if (chosen && !isNoteChannel(chosen)) { toast(`${chosen.name} plays ${chosen.type === 'drum' ? 'steps' : chosen.type === 'loop' ? 'a loop' : 'a strum'}, not notes: it has no piano roll.`);
    return false; }
  const channel = chosen ?? rolls.find((c) => notesIn(filled[c.name] ?? '') > 0) ?? rolls[0];
  if (!channel) { toast('This sequence has no channel with notes.'); return false; }
  const button = [...document.querySelectorAll('#sq-patterns .sqgridrow')].find((row) => row.dataset.voice === channel.name)?.querySelector('button.sqlite:not(:disabled)');
  // open already: the key closes it again, as it does for a clip
  const jam = `sq-${Q.blockId || Q.path || 'sequence'}·${channel.name}·${rows.name}`, shown = [...document.querySelectorAll('dialog.mls-panel[open]')].find((panel) => panel.dataset.block === jam);
  if (shown) { shown.querySelector('.mls-close')?.click(); return true; }
  if (!button) { toast(isLocked() ? 'This block is locked.' : `The notes of ${channel.name} cannot be opened here.`); return false; }
  button.click();   // the same button as with the mouse: a row that is a formula opens as a formula
  return true;
}

// what the transport bar on top plays when this view is in front, or when it plays a pattern
const barPlayer = {
  id: 'sequencer', front: () => V.mode === 'seq' && !!Q.seq, play: () => playNow().catch((e) => { setStatus(''); throw e; }), stop: () => stopNow(),
  playing: () => loopState().playing, busy: () => !!Q.preparing, bar: () => (loopState().playing ? barAt(loopState().position, places()) + originOf(node()) - 1 : null),
  mode: () => Q.playMode, setMode: (mode) => { if (V.mode === 'seq' && Q.seq) setPlayMode(mode); else Q.playMode = mode; }, whyNoPattern: () =>
    (!Q.seq ? 'Choose a pattern in the rack first.' : Q.pattern ? null : 'Choose a pattern first.'),
};

export function initSequencer() {
  registerPlayer(barPlayer);
  registerView('seq', render);
  watchLeaving();
  watchHands();
  addEventListener('keydown', (event) => {
    if (V.mode !== 'seq' || event.code !== 'Space' || event.ctrlKey || event.metaKey || event.altKey) return;
    const target = event.target;
    const isControl = target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable);
    if (isControl || target?.tagName === 'BUTTON' || target?.closest?.('.mls-panel')) return;   // a Jam of a row owns its own Space
    event.preventDefault(); event.stopPropagation();
    if (loopState().playing || Q.preparing) stopNow(); else playNow().catch((error) => { setStatus(''); toast(error.message || String(error)); });
  }, true);
  addEventListener('keydown', (event) => {
    if (V.mode !== 'seq' || !Q.seq || event.altKey) return;
    const target = event.target;
    if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)) return;
    if (target?.closest?.('.mls-panel')) return;   // AMPLE Jam of a row keeps its own undo
    const key = event.key.toLowerCase();
    const locked = isLocked();
    if ((event.ctrlKey || event.metaKey) && (key === 'z' || key === 'y')) {
      event.preventDefault(); event.stopPropagation();
      if (key === 'y' || event.shiftKey) redoEdit(); else undoEdit();
    } else if (!event.ctrlKey && !event.metaKey && (key === 'delete' || key === 'backspace') && !locked) {
      // the clip that has the focus is the one to delete (Tab moves the focus, not the chosen clip); else the chosen one (bug 7)
      const focused = Number(target?.closest?.('.sqclip[data-clip]')?.dataset.clip);
      if (Number.isInteger(focused) && focused >= 0 && focused < Q.seq.clips.length) Q.clip = focused;
      if (Q.clip < 0 || Q.clip >= Q.seq.clips.length) return;
      event.preventDefault(); event.stopPropagation();
      deleteChosenClip();
    }
  }, true);
  typedProbe(() => V.mode === 'seq' && (dirty() || queue.busy()));
  // what is saved is the new baseline Revert goes back to
  beforeSave(async () => {
    if (V.mode !== 'seq' || !Q.seq || isLocked()) return;
    await queue.idle();
    if (dirty()) await writeFile();
    Q.proposal = null;
    Object.assign(Q, afterSavedWrite(Q, Q.snapshot));
    paintSaved();
  });
  onRevert({ can: () => V.mode === 'seq' && changed(), run: revertSequence });
  subscribe(() => {
    if (V.mode === 'seq') keeper.look();
    if (V.mode === 'seq' && !Q.busy) { const lanes = $('#sq-lanes'); if (lanes) paintLanes(lanes); }
  });
  initPlaylistOn();
  import('./sound-browser.js').then((m) => m.addSoundsTab()).catch((error) => console.error('sounds', error));
  // the page was read again while the sequencer was open: it opens on the same block, with the same steps
  const again = subscribe(() => {
    if (!S.path || !S.doc) return;
    again();
    const block = openBefore(S.path);
    if (block && flat().nodes.some((n) => n.id === block && n.tpl === 'sequencer')) openSequencer(block).catch((error) => toast(error.message || String(error)));
  });
}

/** The text of the sequence that the song holds now, or null when it holds none. */
function inSong() {
  const line = headerLineOf(Q.blockId);
  const text = line === undefined || S.moduleStack.length ? null : readEmbedded(S.doc.text, line);
  return text === null ? null : `${text}\n`;
}

/** Puts a text in the editor that did not come from an edit: a draft, or what another window wrote. One step of Undo. */
function takeText(text, pattern) {
  const before = Q.seq, next = seqOf(text);
  next.lanes = lanesText();
  if (cameOrWent(before, next)) listChanges++;
  Q.undo.push(before); Q.redo = [];
  Q.seq = next; Q.stale = true; Q.clip = -1;
  if (pattern) Q.pattern = pattern;
  keepPattern();
  redraw();
  refreshSaveControls();
  scheduleLive();
}

const keeper = createKeeper({
  Q,
  queue,
  dirty,
  locked: isLocked,
  inSong,
  write: (staged) => writeFile(staged),
  take: takeText,
  paint: () => paintSaved(),
});
/** The words in the bar that say where the work is. */
const savedNode = () => savedState(keeper, {
  onRetry: () => { Q.keepError = ''; keeper.now().catch(() => {}); },
  onKeep: keepProposal,
  onTakeBack: () => takeProposalBack().catch((error) => toast(error.message || String(error))),
});
function paintSaved() {
  const now = $('#sq-saved');
  if (!now || V.mode !== 'seq' || !Q.seq) return;
  const next = savedNode();
  if (next.dataset.state !== now.dataset.state || next.textContent !== now.textContent) now.replaceWith(next);
}

/**
 * Puts back what an earlier Play, Build or live change wrote (the file, or the block in the song)
 * so the original text is on disk again.
 */
async function restoreWritten() {
  if (!needsRestore(Q)) return;
  if (!mayWrite({ locked: isLocked() })) return;
  if (Q.embedded) {
    if (headerLineOf(Q.blockId) !== undefined) await songEdits([{ type: 'kept.write', block: Q.blockId, sequence: Q.original }]);
  } else await putFile(Q.original);
  Object.assign(Q, afterRestore(Q)); refreshInputs().catch(() => {});
}

/**
 * Revert in the Sequencer: back to the version the editor was opened on (or last saved),
 * also after Play or Build wrote the staged text.
 */
async function revertSequence() {
  await queue.idle();
  if (!parseSeq(Q.original).seq) { toast('The saved sequence could not be read.'); return; }
  const done = keeper.writing();
  try { await restoreWritten(); } catch (error) {
    // another window wrote the file since: nothing is put back over it before the person chose
    paintSaved(); refreshSaveControls();
    toast(Q.conflict ? 'Another window changed this sequence too. Choose which one stays first.' : error.message || String(error));
    return;
  } finally { done(); }
  Q.seq = seqOf(Q.original); Q.undo = []; Q.redo = []; Q.clip = -1; Q.stale = true; Q.error = '';
  Q.proposal = null; Q.conflict = null; Q.keepError = '';
  keepPattern();
  render(); refreshSaveControls(); keeper.soon(); scheduleLive(); toast('Reverted the sequence to the saved version.');
}

/**
 * Writes the sequence out. A staged write (Play, Build, Live) is marked, so Undo and Revert put the saved text back;
 * any other write is a save and becomes the text they go back to. A locked block is never written.
 */
async function writeFile(staged = false) {
  if (!mayWrite({ locked: isLocked() })) throw new Error('This block is locked: the sequence is not written.');
  await queue.idle();
  const text = Q.seq.text, opened = Q.opened;
  const done = keeper.writing();
  try {
    if (Q.embedded) {
      keeper.mine();   // another window may have written this sequence since: then it is not written over
      if (!(await songEdits([{ type: 'kept.write', block: Q.blockId, sequence: text }]))) throw new Error('The sequence could not be written into the song.');
    } else await putFile(text);
    if (Q.opened !== opened) return;
    if (!staged) Q.proposal = null;
    Q.keepError = '';
    Object.assign(Q, staged ? afterStagedWrite(Q, text) : afterSavedWrite(Q, text));
  } finally { done(); }
  await refreshInputs().catch(() => {});
  refreshSaveControls();
}

/** Writes the file of the sequence over the text this editor read: when another window wrote it since, both are kept and the person chooses. */
async function putFile(text) {
  try {
    Q.version = (await api.put('/api/file', { path: Q.path, text, ...(Q.version ? { baseVersion: Q.version } : {}) })).version ?? null;
  } catch (error) {
    if (error.code === 'AMP5280') {
      const now = await api.get(`/api/file?path=${encodeURIComponent(Q.path)}`).catch(() => null);
      if (now) Q.conflict = { text: now.text, version: now.version };
    }
    throw error;
  }
}

/**
 * A channel rename or removal also changes the lanes of the block, which are not part of the sequence: each state remembers the lanes it was made with,
 * and Undo and Redo put them back with it, so a lane never points at a channel that is not there (issue 253).
 */
async function restoreLanes(left) {
  const names = (seq) => (seq?.channels ?? []).map((channel) => channel.name).join('|');
  if (names(left) === names(Q.seq)) return;   // the channels are the same: the lanes are not touched (a lane chip is not part of the history)
  if (Q.seq.lanes !== undefined && Q.seq.lanes !== lanesText()) await writeLanes(Q.seq.lanes);
}

/** Undo and Redo wait for an edit that is on its way, so they never take back the step before it. */
const undoEdit = () => queue.run(() => stepBack(Q.undo, Q.redo));
const redoEdit = () => queue.run(() => stepBack(Q.redo, Q.undo));

/** Goes back (or forward) one step. It changes the sequence like an edit does: the take is stale and, while it plays, the change is heard at the next return. */
async function stepBack(from, to) {
  if (!from.length || !Q.seq) return;
  const left = Q.seq;
  to.push(left); Q.seq = from.pop(); Q.clip = -1;
  if (cameOrWent(left, Q.seq)) listChanges++;
  keepPattern();
  await restoreLanes(left);
  Q.stale = true;
  if (Q.proposal?.before === Q.seq) Q.proposal = null;
  redraw();
  refreshSaveControls();
  keeper.soon();
  scheduleLive();
}

/** The chosen pattern, or the first one when that pattern is gone. */
function keepPattern() {
  if (!Q.seq.patterns.some((p) => p.name === Q.pattern)) Q.pattern = Q.seq.patterns[0]?.name ?? null;
}

/** Removes the clip that is chosen in the playlist (the one with the outline). */
function deleteChosenClip() {
  if (Q.clip < 0 || !Q.seq || Q.clip >= Q.seq.clips.length) return;
  const index = Q.clip;
  Q.clip = -1;
  change([{ type: 'seq.clip-remove', index }]);
}

/**
 * Changes the sequence: a list of edits (docs/song-edits.md), all of them or none, as one step of Undo. The server makes them, one list after the other, each on the text that the one before
 * it gave. Gives false when it was refused (the person is told why) or when another sequence was opened in the meantime.
 * @param {{type: string}[] | ((seq: object) => {type: string}[])} ops the edits, or what makes them of the sequence as it is when their turn comes
 * @param {{ quiet?: boolean, from?: string, lanes?: {type: string} }} options quiet: made in another window (the Jam), drawn when that closes; from: the text to edit instead of the
 *   sequence in the editor; lanes: the edit of the lanes of the block that belongs to it
 * @returns {Promise<boolean>} whether it was made
 */
function change(ops, { quiet = false, from = null, lanes = null } = {}) {
  const opened = Q.opened, asked = listChanges;
  const mine = () => !!Q.seq && Q.opened === opened;
  // what is asked is in the draft before the server hears of it: a page that goes away now makes it again when it is back
  let answered = () => {}, cut = false;
  if (from === null && Q.seq) { try { answered = keeper.started(typeof ops === 'function' ? ops(Q.seq) : ops); } catch { /* it is refused below, with its reason */ } }
  return queue.run(async () => {
    if (!mine()) return false;
    const list = typeof ops === 'function' ? ops(Q.seq) : ops;
    // the third clip is another one once a clip came or went: a Delete that repeats before the answer would take the next one too
    if (listChanges !== asked && list.some((op) => op.index !== undefined)) throw new Error('The playlist changed while this change was on its way, so it was not applied. Try again.');
    const made = from !== null && !list.length ? { text: from, selection: null } : await textEdits(from ?? Q.seq.text, list);
    if (!mine()) return false;
    const before = Q.seq;
    if (made.text !== before.text) {
      if (lanes) { before.lanes = lanesText(); await changeLanesNow(lanes); if (!mine()) return false; }
      const next = seqOf(made.text);
      next.lanes = lanesText();
      if (cameOrWent(before, next)) listChanges++;
      Q.undo.push(before); Q.redo = [];
      Q.seq = next;
      Q.stale = true;
    }
    choose(made.selection);
    if (!quiet) redraw();
    refreshSaveControls();
    answered();
    if (Q.seq !== before) { keeper.soon(); scheduleLive(); }
    return true;
  }).catch((error) => { cut = error instanceof TypeError; toast(error.message || String(error)); if (!quiet && mine()) redraw(); return false; })
    .finally(() => {
      // a request that was cut off got no answer: the browser does that when the page goes, before it says so. The draft keeps the click for a moment, so the page makes it again when it is back
      if (cut) setTimeout(() => { answered(); if (mine()) keeper.soon(); }, 2000); else answered();
      if (mine()) keeper.soon();
    });
}

/** What is chosen after an edit. */
function choose(selection) {
  if (selection?.kind === 'pattern') Q.pattern = selection.names[0] ?? null;
  if (selection?.kind === 'clip') Q.clip = selection.index;
  keepPattern();
  if (Q.clip >= Q.seq.clips.length) Q.clip = -1;
}

/** The swing a channel plays with, its own or that of the block, in hundredths of a percent (the Jam of its notes plays with it). */
const swingOf = (name) => sequencerSwing(flat().nodes.find((n) => n.id === Q.blockId)?.params.swing, Q.seq?.channels.find((c) => c.name === name)?.settings.swing) ?? 0;
const setChannel = (channel, settings) => change([{ type: 'seq.channel-set', channel, settings }]);
const setRow = (pattern, channel, row, options) => change([{ type: 'seq.row', pattern, channel, row }], options);
const setClip = (index, patch) => change([{ type: 'seq.clip-set', index, ...patch }]);
/** Places a pattern where a click, a drop or a menu asks for it: a place past the last bar or track is the last one. */
const addClip = (pattern, at, bars, track) => change([{ type: 'seq.clip-add', pattern, at: barInside(at), bars, track: Math.min(MAX_TRACK, track) }]);
/**
 * What the number fields of a dialog hold, by name: every one a whole number, or null with a message that names the field that is not one. The range is checked by the edit.
 * @param {Record<string, HTMLInputElement>} fields the fields
 * @returns {Record<string, number> | null} the numbers
 */
function wholes(fields) {
  const read = {};
  for (const [key, input] of Object.entries(fields)) {
    read[key] = wholeOf(input.value);
    if (read[key] === null) { toast(`${input.getAttribute('aria-label')} takes a whole number.`); return null; }
  }
  return read;
}

const node = () => flat().nodes.find((n) => n.id === Q.blockId);

/** Moves the sequence of the block into the song. The file stays where it is: only the block stops using it. */
async function embedSequence() {
  stopNow();
  await queue.idle();
  const text = Q.seq.text;
  if (headerLineOf(Q.blockId) === undefined) { toast('The block was not found in the song.'); return; }
  if (!(await songEdits([{ type: 'kept.embed', block: Q.blockId, sequence: text }]))) return;
  const was = Q.path;
  Q.embedded = true; Q.path = '(kept in the song)'; Q.version = null; Q.snapshot = text; Q.original = text; Q.wroteLive = false; Q.stale = true;
  render();
  toast(`The sequence is kept in the song now. ${was} is still there, and the block no longer uses it.`);
}

/** Writes the sequence out to a file of the project and lets the block use that file; the file is made new, never over another one without asking. */
async function extractSequence() {
  stopNow();
  if (headerLineOf(Q.blockId) === undefined) { toast('The block was not found in the song.'); return; }
  const input = el('input', { value: `sequences/${Q.blockId}.ampleseq`, 'aria-label': 'Path of the sequence file' });
  if (!(await ask('Extract to a file', 'The sequence is written to this file, and the block uses the file from now on.', [{ label: 'Extract', value: true, primary: true }, { label: 'Cancel', value: false }], [input]))) return;
  const path = input.value.trim().replace(/^\/+/, '');
  if (!path || !/\.(ampleseq|seq)$/i.test(path)) { toast('Give a path that ends with .ampleseq.'); return; }
  const exists = await api.get(`/api/file?path=${encodeURIComponent(path)}`).then(() => true, () => false);
  if (exists && !(await ask('File exists', `${path} is already there. Replace it with this sequence?`, [{ label: 'Replace', value: true, primary: true }, { label: 'Cancel', value: false }]))) return;
  await queue.idle();
  const text = Q.seq.text;
  const { version = null } = await api.put('/api/file', { path, text });
  if (!(await songEdits([{ type: 'kept.extract', block: Q.blockId, path }]))) return;
  Q.embedded = false; Q.path = path; Q.version = version; Q.snapshot = text; Q.original = text; Q.wroteLive = false; Q.stale = true;
  render();
  toast(`The sequence is in ${path} now, and the block uses it.`);
}
/** The lanes parameter of the block as the source writes it ('' when it has none). */
const lanesText = () => (node()?.params.lanes ?? '').replace(/^"|"$/g, '');
const lanesNow = () => parseLanes(lanesText(), Q.seq.channels);

const writeLanes = (text) => edit([text ? { type: 'setParameter', block: Q.blockId, name: 'lanes', value: text } : { type: 'removeParameter', block: Q.blockId, name: 'lanes' }]);

/** Makes an edit of the lanes of the block (docs/song-edits.md, `lanes.*`); a part of an edit of the sequence, or a turn of its own. */
async function changeLanesNow(op) {
  if (isLocked()) { toast('This block is locked: its lanes cannot be changed.'); return; }
  const before = lanesText(), { text } = await textEdits(before, [op]);
  if (text !== before) await writeLanes(text);
}
const changeLanes = (op) => queue.run(() => changeLanesNow(op)).catch((error) => toast(error.message || String(error)));

/** On opening: when the song is wider than the playlist, zoom out until all of it is in view; it never zooms in (the Fit button does that too). */
function fitIfTooWide() {
  const scroll = $('#sq-playlist .sqscroll');
  if (!scroll || !Q.seq) return;
  const total = Math.max(16, songBars(Q.seq) + 4), px = Math.floor((scroll.clientWidth - 4) / total);
  if (px >= 4 && px < Q.barPx) { Q.barPx = px; render(); }
}
let bottomWasOpen = null;
function foldBottom() { const bottom = document.querySelector('#bottom'); if (!bottom) return; if (bottomWasOpen === null) bottomWasOpen = !bottom.classList.contains('min'); bottom.classList.add('min'); const toggle = document.querySelector('#b-min'); if (toggle) toggle.textContent = '▴'; }
function unfoldBottom() { if (bottomWasOpen === null) return; const bottom = document.querySelector('#bottom'); if (bottom && bottomWasOpen) { bottom.classList.remove('min'); const toggle = document.querySelector('#b-min'); if (toggle) toggle.textContent = '▾'; } bottomWasOpen = null; }
/**
 * Before another song opens: the sequencer belongs to the song it was opened in, so its changes go into that song (or its file) first and the
 * workspace closes. Else it stayed open over the next song, and Apply or Play wrote this sequence into a block of the same name there.
 * Returns false when the person wants to keep editing (the sequence has an error and cannot be written).
 */
export async function closeSequencerForSongSwitch() {
  if (V.mode !== 'seq' || !Q.seq) return true;
  await queue.idle();
  if (dirty() && !isLocked()) {
    if (Q.error) {
      const choices = [{ label: 'Keep editing', value: false }, { label: 'Throw away and switch', value: true, primary: true }];
      if (!(await ask('Switch song', `The sequence cannot be written: ${Q.error}`, choices))) return false;
    } else {
      try { await writeFile(); } catch (error) { toast(error.message); return false; }
    }
  }
  stopNow();
  keeper.stop({ forget: !dirty() });
  Q.seq = null; Q.snapshot = ''; Q.original = ''; Q.blockId = null; Q.opened = null;
  unfoldBottom();
  setView(home());
  return true;
}

/** Back to the song. What was done here is in it: a sequence of the song is written already, the file of one is written now. Undo in the sequencer, or Revert, takes changes back. */
async function leave() {
  await queue.idle();
  if (Q.conflict) { toast('Another window changed this sequence too. Choose which one stays first.'); return; }
  if (Q.proposal) {
    const choices = [{ label: 'Stay here', value: false }, { label: 'Take it back', value: 'back' }, { label: 'Keep it', value: 'keep', primary: true }];
    const choice = await ask('A proposal', 'The change that was proposed is in this editor and not in the song yet.', choices);
    if (!choice) return;
    if (choice === 'back') await takeProposalBack();
    Q.proposal = null;
  }
  if (dirty() && !Q.error) {
    if (isLocked()) { toast('This block is locked: the changes are not written.'); return; }
    try { await writeFile(); } catch (error) { Q.keepError = error.message || String(error); paintSaved(); toast(error.message || String(error)); return; }
  }
  Object.assign(Q, afterSavedWrite(Q, Q.snapshot));
  stopNow();
  keeper.stop({ forget: true });
  unfoldBottom();
  setView(home());
}

/** The scroll places of the workspace: they survive the redraw that follows every change. */
const SCROLLERS = ['.sqbody', '#sq-rack', '#sq-patterns', '#sq-playlist', '.sqscroll'];
/** On a desktop the rack and the rows of the pattern are one grid (the style sheet makes #sq-rack, .sqmain and #sq-patterns display: contents): the card of a channel and its row of the chosen pattern sit on one line, like the channel rack of FL Studio. The DOM stays what it was. */
function placeRack(rack, main) {
  const put = (node, row, column) => { if (node) { node.style.gridRow = String(row); node.style.gridColumn = String(column); } };
  put(rack.querySelector('h4'), 1, 1); put(rack.querySelector('#sq-add-channel'), 2, 1);
  const box = main.querySelector('#sq-patterns');
  if (box) { put(box.firstElementChild, 1, 2); put(box.querySelector('#sq-pattern-head'), 2, 2); put(box.querySelector(':scope > p.note'), 2, 2); }
  const cards = [...rack.querySelectorAll(':scope > .sqchannel')], rows = box ? [...box.querySelectorAll(':scope > .sqgridrow')] : [];
  cards.forEach((card, i) => put(card, 3 + i, 1));
  rows.forEach((row, i) => put(row, 3 + i, 2));
  put(rack.querySelector(':scope > p.note'), 3 + cards.length, 1);
  for (const wide of main.querySelectorAll(':scope > :not(#sq-patterns)')) wide.style.gridColumn = '1 / -1';   // the playlist, the lanes and the messages use the whole width
}
/**
 * Set while Tab or a pointer press is moving the focus away (the step of Tab, or 'pointer'):
 * the change event it fires must not put the focus back on the redrawn control.
 */
let leaving = 0;
// the control Tab was pressed in: Chromium has already moved the focus to body when the change event of that Tab fires,
// so the step of Tab is counted from this control, not from document.activeElement
let leavingFrom = null;
function watchLeaving() {
  const mark = () => { leaving = 'pointer'; setTimeout(() => { leaving = 0; }, 0); };
  addEventListener('keydown', (event) => {
    if (event.key !== 'Tab') return;
    leaving = event.shiftKey ? -1 : 1;
    leavingFrom = event.target instanceof Element ? event.target : null;
    addEventListener('keyup', () => { leaving = 0; }, { once: true, capture: true });
    setTimeout(() => { leaving = 0; }, 1000);
  }, true);
  addEventListener('pointerdown', (event) => { if (event.target !== document.activeElement) mark(); }, true);
}
function scrollPlaces(root) {
  const places = SCROLLERS.map((selector) => [selector, root.querySelector(selector)?.scrollTop ?? 0, root.querySelector(selector)?.scrollLeft ?? 0]);
  const active = leaving && leaving !== 'pointer' && document.activeElement === document.body && leavingFrom?.isConnected ? leavingFrom : document.activeElement;
  // a change caused by Tab goes on to the next control, one caused by a click elsewhere leaves the focus alone
  const focusKey = leaving === 'pointer' ? null : leaving ? neighbourKey(root, active, leaving) : focusKeyOf(root, active);
  return {
    focusKey,
    places,
    self: [root.scrollTop, root.scrollLeft],
    parent: root.parentElement ? [root.parentElement.scrollTop, root.parentElement.scrollLeft] : null,
  };
}
function restoreScroll(root, saved) {
  const apply = () => {
    root.scrollTop = saved.self[0]; root.scrollLeft = saved.self[1];
    if (saved.parent && root.parentElement) { root.parentElement.scrollTop = saved.parent[0]; root.parentElement.scrollLeft = saved.parent[1]; }
    for (const [selector, top, left] of saved.places) { const node = root.querySelector(selector); if (node) { node.scrollTop = top; node.scrollLeft = left; } }
  };
  findByFocusKey(root, saved.focusKey)?.focus({ preventScroll: true });   // the edited clip or step keeps the keyboard
  apply();
  requestAnimationFrame(apply);
}

/** One line that says what the transport does now, and what to do next. */
function hintText() {
  const playing = loopState().playing;
  if (Q.playMode === 'pattern' && !Q.range) return `${playing ? '▶ ' : ''}PAT: the pattern ${Q.pattern ?? ''} plays alone and repeats, also before it is placed in the playlist. SONG plays the whole song with the other clips; a chosen range plays the playlist. ${Q.live ? 'A change you make while it plays comes in at the next loop.' : 'Changes are heard the next time you press Play.'} Space plays and stops.`;
  const range = Q.range ? `bars ${Q.range.at} to ${Q.range.at + Q.range.bars - 1}` : null;
  const where = range ? `The chosen part (${range}) ${Q.repeat ? 'repeats' : 'plays once'}` : `The whole song ${Q.repeat ? 'repeats' : 'plays once'}`;
  const change = Q.live ? 'A change you make while it plays comes in at the next loop.' : 'Changes are heard the next time you press Play.';
  const choose = range ? 'Drag over the bar numbers above the playlist to choose other bars (✕ clears the choice).' : 'Drag over the bar numbers above the playlist to choose bars to repeat; click a number to start from there.';
  return `${playing ? '▶ ' : ''}${where}. ${choose} ${change} Space plays and stops.`;
}

/**
 * Draws the workspace after an edit came back. By then the person may be busy again: with a button or a clip under the pressed pointer, with a pattern tab that is dragged, or in the middle
 * of typing in a field. The drawing would take that from under them, so it waits until it is done.
 */
let drawLater = false, pressed = false, typing = null;
const holds = () => pressed || !!draggingPattern || !!typing?.isConnected;
function redraw() {
  leaving = 0; leavingFrom = null;   // the focus has moved by now
  if (holds()) { drawLater = true; return; }
  render();
}
const drawWaiting = () => { if (drawLater && !holds()) redraw(); };
function watchHands() {
  const root = $('#sq');
  const soon = () => setTimeout(drawWaiting, 0);
  root.addEventListener('pointerdown', () => { pressed = true; }, true);
  // the channel that was touched last is the chosen one: F7 opens its notes
  const touch = (event) => { const row = event.target.closest?.('.sqchannel, .sqgridrow'), name = row?.dataset.channel ?? row?.dataset.voice; if (name) Q.channel = name; };
  root.addEventListener('pointerdown', touch, true);
  root.addEventListener('focusin', touch);
  for (const name of ['pointerup', 'pointercancel']) addEventListener(name, () => { setTimeout(() => { pressed = false; drawWaiting(); }, 0); }, true);   // after the click
  addEventListener('dragend', soon, true);
  root.addEventListener('input', (event) => { typing = event.target; }, true);
  for (const name of ['change', 'focusout']) root.addEventListener(name, () => { typing = null; soon(); }, true);
}

let hintOpen = false;   // the explanation of playing and looping is behind the (i) button until it is asked for
function render() {
  const root = $('#sq');
  drawLater = false;
  if (!root || !Q.seq) return;
  const savedScroll = scrollPlaces(root);
  root.innerHTML = '';
  const locked = readOnly() || !!node()?.flags.includes('lock');
  const undoButton = el('button', { id: 'sq-undo', textContent: `↶ Undo (${Q.undo.length})`, title: 'Undo (Ctrl+Z)', disabled: !Q.undo.length, onclick: () => undoEdit() });
  const redoButton = el('button', { id: 'sq-redo', textContent: `↷ Redo (${Q.redo.length})`, title: 'Redo (Ctrl+Y)', disabled: !Q.redo.length, onclick: () => redoEdit() });
  const deleteClipButton = el('button', { id: 'sq-clip-delete', textContent: '✕ Delete clip', disabled: locked || Q.clip < 0 || Q.clip >= Q.seq.clips.length, title: 'Remove the chosen clip of the playlist (the one with the outline): Delete does the same, Ctrl+Z takes it back', onclick: () => deleteChosenClip() });
  const bar = el('div', { className: 'bmbar' }, [
    el('button', { id: 'sq-apply', textContent: '← To the song', title: 'Go back to the song. Every change is kept.', onclick: () => leave().catch((error) => toast(error.message || String(error))) }),
    el('b', { textContent: `Sequencer: ${node()?.title ?? ''}  ${Q.path}` }),
    savedNode(),
    el('button', { id: 'sq-ai', textContent: 'AI ▾', title: 'Ask Codex about this sequence (nothing changes until you accept a proposal)', onclick: (event) => { const r = event.currentTarget.getBoundingClientRect(); import('./ai.js').then((m) => m.openAiMenu(r.left, r.bottom + 2, { context: 'sequence', path: Q.embedded ? S.path : Q.path, song: S.path, block: Q.blockId })).catch((error) => toast(error.message || String(error))); } }),
    undoButton, redoButton, deleteClipButton,
    el('button', { id: Q.embedded ? 'sq-extract' : 'sq-embed', textContent: Q.embedded ? '⤒ Extract to a file...' : '⤓ Keep in the song', title: Q.embedded ? 'Write this sequence to a file of the project and use that file instead' : 'Keep this sequence in the song itself, in the block (the file stays where it is)', disabled: locked, onclick: () => (Q.embedded ? extractSequence() : embedSequence()).catch((error) => toast(error.message || String(error))) }),
    el('span', { className: 'sqtransport' }, [
      el('span', { className: 'sqmode', role: 'group', 'aria-label': 'Play mode' }, [
        el('button', { id: 'sq-mode-pat', textContent: 'PAT', className: Q.playMode === 'pattern' ? 'on' : '', 'aria-pressed': String(Q.playMode === 'pattern'), title: 'Pattern: the chosen pattern repeats, from its first place in the playlist', onclick: () => setPlayMode('pattern') }),
        el('button', { id: 'sq-mode-song', textContent: 'SONG', className: Q.playMode === 'song' ? 'on' : '', 'aria-pressed': String(Q.playMode === 'song'), title: 'Song: the playlist plays, the whole song or the bars chosen on the ruler', onclick: () => setPlayMode('song') }),
      ]),
      el('button', { id: 'sq-play', className: 'primary', textContent: '▶ Play', title: Q.stale || !Q.builtTake ? 'Build what changed, then play (Space). It starts at the first of the chosen bars, or at the bar you clicked on the ruler, or at bar 1.' : 'Play (Space). It starts at the first of the chosen bars, or at the bar you clicked on the ruler, or at bar 1.', onclick: () => playNow().catch((e) => { setStatus(''); toast(e.message || String(e)); }) }),
      el('button', { id: 'sq-stop', textContent: '■ Stop', title: 'Stop playing', disabled: !(loopState().playing || Q.preparing), onclick: () => stopNow() }),
      el('button', { id: 'sq-repeat', className: Q.repeat ? 'on' : '', textContent: '⟳ Loop', 'aria-pressed': String(Q.repeat), title: 'On: when it reaches the end it starts again (the chosen bars, or the whole song when none are chosen). Off: it plays once and stops.', onclick: () => { Q.repeat = !Q.repeat; setLoopRange(loopSeconds(), Q.repeat).catch(() => {}); render(); } }),
      el('button', { id: 'sq-live', className: Q.live ? 'on' : '', textContent: '● Live', 'aria-pressed': String(Q.live), title: 'On: changes play next loop. Off: on next Play.', onclick: () => { Q.live = !Q.live; if (!Q.live) { clearTimeout(liveTimer); Q.liveAgain = false; } render(); } }),
      el('span', { id: 'sq-pos', className: 'sqpos', textContent: `bar ${Q.cursor}` }),
      rangeFields(),
      el('span', { id: 'sq-scope', className: 'sqrangelabel', textContent: scopeText({ mode: Q.playMode, pattern: Q.pattern, range: Q.range, repeat: Q.repeat, savedLoop: Q.seq.loop }) }),
      el('span', { id: 'sq-version', className: 'sqrangelabel', role: 'status' }),
      ...(Q.range ? [el('span', { id: 'sq-range', className: 'sqrangelabel', textContent: `repeat bars ${Q.range.at} to ${Q.range.at + Q.range.bars - 1}` }), el('button', { id: 'sq-range-clear', textContent: '✕', title: 'Do not repeat a part: repeat the whole song', onclick: () => chooseRange(null).catch(() => {}) })] : []),
      el('span', { id: 'sq-status', className: 'sqstatus', textContent: Q.status }),
      el('button', { id: 'sq-hint-toggle', className: 'sqinfo', textContent: 'ⓘ', title: 'How playing and looping work', 'aria-label': 'Explain playing and looping', 'aria-expanded': String(hintOpen), onclick: () => { hintOpen = !hintOpen; render(); } }),
    ]),
    el('span', { className: 'sp' }), createSaveControl(),
  ]);
  root.append(bar);
  root.append(el('p', { id: 'sq-hint', className: 'sqhint', hidden: !hintOpen, textContent: hintText() }));
  if (Q.error) root.append(el('p', { className: 'seqerr', id: 'sq-error', textContent: `The file cannot be read as a sequence: ${Q.error}. Fix it in the source (Edit as text in the project panel) and open the sequencer again.` }));
  const body = el('div', { className: 'sqbody' });
  const rack = el('div', { className: 'sqrack', id: 'sq-rack' });
  const main = el('div', { className: 'sqmain' });
  body.append(rack, main);
  root.append(body);
  paintRack(rack, locked);
  paintPatterns(main, locked);
  paintPlaylist(main, locked);
  const lanes = el('div', { className: 'sqlanes', id: 'sq-lanes' });
  main.append(lanes);
  paintLanes(lanes);
  placeRack(rack, main);
  startTick();
  restoreScroll(root, savedScroll);
  const problems = check(Q.seq);
  if (problems.length) main.append(el('p', { className: 'seqerr', textContent: problems.join('. ') + '.' }));
}

// ---------- playing: a repeat range, a playhead and live changes (plan sequencer-live) ----------
/** The places of this block, from its own bar 1: the sequence starts where the block starts in the song. */
const places = () => songPlaces().from(originOf(node()));
const barAxis = () => new BarAxis(places(), Q.barPx);
/** The bars that PAT repeats: the first place of the chosen pattern in the playlist (null when it is in no clip). */
const patternRange = () => { const clip = Q.seq?.clips.find((c) => c.pattern === Q.pattern); return clip ? { at: clip.at, bars: clip.bars } : null; };
/** The part that repeats: the bars chosen on the ruler, else (in PAT) the chosen pattern, else the whole song. */
const effectiveRange = () => Q.range;   // PAT without a range plays the pattern alone (issue 238), it no longer borrows its first place in the playlist
const loopSeconds = () => { const range = effectiveRange(); return range ? rangeSeconds(range, places(), Infinity) : null; };
function setPlayMode(mode) {
  if (Q.playMode === mode) return;
  Q.playMode = mode;
  try { localStorage.setItem('ample.sq.playMode', mode); } catch { /* storage may be blocked */ }
  render();
  if (loopState().playing) playNow().catch((e) => toast(e.message || String(e)));   // the music follows the switch
}

/** Makes sure there is a take of the block that matches the file: writes the file and builds the block when something changed. */
async function ensureTake() {
  while (Q.liveBusy) await new Promise((r) => setTimeout(r, 100));   // a background build of the same block finishes first
  await queue.idle();
  const plan = playPlan({ locked: isLocked(), hasTake: !!Q.builtTake, stale: Q.stale });
  if (plan === 'reuse') return Q.builtTake;
  Q.busy = true;
  try {
    if (plan === 'write-and-build') await writeFile(true);
    // the take of THIS build: the store still holds the take of an earlier build, which a failed or cancelled build must not hand back
    const made = takeFromReport(await build(Q.blockId), Q.blockId);
    if (!made.ok) { Q.stale = true; throw new Error(made.message); }
    Q.builtTake = made.take; Q.stale = false;
    return made.take;
  } finally { Q.busy = false; }
}

/** Plays from the start of the repeat range, else from the cursor (the bar last clicked on the ruler). */
const playGuard = createAuditionGuard(() => Q.path + '|' + (Q.blockId || ''));

/** Shows that Play is preparing (a build may be needed): Stop is then a Cancel. */
function setPreparing(on) {
  Q.preparing = on;
  const stop = $('#sq-stop');
  if (stop) { stop.disabled = !(on || loopState().playing); stop.title = on ? 'Cancel: nothing will play' : 'Stop playing'; }
}

/** PAT: the chosen pattern alone, built as a draft (the song and its files stay as they are) and looped; it needs no place in the playlist and has no other clip in it (issue 238). */
async function playIsolated() {
  const current = playGuard.begin();
  await queue.idle();
  if (!current()) return;
  const pattern = Q.seq?.patterns.find((p) => p.name === Q.pattern);
  if (!pattern) { toast('Choose a pattern first.'); return; }
  setPreparing(true);
  try {
    setStatus('building the pattern...');
    const alone = await textEdits(Q.seq.text, [{ type: 'seq.pattern-alone', pattern: pattern.name }]);
    const report = await api.post('/api/build', { path: S.path, intent: 'preview', only: Q.blockId, override: { block: Q.blockId, name: 'sequence', value: alone.text } });
    const made = takeFromReport(report, Q.blockId);
    if (!made.ok) throw new Error(made.message);
    if (!current()) return;
    Q.isolated = true;
    await startLoopPlayer(made.take, { from: 0, loop: rangeSeconds({ at: 1, bars: pattern.bars }, places(), Infinity), looping: true });
    if (!current()) { stopLoopPlayer(); Q.isolated = false; return; }
    setStatus('');
  } finally {
    if (current.latest()) setPreparing(false);
  }
}

async function playNow() {
  unlockAudio();
  if (Q.error) { toast('Fix the file first: ' + Q.error); return; }
  if (Q.playMode === 'pattern' && !Q.range) { await playIsolated(); return; }
  Q.isolated = false;
  const current = playGuard.begin();   // Stop, leaving, or a newer Play makes this one stale after each wait
  setPreparing(true);
  try {
    setStatus(Q.stale || !Q.builtTake ? 'building...' : '');
    const take = await ensureTake();
    if (!current()) return;
    const range = effectiveRange();
    const from = secondsOfBar(range ? range.at : Q.cursor, places());
    await startLoopPlayer(take, { from, loop: loopSeconds(), looping: Q.repeat });
    if (!current()) { stopLoopPlayer(); return; }
    setStatus('');
  } finally {
    if (current.latest()) setPreparing(false);
  }
}

async function stopNow() { playGuard.invalidate(); Q.isolated = false; setPreparing(false); stopLoopPlayer(); setStatus(''); }

/** Chooses (or clears) the stretch that repeats; while it plays the change is heard at once. */
async function chooseRange(range, { play = false } = {}) {
  Q.range = range;
  if (range) Q.cursor = range.at;
  render();
  if (play) await playNow();
  else if (loopState().playing) { if (Q.isolated) await playNow(); else await setLoopRange(loopSeconds(), Q.repeat); }   // a chosen range plays the playlist, not the pattern alone
}

const repeatRange = (range) => { Q.repeat = true; chooseRange(range, { play: true }).catch((e) => toast(e.message || String(e))); };

/** The bars to audition typed in two fields, next to the transport: the keyboard and a small zoom reach an exact range (issue 257). */
function rangeFields() {
  const from = el('input', { type: 'number', min: '1', className: 'sqrange-in', value: String(Q.range?.at ?? Q.cursor), 'aria-label': 'First bar of the range to audition' });
  const bars = el('input', { type: 'number', min: '1', className: 'sqrange-in', value: String(Q.range?.bars ?? 1), 'aria-label': 'Number of bars of the range' });
  const apply = () => {
    const range = rangeFromFields(from.value, bars.value);
    if (!range) { toast('Give the first bar and the number of bars, both 1 or more.'); return; }
    chooseRange(range).catch((error) => toast(error.message || String(error)));
  };
  from.onchange = apply;
  bars.onchange = apply;
  const word = (text) => el('span', { textContent: text });
  return el('span', { className: 'sqrange-fields', role: 'group', 'aria-label': 'Range to audition' }, [word('range: bar '), from, word(' for '), bars, word(' bars')]);
}

function setStatus(text) {
  Q.status = text;
  const node = $('#sq-status');
  if (node) node.textContent = text;
}

/** A change while the music plays: build it in the background and let the player bring it in when the loop comes round. */
let liveTimer = 0;
function scheduleLive() {
  clearTimeout(liveTimer);
  if (!Q.live || !loopState().playing || isLocked()) return;
  liveTimer = setTimeout(() => liveSwap().catch((e) => { setStatus('the new version could not be built'); toast(e.message || String(e)); }), 700);
}

let liveReport = null;   // the report of the live build that just ran: the take comes from it, not from an earlier build
const liveSwap = createLiveSwap({
  state: Q,
  isPlaying: () => loopState().playing,
  write: () => writeFile(true),
  build: async () => { liveReport = await build(Q.blockId); },
  takeOf: () => takeFromReport(liveReport, Q.blockId).take,
  swap: (take) => swapTake(take),
  setStatus: (text) => setStatus(text),
});

let tickFrame = 0;
function startTick() {
  if (tickFrame) return;
  const frame = () => {
    if (V.mode !== 'seq') { tickFrame = 0; return; }
    paintPlayhead();
    tickFrame = requestAnimationFrame(frame);
  };
  tickFrame = requestAnimationFrame(frame);
}

/** The light next to a channel follows what plays at the playhead (a note, a drum step, a loop). */
function paintLights(st) {
  const lights = document.querySelectorAll('#sq-rack .sqlight');
  if (!lights.length) return;
  const on = st.playing ? activeChannels(Q.seq, barAt(st.position, places()), barBeats()) : new Set();
  lights.forEach((light) => light.classList.toggle('on', on.has(light.dataset.channel)));
}
/** The place in the sequence (1-based bar, fractional) that sounds now: the loop player of this window first, else the song that plays (the block's parts, like the Jam follows it). Null when nothing plays. */
function sequenceBarNow(st) {
  if (st.playing) return barAt(st.position, places());
  const bar = Q.blockId ? songBarNow() : null;
  if (bar == null) return null;
  const node = flat().nodes.find((n) => n.id === Q.blockId), tick = clipTickAt(node?.parts, bar, 3840, restarts(node?.params));
  return tick == null ? null : 1 + tick / 3840;
}
/** A thin line in every row of the chosen pattern that moves over the bars while that pattern plays (paintRowHeads). */
function paintRowHeads(st) {
  const rows = document.querySelectorAll('#sq-patterns .sqgridrow');
  if (!rows.length) return;
  const at = sequenceBarNow(st), clip = at == null ? null : Q.seq?.clips.find((c) => at >= c.at && at < c.at + c.bars && c.pattern === Q.pattern), pattern = clip && Q.seq.patterns.find((p) => p.name === clip.pattern);
  const fraction = pattern ? ((at - clip.at) % pattern.bars) / pattern.bars : null;
  rows.forEach((row) => {
    let head = row.querySelector(':scope > .sqrowhead');
    const cells = [...row.querySelectorAll('.sqbar')], span = cells.length ? cells : [row.querySelector('.sqthumbwrap, canvas, svg')].filter(Boolean);
    if (fraction == null || !span.length) { if (head) head.hidden = true; return; }
    if (!head) { head = el('i', { className: 'sqrowhead', 'aria-hidden': 'true' }); row.append(head); }
    const box = row.getBoundingClientRect(), first = span[0].getBoundingClientRect(), last = span[span.length - 1].getBoundingClientRect();
    head.hidden = false; head.style.left = `${first.left - box.left + fraction * (last.right - first.left)}px`;
  });
}
function paintPlayhead() {
  const st = loopState();
  paintLights(st); paintRowHeads(st);
  const hint = $('#sq-hint');
  if (hint) { const text = hintText(); if (hint.textContent !== text) hint.textContent = text; }
  const head = $('#sq-playhead');
  if (head) { head.style.display = st.playing ? '' : 'none'; head.style.left = `${barAxis().xAtSeconds(st.position)}px`; }
  const pos = $('#sq-pos');
  if (pos) pos.textContent = st.playing ? `bar ${barAt(st.position, places()).toFixed(1)}` : `bar ${Q.cursor}`;
  const stop = $('#sq-stop');
  if (stop) stop.disabled = !(st.playing || Q.preparing);
  const version = $('#sq-version');   // which version of the edits is heard (issue 264)
  if (version) version.textContent = versionState({ playing: st.playing, preparing: Boolean(Q.preparing || Q.busy || Q.liveBusy), pending: Boolean(st.pending), stale: Q.stale });
  if (st.playing && st.pending) { const status = $('#sq-status'); if (status && !status.textContent) status.textContent = 'change plays next loop'; }
  if (!st.pending && Q.status === 'change plays next loop' && st.playing) setStatus('');
}

// ---------- the channel rack ----------
let hearing = 0;
/** Plays a short phrase of the instrument of a General MIDI channel (its soundfont, bank and program), so it can be chosen by ear. */
const stopHearing = () => { hearing++; stopPlayback(); };
async function hearGm(c, programOverride) {
  const mine = ++hearing;
  const program = programOverride ?? Number(c.settings.program ?? 0);
  const base = auditionPitch({ ...c, settings: { ...c.settings, program: String(program) } }), ppq = 480;
  const notes = [0, 4, 7, 12].map((interval, index) => ({ bar: 1, tick: index * 240, ticks: index === 3 ? 960 : 240, ppq, pitch: base + interval, velocity: 90 }));
  try {
    const result = await api.gmAudition({ file: c.settings.file || 'pack:musescore-general', bank: Number(c.settings.bank ?? 0), program, channel: 0, gain: 0, limiter: 'soft', notes });
    if (mine === hearing) await playTransient(result.blob);
  } catch (error) { if (mine === hearing) toast(error.message || String(error)); }
}

function baseName(path) { return String(path || '').split('/').pop() || '(none)'; }

/**
 * Sounds dropped on the channels: on a channel they replace its sound (the sample of a drum, the file of a loop, the sample set of a notes channel when a folder is dropped),
 * on the empty part of the rack, or below the channels, they make a new channel. A file from the project panel or from the computer (it is uploaded first) can be dropped;
 * an MP3 is turned into a WAV first.
 */
const AUDIO = /\.(wav|mp3|flac|ogg|aif|aiff)$/i;
async function droppedSounds(event) {
  const own = draggedFile();
  if (own) return [{ path: own.path, isDir: !!own.isDir }];
  const files = [...(event.dataTransfer?.files || [])];
  if (!files.length) return [];
  const done = await uploadProjectFiles(files, 'samples', () => {});
  return done.filter(Boolean).map((result) => ({ path: result.converted || result.path, isDir: false }));
}

function dropOnChannel(host, row, channel, locked) {
  row.ondragover = (event) => { if (locked || !(draggedFile() || dragHasFiles(event))) return; event.preventDefault(); event.stopPropagation(); event.dataTransfer.dropEffect = 'copy'; row.classList.add('drop-ok'); };
  row.ondragleave = () => row.classList.remove('drop-ok');
  row.ondrop = async (event) => {
    row.classList.remove('drop-ok');
    if (locked) return;
    event.preventDefault(); event.stopPropagation();
    try {
      const [sound] = await droppedSounds(event);
      if (!sound) return;
      const { key, problem } = dropKey(channel, sound.path, sound.isDir);
      if (problem) { toast(sound.isDir ? problem : `${problem} On the empty part of the rack a sound makes a channel of its own.`); return; }
      if (await setChannel(channel.name, { [key]: sound.path })) toast(`${channel.name} plays ${sound.path} now.`);
    } catch (error) { toast(error.message || String(error)); }
  };
}

/** Adds a sound file as a drum channel of the sequencer that is open; without one the rack is opened (or made) first. */
export async function addSoundChannel(path) {
  if (V.mode !== 'seq' || !Q.seq) {
    const there = flat().nodes.find((n) => n.tpl === 'sequencer');
    if (!there) {
      const { makeRack } = await import('./rack.js');
      const made = await makeRack({ samples: [{ name: baseName(path).replace(/\.[^.]+$/, ''), file: await asWav(path) }] });
      if (made) await openSequencer(made);
      return;
    }
    await openSequencer(there.id);
    if (V.mode !== 'seq' || !Q.seq) return;
  }
  if (isLocked()) { toast('This sequence is locked: nothing was added.'); return; }
  const file = await asWav(path), name = baseName(path).replace(/\.[^.]+$/, '');
  if (await change((seq) => [{ type: 'seq.channel-add', name, fromFile: true, kind: 'drum', settings: { sample: file, color: colorOf(seq.channels.length) } }])) {
    toast(`${name} is a new channel.`, { label: 'Undo', run: undoEdit });
  }
}

function dropOnRack(host, locked) {
  host.ondragover = (event) => { if (locked || !(draggedFile() || dragHasFiles(event))) return; event.preventDefault(); event.dataTransfer.dropEffect = 'copy'; host.classList.add('drop-ok'); };
  host.ondragleave = (event) => { if (!host.contains(event.relatedTarget)) host.classList.remove('drop-ok'); };
  host.ondrop = async (event) => {
    host.classList.remove('drop-ok');
    if (locked) return;
    event.preventDefault();
    try {
      const sounds = (await droppedSounds(event)).filter((sound) => sound.isDir || AUDIO.test(sound.path));
      if (!sounds.length) return;
      const added = (sound, place) => ({
        type: 'seq.channel-add',
        name: sound.path.split('/').pop().replace(/\.[A-Za-z0-9]+$/, ''),
        fromFile: true,
        kind: sound.isDir ? 'notes' : 'drum',
        settings: { [sound.isDir ? 'set' : 'sample']: sound.path, color: colorOf(place) },
      });
      if (await change((seq) => sounds.map((sound, i) => added(sound, seq.channels.length + i)))) toast('A channel was made of what was dropped.');
    } catch (error) { toast(error.message || String(error)); }
  };
}

const removeChannel = (c) => change([{ type: 'seq.channel-remove', channel: c.name }], { lanes: { type: 'lanes.remove', channel: c.name } });

/** Renames a channel on its own button: Enter keeps the name, Escape and leaving the field put the old one back; a name that cannot be is refused with the reason. */
function renameHere(c) {
  const button = [...document.querySelectorAll('#sq-rack .sqchannel')].find((row) => row.dataset.channel === c.name)?.querySelector('.sqname');
  if (!button) return;
  const field = el('input', { type: 'text', className: 'sqname', value: c.name, maxLength: 60, 'aria-label': `New name of ${c.name}` });
  let done = false;
  const end = async (keep) => {
    if (done) return;
    done = true;
    const to = field.value.trim();
    if (!keep || !to || to === c.name) { typing = null; redraw(); return; }
    typing = null;
    await change([{ type: 'seq.channel-rename', channel: c.name, to }], { lanes: { type: 'lanes.rename', channel: c.name, to } });
  };
  field.onkeydown = (event) => {
    event.stopPropagation();
    if (event.key === 'Enter') { event.preventDefault(); end(true); } else if (event.key === 'Escape') { event.preventDefault(); end(false); }
  };
  field.onblur = () => end(false);
  button.replaceWith(field);
  typing = field;   // a drawing waits while the name is typed
  field.focus(); field.select();
}

/** Plays the sound of a channel once. The song that plays goes on only when the sound has a player of its own; so it is not started over a playing song. */
async function hearChannel(c) {
  if (c.type === 'gm') { await hearGm(c); return true; }
  const path = c.type === 'drum' ? c.settings.sample : c.type === 'loop' ? c.settings.file : null;
  if (!path) return false;
  await soundPlayer.play(path);
  return true;
}

/** The sound of a channel in a small window beside it: what it plays, a button to hear it, its level and its place. */
function openSound(c, row, locked) {
  const now = () => Q.seq?.channels.find((x) => x.name === c.name) ?? c;
  const say = (error) => toast(error.message || String(error));
  const field = (key, label, min, max, empty = 0) => {
    const input = el('input', { type: 'number', className: 'seqn', min, max, step: 'any', value: now().settings[key] ?? empty, disabled: locked, 'aria-label': `${label} of ${c.name}` });
    input.onchange = async () => {
      const typed = input.value;
      const { changes, error } = input.validity.badInput ? { error: `${label} takes a number.` } : channelChanges(now(), { [key]: typed });
      if (error) toast(error); else if (Object.keys(changes).length) await setChannel(c.name, changes);
      if (input.value === typed) input.value = now().settings[key] ?? empty;   // typed in again meanwhile: that stays
    };
    return el('label', {}, [`${label} `, input]);
  };
  const source = { drum: ['sample', ['.wav'], 'file'], loop: ['file', ['.wav'], 'file'], gm: ['file', ['.sf2'], 'file'] }[c.type] ?? ['set', [], 'folder'];
  const [key, accept, mode] = source;
  const words = () => (now().settings[key] ? now().settings[key] : c.type === 'gm' ? 'General MIDI pack' : key === 'set' ? 'built-in tone' : 'no sound yet');
  const path = el('span', { className: 'note', textContent: words() });
  const choose = el('button', { textContent: 'Choose...', disabled: locked, onclick: async () => {
    const chosen = await openProjectFilePicker(now().settings[key] ?? '', accept, mode);
    if (chosen !== undefined && await setChannel(c.name, { [key]: chosen })) path.textContent = words();
  } });
  const hear = el('button', { className: 'sqhear', textContent: '▶ Hear it',
    onclick: () => hearChannel(now()).then((heard) => { if (!heard) toast(noSound(now())?.tip ?? 'Play the pattern to hear this channel: it has no sound of its own to play.'); }, say) });
  openSoundBox(c.name, row, [[hear, path, choose], [field('vol', 'Level in dB', -60, 12), field('pan', 'Pan', -32, 32)],
    ...(c.type === 'loop' ? [] : [[field('swing', 'Swing in percent', 0, 60, '')]])]);
  if (!loopState().playing) hearChannel(now()).catch(say);
}

/** The items of the menu of a channel (sequencer-channel in ThingMenus.txt gives their order); `where` is what was pressed, for the window of its sound. */
function channelItems(c, locked, where) {
  const drum = c.type === 'drum', notes = isNoteChannel(c) || c.type === 'guitar';
  const row = [...document.querySelectorAll('#sq-rack .sqchannel')].find((x) => x.dataset.channel === c.name);
  const jam = [...document.querySelectorAll('#sq-patterns .sqgridrow')].find((x) => x.dataset.voice === c.name)?.querySelector('button.sqlite');
  const fill = (every) => ({ label: `Every ${every} steps`, edits: true, fn: () => change([{ type: 'seq.row-fill', pattern: Q.pattern, channel: c.name, every, sixteenths: stepsPerBar() }]) });
  return [
    { label: 'Open', fn: () => openSound(c, row ?? where, locked) },
    ...(notes && jam && !jam.disabled ? [{ label: 'Piano roll', fn: () => jam.click() }] : []),
    { label: 'Rename…', hint: 'F2', edits: true, fn: () => renameHere(c) },
    { label: 'Colour…', edits: true, fn: () => row?.querySelector('.sqcolor')?.click() },
    ...(drum && Q.pattern ? [{ label: 'Fill steps', children: [2, 4, 8].map(fill) }, { label: 'Clear the row', edits: true, fn: () => setRow(Q.pattern, c.name, '') }] : []),
    { label: 'Duplicate', edits: true, fn: () => change([{ type: 'seq.channel-copy', channel: c.name }]) },
    { label: 'Delete', danger: true, edits: true, fn: () => removeChannel(c) },
  ];
}
/** Gives an element the menu of a channel: right click, Shift+F10, the menu key and a long press. `skip` says which presses are no menu (a field keeps its own). */
const wireChannel = (element, c, locked, skip) => wireThingMenu(element, 'sequencer-channel', (event) => (skip(event) ? null : element),
  (thing) => channelItems(c, locked, thing), { readOnly: locked, label: `Actions of ${c.name}` });

function paintRack(host, locked) {
  dropOnRack(host, locked);
  const add = el('select', { id: 'sq-add-channel', disabled: locked, 'aria-label': 'Add a channel', title: 'Add a channel of a type' }, [el('option', { value: '', textContent: '+ channel...' }), ...TYPES.map((t) => el('option', { value: t, textContent: t }))]);
  add.onchange = () => {
    if (!add.value) return;
    const kind = add.value;
    add.value = '';
    change((seq) => [{ type: 'seq.channel-add', kind, settings: { ...(kind === 'loop' ? { bars: '2' } : {}), color: colorOf(seq.channels.length) } }]);
  };
  host.append(el('h4', { textContent: 'Channels', style: 'padding:0 0 4px' }), add);
  Q.seq.channels.forEach((c, index) => {
    const row = el('div', { className: 'sqchannel' });
    row.dataset.channel = c.name;
    dropOnChannel(host, row, c, locked);
    const color = el('input', { type: 'color', className: 'sqcolor', value: /^#[0-9a-f]{6}$/i.test(c.settings.color ?? '') ? c.settings.color : colorOf(index), disabled: locked, 'aria-label': `Colour of ${c.name}` });
    color.onchange = () => setChannel(c.name, { color: color.value });
    const rename = async () => {
      const input = el('input', { value: c.name });
      const buttons = [{ label: 'OK', value: true, primary: true }, { label: 'Cancel', value: false }];
      if (!(await ask('Rename channel', 'Letters, digits, - and _. The lanes follow.', buttons, [input]))) return;
      const to = input.value.trim();
      await change([{ type: 'seq.channel-rename', channel: c.name, to }], { lanes: { type: 'lanes.rename', channel: c.name, to } });
    };
    const opens = mouseScheme() === 'nectar';
    const name = el('button', {
      className: 'sqname',
      textContent: c.name,
      title: opens ? 'Hear it and see its sound (F2 or a double click renames it)' : 'Rename this channel',
      disabled: locked && !opens,
      onclick: () => (opens ? openSound(c, row, locked) : rename()),
    });
    if (!locked) name.ondblclick = () => renameHere(c);
    name.addEventListener('keydown', (event) => {
      if (locked || (event.key !== 'F2' && event.key !== 'Delete')) return;
      event.preventDefault(); event.stopPropagation();
      if (event.key === 'F2') renameHere(c); else removeChannel(c);
    });
    wireChannel(row, c, locked, (event) => event.target?.closest?.('input, select'));   // a field keeps the menu of the browser: paste
    const type = el('select', { disabled: locked, 'aria-label': `Type of ${c.name}` }, TYPES.map((t) => el('option', { value: t, textContent: t, selected: t === c.type })));
    type.onchange = () => change([{ type: 'seq.channel-set', channel: c.name, kind: type.value }]);
    const isOn = (seq, key) => seq.channels.find((x) => x.name === c.name)?.settings[key] === 'on';
    const toggle = (key, label, title) => el('button', {
      className: `sqtoggle${isOn(Q.seq, key) ? ' on' : ''}`,
      textContent: label,
      title,
      disabled: locked,
      'aria-pressed': String(isOn(Q.seq, key)),
      onclick: () => change((seq) => [{ type: 'seq.channel-set', channel: c.name, settings: { [key]: isOn(seq, key) ? null : 'on' } }]),
    });
    // what a person typed or chose, as it was typed: the default is not written, a value that cannot be is refused with the reason and the old one comes back
    const typed = (input, key, old) => () => {
      const { changes, error } = channelChanges(c, { [key]: input.value });
      if (error) { input.value = old; toast(error); return; }
      if (Object.keys(changes).length) setChannel(c.name, changes); else input.value = old;
    };
    const number = (key, label, min, max, fallback) => {
      const about = { title: label, disabled: locked, 'aria-label': `${label} of ${c.name}` };
      const input = el('input', { type: 'number', className: 'seqn', value: c.settings[key] ?? fallback, min, max, step: 'any', ...about });
      const change = typed(input, key, input.value);
      input.onchange = () => {
        if (input.validity.badInput) { toast(`${label} takes a number.`); input.value = c.settings[key] ?? fallback; return; }
        change();
      };
      return input;
    };
    row.append(el('span', { className: 'sqlight', 'data-channel': c.name, title: 'Lights up while this channel sounds', 'aria-hidden': 'true' }), color, name, type, toggle('mute', 'M', `Mute ${c.name}`), toggle('solo', 'S', `Solo ${c.name}`), number('vol', 'Level in dB', -60, 12, 0), number('pan', 'Pan', -32, 32, 0),
      el('button', {
        className: 'seqx',
        textContent: '✕',
        title: `Remove ${c.name} (its rows go too)`,
        disabled: locked,
        onclick: () => removeChannel(c),
      }));
    const details = el('div', { className: 'sqdetails' });
    // the General MIDI program: type a number or a name (the browser suggests the names), the name of the chosen instrument is shown under the row
    const gmName = el('span', { className: 'sqgmname' });
    const showGmName = () => { const program = Number(c.settings.program ?? 0), bank = Number(c.settings.bank ?? 0); gmName.textContent = bank === 0 && gmProgramName(program) ? `♪ ${gmProgramName(program)} (GM ${program})` : ''; gmName.hidden = !gmName.textContent; };
    const programField = () => {
      const input = el('input', { type: 'text', className: 'seqn', autocomplete: 'off', inputMode: 'text', value: String(c.settings.program ?? 0), title: 'Program (0 to 127): type a number or an instrument name', disabled: locked, 'aria-label': `Program of ${c.name}` });
      // a chosen instrument ends the typing: the field is left, so the drawing that follows does not put the focus back in it, which would open the list again
      const pick = (program) => { input.onchange = null; input.blur(); setChannel(c.name, { program: String(program) }); };
      if (!locked) attachGmPicker(input, { hear: (program) => hearGm(c, program), stopHear: stopHearing, pick });
      input.onchange = typed(input, 'program', input.value);
      return input;
    };
    const pick = async (key, label, mode, accept) => {
      const chosen = await openProjectFilePicker(c.settings[key] ?? '', accept, mode);
      if (chosen !== undefined) setChannel(c.name, { [key]: chosen });
    };
    const pickSet = (title, none) => el('button', {
      textContent: `set: ${c.settings.set ? baseName(c.settings.set) : none}`, title, disabled: locked, onclick: () => pick('set', 'set', 'folder', []),
    });
    const silent = noSound(c);
    const sourceOf = (key, choose) => ({
      className: silent ? 'nosound' : '', textContent: silent ? `${silent.mark}: silent` : `${key}: ${baseName(c.settings[key])}`, title: silent ? `${silent.tip} ${choose}.` : c.settings[key],
    });
    if (c.type === 'drum') details.append(el('button', { ...sourceOf('sample', 'Choose a WAV file of the project'), disabled: locked,
      onclick: () => pick('sample', 'sample', 'file', ['.wav']) }),
      el('button', { className: 'sqhear', textContent: '▶', title: 'Hear this sample', 'aria-label': `Hear ${c.name}`, disabled: !c.settings.sample,
      onclick: () => soundPlayer.play(c.settings.sample).catch((error) => toast(error.message || String(error))) }));
    else if (c.type === 'loop') details.append(el('button', { ...sourceOf('file', 'Choose a loop'), disabled: locked,
      onclick: () => pick('file', 'file', 'file', ['.wav']) }),
      number('bars', 'Bars of the loop', 1, 64, 1));
    else if (c.type === 'guitar') {
      const voicing = el('select', { disabled: locked, 'aria-label': `Voicing of ${c.name}` }, ['open', 'triad', 'power'].map((v) => el('option', { value: v, textContent: v, selected: v === (c.settings.voicing ?? 'open') })));
      voicing.onchange = typed(voicing, 'voicing', voicing.value);
      details.append(pickSet('A folder of guitar notes (e2.wav, a2.wav, ...)', '(choose)'), voicing, number('stagger', 'Stagger in ms', 0, 80, 22));
    } else if (c.type === 'gm') {
      details.append(el('button', { textContent: `soundfont: ${c.settings.file ? baseName(c.settings.file.replace(/^pack:/, '')) : 'General MIDI pack'}`, title: c.settings.file || 'Choose a SoundFont of the project (the General MIDI pack is the default)', disabled: locked, onclick: () => pick('file', 'file', 'file', ['.sf2']) }), programField(), number('bank', 'Bank', 0, 127, 0), el('button', { className: 'sqhear', textContent: '▶', title: 'Hear this instrument: a short phrase with the soundfont, bank and program that are chosen', 'aria-label': `Hear ${c.name}`, onclick: () => hearGm(c) }), gmName);
      showGmName();
    } else {
      const wave = el('select', { disabled: locked || !!c.settings.set, 'aria-label': `Tone of ${c.name}` }, ['square', 'triangle', 'saw'].map((w) => el('option', { value: w, textContent: w, selected: w === (c.settings.wave ?? (c.type === 'bass' ? 'saw' : c.type === 'piano' ? 'triangle' : 'square')) })));
      wave.onchange = typed(wave, 'wave', wave.value);
      const set = pickSet('Play a sample set (a folder of notes) instead of the built-in tone', 'built-in tone');
      details.append(wave, set, number('shift', 'Shift in semitones', -48, 48, c.type === 'bass' ? -12 : 0));
    }
    if (['guitar', 'notes', 'bass', 'piano'].includes(c.type)) {
      // tuning of a sample set whose file names are an octave off (docs/sequencer.md); the old reading is the default and is not written
      const tuning = el('select', { disabled: locked || !c.settings.set, title: 'How a set named growlybass, black-and-blue-basses or black-and-green-guitars is read',
        'aria-label': `Tuning of ${c.name}` },
        ['ample-legacy-v0.2.2', 'exact'].map((w) => el('option', { value: w, textContent: w, selected: w === (c.settings.tuning || 'ample-legacy-v0.2.2') })));
      tuning.onchange = typed(tuning, 'tuning', tuning.value);
      details.append(tuning);
    }
    // the card stays as low as it was: without a swing of its own the field is in the window of the sound (Open the sound)
    if (c.type !== 'loop' && (c.settings.swing !== undefined || behaviour('layout') === 'nectar')) details.append(number('swing', 'Swing in percent (empty: that of the block)', 0, 60, ''));
    row.append(details);
    host.append(row);
  });
  if (!Q.seq.channels.length) host.append(el('p', { className: 'note', textContent: 'No channels yet. Add a drum channel with a sample, a notes channel for a melody or a loop, or drop a sound here.' }));
}

// ---------- the patterns ----------
/** A small picture of the notes of a row: one bar per note, the high ones at the top. */
function thumbOf(text, bars, colour) {
  const NS = 'http://www.w3.org/2000/svg', svg = document.createElementNS(NS, 'svg');
  svg.setAttribute('class', 'sqthumb'); svg.setAttribute('viewBox', '0 0 100 24'); svg.setAttribute('preserveAspectRatio', 'none'); svg.setAttribute('aria-hidden', 'true');
  for (const r of thumbRects(text, bars)) {
    const rect = document.createElementNS(NS, 'rect');
    rect.setAttribute('x', String(r.x * 100)); rect.setAttribute('y', String(1 + r.y * 19)); rect.setAttribute('width', String(Math.max(0.8, r.w * 100))); rect.setAttribute('height', '3');
    rect.setAttribute('fill', colour || 'currentColor'); rect.setAttribute('opacity', String(0.4 + Math.min(127, r.velocity) / 127 * 0.6));
    svg.append(rect);
  }
  return el('span', { className: 'sqthumbwrap' }, [svg]);
}
let draggingPattern = null;   // the name of the pattern tab that is being dragged (to another place in the row, or onto a track of the playlist)
/** The menu of a pattern tab: the same actions as the buttons beside the tabs, which it presses. */
function patternItems(p) {
  const press = (id) => () => { Q.pattern = p.name; render(); document.getElementById(id)?.click(); };
  return [
    { label: 'Rename…', edits: true, fn: press('sq-pattern-rename') }, { label: 'Duplicate', edits: true, fn: press('sq-pattern-copy') },
    { label: 'Variation', edits: true, fn: press('sq-pattern-variation') }, { label: 'Play pattern', fn: press('sq-pattern-play') },
    { label: 'Delete…', danger: true, edits: true, fn: press('sq-pattern-delete') },
  ];
}
const isNoteChannel = (c) => c.type !== 'drum' && c.type !== 'loop' && c.type !== 'guitar';
/** How many notes a pattern has in all its rows of notes. */
const patternNotes = (p) => { const rows = rowsOf(Q.seq, p); return Q.seq.channels.filter(isNoteChannel).reduce((sum, c) => sum + notesIn(rows[c.name] ?? ''), 0); };
const patternColour = (p, i) => (/^#[0-9a-f]{6}$/i.test(p.color) ? p.color : colorOf(i));
const plural = (n, word) => `${n} ${word}${n === 1 ? '' : 's'}`;
/** Deleting a pattern also removes its variations and every clip that plays them: say so first, and only when there is something besides the pattern itself. */
async function deleteCurrentPattern(current) {
  const { variations, clips } = deletePatternImpact(Q.seq, current.name);
  const ops = [{ type: 'seq.pattern-remove', pattern: current.name }];
  if (variations.length || clips) {
    const own = Q.seq.clips.filter((c) => c.pattern === current.name).length;
    const list = variations.length ? ` (${variations.join(', ')})` : '';
    const text = variations.length
      ? `Delete '${current.name}'? It has ${plural(variations.length, 'variation')}${list}, and ${plural(clips, 'clip')} in the playlist play it or its variations (${plural(own, 'clip')} play '${current.name}' itself).`
        + ` "Delete all" removes the pattern, its variations and all ${plural(clips, 'clip')}. "Keep variations" removes only '${current.name}' and its ${plural(own, 'clip')}; the variations stay as patterns of their own with their clips. Undo (Ctrl+Z) takes it back.`
      : `Delete '${current.name}'? This also removes ${plural(clips, 'clip')} in the playlist. Undo (Ctrl+Z) takes it back.`;
    const buttons = variations.length
      ? [{ label: 'Cancel', value: false }, { label: 'Keep variations', value: 'keep' }, { label: 'Delete all', value: true, primary: true }]
      : [{ label: 'Cancel', value: false }, { label: 'Delete', value: true, primary: true }];
    const choice = await ask('Delete pattern', text, buttons);
    if (!choice) return;
    if (choice === 'keep') ops.unshift({ type: 'seq.pattern-flatten', pattern: current.name });   // the variations stop pointing at the base: only the base and its own clips go
  }
  await change(ops);
}

function paintPatterns(host, locked) {
  const box = el('div', { className: 'sqpatterns', id: 'sq-patterns' });
  const tabs = el('div', { className: 'sqtabs', role: 'tablist' });
  Q.seq.patterns.forEach((p, i) => {
    const tab = el('button', { className: `sqtab${p.name === Q.pattern ? ' on' : ''}`, textContent: p.name, role: 'tab', 'aria-selected': String(p.name === Q.pattern), onclick: () => { if (Q.pattern === p.name) return; Q.pattern = p.name; render(); if (Q.playMode === 'pattern' && loopState().playing) playNow().catch((e) => toast(e.message || String(e))); } });
    tab.dataset.pattern = p.name;
    wireThingMenu(tab, 'sequencer-pattern', () => tab, () => patternItems(p), { readOnly: locked, label: `Actions of ${p.name}` });
    if (!locked) {
      tab.addEventListener('dblclick', () => { Q.pattern = p.name; document.getElementById('sq-pattern-rename')?.click(); });
      tab.draggable = true;
      tab.addEventListener('dragstart', (event) => { draggingPattern = p.name; event.dataTransfer.effectAllowed = 'copyMove'; event.dataTransfer.setData('text/plain', p.name); });
      tab.addEventListener('dragend', () => { draggingPattern = null; });
      tab.addEventListener('dragover', (event) => { if (!draggingPattern || draggingPattern === p.name) return; event.preventDefault(); event.dataTransfer.dropEffect = 'move'; });
      tab.addEventListener('drop', (event) => {
        if (!draggingPattern) return;
        event.preventDefault();
        const pattern = draggingPattern;
        draggingPattern = null;
        change([{ type: 'seq.pattern-move', pattern, to: i }]);
      });
    }
    const made = patternNotes(p);
    tab.dataset.count = String(made);   // shown behind the name by the style sheet, so the text of the tab stays its name
    tab.title = `${p.name} · ${plural(p.bars, 'bar')} · ${plural(made, 'note')}`;
    tab.setAttribute('aria-label', p.name);
    tab.style.setProperty('--pc', patternColour(p, i));
    tab.style.borderBottomColor = p.color || colorOf(i);
    tabs.append(tab);
  });
  const askName = async (title, start) => { const input = el('input', { value: start }); return (await ask(title, 'Letters, digits, - and _.', [{ label: 'OK', value: true, primary: true }, { label: 'Cancel', value: false }], [input])) ? input.value.trim() : null; };
  const current = Q.seq.patterns.find((p) => p.name === Q.pattern);
  const newPattern = async () => {
    const name = await askName('New pattern', 'pattern');
    if (name !== null) await change([{ type: 'seq.pattern-add', name, bars: 1 }]);
  };
  const renamePattern = async () => {
    const name = await askName('Rename pattern', current.name);
    if (name && name !== current.name) await change([{ type: 'seq.pattern-rename', pattern: current.name, to: name }]);
  };
  const buttons = el('span', { className: 'row', style: 'margin:0' }, [
    el('button', { id: 'sq-pattern-new', textContent: 'New', disabled: locked, onclick: newPattern }),
    el('button', { id: 'sq-pattern-copy', textContent: 'Duplicate', disabled: locked || !current, onclick: () => change([{ type: 'seq.pattern-copy', pattern: current.name }]) }),
    el('button', {
      id: 'sq-pattern-variation',
      textContent: 'Variation',
      title: 'A variation starts with the rows of this pattern; change only what differs',
      disabled: locked || !current,
      onclick: () => change([{ type: 'seq.pattern-variation', pattern: current.name }]),
    }),
    el('button', { id: 'sq-pattern-play', textContent: '⟳ Play pattern', title: 'Repeat the first place of this pattern in the playlist', disabled: !current, onclick: () => { const clip = Q.seq.clips.find((c) => c.pattern === current.name); if (!clip) { toast('Put this pattern in the playlist first.'); return; } repeatRange({ at: clip.at, bars: Math.min(clip.bars, current.bars) }); } }),
    el('button', { id: 'sq-pattern-rename', textContent: 'Rename', disabled: locked || !current, onclick: renamePattern }),
    el('button', { id: 'sq-pattern-delete', textContent: 'Delete', disabled: locked || !current, onclick: () => deleteCurrentPattern(current).catch((e) => toast(e.message || String(e))) }),
  ]);
  box.append(el('div', { className: 'row' }, [tabs, buttons]));
  if (!current) { box.append(el('p', { className: 'note', textContent: 'No pattern yet: make one with New.' })); host.append(box); return; }
  const currentIndex = Q.seq.patterns.indexOf(current);
  const jamOpeners = new Map();   // channel name -> opens the Jam of that row (filled while the rows are made)
  const withNotes = () => Q.seq.channels.filter((c) => isNoteChannel(c) && jamOpeners.has(c.name) && notesIn(rowsOf(Q.seq, current)[c.name] ?? '') > 0);
  box.append(el('div', { className: 'sqpatternhead', id: 'sq-pattern-head', style: `--pc:${patternColour(current, currentIndex)}` }, [el('span', { className: 'sqdot', 'aria-hidden': 'true' }), el('strong', { textContent: current.name }), el('span', { className: 'note', id: 'sq-pattern-summary', textContent: `${plural(current.bars, 'bar')} · ${plural(patternNotes(current), 'note')}` }),
    el('button', { className: 'sqjamall', id: 'sq-jam-all', textContent: 'Jam all voices', disabled: locked || !Q.seq.channels.some((c) => isNoteChannel(c) && notesIn(rowsOf(Q.seq, current)[c.name] ?? '') > 0), title: 'Open the Jam on the first voice with notes; the other voices show behind it as outlines in their own colour, and a click on one opens that voice', onclick: () => withNotes()[0] && jamOpeners.get(withNotes()[0].name)() })]));
  const colour = el('input', { type: 'color', value: /^#[0-9a-f]{6}$/i.test(current.color) ? current.color : colorOf(Q.seq.patterns.indexOf(current)), disabled: locked, 'aria-label': 'Colour of the pattern' });
  colour.onchange = () => change([{ type: 'seq.pattern-set', pattern: current.name, color: colour.value }]);
  const bars = el('input', { type: 'number', className: 'seqn', id: 'sq-pattern-bars', value: current.bars, min: 1, max: 999, disabled: locked, 'aria-label': 'Bars of the pattern' });
  bars.onchange = () => {
    const typed = wholes({ bars });
    if (typed) change([{ type: 'seq.pattern-set', pattern: current.name, ...typed }]);
    else bars.value = current.bars;
  };
  // the bars and the colour sit in the line of the pattern itself, so there is no row of their own
  const head = box.querySelector('#sq-pattern-head');
  head.insertBefore(el('span', { className: 'sqpatternfields' }, [...(current.from ? [el('span', { className: 'note', id: 'sq-from', textContent: `variation of ${current.from}` })] : []), el('label', { textContent: 'bars', htmlFor: 'sq-pattern-bars' }), bars, colour]), head.querySelector('#sq-jam-all'));
  const rows = rowsOf(Q.seq, current);
  // a row per channel: steps for a drum, a roll for notes, a switch for a loop
  Q.seq.channels.forEach((c, channelIndex) => {
    const row = el('div', { className: `seqrow sqgridrow${current.from && !(c.name in current.rows) ? ' inherited' : ''}` });
    row.dataset.voice = c.name;
    row.style.setProperty('--vc', /^#[0-9a-f]{6}$/i.test(c.color) ? c.color : colorOf(channelIndex));   // the colour of the channel, the same as in the list on the left
    wireChannel(row, c, locked, (event) => event.target?.closest?.('.seqc'));   // on a step the right button clears it
    row.append(el('span', { className: 'seqname', textContent: c.name, title: c.type === 'gm' && Number(c.settings.bank ?? 0) === 0 ? `gm · ${gmProgramName(Number(c.settings.program ?? 0))}` : c.type }));
    const text = rows[c.name] ?? '';
    const own = c.name in current.rows;
    if (current.from && current.rows[c.name]?.trim() === '-') {
      const inherit = el('button', { className: 'seqx word', textContent: 'Inherit', disabled: locked, onclick: () => setRow(current.name, c.name, '') });
      row.append(el('span', { className: 'note', textContent: 'silenced in this variation' }), inherit);
      box.append(row);
      return;
    }
    if (c.type === 'drum') {
      barsOfRow(text, current.bars, stepsPerBar()).forEach((steps, bar) => {
        const group = el('span', { className: 'sqbar' });
        [...steps].forEach((ch, s) => {
          const look = `seqc ${stepClass(s, steps.length, barBeats())} v${ch === '.' ? 'rest' : ch}`;
          const cell = el('button', { className: look, textContent: ch === '.' ? '' : ch, disabled: locked, title: `bar ${bar + 1}, step ${s + 1}` });
          cell.dataset.bar = String(bar); cell.dataset.step = String(s); cell.dataset.value = ch;
          group.append(cell);
        });
        row.append(group);
      });
      if (!locked) {
        const where = { pattern: current.name, channel: c.name, sixteenths: stepsPerBar() };
        wireSteps(row, {
          step: (at, value) => change([{ type: 'seq.step', ...where, ...at, ...(value === null ? {} : { value }) }]),
          paint: (steps, value) => change([{ type: 'seq.row-paint', ...where, steps, value }]),
        });
      }
      const rowButton = (textContent, title, value) => el('button', { className: 'seqx word', textContent, title, disabled: locked, onclick: () => setRow(current.name, c.name, value) });
      if (text || own) row.append(current.from ? rowButton('Inherit', 'Use the row of the base pattern again', '') : rowButton('Clear', 'Empty this row', ''));
      if (current.from && text) row.append(rowButton('Silence', 'This channel is silent in the variation', '-'));
    } else if (c.type === 'loop') {
      const on = c.name in rows;
      const plays = el('button', {
        className: `sqtoggle${on ? ' on' : ''}`,
        textContent: on ? 'plays in this pattern' : 'silent here',
        'aria-pressed': String(on),
        disabled: locked,
        onclick: () => setRow(current.name, c.name, on ? (current.from ? '-' : '') : 'on'),
      });
      row.append(plays, el('span', { className: 'note', textContent: `starts every ${c.settings.bars ?? 1} bar(s)` }));
    } else if (c.type === 'guitar') {
      const at = text.indexOf(' chords ');
      const strum = el('input', { className: 'seqtext', value: at < 0 ? text : text.slice(0, at), placeholder: 'D...D.u.D.u.D.u.', disabled: locked, 'aria-label': `Strum of ${c.name}` });
      const chords = el('input', { className: 'seqtext', value: at < 0 ? '' : text.slice(at + 8), placeholder: 'Am F', disabled: locked, 'aria-label': `Chords of ${c.name}` });
      const save = () => setRow(current.name, c.name, strum.value.trim() || chords.value.trim() ? `${strum.value.trim()} chords ${chords.value.trim()}`.trim() : '');
      strum.onchange = save; chords.onchange = save;
      row.append(strum, el('span', { className: 'note', textContent: 'chords' }), chords);
    } else {
      const count = text ? (text.match(/\d+:[\d.]+:[\d.]+:\d+:\d+/g) || []).length : 0;
      // a row that starts with = is a formula (a note pipeline worked out for this pattern): it is shown and edited as text, the roll is for rows of notes
      if (text.trim().startsWith('=')) {
        const edit = el('button', { className: 'sqlite', textContent: 'Edit formula', disabled: locked, title: 'A note pipeline (a rhythm that repeats with values that cycle) that is worked out for this pattern', onclick: async () => {
          const field = el('textarea', { rows: 6, value: text.trim().replace(/^=\s*/, ''), 'aria-label': 'Formula', spellcheck: false });
          if (!(await ask('Formula of ' + c.name, 'Notes written as a pipeline, for example: 1:0:0.5:60:100 1:2:0.5:62:90 |> bars(1..=1) |> repeat(4) |> set(pitch="38 43 45 38"). Leave it empty to remove the row.', [{ label: 'Save', value: true, primary: true }, { label: 'Cancel', value: false }], [field]))) return;
          const next = field.value.trim();
          setRow(current.name, c.name, next ? '= ' + next : '');
        } });
        row.append(el('span', { className: 'note', textContent: 'ƒ formula' }), edit);
        box.append(row);
        return;
      }
      const ghostRowsOf = (self) => withNotes().filter((o) => o !== self).map((o) => ({ id: 'sq-' + o.name, title: o.name, color: /^#[0-9a-f]{6}$/i.test(o.color) ? o.color : colorOf(Q.seq.channels.indexOf(o)), text: rowsOf(Q.seq, current)[o.name] ?? '', open: () => jamOpeners.get(o.name)?.() }));
      // the Jam belongs to the sequencer it was opened in: its window is named after that block, and it writes only while that sequencer is open
      const owner = { block: Q.blockId || '', path: Q.path };
      const jamId = 'sq-' + (owner.block || owner.path || 'sequence') + '·' + c.name + '·' + current.name;
      const ownerOpen = () => Boolean(Q.seq) && (Q.blockId || '') === owner.block && Q.path === owner.path;
      const openJam = () => {
        import('./pianoroll-lite.js').then((m) => m.openPianoRollLite(jamId, {
          swing: () => swingOf(c.name), sequencerBlock: Q.blockId || '', ghostRows: ghostRowsOf(c),
          voiceColor: /^#[0-9a-f]{6}$/i.test(c.settings.color ?? '') ? c.settings.color : colorOf(Q.seq.channels.indexOf(c)), bars: current.bars,
          pseudo: { id: jamId, title: `${c.name} · ${current.name}`, params: {}, flags: [], tpl: 'midi-clip', parts: [] }, text: text ? `"${text}"` : '',
          ppq: Number(c.settings.ppq) > 0 ? Number(c.settings.ppq) : 1_000_000, write: async (value) => {
          if (!ownerOpen()) { toast('This Jam belongs to another sequencer: nothing was written.'); return false; }
          return setRow(current.name, c.name, value.replace(/^"|"$/g, '').trim(), { quiet: true });
        }, onClose: () => queue.idle().then(render), instrument: c.type === 'gm' ? { file: c.settings.file || '', bank: c.settings.bank ?? 0, program: c.settings.program ?? 0 } : null }));
      };
      jamOpeners.set(c.name, openJam);
      const jam = withJamIcon(el('button', { className: 'sqlite', disabled: locked, 'aria-label': 'AMPLE Jam', title: 'Jam on the notes of this channel in this pattern: draw, paint, slice and hear them as you go', onclick: openJam }));
      jam.lastChild.remove();   // the icon alone: the count and the picture of the row open the Jam as well
      const summary = el('span', { className: 'note sqopen', textContent: `${count} note${count === 1 ? '' : 's'}`, title: locked ? '' : `Open ${c.name} in AMPLE Jam` });
      const picture = thumbOf(text, current.bars, row.style.getPropertyValue('--vc'));
      picture.title = locked ? '' : `Open ${c.name} in AMPLE Jam`;
      for (const part of [summary, picture]) part.addEventListener('click', () => { if (!locked) openJam(); });
      if (!count) row.classList.add('silent');
      row.append(summary, picture, jam);
    }
    box.append(row);
  });
  host.append(box);
}

// ---------- the playlist ----------
const fmtTime = (seconds) => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}`;
const clockOf = (at, bars) => {
  const time = places();
  return `${fmtTime(time.secondsAt(at))} to ${fmtTime(time.secondsAt(at + bars))} at ${Math.round(time.tempoAt(at) * 100) / 100} BPM`;
};
/** A tooltip card for a block of the playlist: what kind of block it is, where it sits and what it means. */
let sqTip;
function wireSqTip(node, build) {
  const show = () => {
    sqTip ||= el('div', { className: 'sq-tip', role: 'tooltip' });
    sqTip.replaceChildren(...build());
    document.body.append(sqTip);
    const r = node.getBoundingClientRect(), t = sqTip.getBoundingClientRect();
    sqTip.style.left = `${Math.max(8, Math.min(r.left, innerWidth - t.width - 8))}px`;
    sqTip.style.top = `${r.top - t.height - 10 > 8 ? r.top - t.height - 10 : r.bottom + 10}px`;
    sqTip.classList.add('visible');
  };
  const hide = () => sqTip?.classList.remove('visible');
  node.addEventListener('pointerenter', show); node.addEventListener('pointerleave', hide); node.addEventListener('pointerdown', hide);
}
const tipCard = (kind, color, title, lines, hint) => [el('div', { className: 'sq-tip-kind', style: `--kc:${color}`, textContent: kind }), el('strong', { textContent: title }), ...lines.map((text) => el('p', { textContent: text })), el('em', { className: 'sq-tip-hint', textContent: hint })];
const sectionTip = (s, i) => tipCard('SECTION', s.color || colorOf(i + 3), s.name, [`Bars ${s.at} to ${s.at + s.bars - 1} (${s.bars} bars) · ${clockOf(s.at, s.bars)}`, 'A section plays nothing by itself: it labels the part so you can see the structure and repeat just that part with the loop button.'], 'Click to rename, move or recolour it · ⟳ repeats it · right-click for more');
const clipTip = (c, p, track) => tipCard(`CLIP · TRACK ${track}`, p?.color || colorOf(Q.seq.patterns.indexOf(p)), c.pattern, [`Starts at bar ${c.at} for ${c.bars} bars · ${clockOf(c.at, c.bars)}`, `Plays the pattern "${c.pattern}"${p ? ` (${p.bars} bar${p.bars === 1 ? '' : 's'} long)` : ' (this pattern is missing)'} at this place. A pattern holds the steps and notes of the channels; the clip puts it on the timeline.`], 'Drag to move · drag the right edge to resize · double-click edits the pattern · right-click for more');
/** The items of the menu of a section band and of a marker of the playlist of the Sequencer; the plans `sections` and `marker` put them in place. */
const sectionItems = (s, i) => [
  { label: 'Repeat this section', fn: () => repeatRange({ at: s.at, bars: s.bars }) },
  { label: 'Rename…', edits: true, title: 'Name, place and colour of the section', fn: () => sectionDialog(i) },
  { label: 'Delete', edits: true, danger: true, fn: () => change([{ type: 'seq.section-remove', index: i }]) },
];
const markerItems = (i) => [
  { label: 'Rename…', edits: true, title: 'Name and bar of the marker', fn: () => markerDialog(i) },
  { label: 'Delete', edits: true, danger: true, fn: () => change([{ type: 'seq.marker-remove', index: i }]) },
];
let sqLocked = false;   // whether the song of the Sequencer is locked now: its sections and markers keep their menus, the rows that change them are grey
/** The items of the menu of a clip of a track (track-clip in ThingMenus.txt). */
function clipItems(index, c) {
  const others = Q.seq.patterns.filter((p) => p.name !== c.pattern);
  const tracks = Array.from({ length: Math.min(MAX_TRACK, trackCount(Q.seq) + 1) }, (_, i) => i + 1).filter((t) => t !== c.track);
  return [
    { label: 'Open', fn: () => { Q.pattern = c.pattern; render(); } },
    { label: 'Duplicate', edits: true, fn: () => addClip(c.pattern, c.at + c.bars, c.bars, c.track) },
    ...(others.length ? [{ label: 'Pattern', edits: true, children: others.map((p) => ({ label: p.name, edits: true, fn: () => setClip(index, { pattern: p.name }) })) }] : []),
    { label: 'Move to track', edits: true, children: tracks.map((t) => ({ label: `Track ${t}`, edits: true, fn: () => setClip(index, { track: t }) })) },
    { label: 'Delete', danger: true, edits: true, fn: () => change([{ type: 'seq.clip-remove', index }]) },
  ];
}
/** The items of the menu of a track at a bar (track in ThingMenus.txt); no pattern in the song: no menu. */
function trackItems(bar, track) {
  if (!Q.seq.patterns.length) return [];
  const place = (name) => { const p = Q.seq.patterns.find((x) => x.name === name); addClip(name, bar, p?.bars ?? 1, track); };
  return [
    ...(Q.pattern ? [{ label: `Place ${Q.pattern} at bar ${bar}`, edits: true, fn: () => place(Q.pattern) }] : []),
    { label: `Place a pattern at bar ${bar}`, edits: true, children: Q.seq.patterns.map((p) => ({ label: p.name, edits: true, fn: () => addClip(p.name, bar, p.bars ?? 1, track) })) },
  ];
}
const openTrackMenu = (lane, track, event, locked, axis) => openThingMenu('track', lane, event,
  () => trackItems(axis.barIn((event.clientX ?? event.x) - lane.getBoundingClientRect().left), track), { label: `Actions of track ${track}`, readOnly: locked });
/** A pattern tab or a sound that is dropped on a track. A clip places a pattern, so a sound gets a channel and a pattern of its own, all in one step (seq.sound-clip). */
let dropGhost = null;
const noGhost = () => { dropGhost?.remove(); dropGhost = null; hideTag();
  document.querySelectorAll('#sq-playlist .drop-track, #sq-playlist .drop-bad').forEach((x) => x.classList.remove('drop-track', 'drop-bad')); };
addEventListener('dragend', noGhost, true);
addEventListener('keydown', (event) => { if (event.key === 'Escape') noGhost(); }, true);
function dropOnTrack(lane, t, { axis, locked }) {
  const barOf = (event) => axis.barIn(event.clientX - lane.getBoundingClientRect().left);
  lane.ondragover = (event) => {
    const own = draggedFile(), outside = dragHasFiles(event);
    if (!draggingPattern && !own && !outside) return;
    event.preventDefault(); event.stopPropagation();
    if (dropGhost?.parentElement !== lane) noGhost();
    const why = locked ? 'this sequence is locked' : own && own.isDir ? 'a folder is no sound: drop it on the rack' : own && !AUDIO.test(own.path) ? 'no channel plays this kind of file' : '';
    lane.classList.toggle('drop-bad', !!why);
    lane.classList.toggle('drop-track', !why);
    event.dataTransfer.dropEffect = why ? 'none' : 'copy';
    const bar = barOf(event), name = draggingPattern ?? (own ? baseName(own.path) : 'a sound');
    if (why) { dropGhost?.remove(); dropGhost = null; showTag(event, `${name}: ${why}`, true); return; }
    const p = draggingPattern && Q.seq.patterns.find((x) => x.name === draggingPattern);
    if (!dropGhost) { dropGhost = el('div', { className: 'sqclip ghost', 'aria-hidden': 'true' }); lane.append(dropGhost); }
    dropGhost.textContent = name;
    dropGhost.style.setProperty('--c', p ? p.color || colorOf(Q.seq.patterns.indexOf(p)) : colorOf(Q.seq.channels.length));
    dropGhost.style.left = `${axis.x(bar)}px`;
    dropGhost.style.width = `${Math.max(12, axis.width(bar, p?.bars ?? 1) - 2)}px`;
    showTag(event, `${name} · ${draggingPattern ? 'clip' : 'audio clip'} at bar ${bar}, track ${t}`);
  };
  lane.ondragleave = (event) => { if (!lane.contains(event.relatedTarget)) noGhost(); };
  lane.ondrop = async (event) => {
    const bar = barOf(event), pattern = draggingPattern;
    noGhost();
    if (!pattern && !draggedFile() && !dragHasFiles(event)) return;
    event.preventDefault(); event.stopPropagation();
    if (locked) { toast('This sequence is locked: nothing was added.'); return; }
    if (pattern) {
      draggingPattern = null;
      addClip(pattern, bar, Q.seq.patterns.find((x) => x.name === pattern)?.bars ?? 1, t);
      return;
    }
    try { await dropSounds(await droppedSounds(event), bar, t); } catch (error) { toast(error.message || String(error)); }
  };
}
/** Puts sounds on the playlist, one behind the other on one track, as one step of Undo. */
async function dropSounds(sounds, bar, track) {
  const fit = sounds.filter((sound) => !sound.isDir && AUDIO.test(sound.path));
  if (!fit.length) { toast(sounds.length ? `${baseName(sounds[0].path)} is no sound that a channel can play: drop a WAV or an MP3 file.` : 'Nothing was dropped that can be used here.'); return; }
  const ops = [];
  let at = bar;
  setStatus('reading the sound...');
  try {
    for (const sound of fit) {
      const file = await asWav(sound.path), bars = Math.min(999, barsFor(await fileSeconds(file), at, places()));
      ops.push({ type: 'seq.sound-clip', file, at: barInside(at), track, bars });
      at += bars;
    }
  } finally { setStatus(''); }
  const before = Q.seq.channels.length;
  if (!(await change(ops))) return;
  const made = Q.seq.channels.length - before, name = baseName(fit[0].path).replace(/\.[^.]+$/, '');
  toast(fit.length > 1 ? `${fit.length} sounds are on track ${track} from bar ${bar}.` : made ? `${name} is a new channel and pattern, at bar ${bar}.` : `${name} is at bar ${bar}.`,
    { label: 'Undo', run: undoEdit });
}

/** After a clip moved its name says another bar, so the drawing cannot find it by its name: the focus goes back to it by its place in the list. */
function focusClip(made, index) {
  made.then((ok) => { if (ok && V.mode === 'seq') document.querySelector(`#sq-playlist .sqclip[data-clip="${index}"]`)?.focus({ preventScroll: true }); });
}

function paintPlaylist(host, locked) {
  sqLocked = locked;
  wireOnce(host, ['sections', 'marker'], { get readOnly() { return sqLocked; } });
  const total = Math.max(16, songBars(Q.seq) + 4);
  const px = Q.barPx, axis = barAxis();
  const box = el('div', { className: 'sqplaylist', id: 'sq-playlist', role: 'region', tabIndex: 0, 'aria-label': 'Sequencer playlist' });
  const zoom = el('span', { className: 'row', style: 'margin:0' }, [el('b', { textContent: 'Playlist' }),
    el('span', { className: 'note', style: 'margin:0 6px', textContent: 'drag over the bar numbers to choose a part to repeat · click a number to start there' }),
    el('button', { textContent: '-', title: 'Zoom out', onclick: () => { Q.barPx = Math.max(4, Q.barPx - 6); render(); } }),
    el('button', { textContent: '+', title: 'Zoom in', onclick: () => { Q.barPx = Math.min(80, Q.barPx + 6); render(); } }),
    el('button', { id: 'sq-zoom-fit', textContent: 'Fit', title: 'Zoom so that the whole song is in view', onclick: () => { const room = ($('#sq-playlist .sqscroll')?.clientWidth || 600) - 4; Q.barPx = Math.max(4, Math.min(80, Math.floor(room / total))); render(); } }),
    el('button', { id: 'sq-add-section', textContent: '+ Section', disabled: locked, onclick: () => sectionDialog(-1) }),
    el('button', { id: 'sq-add-marker', textContent: '+ Marker', disabled: locked, onclick: () => markerDialog(-1) }),
    el('button', { id: 'sq-loop', textContent: Q.seq.loop ? `Loop: bar ${Q.seq.loop.at} for ${Q.seq.loop.bars}` : '+ Loop', title: 'From the loop start on, the bars of the loop repeat', disabled: locked, onclick: () => loopDialog() })]);
  box.append(zoom);
  const scroll = el('div', { className: 'sqscroll' });
  const width = axis.width(1, total);
  const ruler = el('div', { className: 'sqruler' });
  ruler.style.width = `${width}px`;
  const across = (element, at, bars) => { element.style.left = `${axis.x(at)}px`; element.style.width = `${axis.width(at, bars)}px`; };
  for (let bar = 1; bar <= total; bar += 1) {
    const tick = el('span', { className: 'sqtick', textContent: bar % 4 === 1 ? String(bar) : '' });
    across(tick, bar, 1);
    ruler.append(tick);
  }
  ruler.title = 'Drag over some bars to repeat them; click a bar to start from there';
  ruler.onpointerdown = (event) => {
    event.preventDefault();
    const rect = ruler.getBoundingClientRect(), x0 = event.clientX - rect.left;
    ruler.setPointerCapture(event.pointerId);
    const prior = Q.range;
    let dragged = null;
    ruler.onpointermove = (move) => {
      const now = rangeWhileDragging(x0, move.clientX - rect.left, axis, prior);
      dragged = now.dragging ? now.range : null;
      Q.range = now.range;
      paintRangeBand(scroll);
    };
    ruler.onpointercancel = () => {
      ruler.onpointermove = null; ruler.onpointerup = null; ruler.onpointercancel = null;
      Q.range = prior;
      paintRangeBand(scroll);
    };
    ruler.onpointerup = (up) => {
      ruler.onpointermove = null; ruler.onpointerup = null; ruler.onpointercancel = null;
      if (dragged) { chooseRange(dragged).catch(() => {}); return; }
      Q.cursor = barOfClick(x0, axis);
      if (loopState().playing) seekLoopPlayer(secondsOfBar(Q.cursor, places()));
      render();
    };
  };
  // the wheel scrolls the playlist sideways, Ctrl + wheel zooms (around the left edge)
  scroll.addEventListener('wheel', (event) => {
    if (event.ctrlKey) { event.preventDefault(); Q.barPx = Math.round(Math.min(80, Math.max(4, Q.barPx * (event.deltaY < 0 ? 1.15 : 0.87)))); render(); }
    else if (!event.shiftKey && Math.abs(event.deltaY) > Math.abs(event.deltaX) && scroll.scrollWidth > scroll.clientWidth) { event.preventDefault(); scroll.scrollLeft += event.deltaY; }
  }, { passive: false });
  scroll.append(ruler);
  const sections = el('div', { className: 'sqsections' });
  sections.style.width = `${width}px`;
  Q.seq.sections.forEach((s, i) => {
    const name = `Section ${s.name}: bar ${s.at} for ${s.bars} bars`;
    const band = el('button', { className: 'sqsection', textContent: s.name, 'aria-label': name, onclick: () => sectionDialog(i) });
    band.dataset.section = String(i);
    across(band, s.at, s.bars);
    band.style.setProperty('--c', s.color || colorOf(i + 3));
    wireSqTip(band, () => sectionTip(s, i));
    markThing(band, 'sections', () => sectionItems(s, i));
    sections.append(band);
  });
  Q.seq.sections.forEach((sec) => {
    const again = el('button', { className: 'sqsecloop', textContent: '⟳', title: `Repeat ${sec.name} (bars ${sec.at} to ${sec.at + sec.bars - 1})` });
    again.onclick = (event) => { event.stopPropagation(); repeatRange({ at: sec.at, bars: sec.bars }); };
    again.style.left = `${axis.x(sec.at + sec.bars) - 24}px`;
    sections.append(again);
  });
  scroll.append(sections);
  if (Q.seq.markers.length || Q.seq.loop) {
    const marks = el('div', { className: 'sqmarkers' });
    marks.style.width = `${width}px`;
    if (Q.seq.loop) {
      const { at, bars } = Q.seq.loop, title = `The loop: bar ${at} for ${bars} bars, repeating to the end`;
      const band = el('button', { className: 'sqloop', textContent: '⟳ loop', title, onclick: () => loopDialog() });
      across(band, at, bars);
      marks.append(band);
    }
    Q.seq.markers.forEach((m, i) => {
      const title = `${m.name}: bar ${m.at}`;
      const flag = el('button', { className: 'sqmarker', textContent: `⚑ ${m.name}`, title, onclick: () => markerDialog(i) });
      flag.dataset.marker = String(i);
      markThing(flag, 'marker', () => markerItems(i));
      flag.style.left = `${axis.x(m.at)}px`;
      marks.append(flag);
    });
    scroll.append(marks);
  }
  const tracks = trackCount(Q.seq);
  // the right button wipes every clip it goes over (Nectar); the name of a clip, Alt and a finger have the menu
  let swept = false;
  box.addEventListener('pointerdown', (event) => {
    swept = false;
    if (event.button !== 2 || event.pointerType === 'touch' || event.altKey || locked || mouseScheme() !== 'nectar') return;
    const clipAt = (x, y) => { const clip = document.elementFromPoint(x, y)?.closest?.('.sqclip[data-clip]'); return clip && box.contains(clip) ? clip : null; };
    const first = clipAt(event.clientX, event.clientY);
    if (first ? clipRightClick(event, first, false) === 'menu' : !event.target.classList?.contains('sqtrack')) return;
    swept = true;   // the menu event comes with the press or with the release, as the system has it
    const lane = event.target;
    sweepClips(event, {
      clipAt,
      none: () => openTrackMenu(lane, Number(lane.dataset.track), { clientX: event.clientX, clientY: event.clientY, preventDefault() {} }, locked, axis),
      done: (clips) => {
        const last = clips.map((clip) => Number(clip.dataset.clip)).sort((a, b) => b - a);   // the last one first: the numbers before it stay
        change(last.map((index) => ({ type: 'seq.clip-remove', index }))).then((made) => { if (made) toast(`${last.length} clip${last.length === 1 ? '' : 's'} deleted.`,
          { label: 'Undo', run: undoEdit }); });
      },
    });
  }, true);
  box.addEventListener('contextmenu', (event) => { if (swept) { event.preventDefault(); event.stopPropagation(); } }, true);
  for (let t = 1; t <= tracks; t++) {
    const lane = el('div', { className: 'sqtrack', 'aria-label': `Track ${t}` });
    lane.dataset.track = String(t);   // the number of the track is drawn at its left edge by the style sheet
    if (!Q.seq.clips.some((c) => c.track === t)) lane.classList.add('empty');   // a track without clips is lower
    lane.style.width = `${width}px`;
    lane.style.setProperty('--bar', `${px}px`);
    if (!axis.even) { const lines = axis.lines(total); lane.style.backgroundImage = lines.image; lane.style.backgroundSize = lines.size; }
    lane.onclick = (event) => {
      if (locked || event.target !== lane || !Q.pattern) return;
      const bar = axis.barIn(event.clientX - lane.getBoundingClientRect().left);
      const p = Q.seq.patterns.find((x) => x.name === Q.pattern);
      addClip(Q.pattern, bar, p?.bars ?? 1, t);
    };
    dropOnTrack(lane, t, { axis, locked });
    // the menu of the empty part of a track: where a clip would go is where the press was (a key or a finger: the middle of the lane that is in view)
    const barAt = (event) => axis.barIn((event.clientX ?? event.x ?? lane.getBoundingClientRect().left) - lane.getBoundingClientRect().left);
    wireThingMenu(lane, 'track', (event) => (event.target === lane ? lane : null), (thing, event) => trackItems(barAt(event), t), { readOnly: locked, label: `Actions of track ${t}` });
    Q.seq.clips.forEach((c, index) => {
      if (c.track !== t) return;
      const p = Q.seq.patterns.find((x) => x.name === c.pattern);
      const clip = el('div', { className: `sqclip${index === Q.clip ? ' on' : ''}${p ? '' : ' missing'}${c.pattern === Q.pattern ? ' ofchosen' : ''}`, textContent: c.pattern, tabIndex: 0, 'aria-label': `Clip ${c.pattern}: bar ${c.at} for ${c.bars} bars` });
      clip.dataset.clip = String(index);
      wireSqTip(clip, () => clipTip(c, p, t));
      let touched = false;
      clip.addEventListener('pointerdown', (event) => { touched = event.pointerType === 'touch'; }, true);
      // a right click is a menu or deletes the clip by the mouse scheme (the names of a clip, Alt, a finger and a locked song have the menu); a key and a long press are always the menu
      wireThingMenu(clip, 'track-clip', (event) => {
        Q.clip = index;
        if (event.type !== 'contextmenu') return clip;
        event.preventDefault(); event.stopPropagation();
        if (swept) return null;   // the sweep of the right button took it, or took nothing with Escape
        if (clipRightClick(event, clip, locked, touched) === 'menu') return clip;
        change([{ type: 'seq.clip-remove', index }]).then((made) => { if (made) toast(`Clip ${c.pattern} deleted (bar ${c.at} to ${c.at + c.bars - 1}).`, { label: 'Undo', run: undoEdit }); });
        return null;
      }, () => clipItems(index, c), { readOnly: locked, label: `Actions of clip ${c.pattern}` });
      clip.style.left = `${axis.x(c.at)}px`; clip.style.width = `${Math.max(px * 0.8, axis.width(c.at, c.bars) - 2)}px`;
      clip.style.setProperty('--c', p?.color || colorOf(Q.seq.patterns.indexOf(p)));
      const grip = el('span', { className: 'sqgrip', title: 'Resize' });
      clip.append(grip);
      if (!locked) {
        const resize = (event) => {
          if (event.button !== 0) return;
          event.preventDefault(); event.stopPropagation();
          Q.clip = index;
          let bars = c.bars;
          const draw = () => { clip.style.width = `${Math.max(px * 0.8, axis.width(c.at, bars) - 2)}px`; };
          follow(event, {
            move: (e) => { bars = barInside(c.bars + axis.moved(c.at + c.bars, e.clientX - event.clientX)); draw(); showTag(e, `${bars} bar${bars === 1 ? '' : 's'}`); },
            end: () => { if (bars !== c.bars) setClip(index, { bars }); else redraw(); },
            cancel: () => { bars = c.bars; draw(); redraw(); },
          });
        };
        clip.onpointerdown = (event) => {
          if (event.button !== 0) return;
          event.preventDefault(); event.stopPropagation();
          clip.focus({ preventScroll: true });   // the press is taken from the browser, so the focus is given here
          Q.clip = index;
          dragClip(event, {
            clip, at: c.at, track: t, most: MAX_TRACK,
            barAt: (dx) => barInside(c.at + axis.moved(c.at, dx)),
            xOf: (bar) => axis.x(bar),
            lanes: [...scroll.querySelectorAll(':scope > .sqtrack')],
            drop: (to) => {
              if (to.copy) { addClip(c.pattern, to.at, c.bars, to.track); return; }
              // the place and the track are one edit, so one step of Undo
              const patch = { ...(to.at === c.at ? {} : { at: to.at }), ...(to.track === t ? {} : { track: to.track }) };
              focusClip(setClip(index, patch), index);
            },
            back: redraw,
          });
        };
        grip.onpointerdown = resize;
        // a key that repeats counts on from the last place
        const step = (by) => focusClip(change((seq) => [{ type: 'seq.clip-set', index, at: barInside((seq.clips[index]?.at ?? 1) + by) }]), index);
        const lift = (by) => focusClip(change((seq) => [{ type: 'seq.clip-set', index, track: Math.max(1, Math.min(MAX_TRACK, (seq.clips[index]?.track ?? 1) + by)) }]), index);
        const remove = () => change([{ type: 'seq.clip-remove', index }]);
        const keys = { Delete: remove, Backspace: remove, ArrowLeft: () => step(-1), ArrowRight: () => step(1), ArrowUp: () => lift(-1), ArrowDown: () => lift(1) };
        clip.onkeydown = (event) => { if (!Object.hasOwn(keys, event.key)) return; event.preventDefault(); keys[event.key](); };
        clip.ondblclick = () => { Q.pattern = c.pattern; render(); };
      }
      lane.append(clip);
    });
    scroll.append(lane);
  }
  paintRangeBand(scroll);
  const head = el('div', { id: 'sq-playhead', className: 'sqplayhead' });
  head.style.display = 'none';
  scroll.append(head);
  box.append(scroll, el('p', { className: 'note', textContent: 'Click an empty spot of a track to put the selected pattern there, or drop a sound on it; '
    + 'drag a clip to another bar or track, its right edge to make it longer (the pattern repeats); Delete removes it.' }));
  host.append(box);
}

/** The shaded band over the bars that repeat. */
function paintRangeBand(scroll) {
  scroll.querySelector('.sqrange')?.remove();
  if (!Q.range) return;
  const band = el('div', { className: 'sqrange' });
  const axis = barAxis();
  band.style.left = `${axis.x(Q.range.at)}px`;
  band.style.width = `${axis.width(Q.range.at, Q.range.bars)}px`;
  scroll.append(band);
}

async function sectionDialog(index) {
  const s = index >= 0 ? Q.seq.sections[index] : { name: 'Section', at: 1, bars: 8, color: '' };
  const name = el('input', { value: s.name, 'aria-label': 'Name' }), at = el('input', { type: 'number', value: s.at, min: 1, 'aria-label': 'First bar' }), bars = el('input', { type: 'number', value: s.bars, min: 1, 'aria-label': 'Bars' });
  const color = el('input', { type: 'color', value: /^#[0-9a-f]{6}$/i.test(s.color) ? s.color : colorOf(index >= 0 ? index + 3 : Q.seq.sections.length + 3), 'aria-label': 'Colour' });
  const buttons = [{ label: 'Cancel', value: false }, ...(index >= 0 ? [{ label: 'Remove', value: 'remove' }] : []), { label: 'OK', value: true, primary: true }];
  const result = await ask(index >= 0 ? 'Section' : 'New section', 'A named stretch of the song, shown as a band above the tracks.', buttons, [name, at, bars, color]);
  if (result === 'remove') await change([{ type: 'seq.section-remove', index }]);
  else if (result === true) {
    const typed = wholes({ at, bars });
    if (!typed) return;
    if (index >= 0) await change([{ type: 'seq.section-set', index, name: name.value.trim() || s.name, ...typed, color: color.value }]);
    else await change([{ type: 'seq.section-add', name: name.value.trim() || 'Section', ...typed, color: color.value }]);
  }
}

async function markerDialog(index) {
  const m = index >= 0 ? Q.seq.markers[index] : { name: 'Marker', at: 1 };
  const name = el('input', { value: m.name, 'aria-label': 'Name' }), at = el('input', { type: 'number', value: m.at, min: 1, 'aria-label': 'Bar' });
  const buttons = [{ label: 'Cancel', value: false }, ...(index >= 0 ? [{ label: 'Remove', value: 'remove' }] : []), { label: 'OK', value: true, primary: true }];
  const result = await ask(index >= 0 ? 'Marker' : 'New marker', 'A named point of the song. It does not change the sound.', buttons, [name, at]);
  if (result === 'remove') await change([{ type: 'seq.marker-remove', index }]);
  else if (result === true) {
    const typed = wholes({ at });
    if (!typed) return;
    await change([index >= 0
      ? { type: 'seq.marker-set', index, name: name.value.trim() || m.name, ...typed }
      : { type: 'seq.marker-add', name: name.value.trim() || 'Marker', ...typed }]);
  }
}

async function loopDialog() {
  const l = Q.seq.loop ?? { at: 1, bars: 4 };
  const at = el('input', { type: 'number', value: l.at, min: 1, 'aria-label': 'First bar of the loop' }), bars = el('input', { type: 'number', value: l.bars, min: 1, 'aria-label': 'Bars of the loop' });
  const buttons = [{ label: 'Cancel', value: false }, ...(Q.seq.loop ? [{ label: 'Remove', value: 'remove' }] : []), { label: 'OK', value: true, primary: true }];
  const result = await ask('Loop', 'From the first bar on, the bars of the loop play again and again to the end of the block.', buttons, [at, bars]);
  if (result === 'remove') await change([{ type: 'seq.loop', on: false }]);
  else if (result === true) {
    const typed = wholes({ at, bars });
    if (typed) await change([{ type: 'seq.loop', on: true, ...typed }]);
  }
}

// ---------- the lanes ----------
function paintLanes(host) {
  host.innerHTML = '';
  const lanes = lanesNow();
  host.append(el('h4', { textContent: 'Lanes', style: 'padding:0 0 4px' }), el('p', { className: 'note', textContent: 'Every channel is in the mix. A lane is an extra output of the block that carries the channels you pick; connect it to any block, or render it to a file.' }));
  const locked = isLocked();
  for (let n = 1; n <= 8; n++) {
    const names = lanes[n] ?? [];
    const row = el('div', { className: 'sqlane' });
    row.dataset.lane = String(n);
    row.append(el('span', { className: 'seqname', textContent: `lane ${n}` }));
    Q.seq.channels.forEach((c) => {
      const on = names.includes(c.name);
      row.append(el('button', {
        className: `sqchip${on ? ' on' : ''}`,
        textContent: c.name,
        'aria-pressed': String(on),
        disabled: locked,
        title: on ? `Take ${c.name} out of lane ${n}` : `Put ${c.name} in lane ${n}`,
        onclick: () => changeLanes({ type: 'lanes.toggle', channels: Q.seq.channels.map((x) => x.name), lane: n, channel: c.name }),
      }));
    });
    if (names.length) row.append(el('button', { className: 'sqrender', textContent: 'Render to file...', title: 'Build the block and write this lane as a WAV or MP3 file of the project', onclick: () => renderLane(n).catch((e) => toast(e.message || String(e))) }));
    host.append(row);
  }
}

async function renderLane(n) {
  await queue.idle();
  if (dirty() && !isLocked()) await writeFile(true);
  const laneTake = takeFromReport(await build(Q.blockId), Q.blockId);
  if (!laneTake.ok) { toast(laneTake.message); return; }
  const take = laneTake.take;
  const name = el('input', { value: `${Q.blockId}-lane${n}`, 'aria-label': 'File name without extension' });
  const folder = el('input', { value: 'renders', 'aria-label': 'Project folder' });
  const format = el('select', { 'aria-label': 'Format' }, [el('option', { value: 'wav', textContent: 'WAV' }), el('option', { value: 'mp3', textContent: 'MP3' })]);
  if (!(await ask(`Render lane ${n}`, `Writes lane ${n} of ${Q.blockId} to a file of the project.`, [{ label: 'Render', value: true, primary: true }, { label: 'Cancel', value: false }], [name, folder, format]))) return;
  const made = await api.post(`/api/takes/${encodeURIComponent(take)}/export`, { name: name.value.trim(), folder: folder.value.trim(), format: format.value, role: `lane${n}` });
  toast(`Wrote ${made.path}`);
}
