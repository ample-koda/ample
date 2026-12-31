// The client's state. The server owns the document; this only holds the last view of it plus view state
// (selection, zoom, groups). Every change of the song goes through edit(), which calls the edit API.

import { api, ApiError } from './api.js';
import { readNotes } from '../lib/notes-load.mjs';
import { stop } from './player.js';
import { abortable } from '../lib/settle.mjs';
import { containerView, flatGraph, pruneGroups, regionReveal } from './graph.js';
import { ask, toast } from './ui.js';
import { cutOffAlreadySeen, cutOffSentence, cutOffToSay } from '../lib/history-cutoff.mjs';
import { documentTarget, sameTarget, staleTargetMessage } from '../lib/edit-target.mjs';
import { signatureOf, staleBlocks, staleByFiles } from '../lib/build-stale.mjs';
import { buildSummary } from '../lib/transport-model.mjs';
import { collectBuildErrors } from '../lib/build-errors.mjs';
import { parseView, withoutViewText } from '../lib/view-lines.mjs';
import { sizes } from './geometry.js';
import { setBarBeats } from '../lib/meter.mjs';
import { ClipBars } from '../lib/clip-bars.mjs';
import { consumeRecoveryAcceptance, decide, listWorkRecords, parseRecord, removeWorkRecord, sameOpening, workRecord } from '../lib/work-state.mjs';
import { peekSongs } from '../lib/peek-songs.mjs';
import { templateForVersion } from '../lib/component-versions.mjs';
import { learnCurveTargets } from '../lib/automation-model.mjs';

export const S = {
  project: null,
  doc: null,
  songDiagnostics: [],
  sourceEditMessage: null,
  path: null,
  files: [],
  templates: [],
  tpl: {},
  plugins: [],
  groups: {},
  pins: new Set(),   // blocks whose place is fixed: they are not moved by hand or by Auto format (kept in the song as view lines)
  stack: ['root'],
  moduleStack: [],
  moduleDoc: null,
  modulePath: null,
  moduleFlat: null,
  view: { x: 20, y: 10, k: 0.8 },
  sel: null,
  selSet: new Set(),
  selLink: null,
  build: { running: false, status: {}, takes: {}, sig: '', log: [] },
  projectLog: [],
  history: null,
  peek: null,
  editPeek: null,
  selRev: null,
  adv: false,
  range: null,
  undo: [],
  redo: [],
  notes: {},
};

const listeners = new Set();
/** True while an edit that only moves blocks is applied: the canvas then keeps its blocks (and their waveforms) and only puts them in place. */
export const quiet = { layout: false, edits: 0, missed: null };   // edits: how many of our own edits are on their way (their doc.changed events need no reload: the answer of the edit is the new song)
let buildAbortController = null;
let buildCounter = 0;
const stoppedBuilds = new Set();   // the ids of builds this page stopped: the server may still send a few of their events, which belong to a song that is no longer the one on the screen
const stale = (e) => !!(e.buildId && stoppedBuilds.has(e.buildId));
function appendBuildLog(message) {
  S.build.log.push({ message, at: Date.now(), elapsedMs: S.build.startedAt ? Math.round(performance.now() - S.build.startedAt) : null });
}
export const subscribe = (f) => { listeners.add(f); return () => listeners.delete(f); };
export const notify = () => listeners.forEach((f) => f());
// A build reports every block (and every state change of it); redrawing the whole graph for each one froze the page with 200 blocks.
// The build events ask for one redraw per 200 ms instead: the last state always arrives.
let notifyTimer = 0;
const notifySoon = () => { if (notifyTimer) return; notifyTimer = setTimeout(() => { notifyTimer = 0; notify(); }, 200); };

// How far the blocks are while a build runs (event build.block): { state: 'queued' | 'running', fraction, steps: [{ name, fraction }] }. A bar that only moves is painted without redrawing the graph.
const progressListeners = new Set();
export const subscribeProgress = (f) => { progressListeners.add(f); return () => progressListeners.delete(f); };
export function onBlockProgress(e) {
  if (stale(e)) return;
  if (e.listen && e.buildId !== buildAbortController?.buildId) return;   // a Live Preview build that this page is not running (another page's): not the build of this one
  const block = e.block ?? e.Block;
  const live = S.build.live || (S.build.live = {});
  const before = live[block];
  live[block] = { state: e.state ?? e.State, fraction: e.fraction ?? e.Fraction ?? 0, steps: (e.steps ?? e.Steps ?? []).map((x) => ({ name: x.name ?? x.Name, fraction: x.fraction ?? x.Fraction ?? null })) };
  const step = live[block].steps.at(-1)?.name;
  if (S.projectLog.at(-1)?.block !== block || S.projectLog.at(-1)?.step !== step || S.projectLog.at(-1)?.state !== live[block].state) {
    S.projectLog.push({ at: Date.now(), block, step: step || live[block].state, state: live[block].state });
    if (S.projectLog.length > 5000) S.projectLog.splice(0, S.projectLog.length - 5000);
  }
  S.build.queued?.add(block);
  if (!before || before.state !== live[block].state) notifySoon(); else progressListeners.forEach((f) => f());
}

/** Adds a line to the project log (the Log tab), for things that are not a build step, like the client preview. */
export function logProject(block, state, step) {
  S.projectLog.push({ at: Date.now(), block, step, state });
  if (S.projectLog.length > 5000) S.projectLog.splice(0, S.projectLog.length - 5000);
}

// Selection changes must not rebuild the canvas (a drag or a double-click is in progress on the very element
// that would be replaced), so they have their own channel.
const selectionListeners = new Set();
export const subscribeSelection = (f) => { selectionListeners.add(f); return () => selectionListeners.delete(f); };
export const notifySelection = () => selectionListeners.forEach((f) => f());

let cache = { key: '', graph: { nodes: [], links: [] } };

/** The flat graph of the open song (every block). */
/**
 * Layout ops that write down where the blocks without a layout line are drawn now. A block that was never moved is placed by its depth in the graph,
 * so removing a connection or a block would make it jump; call this first in such an edit to keep every block where it is.
 * @param {string[]} [except] blocks that the edit removes
 */
export function pinUnplaced(except = []) {
  return flat().nodes.filter((n) => !n.placed && !n.isGroup && !n.proxy && !except.includes(n.id)).map((n) => ({ type: 'setLayout', block: n.id, x: n.x, y: n.y }));
}

function rootFlat() {
  if (!S.doc) return { nodes: [], links: [] };
  const key = `${S.doc.path}#${S.doc.version}#${S.peek ? S.peek.ref : ''}#${regionReveal.on ? 'r' : ''}${regionReveal.control ? 'c' : ''}#${S.tplRev || 0}`;
  if (cache.key !== key) cache = { key, graph: flatGraph(S.doc, S.tpl) };
  return cache.graph;
}

/** The document the views show: the module that is open, else the song. */
export const activeDoc = () => (S.moduleStack.length && S.moduleDoc ? S.moduleDoc : S.doc);
export function flat() { return S.moduleStack.length && S.moduleFlat ? S.moduleFlat : rootFlat(); }

// the blocks of a graph by name: one index per graph, for the views that ask for every clip and row of a big song
const indexes = new WeakMap();
export function blockById(id) {
  const graph = flat();
  let index = indexes.get(graph);
  if (!index) indexes.set(graph, index = new Map(graph.nodes.map((n) => [n.id, n])));
  return index.get(id);
}

export const container = () => S.stack[S.stack.length - 1];
export const current = () => S.moduleStack.length && S.moduleFlat ? containerView(S.moduleFlat, {}, 'root') : containerView(flat(), S.groups, container());
export const errors = () => ((S.moduleStack.length ? S.moduleDoc : S.doc)?.diagnostics.filter((d) => d.severity === 'error') || []);
export const unsupportedFeatures = () => (S.moduleStack.length ? S.moduleDoc?.unsupported : []) || [];
export const dirty = () => !!(S.moduleStack.length ? S.moduleDoc?.dirty || S.moduleStack[0]?.midiBlock && S.doc?.dirty : S.doc?.dirty);
/** True when the text cannot be read into blocks and links (a graph-breaking error): the Blocks view is out of use and the errors are fixed in the code view. */
export const graphBroken = () => !!(S.moduleStack.length ? S.moduleDoc : S.doc)?.graphBroken;
/** The problems (errors and warnings) that belong to one block, as the server attributed them by line. */
export const blockProblems = (name) => ((S.moduleStack.length ? S.moduleDoc : S.doc)?.diagnostics || []).filter((d) => d.block === name);
/** The error of the line of one parameter of a block, or null: the properties panel marks that field. */
export function paramProblem(name, param) {
  const doc = S.moduleStack.length ? S.moduleDoc : S.doc;
  const parameter = doc?.blocks?.find((b) => b.name === name || b.Name === name)?.parameters?.find((p) => (p.name ?? p.Name) === param);
  if (!parameter) return null;
  const line = (parameter.line ?? parameter.Line) + 1;   // a parameter counts lines from 0, a diagnostic from 1
  return (doc.diagnostics || []).find((d) => d.severity === 'error' && d.line === line) || null;
}
/** Read-only: only when the text cannot be read into blocks, or a state is only being looked at. One block with an invalid value no longer freezes the whole song. */
export const readOnly = () => graphBroken() || !!S.peek;

const groupsKey = () => `ample.groups:${S.project ? S.project.id : ''}:${S.path}:${S.moduleStack.length ? S.modulePath : ''}`;
const loadGroups = () => { try { return JSON.parse(localStorage.getItem(groupsKey()) || '{}'); } catch { return {}; } };
const forgetGroups = () => { try { localStorage.removeItem(groupsKey()); } catch { /* storage may be blocked */ } };

// what an older version kept in this browser for the open song: the groups with all their members, and the sizes the song took over with them. The page shows it
// while the song has no view block, also again after an Undo that takes the view block away. A pin was never kept in the browser, so there are no older pins
let older = { groups: {}, sizes: {} };

/**
 * What an older version kept goes into the song with the first edit of the view, and before a build: a song with a view of its own keeps that.
 * The page shows a new size before the song has it, so a size that `ops` sets, or that still waits to be written, is not an older one.
 */
function adoptOps(ops = []) {
  if (parseView(S.doc.text).found) return [];
  const fresh = new Set([...waitingSizes.keys(), ...ops.filter((op) => op.type === 'view.size').map((op) => op.key)]);
  const groups = Object.values(older.groups);
  const kept = Object.entries(sizes).filter(([key, scale]) => scale && scale !== 1 && !fresh.has(key));
  if (!groups.length && !kept.length) return [];
  older = { ...older, sizes: Object.fromEntries(kept) };
  return [{ type: 'view.adopt', groups, sizes: kept.map(([key, scale]) => ({ key, scale })), pins: [] }];
}

/** The older groups go into the song with an edit that deletes or renames a block of one of them, in the same step of Undo, so the group follows it. */
function adoptFor(ops) {
  if (S.moduleStack.length) return [];
  const members = new Set(Object.values(older.groups).flatMap((g) => g.members));
  return ops.some((op) => (op.type === 'removeBlock' || op.type === 'rename') && members.has(op.block)) ? adoptOps() : [];
}

/** The view of a song can be written now: not inside a module (it has no view), not while a state is only being looked at, not while the text cannot be read. */
export const viewWritable = () => !!S.doc && !S.moduleStack.length && !readOnly();

/**
 * Edits the view block of the song: groups, sizes, pins, sections, the names and the order of the lines (docs/song-edits.md). One undo step. Returns what songEdits gives.
 * @param {{type: string}[]} ops the edits
 * @param {{ madeFrom?: string }} options as songEdits takes them
 */
export async function viewEdits(ops, options) {
  if (!viewWritable()) { toast('The song cannot be edited now.'); return null; }
  const made = await songEdits([...adoptOps(ops), ...ops], options);
  const now = made && parseView(made.doc.text);
  if (made && !Object.keys(now.groups).length) {   // the last group was ungrouped, or the view is empty now: the older ones do not come back
    older = now.found ? { ...older, groups: {} } : { groups: {}, sizes: {} };
    forgetGroups();
    readView(S.doc, null, true);
    notify();
  } else if (!made && viewWritable()) {   // refused: what the page showed already goes back to what the song says
    for (const op of ops) if (op.type === 'view.size') delete sizes[op.key];
    readView(S.doc);
    notify();
  }
  return made;
}

// a size changes many times while it is dragged: the last one of each key is written, a moment after it
const waitingSizes = new Map();
let sizeTimer = 0;
/** Writes the size of a block, or of a llama (`llama:block`), into the song a moment after its last change; the page shows it at once. */
export function saveSizeSoon(key) {
  waitingSizes.set(key, sizes[key] ?? null);
  clearTimeout(sizeTimer);
  sizeTimer = setTimeout(writeSizes, 150);
}
async function writeSizes() {
  clearTimeout(sizeTimer);
  const ops = [...waitingSizes].map(([key, scale]) => ({ type: 'view.size', key, scale }));
  waitingSizes.clear();
  if (ops.length && viewWritable()) await viewEdits(ops);
}
async function flushView() {
  await writeSizes();
  if (viewWritable()) { const ops = adoptOps(); if (ops.length) await songEdits(ops); }
}

/** The sections of the song, as the view block holds them. */
export const sectionsOf = () => (S.doc ? parseView(S.doc.text).sections : []);

/** What the view block holds besides the groups: { sections, lineNames, order }, read from the song text. */
export const viewOf = () => (S.doc ? parseView(S.doc.text) : { sections: [], lineNames: {}, order: [], groups: {}, unread: [] });

/**
 * Applies a list of graph edits to the song, all of them or none (the server refuses the whole list when one edit is refused), as one undo step.
 * Inside a module the list goes one by one, as `edit` does.
 */
export function editAll(ops) {
  const target = documentTarget(S);   // as in edit: the document that is open now
  const p = chain.then(() => runAll(ops, target));
  chain = p.catch(() => {});
  return p;
}

async function runAll(ops, target) {
  otherEdits++;
  const stillHere = () => sameTarget(target, documentTarget(S));
  if (!stillHere()) { toast(staleTargetMessage(target)); return false; }
  if (!S.doc || readOnly()) { toast('The song has errors: it is read-only until they are fixed.'); return false; }
  if (target.kind === 'module') return run(ops, target);
  stopBuild();
  quiet.edits++;
  const prev = S.doc.text;
  const adopt = adoptFor(ops);
  try {
    if (adopt.length && !(await songEditsNow(adopt, target, false))) return false;
    const doc = await api.post('/api/doc/edits', { path: target.songPath, baseVersion: S.doc.version, ops });
    if (!stillHere()) { toast(staleTargetMessage(target)); return false; }
    if (doc.text !== prev) { S.undo.push(prev); editCount++; S.redo.length = 0; }
    setDoc(doc);
    return true;
  } catch (e) {
    if (!stillHere()) { toast(staleTargetMessage(target)); return false; }
    keepUndo(prev);
    fail(e);
    return false;
  } finally {
    quiet.edits--;
  }
}

// an edit was refused after the older groups went into the song: that change stays, as a step of Undo
function keepUndo(prev) {
  if (S.moduleStack.length || S.doc.text === prev) return;
  S.undo.push(prev);
  editCount++;
  S.redo.length = 0;
}

/** Fixes the place of these blocks (or lets them move again). */
export function setPinned(ids, on) {
  for (const id of ids) { if (on) S.pins.add(id); else S.pins.delete(id); }
  notify();
  return viewWritable() ? viewEdits([{ type: 'view.pin', blocks: ids, on }]) : Promise.resolve(null);
}

const moduleNavigationFile = () => `notes/${encodeURIComponent(S.path)}.module-navigation.json`;
let navigationTimer = 0;
const documentHistory = new Map();
const historyKey = () => S.moduleStack.length && S.modulePath ? `module:${S.modulePath}` : `song:${S.path}`;
function activateHistory(reset) {
  const key = historyKey();
  if (reset) documentHistory.delete(key);
  let history = documentHistory.get(key);
  if (!history) { history = { undo: [], redo: [] }; documentHistory.set(key, history); }
  S.undo = history.undo;
  S.redo = history.redo;
}

function persistModuleNavigation() {
  clearTimeout(navigationTimer);
  if (!S.path) return;
  const path = moduleNavigationFile();
  const text = JSON.stringify({ stack: S.moduleStack, path: S.modulePath });
  navigationTimer = setTimeout(() => { api.put('/api/file', { path, text }).catch(() => {}); }, 200);
}

async function restoreModuleNavigation() {
  try {
    const saved = JSON.parse((await api.get(`/api/file?path=${encodeURIComponent(moduleNavigationFile())}&optional=1`)).text || '{}');
    S.moduleStack = Array.isArray(saved.stack) && saved.stack.every((x) => x && typeof x.instance === 'string' && x.instance.length > 0 && x.instance.length <= 128 && !x.instance.includes('/') && typeof x.path === 'string' && x.path.startsWith('modules/') && x.path.endsWith('.module') && (x.midiBlock === undefined || typeof x.midiBlock === 'string' && x.midiBlock === x.instance)) ? saved.stack : [];
    S.modulePath = typeof saved.path === 'string' && saved.path.startsWith('modules/') && saved.path.endsWith('.module') ? saved.path : null;
    if (S.moduleStack.length && S.moduleStack.at(-1).path !== S.modulePath) { S.moduleStack = []; S.modulePath = null; }
    const first = S.moduleStack[0];
    const useMatches = S.doc?.uses?.some((u) => u.instance === first?.instance && `modules/${u.module}.module` === first?.path);
    const midiBlock = first?.midiBlock && S.doc?.blocks?.find((block) => block.name === first.midiBlock && block.type === 'midi');
    const variantMatches = midiBlock?.parameters?.some((parameter) => parameter.name === 'variant-module' && `modules/${parameter.value}.module` === first?.path);
    if (!S.modulePath || !(useMatches || variantMatches)) { S.moduleStack = []; S.modulePath = null; }
  } catch { S.moduleStack = []; S.modulePath = null; }
}

async function refreshModuleGraph() {
  if (!S.moduleStack.length) { S.moduleFlat = null; return; }
  try {
    S.moduleDoc = await api.get(`/api/module/doc?path=${encodeURIComponent(S.modulePath)}`);
    if (!S.moduleDoc.blocks.length) throw new ApiError({ code: 'AMP5320', detail: 'The saved module navigation no longer exists.' });
    S.moduleFlat = flatGraph(S.moduleDoc, S.tpl);
  } catch (error) {
    S.moduleFlat = null;
    S.moduleDoc = null;
    if (error instanceof ApiError && (error.status === 404 || error.code === 'AMP5320' || error.code === 'AMP5326')) {
      S.moduleStack = S.moduleStack.slice(0, -1);
      S.modulePath = S.moduleStack.at(-1)?.path || null;
      S.moduleDoc = null;
      persistModuleNavigation();
      if (S.moduleStack.length) await refreshModuleGraph();
    } else toast(`Could not load the module graph: ${error.message || error}`);
  }
}

export async function refreshActiveModule() { await refreshModuleGraph(); notify(); }

export async function enterModule(node) {
  if (!node?.isModule) return;
  S.modulePath = `modules/${node.moduleName}.module`;
  S.moduleStack.push({ instance: node.id, path: S.modulePath });
  S.stack = ['root'];
  await refreshModuleGraph();
  activateHistory(false);
  await resumeModuleWork();
  persistModuleNavigation();
  S.sel = null;
  S.selSet.clear();
  S.selLink = null;   // a link of the level before is not chosen on this one
  notify();
}

export async function enterMidiVariant(node, moduleName) {
  if (!node || !/^[A-Za-z0-9_-]{1,64}$/.test(moduleName)) return;
  S.modulePath = `modules/${moduleName}.module`;
  S.moduleStack.push({ instance: node.id, path: S.modulePath, midiBlock: node.id });
  S.stack = ['root'];
  await refreshModuleGraph();
  activateHistory(false);
  await resumeModuleWork();
  persistModuleNavigation();
  S.sel = null;
  S.selSet.clear();
  S.selLink = null;   // a link of the level before is not chosen on this one
  notify();
}
export async function setModuleLevel(length) {
  if (length < 0 || length > S.moduleStack.length || length === S.moduleStack.length) return;
  S.moduleStack = S.moduleStack.slice(0, length);
  if (!S.moduleStack.length) { S.modulePath = null; S.moduleDoc = null; }
  else S.modulePath = S.moduleStack.at(-1).path;
  await refreshModuleGraph();
  activateHistory(false);
  if (S.modulePath) await resumeModuleWork();
  persistModuleNavigation();
  S.sel = null;
  S.selSet.clear();
  S.selLink = null;   // a link of the level before is not chosen on this one
  notify();
}

const notesFile = () => notesFileFor(S.path);
let notesTimer = 0;
/** Block notes live in the project (notes/<song>.notes.json, written through the command bus), so they travel with the project and its history. */
export function saveNotes() {
  clearTimeout(notesTimer);
  const path = notesFile();
  const text = JSON.stringify(S.notes, null, 2);
  notesTimer = setTimeout(() => { api.put('/api/file', { path, text }).catch(() => {}); }, 400);
}
const notesFileFor = (path) => `notes/${path.replace(/[\/]/g, '_')}.notes.json`;
/** Reads the notes of one song and returns them; the caller commits them only while that song is still the one being opened. */
const loadNotes = (path) => readNotes({ get: (url) => api.get(url), file: notesFileFor(path), legacyKey: `ample.notes:${S.project ? S.project.id : ''}:${path}`, storage: localStorage });

const workKey = (path) => `ample.work:${S.project ? S.project.id : ''}:${path}`;
let workTimer = 0, workHold = false;
/** Keeps the text and the undo/redo history of the song in this browser a moment after the last change, so a refresh or a restart of the server loses nothing. */
function persistWorkSoon() {
  clearTimeout(workTimer);
  if (workHold) return;
  workTimer = setTimeout(persistWork, 300);
}
function persistWork() {
  if (workHold || !S.doc || S.peek) return;
  const active = S.moduleStack.length && S.moduleDoc ? S.moduleDoc : S.doc;
  const path = active.path || (S.moduleStack.length ? S.modulePath : S.path);
  if (!path || thrown.has(path)) return;
  const record = workRecord({ project: S.project ? S.project.id : '', opening: S.project?.opening, path, text: active.text, undo: S.undo, redo: S.redo });
  try { if (record) localStorage.setItem(workKey(path), JSON.stringify(record)); } catch { /* storage may be full or blocked */ }
}
const readWork = (path) => { try { return parseRecord(localStorage.getItem(workKey(path)) || '', path); } catch { return null; } };
const dropWork = (path) => { try { localStorage.removeItem(workKey(path)); } catch { /* blocked */ } };
// files whose unsaved changes are being thrown away, or were thrown away while they closed: until the file is there again as it is saved, nothing writes the copy of this browser
// and no text that was typed goes to the server
const thrown = new Set();
const unsent = new Map();   // the reverts that wait for an edit that is on its way: sent at once when the page is left
export const isThrownAway = (path) => thrown.has(path);
/** A text file is opened again: what is typed in it counts from now on. */
export const openedAgain = (path) => thrown.delete(path);

/**
 * The person throws the unsaved changes of a file away (Revert, or Discard when a tab closes). Everything that could bring the text back goes with it, from the moment of the choice:
 * the copies of this browser, the text in the source editor, and an edit that is still on its way (the revert waits for it). When the server refuses, all of it is kept, and this throws.
 * @param {string} path the file
 * @param {{ song?: boolean, closing?: boolean }} options song: a song and not another text file; closing: the file is not read again now
 */
export async function throwAway(path, { song = true, closing = false } = {}) {
  const route = song ? '/api/doc/revert' : '/api/wc/revert';
  const tell = (type) => document.dispatchEvent(new CustomEvent(type, { detail: { path } }));
  thrown.add(path);
  dropWork(path);
  tell('ample:throwing');
  unsent.set(path, route);
  const step = chain.then(() => {
    otherEdits++;   // a text that was made before this one is not applied after it
    unsent.delete(path);
    return api.postLasting(route, { path });
  });
  chain = step.catch(() => {});
  try { await step; } catch (error) {
    // no answer at all: often because the page is being left at this moment, and then nothing is kept
    if (!(error instanceof ApiError)) await new Promise((later) => setTimeout(later, 500));
    thrown.delete(path);
    persistWork();
    tell('ample:kept');
    throw error;
  }
  tell('ample:discarded');
  if (closing) return;
  if (!song || path !== S.path) { thrown.delete(path); return; }
  // the song as it is saved comes on the page now: an editor that still shows its own copy takes this one (the copy can be the text that was thrown away)
  const read = () => reloadDoc().then(() => { thrown.delete(path); tell('ample:reverted'); persistWorkSoon(); });
  try { await read(); } catch (error) {
    // the server has thrown it away and the page could not read the song: the path stays thrown away, so nothing of the old text is applied or
    // kept as work, and the song is asked again until it comes
    const again = () => { if (path === S.path && thrown.has(path)) read().catch(() => setTimeout(again, 2000)); else thrown.delete(path); };
    setTimeout(again, 1000);
    throw error;
  }
}
addEventListener('pagehide', () => { for (const [path, route] of unsent) api.postLasting(route, { path }).catch(() => {}); });
addEventListener('pagehide', () => persistWork());

// the view of the song as the page draws it: a block that is not there (deleted in the text, or half typed) is not drawn in its group, and the song keeps its member line.
// Only a deletion takes a block out of its group: that edit does it itself, in the same step of Undo (Edits.RemoveBlock)
function readView(doc, previous = null, emptied = false) {
  const view = parseView(doc.text);
  S.pins = new Set(view.pins);
  if (view.found || emptied || (previous && previous.path === doc.path && parseView(previous.text).found)) {
    S.groups = view.groups;
    for (const key of Object.keys(sizes)) delete sizes[key];
    Object.assign(sizes, view.found ? view.sizes : older.sizes);
    for (const [key, scale] of waitingSizes) { if (scale) sizes[key] = scale; else delete sizes[key]; }
  }
  if (!view.found) S.groups = older.groups;
  // a group that is written without a title shows its id: the canvas draws a text, and without one it stopped drawing the song
  const shown = Object.entries(pruneGroups(S.groups, rootFlat())).map(([id, g]) => [id, typeof g.title === 'string' ? g : { ...g, title: id }]);
  S.groups = Object.fromEntries(shown);
}

export function setDoc(doc) {
  const previous = S.doc;
  // the components a song can see change with its import, component and embedded lines: read them again then (the palette and the blocks need them)
  const componentLines = (doc.text.match(/^(?:import|component|embedded)\b.*$/gm) || []).join('\n');
  const componentsChanged = previous?.path !== doc.path || S.componentLines !== componentLines;
  S.componentLines = componentLines;
  if (previous?.path !== doc.path) S.projectLog = [];
  S.doc = doc;
  setBarBeats(doc.project?.beatsPerBar, ClipBars.of(doc.project).even);   // the roll and the grids draw bars of the song's meter
  S.songDiagnostics = doc.diagnostics || [];
  S.path = doc.path;
  // the groups and block sizes live in the song file; a text without them after one with them (Ctrl+Z) shows what an older version kept, or none
  readView(doc, previous);
  if (S.stack.some((id) => id !== 'root' && !S.groups[id])) S.stack = ['root'];
  S.selSet = new Set([...S.selSet].filter((id) => current().nodes.some((n) => n.id === id) || S.groups[id]));
  if (S.sel && !S.selSet.has(S.sel)) S.sel = [...S.selSet].pop() || null;
  // Only the blocks that changed, and the blocks that read them, lose their build (the engine keys its takes the same way).
  const stale = previous && previous.path !== doc.path ? 'all' : staleBlocks(S.build.sig, previous, doc, S.build.follows || null);
  // a build only stops when what it builds changed: moving a block (a layout line) changes the text, not the sound
  if (S.build.running && previous && (previous.path !== doc.path || stale === 'all' || stale.size)) stopBuild();
  if (stale === 'all') { S.build.status = {}; S.build.takes = {}; } else for (const id of stale) { delete S.build.takes[id]; delete S.build.status[id]; }
  S.build.sig = signatureOf(doc);
  notify();
  refreshInputs().catch(() => {});
  refreshBuildStatus();
  persistWorkSoon();
  if (componentsChanged && !S.peek) import('./components.js').then((m) => m.loadComponents(doc.path)).catch(() => { /* the palette just has no components */ });
}

/** The template of a block as its own version shows it: the ports and properties of the version a component instance resolves to (issue 111). */
export const tplOf = (n) => templateForVersion(S.tpl[n.tpl], n.ver);

/** An audio component instance is built as the blocks "<instance>__<node>"; the instance itself plays with the take of the processor that gives its first output. */
export function aliasComponentTakes(takes = S.build.takes, status = S.build.status) {
  for (const b of S.doc?.blocks || []) {
    const t = S.tpl[b.type];
    if (!t?.component || t.kind === 'Notes') continue;
    const node = Object.values(t.outputNodes || {})[0];
    if (!node) continue;
    const part = `${b.name}__${node}`;
    if (takes[part]) takes[b.name] = takes[part]; else delete takes[b.name];
    if (status?.[part]) status[b.name] = status[part];
  }
}

/** The takes of a build report by block (component instances included), without touching the build state: the takes of a Live Preview build. */
export function reportTakes(report) {
  const takes = {};
  for (const b of report?.blocks || []) { const take = b.takeId ?? b.TakeId; if (take) takes[b.block ?? b.Block] = take; }
  aliasComponentTakes(takes, null);
  return takes;
}

let statusTimer = null, statusSeq = 0;
/**
 * Asks the server which blocks already have a take (a dry run of the build: nothing is rendered or stored) and shows those as built, so a song that was
 * built before, or a block that came with its take, is ready without pressing Build. Called after every change of the song, a little delayed.
 */
export function refreshBuildStatus() {
  clearTimeout(statusTimer);
  statusTimer = setTimeout(async () => {
    if (!S.path || S.peek || S.build.running) return;
    const seq = ++statusSeq, path = S.path;
    let report;
    try { report = await api.get(`/api/build/status?path=${encodeURIComponent(path)}`); } catch { return; }
    if (seq !== statusSeq || S.build.running || path !== S.path || !report.ok) return;
    const before = JSON.stringify([S.build.takes, S.build.status]);
    for (const b of report.blocks || []) {
      const name = b.block ?? b.Block, take = b.takeId ?? b.TakeId, st = b.status ?? b.Status;
      if (take) { if (S.build.takes[name] !== take || !S.build.status[name]) { S.build.takes[name] = take; S.build.status[name] = { status: st, message: b.message ?? b.Message }; } continue; }   // the same take keeps its status (rendered stays rendered)
      delete S.build.takes[name];
      if (st === 'disabled' || st === 'skipped') S.build.status[name] = { status: st, message: b.message ?? b.Message };   // blocked: say so before the first build
      else if (S.build.status[name]?.status === 'cached') delete S.build.status[name];   // it had a take and has none now; a failed block keeps its message
    }
    aliasComponentTakes();
    if (JSON.stringify([S.build.takes, S.build.status]) !== before) notify();   // nothing to redraw when the server agrees with what is shown
  }, 300);
}

/** A block is also out of date when a file it reads (a sample, a lyrics, MIDI or audio file, a SoundFont) changed while the song text did not: compare the stamps the server gives per block. */
export async function refreshInputs() {
  if (!S.path || S.peek) return;
  const buildWasRunning = S.build.running;
  const { hash, blocks = {}, followsMaster = null } = await api.get(`/api/doc/inputs?path=${encodeURIComponent(S.path)}`);
  if (S.build.running) { if (buildWasRunning && S.build.inputs && S.build.inputs !== hash) stopBuild(); return; }
  S.build.follows = followsMaster;   // which blocks a change of the master seed reaches
  if (S.build.inputs === hash) return;
  // only the blocks that read a changed file, and what follows them, lose their build
  const stale = [...staleByFiles(S.build.files, blocks, S.doc)].filter((id) => S.build.takes[id] || S.build.status[id]);
  for (const id of stale) { delete S.build.takes[id]; delete S.build.status[id]; }
  S.build.files = blocks;
  S.build.inputs = hash;
  if (stale.length) notify();   // redraw only when a block lost its build (the first answer after loading usually changes nothing on the board)
  refreshBuildStatus();
}

export async function loadProject() {
  const [project, tpl, files, plugins] = await Promise.all([api.get('/api/project'), api.get('/api/templates'), api.get('/api/docs'), api.get('/api/plugins')]);
  S.project = project;
  S.templates = tpl.templates;
  S.tpl = Object.fromEntries(tpl.templates.map((t) => [t.id, t]));
  learnCurveTargets(tpl.templates);   // which parameters can follow a curve
  S.files = files;
  S.plugins = plugins.plugins || [];
  if (files.length) {
    const wanted = S.path && files.includes(S.path) ? S.path : project.lastSong;
    const first = files.includes(wanted) ? wanted : files[0];
    // a song that will not open must not leave the Studio empty: the next one is tried (security finding 252)
    let opened = false;
    for (const path of [first, ...files.filter((f) => f !== first)].slice(0, 20)) {
      try { await openDoc(path); opened = true; break; } catch { /* the next song */ }
    }
    if (!opened) notify();
  } else notify();
}

let openGeneration = 0;
/** Opens a song. Returns false when the open was refused or superseded by a newer open. */
export async function openDoc(path, stillWanted) {
  const leftPath = S.path, leftText = S.doc?.text;
  if (path !== S.path) { const { confirmSongSwitch } = await import('./source.js'); if (!(await confirmSongSwitch(path))) return false; }
  if (stillWanted && !stillWanted()) return false;
  const gen = ++openGeneration;
  const current = () => gen === openGeneration && (!stillWanted || stillWanted());
  if (path !== S.path) stopBuild();
  const doc = await api.get(`/api/doc?path=${encodeURIComponent(path)}`);
  if (!current()) return false;   // a newer open owns the editor now
  const loaded = await loadNotes(path).catch(() => ({ notes: {}, migrate: false }));
  if (!current()) return false;
  S.path = path;
  S.notes = loaded.notes;
  if (loaded.migrate) saveNotes();   // notes an older version kept in this browser move into the project once
  S.stack = ['root'];
  S.moduleStack = [];
  S.modulePath = null;
  S.moduleDoc = null;
  S.moduleFlat = null;
  const saved = parseView(doc.text);
  if (!doc.dirty && Object.keys(saved.groups).length) forgetGroups();   // the saved song holds its groups: the older ones are done with
  older = { groups: saved.found ? {} : loadGroups(), sizes: {} };
  // the undo history of a song survives a switch to another tab and back, as long as the text is the one it was left with
  const leftHistory = leftPath && leftPath !== path ? documentHistory.get(`song:${leftPath}`) : null;
  if (leftHistory) leftHistory.text = leftText;
  const mine = documentHistory.get(`song:${path}`);
  const keepMine = mine && mine.text === doc.text ? mine : null;
  documentHistory.clear();
  if (leftHistory) documentHistory.set(`song:${leftPath}`, leftHistory);
  if (keepMine) documentHistory.set(`song:${path}`, keepMine);
  activateHistory(!keepMine);
  S.selSet.clear();
  S.sel = null;
  S.selLink = null;   // a link chosen in the song before is not chosen here (a Delete removed a link of the same name, bug 17)
  // the bars chosen on the ruler belong to the song they were chosen in: another song starts with none
  // (else its previews, the play-range button and "Master slice = these bars" used the bars of the song before)
  if (path !== leftPath) S.range = null;
  thrown.delete(path);
  const stored = readWork(path);   // read before setDoc, which keeps the song as it is now
  workHold = true;
  setDoc(doc);
  const keepWorkRecord = await resumeWork(stored, doc);
  workHold = false;
  if (!current()) return false;
  if (keepWorkRecord) persistWorkSoon();
  await restoreModuleNavigation();
  await refreshModuleGraph();
  if (!current()) return false;
  activateHistory(false);
  notify();
  try { await api.post('/api/project/last-song', { path }); } catch (error) { toast(`Could not remember the last song: ${error.message}`); }
  if (!current()) return false;
  document.dispatchEvent(new CustomEvent('ample:song-opened'));
  // a song that opens with errors cannot be edited as blocks: it starts in the source editor, as at the start of the app
  if (graphBroken()) { const { setView } = await import('./views.js'); if (setView('src', true)) toast('This song opened with errors that stop the blocks from being read, so it starts in the code view. Fix them to use the Blocks view.'); }
  return true;
}

/** The browser may hold more than the saved song has after a server restart: restore undo history for identical text, otherwise require a saved-versus-recovered review. */
async function resumeWork(stored, doc) {
  const accepted = consumeRecoveryAcceptance(localStorage, S.project?.id || '', doc.path, 'work', stored?.updated, doc.text);
  const what = decide(stored, doc.text, doc.dirty === true || sameOpening(stored, S.project?.opening));
  if (what === 'none') { if (stored) dropWork(doc.path); return true; }
  if (what === 'history') { S.undo.splice(0, S.undo.length, ...stored.undo); S.redo.splice(0, S.redo.length, ...stored.redo); return true; }
  if (accepted) {
    const applied = await applyText(stored.text);
    if (!applied) return false;
    S.undo.splice(0, S.undo.length, ...stored.undo); S.redo.splice(0, S.redo.length, ...stored.redo);
    return true;
  }
  // no question: the unsaved changes of this browser simply come back, and the person saves them or closes the tab and discards them
  const applied = await applyText(stored.text);
  if (!applied) return false;
  S.undo.splice(0, S.undo.length, ...stored.undo); S.redo.splice(0, S.redo.length, ...stored.redo);
  toast(`Your unsaved changes from this browser (${new Date(stored.updated).toLocaleString()}) are back. Save them, or close the tab to discard them.`);
  return true;
}

async function resumeModuleWork() {
  if (!S.moduleDoc || !S.modulePath) return;
  const stored = readWork(S.modulePath);
  const accepted = consumeRecoveryAcceptance(localStorage, S.project?.id || '', S.modulePath, 'work', stored?.updated, S.moduleDoc?.text);
  const what = decide(stored, S.moduleDoc.text, S.moduleDoc.dirty === true || sameOpening(stored, S.project?.opening));
  if (what === 'none') { if (stored) dropWork(S.modulePath); return; }
  if (what === 'history') { S.undo.splice(0, S.undo.length, ...stored.undo); S.redo.splice(0, S.redo.length, ...stored.redo); return; }
  if (accepted) {
    S.moduleDoc = await api.put('/api/module/doc', { path: S.modulePath, text: stored.text, baseVersion: S.moduleDoc.version });
    S.moduleFlat = flatGraph(S.moduleDoc, S.tpl);
    S.undo.splice(0, S.undo.length, ...stored.undo); S.redo.splice(0, S.redo.length, ...stored.redo);
    return;
  }
  S.moduleDoc = await api.put('/api/module/doc', { path: S.modulePath, text: stored.text, baseVersion: S.moduleDoc.version });
  S.moduleFlat = flatGraph(S.moduleDoc, S.tpl);
  S.undo.splice(0, S.undo.length, ...stored.undo);
  S.redo.splice(0, S.redo.length, ...stored.redo);
}

/** Fetches the song again. With ifChanged (coming back to the tab, the event stream that reconnects) nothing is redrawn when the server still has the same text: the players and waveforms stay as they are. */
export async function reloadDoc({ ifChanged = false } = {}) {
  if (S.moduleStack.length && S.modulePath) { await refreshModuleGraph(); notify(); return; }
  if (S.path && !S.peek) {
    const doc = await api.get(`/api/doc?path=${encodeURIComponent(S.path)}`);
    if (ifChanged && S.doc && S.doc.path === doc.path && S.doc.version === doc.version && S.doc.text === doc.text) return;
    setDoc(doc);
  }
}

function fail(e) {
  if (e instanceof ApiError) {
    toast(`${e.code ? `${e.code}: ` : ''}${e.message}`);
    if (e.code === 'AMP5280') reloadDoc().catch(() => {});
    if (e.code === 'AMP5307') import('./diskconflict.js').then((m) => m.resolveDiskConflict()).catch((error) => toast(String(error.message || error)));
  } else {
    toast(String(e.message || e));
  }
}

/** A change of the song that the server told while an edit of our own was on its way: the answer of that edit may be older than it, so it is looked at when the edit is done. */
export function changeWhileEditing(path, version) {
  if (path === S.path && !(quiet.missed?.path === path && quiet.missed.version > version)) quiet.missed = { path, version };
}

// one of our own edits is done: when another tab wrote after it, the page reads the song again, before the next edit in the queue starts from an older one
async function editDone() {
  if (--quiet.edits) return;
  const missed = quiet.missed;
  quiet.missed = null;
  if (missed && missed.path === S.path && S.doc && !S.peek && !S.moduleStack.length && missed.version > S.doc.version) await reloadDoc().catch(() => {});
}

let chain = Promise.resolve();

/** Applies edit operations one after another as one undo step (calls are queued). Returns true when all were applied. */
/** Resolves when the edits that were asked for so far are done (a field that is still being edited has asked for its edit when it loses focus). */
export const editsDone = () => chain;

export function edit(ops) {
  // the edit belongs to the document that is open now, not to the one that is open when its turn comes
  const target = documentTarget(S);
  const p = chain.then(() => run(ops, target));
  chain = p.catch(() => {});
  return p;
}

/** Edits and then song edits that build on them (a clip and its sound), as one step of Undo. The first stay when the second are refused; the refusal is told. */
export function editWithSound(ops, sounds) {
  const target = documentTarget(S);
  const p = chain.then(async () => (await run(ops, target)) && (sounds.length ? (await songEditsNow(sounds, target, false), true) : true));
  chain = p.catch(() => {});
  return p;
}

async function run(ops, target) {
  otherEdits++;
  if (target && !sameTarget(target, documentTarget(S))) { toast(staleTargetMessage(target)); return false; }
  if (!S.doc || readOnly()) { toast('The song has errors: it is read-only until they are fixed.'); return false; }
  if (ops.some((op) => op.type !== 'setLayout')) stopBuild();
  quiet.edits++;
  try { return await runOps(ops, target); } finally { await editDone(); }
}

async function runOps(ops, target = documentTarget(S)) {
  const inModule = target.kind === 'module';
  const editPath = target.songPath;
  const editModulePath = target.path;
  const stillHere = () => sameTarget(target, documentTarget(S));
  const prev = inModule ? S.moduleDoc.text : S.doc.text;
  const adopt = adoptFor(ops);
  if (adopt.length && !(await songEditsNow(adopt, target, false))) return false;
  let doc = inModule ? S.moduleDoc : S.doc;
  let current = null;
  try {
    const layoutsOnly = !inModule && ops.length > 1 && ops.every((op) => op.type === 'setLayout');
    // Auto format, align, distribute: one request instead of one per block
    if (layoutsOnly) {
      const items = ops.map((op) => ({ block: op.block, x: op.x, y: op.y }));
      doc = await api.post('/api/doc/layouts', { path: editPath, baseVersion: doc.version, items });
    }
    else for (const op of ops) doc = (current = op, inModule)
      ? await api.post('/api/module/doc/edit', { path: editModulePath, baseVersion: doc.version, op })
      : await api.post('/api/doc/edit', { path: editPath, baseVersion: doc.version, op });
  } catch (e) {
    if (!stillHere()) { toast(staleTargetMessage(target)); return false; }
    if (inModule && doc !== S.moduleDoc) { S.undo.push(prev); editCount++; S.redo.length = 0; S.moduleDoc = doc; S.moduleFlat = flatGraph(doc, S.tpl); notify(); }
    else if (!inModule && doc !== S.doc) { S.undo.push(prev); editCount++; S.redo.length = 0; setDoc(doc); }
    else keepUndo(prev);
    if (current?.type === 'setParameter' && /AMP2081/.test(String(e.message || ''))) {
      // the property is driven by an expression: no control may overwrite it silently, the person chooses
      const mode = await ask(`${current.block}.${current.name} comes from an expression`, String(e.message).replace(/^AMP2081:\s*/, '') + '\n\nOverride keeps the expression in the source and uses your value on purpose; bake freezes what the expression gives now; a literal drops the expression.', [
        { label: `Override with ${current.value}`, value: 'override', primary: true },
        { label: 'Bake current value', value: 'bake' },
        { label: 'Replace with literal', value: 'literal' },
        { label: 'Edit expression in the source', value: 'source' },
        { label: 'Cancel', value: undefined },
      ]);
      if (mode === 'source') { toast('Edit the expression in the Source tab (the line of this property).'); return false; }
      if (mode && !stillHere()) { toast(staleTargetMessage(target)); return false; }
      const again = { type: 'setPropertyValue', block: current.block, name: current.name, value: String(current.value ?? ''), mode };
      if (mode) return runOps([again], target);
      return false;
    }
    fail(e);
    return false;
  }
  if (!stillHere()) { toast(staleTargetMessage(target)); return false; }
  if (doc.text !== prev) { S.undo.push(prev); editCount++; S.redo.length = 0; }
  if (inModule) { S.moduleDoc = doc; S.moduleFlat = flatGraph(doc, S.tpl); notify(); persistWorkSoon(); }
  else setDoc(doc);
  return true;
}

async function putText(text) {
  if (text !== (S.moduleStack.length ? S.moduleDoc?.text : S.doc?.text)) stopBuild();
  if (S.moduleStack.length && S.modulePath) {
    S.moduleDoc = await api.put('/api/module/doc', { path: S.modulePath, text, baseVersion: S.moduleDoc.version });
    S.moduleFlat = flatGraph(S.moduleDoc, S.tpl);
    notify();
    persistWorkSoon();
    return;
  }
  setDoc(await api.put('/api/doc', { path: S.path, text, baseVersion: S.doc.version }));
}

/**
 * Applies new song text to the working copy (not saved), as one undo step. Returns the new view, or null when it failed.
 * It goes on the edit chain like `edit`: a knob edit that is still on its way would otherwise send the same base version (the second one is refused,
 * AMP5280, and the typed text or the knob value is lost), and an Undo taken while the text is on its way would take the step before it.
 * The text belongs to the document that is open now: when another one is open by its turn, nothing is written. It was made from the text as it is
 * now: when an edit that was on its way changed the song before its turn, writing it would silently take that edit back, so nothing is written then either.
 */
export function applyText(text, { target = documentTarget(S), paste = null } = {}) {
  if (thrown.has(S.path) && !S.moduleStack.length) return Promise.resolve(null);   // the text of before a revert that is under way
  // target: the document the text was made for, when that was settled before this call (an answer of the server that came later)
  const madeFrom = otherEdits;
  const p = chain.then(() => {
    if (!sameTarget(target, documentTarget(S))) { toast(staleTargetMessage(target)); return null; }
    if (otherEdits !== madeFrom && text !== activeText()) { toast(changedOnTheWay); return null; }
    return applyTextNow(text, paste);
  });
  chain = p.catch(() => {});
  return p;
}

// counts the edits that are not whole texts (knobs, graph edits, undo and redo): a text made before one of them must not take it back
let otherEdits = 0;
const changedOnTheWay = 'The song changed while this change was on its way, so it was not applied. Try again.';
const activeText = () => (S.moduleStack.length > 0 && S.modulePath ? S.moduleDoc?.text : S.doc?.text);

// paste: the id of a paste that brings files along (the server writes them with this text, into this document at this version, or refuses)
async function applyTextNow(text, paste = null) {
  if (!S.doc || S.peek) { toast('Read-only: nothing can be applied while a state is only being looked at.'); return null; }
  const inModule = S.moduleStack.length > 0 && S.modulePath;
  const active = inModule ? S.moduleDoc : S.doc;
  const prev = active.text;
  if (text !== prev && withoutViewText(text) !== withoutViewText(prev)) stopBuild();   // a change of only the view block (sections, names, groups) changes no sound, so a running build goes on
  try {
    const doc = inModule
      ? await api.put('/api/module/doc', { path: S.modulePath, text, baseVersion: active.version, ...(paste ? { paste } : {}) })
      : await api.put('/api/doc', { path: S.path, text, baseVersion: active.version, ...(paste ? { paste } : {}) });
    if (doc.text !== prev) { S.undo.push(prev); editCount++; S.redo.length = 0; }
    if (inModule) { S.moduleDoc = doc; S.moduleFlat = flatGraph(doc, S.tpl); notify(); }
    else setDoc(doc);
    return doc;
  } catch (e) { fail(e); return null; }
}

/**
 * Makes edits of the song text on the server (docs/song-edits.md: the rules live in src/Ample.Language/SongEdits, the page only says what the person did), all of them
 * or none, as one undo step on the edit chain. Works on the song or on the open module. Returns { doc, selection, summary }, or null when nothing was made.
 * @param {{type: string}[]} ops the edits, each with its type and fields
 * A function gives the edits when their turn comes, from the song as it is then (null: they do not fit any more).
 * @param {{ madeFrom?: string, first?: object[] }} options first (with a function): edits of the older kind that go before them, in the same step of Undo;
 * madeFrom: the text the person looked at, when that is not the text of now (a menu or a question that was open for a while)
 */
export function songEdits(ops, { madeFrom = activeText(), first = null } = {}) {
  // the edits belong to the document that is open now, not to the one that is open when their turn comes
  const target = documentTarget(S);
  const p = chain.then(async () => {
    if (typeof ops === 'function') {
      const now = ops();
      if (!now) { toast(changedOnTheWay); return null; }
      if (first && !(await run(first, target))) return null;
      return songEditsNow(now, target, !first);
    }
    // a place in a list (the second section, the third clip) means another thing once the song changed: a Delete that repeats would take the next one too;
    // clip.layout holds the whole list by number (clips)
    if (ops.some((op) => op.index !== undefined || op.part !== undefined || op.clips !== undefined) && activeText() !== madeFrom) { toast(changedOnTheWay); return null; }
    return songEditsNow(ops, target);
  });
  chain = p.catch(() => {});
  return p;
}

// step false: the change belongs to the edit that follows it in the same turn, which keeps the text before both as one step of Undo
async function songEditsNow(ops, target, step = true) {
  otherEdits++;
  if (target && !sameTarget(target, documentTarget(S))) { toast(staleTargetMessage(target)); return null; }
  if (!S.doc || readOnly()) { toast('The song has errors: it is read-only until they are fixed.'); return null; }
  const inModule = target.kind === 'module';
  const active = inModule ? S.moduleDoc : S.doc;
  // an edit that may delete or rename blocks (a line, a chain) takes the older groups along; a clip, a step or the view itself does not
  const blocksChange = !inModule && Object.keys(older.groups).length > 0 && ops.some((op) => !/^(view|seq|lanes|kept|clip|timeline|song|auto)\./.test(op.type));
  const all = blocksChange ? [...adoptOps(), ...ops] : ops;
  quiet.edits++;
  try {
    const url = inModule ? '/api/module/doc/song-edits' : '/api/doc/song-edits';
    const path = inModule ? target.path : target.songPath;
    const made = await api.post(url, { path, baseVersion: active.version, ops: all });
    if (!sameTarget(target, documentTarget(S))) { toast(staleTargetMessage(target)); return null; }
    // a change of only the view block (groups, names, pins) changes no sound, so a running build goes on
    if (withoutViewText(made.doc.text) !== withoutViewText(active.text)) stopBuild();
    if (step && made.doc.text !== active.text) { S.undo.push(active.text); editCount++; S.redo.length = 0; }
    if (inModule) { S.moduleDoc = made.doc; S.moduleFlat = flatGraph(made.doc, S.tpl); notify(); persistWorkSoon(); }
    else setDoc(made.doc);
    return made;
  } catch (e) {
    if (e.code === 'AMP5286') toast(e.message); else fail(e);   // a refusal is a sentence for the person
    return null;
  } finally {
    await editDone();
  }
}

// things that are not text edits but can still be undone (closing a tab): each hook gets 'undo' or 'redo' and returns true when it handled it
export const undoHooks = [];
let editCount = 0;
export const editSerial = () => editCount;

export async function undo() {
  if (S.peek) { toast('History previews are read-only. Return to the current work before undoing.'); return; }
  for (const hook of undoHooks) if (await hook('undo')) return;
  return queueStep(S.undo, S.redo, 'Nothing to undo.');
}

export async function redo() {
  if (S.peek) { toast('History previews are read-only. Return to the current work before redoing.'); return; }
  for (const hook of undoHooks) if (await hook('redo')) return;
  return queueStep(S.redo, S.undo, 'Nothing to redo.');
}

/**
 * One undo or redo step, on the edit chain: an edit that is still on its way pushes its own undo step only when the server answers,
 * so a step taken before that would take the step before it (and lose the edit); a quick Ctrl+Z right after a knob move did that (#745).
 * The hooks above run first and outside the chain, because a hook may make an edit of its own.
 */
/**
 * A change of a file that the song reads (a sequence) as a step of the same Undo as the song: { file, before, after }. The person sees one row of steps, whatever file a step was written in.
 */
export function pushFileStep(file, before, after) { S.undo.push({ file, before, after }); editCount++; S.redo.length = 0; notify(); }

/** Takes a step of a file back, or makes it again. A file that was changed since is left as it is: the step goes, and the person is told. */
async function stepFile(step, from, to) {
  const back = from === S.undo, [now, next] = back ? [step.after, step.before] : [step.before, step.after];
  const read = await api.get(`/api/file?path=${encodeURIComponent(step.file)}`);
  if (read.text !== now) { toast(`${step.file} was changed in another place since then, so that step is left out.`); return; }
  const written = await api.put('/api/file', { path: step.file, text: next, baseVersion: read.version });
  to.push(step);
  document.dispatchEvent(new CustomEvent('ample:sequence-file', { detail: { path: step.file, text: next, version: written.version } }));
  toast(`${back ? 'Took back' : 'Made again'} the change of ${step.file}.`);
  notify();
}

function queueStep(from, to, nothing) {
  const step = chain.then(async () => {
    otherEdits++;
    while (from.length && typeof from.at(-1) !== 'string' && !from.at(-1)?.file) from.pop();   // a step of the groups alone, kept by an older version: they are in the text now
    if (!from.length) { toast(nothing); return; }
    const text = from.pop();
    if (text.file) { try { await stepFile(text, from, to); } catch (e) { from.push(text); fail(e); } return; }
    to.push(S.moduleStack.length && S.moduleDoc ? S.moduleDoc.text : S.doc.text);
    try { await putText(text); } catch (e) { fail(e); }
  });
  chain = step.catch(() => {});
  return step;
}

export function editHistory() {
  const text = S.peek ? S.moduleStack.length ? S.peek.returnState?.moduleDoc?.text : S.peek.returnState?.doc?.text : S.moduleStack.length && S.moduleDoc ? S.moduleDoc.text : S.doc?.text;
  const states = S.undo.map((entry, index) => ({ text: typeof entry === 'string' ? entry : text, kind: typeof entry === 'string' ? 'edit' : 'layout',
    label: typeof entry === 'string' ? `Undo step ${S.undo.length - index}` : entry.file ? `Undo in ${entry.file}` : `Undo layout ${S.undo.length - index}` }));
  states.push({ text, kind: 'current', label: 'Current work' });
  [...S.redo].reverse().forEach((entry, index) => states.push({ text: typeof entry === 'string' ? entry : text, kind: typeof entry === 'string' ? 'edit' : 'layout',
    label: typeof entry === 'string' ? `Redo step ${index + 1}` : entry.file ? `Redo in ${entry.file}` : `Redo layout ${index + 1}` }));
  return { states, current: S.undo.length };
}

let editPeekGeneration = 0;   // raised by every new choice and by leaving the preview: an older answer finds it changed and is dropped

export async function enterEditPeek(text, label) {
  if (!S.doc) return false;
  const path = S.moduleStack.length && S.modulePath ? S.modulePath : S.path;
  const mine = ++editPeekGeneration;
  const doc = await api.post('/api/doc/parse', { text, path });
  if (mine !== editPeekGeneration) return false;
  const returnState = S.peek?.edit ? S.peek.returnState : peekReturnState();
  S.editPeek = { text, label };
  S.peek = { ref: label, edit: true, returnState };
  if (S.moduleStack.length) { S.moduleDoc = doc; S.moduleFlat = flatGraph(doc, S.tpl); }
  else { S.doc = doc; setBarBeats(doc.project?.beatsPerBar, ClipBars.of(doc.project).even); }
  S.selSet.clear(); S.sel = null;
  notify();
  return true;
}

export async function restoreEditPeek() {
  if (!S.peek?.edit || !S.editPeek) return false;
  const text = S.editPeek.text;
  const current = S.moduleStack.length ? S.peek.returnState?.moduleDoc?.text : S.peek.returnState?.doc?.text;
  await leavePeek();
  S.editPeek = null;
  if (text === current) { toast('That is already the current state.'); return true; }
  return !!(await applyText(text));
}

let beforeSave = null;
/** The code view hands in what must happen before a save: its typed text is brought into the working copy, so a save never writes an older text than the editor shows. */
export const setBeforeSave = (fn) => { beforeSave = fn; };

/** Brings the text the editor shows into the working copy (it is synced with a delay): call it before a request that sends the working copy to the server. */
export const flushEditor = () => (beforeSave ? Promise.resolve(beforeSave()).catch(() => {}) : Promise.resolve());

export async function save() {
  try {
    if (beforeSave) await Promise.resolve(beforeSave()).catch(() => {});
    if (S.moduleStack.length && S.modulePath) {
      S.moduleDoc = await api.post('/api/module/doc/save', { path: S.modulePath });
      S.moduleFlat = flatGraph(S.moduleDoc, S.tpl);
      const midiBlock = S.moduleStack[0]?.midiBlock;
      if (midiBlock) {
        const activated = await api.activateMidiModule({ path: S.modulePath, songPath: S.path, block: midiBlock, baseVersion: S.doc.version });
        setDoc(activated.midi);
        if (S.doc.dirty) setDoc(await api.post('/api/doc/save', { path: S.path }));
        notify();
        toast('Saved and activated the MIDI variant. The original remains available from the MIDI block.');
      } else {
        notify();
        toast('Saved module.');
      }
      return;
    }
    setDoc(await api.post('/api/doc/save', { path: S.path }));
    toast('Saved.');
  } catch (e) { fail(e); }
}

/** A checkpoint stops when the recovery copy of a file in this browser differs from the file on the server: the person decides (see resolveCheckpointDraft). */
export class CheckpointDraftConflict extends Error {
  constructor(path, isModule) { super(`Checkpoint stopped: ${path} differs from its browser recovery buffer. Open and review that file first.`); this.path = path; this.isModule = isModule; }
}

/** The choice of the person for a recovery copy that stopped a checkpoint: 'keep' saves the browser copy as the file, 'discard' throws the browser copy away (the saved file stays). */
export async function resolveCheckpointDraft(path, choice) {
  const project = S.project?.id || '';
  const record = listWorkRecords(localStorage, project).find((r) => r.path === path);
  if (choice === 'keep' && record) {
    const current = await api.get(`/api/doc?path=${encodeURIComponent(path)}`);
    if (current.text !== record.text) {
      await api.put('/api/doc', { path, text: record.text, baseVersion: current.version });
      await api.post('/api/doc/save', { path, suppressCheckpoint: true });   // the checkpoint that goes on takes this saved text
    }
  }
  try { removeWorkRecord(localStorage, project, path); } catch { /* storage may be blocked */ }
}

/**
 * The first browser recovery copy that differs from the file on the server, found WITHOUT writing anything (null when there is none).
 * A checkpoint looks for it before it saves a single file,
 * so cancelling the question leaves the saved files and the recovery copies as they were.
 */
export async function firstCheckpointDraftConflict() {
  const records = listWorkRecords(localStorage, S.project?.id || '');
  for (const record of records) {
    if (record.path === S.path || record.path === S.modulePath) continue;
    const module = /^modules\/.*\.module$/i.test(record.path);
    let current;
    try {
      current = module
        ? await api.get(`/api/module/doc?path=${encodeURIComponent(record.path)}`)
        : await api.get(`/api/doc?path=${encodeURIComponent(record.path)}`);
    } catch (e) { if (/There is no file/.test(e.message)) continue; throw e; }
    if (record.text !== current.text) return new CheckpointDraftConflict(record.path, module);
  }
  return null;
}

/** Saves the current working documents without creating per-file auto-checkpoints; the caller creates one checkpoint after the whole batch succeeds. */
export async function saveForCheckpoint() {
  await editsDone();
  const records = listWorkRecords(localStorage, S.project?.id || '');
  for (const record of records) {
    if (record.path === S.path || record.path === S.modulePath) continue;
    const module = /^modules\/.*\.module$/i.test(record.path);
    let current;
    try {
      current = module
        ? await api.get(`/api/module/doc?path=${encodeURIComponent(record.path)}`)
        : await api.get(`/api/doc?path=${encodeURIComponent(record.path)}`);
    } catch (e) { if (/There is no file/.test(e.message)) continue; throw e; }   // a draft of a file that was moved or removed is not a reason to stop the checkpoint (the draft stays)
    if (record.text !== current.text) throw new CheckpointDraftConflict(record.path, module);
    if (!current.dirty) continue;
    if (module) await api.post('/api/module/doc/save', { path: record.path });
    else await api.post('/api/doc/save', { path: record.path, suppressCheckpoint: true });
  }
  if (S.moduleStack.length && S.modulePath) {
    if (S.moduleDoc?.dirty) {
      S.moduleDoc = await api.post('/api/module/doc/save', { path: S.modulePath });
      S.moduleFlat = flatGraph(S.moduleDoc, S.tpl);
      const midiBlock = S.moduleStack[0]?.midiBlock;
      if (midiBlock) {
        const activated = await api.activateMidiModule({ path: S.modulePath, songPath: S.path, block: midiBlock, baseVersion: S.doc.version });
        setDoc(activated.midi);
      }
    }
    if (S.doc.dirty) setDoc(await api.post('/api/doc/save', { path: S.path, suppressCheckpoint: true }));
    notify();
    return;
  }
  if (S.doc?.dirty) setDoc(await api.post('/api/doc/save', { path: S.path, suppressCheckpoint: true }));
}

/** Builds the song (or one block, or a bar range). Returns the report, or null when it failed or was refused. */
/** options.keepPlaying: a whole-song build that does not stop what plays (the Live Preview of the code editor swaps the new take in at its loop boundary). */
/** options.separate: a Live Preview build: its takes stay in its report (reportTakes); the takes, status, master, clock and red marks of the normal build are not touched (plan/live-preview 6.1). */
export async function build(only, range, intent, forceRender, options = {}) {
  if (S.build.running) return null;
  await flushView();
  if (S.build.running) return null;
  if (S.peek?.ai && document.body.classList.contains('ai-busy')) { toast('A new build of the proposal is in progress: wait until it is ready.'); return null; }
  if (S.peek?.ai) { import('./ai.js').then((m) => m.buildAndListen(S.peek.ai, only || undefined)); return null; }   // the proposal is built in its own temporary project, never in this one
  if (S.peek) { toast('Read-only: a state that is only being looked at cannot be built.'); return null; }
  buildAbortController = new AbortController();
  const buildId = `b${Date.now().toString(36)}-${++buildCounter}`;
  const textAtStart = S.doc?.text ?? null;   // the master of a whole build belongs to this text (S.build.master)
  buildAbortController.buildId = buildId;
  S.build = {
    running: true, clockAt: S.build.clockAt, clockPath: S.build.clockPath, intent: intent || '', startedAt: performance.now(), only: only || null,
    status: options.separate ? S.build.status || {} : only ? { ...S.build.status } : {}, takes: S.build.takes || {}, separate: !!options.separate,
    sig: S.build.sig, inputs: null, files: S.build.files, follows: S.build.follows, log: S.build.log,
    live: {}, queued: new Set(), completed: new Set(), master: S.build.master,
  };
  if (!options.separate) S.buildErrors = null;   // the red marks in the code belong to the last build: they go when the next one starts
  appendBuildLog(`${options.separate ? 'Live Preview build' : 'Build'} started${only ? ` (only ${only})` : ''}${range ? ` (bars ${range.firstBar} to ${range.firstBar + range.bars - 1})` : ''}.`);
  notify();
  let report = null;
  try {
    // the requests that prepare the build end at once when Cancel build is pressed, not when their answer arrives
    try {
      const request = api.get(`/api/doc/inputs?path=${encodeURIComponent(S.path)}`);
      const inputs = await abortable(request, buildAbortController.signal);
      S.build.inputs = inputs.hash;
      S.build.files = inputs.blocks || S.build.files;
      S.build.follows = inputs.followsMaster || S.build.follows;
    } catch { /* the build itself checks inputs */ }
    buildAbortController.signal.throwIfAborted();
    if (!only && !range && !options.keepPlaying) {
      stop();
      if (S.aiPlaying) (await import('./ai.js')).stopPreview();
    }
    // a full build says first how big and how long it will be (a guess that learns); a big one asks before it starts
    if (!only && !range && intent !== 'preview') {
      try {
        const e = await abortable(api.get(`/api/build/estimate?path=${encodeURIComponent(S.path)}`), buildAbortController.signal);
        if (e.ok && e.blocks > 0) {
          appendBuildLog(`Estimate: ${e.text}`);
          S.build.estimate = { blocks: e.blocks, seconds: e.seconds, startedAt: performance.now(), rendered: 0, nextReport: 0.25 };
          if (e.bytes > 2 * 1024 ** 3) {
            const { ask } = await import('./ui.js');
            const gb = (e.bytes / 1024 ** 3).toFixed(1);
            const choice = await ask('A big build', `This build needs about ${gb} GB (free: ${(e.freeBytes / 1024 ** 3).toFixed(1)} GB) and takes ${e.seconds < 90 ? 'about ' + Math.round(e.seconds) + ' s' : 'about ' + Math.round(e.seconds / 60) + ' min'}. ${e.basis === 'learned' ? 'This estimate rests on ' + e.builds + ' earlier build(s).' : 'This is a first guess; it gets better with every build.'}`, [{ label: 'Build', value: 'build', primary: true }, { label: 'Not now', value: 'no' }]);
            if (choice !== 'build') { S.build.running = false; S.build.estimate = null; appendBuildLog('Build cancelled before it started.'); notify(); return null; }
          }
        }
      } catch { /* the estimate is a help; the build itself checks the disk */ }
    }
    const body = { path: S.path, buildId };
    if (only) body.only = only;
    if (range) body.range = range;
    if (range && options.preRoll) body.preRoll = options.preRoll;   // a fast draft of the range (listen-segments.mjs rangeBuild)
    if (intent) body.intent = intent;
    if (forceRender === true) body.forceRender = true;
    if (options.separate) body.listen = true;   // the server leaves the song clock, the preview-build flag and the build statistics alone (plan/live-preview 6.2)
    buildAbortController.signal.throwIfAborted();
    report = await api.post('/api/build', body, buildAbortController.signal);
    // the clock the build read: what the roll and the preview show must be made with the same one (a Live Preview build keeps the clock of the normal build)
    if (report.clockAt && !options.separate) { S.build.clockAt = report.clockAt; S.build.clockPath = S.path; }
    appendBuildLog(`Build done: ${report.hits ?? report.Hits} cached, ${report.misses ?? report.Misses} rendered.`);
    if (report.timings) appendBuildLog(report.timings);   // where the time went, also for a build that only read the cache (issue 291)
    if (report.builtWithErrors) {
      const left = (report.skippedBlocks || []).map((b) => `${b.block ?? b.Block} (${b.code ?? b.Code}, line ${b.line ?? b.Line})`).join(', ');
      appendBuildLog(`ATTENTION: built WITH ERRORS. Left out of this build: ${left}. Fix the red blocks and build again.`);
      toast(`Built with errors: ${left} left out. Fix the red blocks.`);
    }
    for (const b of report.blocks || []) {
      const st = b.status ?? b.Status;
      if (st === 'failed' || st === 'skipped') appendBuildLog(`${b.block ?? b.Block}: ${st}: ${b.message ?? b.Message ?? ''}`);
    }
    if (!options.separate) {   // a Live Preview build keeps its takes in its report: the players and the transport keep the takes of the normal build
      for (const b of report.blocks || []) {
        const name = b.block ?? b.Block;
        S.build.status[name] = { status: b.status ?? b.Status, message: b.message ?? b.Message, at: Date.now() };
        const take = b.takeId ?? b.TakeId;
        if (take) S.build.takes[name] = take;
      }
      aliasComponentTakes();
      // what the master take is made of: a whole song or a range, from which text, at which quality (the Live Preview cuts bars out of a whole, current render only)
      if (!only) S.build.master = { range: range || null, text: textAtStart, intent: intent || "bake" };
      S.buildErrors = { path: S.path, items: collectBuildErrors(report, S.doc, (S.doc?.text ?? '').split('\n')) };
    }
    const summary = buildSummary(report, false, 0);
    if (summary) { appendBuildLog(summary); if (!options.separate) toast(summary); }
  } catch (e) {
    if (e.name === 'AbortError') { const kept = Object.keys(S.build.takes || {}).length; appendBuildLog(buildSummary(null, true, kept)); toast(buildSummary(null, true, kept)); }
    else { S.build.error = e.message; appendBuildLog(`Build failed: ${e.message}`); fail(e); }   // error: a failed build, told apart from a cancelled one (Live Preview)
  }
  buildAbortController = null;
  S.build.running = false;
  S.build.live = {};
  notify();
  return report;
}

/** The instant the clock of the song is read at in the browser: the one of the last build of this song, else the one of the document, so the roll and the preview show the notes the build made. */
export function songClock() {
  const iso = (S.build.clockAt && S.build.clockPath === S.path ? S.build.clockAt : null) || S.doc?.clockAt;
  const at = iso ? new Date(iso) : null;
  return at && !Number.isNaN(at.getTime()) ? at : null;
}

/** Whether a block has something that reads the clock and can be baked (a build has to exist: its clock is what is baked). */
export function blockReadsClock(id, doc = S.doc) {
  return Object.keys(S.build.status || {}).length > 0 && (doc?.stabilityNotes || []).some((line) => line.startsWith(id + ': ') || line.startsWith(id + '.'));
}

/** After a build the person liked: bakes the values the clock gave in that build into the source (the whole song, or one block): in this song, or in a NEW song so the open one stays dynamic as a seed. */
export async function bakeDynamicHelpers(block) {
  if (!block && !S.doc?.bakeableClock) { toast('There is nothing that reads the clock and can be baked.'); return false; }
  const { ask, el } = await import('./ui.js');
  const scope = block ? `the block ${block}` : 'this song';
  const base = S.path.replace(/^.*\//, '').replace(/\.amplet$/, '');
  const input = el('input', { value: base + '-baked', 'aria-label': 'Name of the new song', style: 'width:100%;box-sizing:border-box' });
  const note = el('p', { className: 'note', textContent: 'Name for a new song (letters, digits, - and _):' });
  const choice = await ask('Bake clock values', `Writes the clock values the last build of ${scope} used into the source, so it stops following the clock.\n\nIn this song: Undo takes it back. In a new song: this song stays as it is (still dynamic), so it can be the seed of several baked songs.`, [
    { label: 'In this song', value: 'here', primary: true },
    { label: 'In a new song', value: 'new' },
    { label: 'Cancel', value: undefined },
  ], [note, input]);
  if (!choice) return false;
  if (choice === 'new') {
    try {
      const made = await api.post('/api/doc/bake-clock-as', { path: S.path, name: input.value.trim(), ...(block ? { block } : {}) });
      toast(`Baked into ${made.path}. ${made.summary || ''}`.trim());
      document.dispatchEvent(new CustomEvent('ample:open', { detail: made.path }));
      return true;
    } catch (e) { fail(e); return false; }
  }
  const before = (S.doc?.text.match(/\bbake\b/g) || []).length;
  const ok = await edit([{ type: 'bakeDynamicHelpers', path: S.path, ...(block ? { block } : {}) }]);
  if (ok) {
    const places = Math.max(0, (S.doc?.text.match(/\bbake\b/g) || []).length - before);
    appendBuildLog(`Baked the clock values of the last build (${places} place${places === 1 ? '' : 's'}).`);
    toast(`Baked ${places} place${places === 1 ? '' : 's'} with the values of the last build.${S.doc?.stability === 'dynamic' ? ' Something still reads the clock (see the status line).' : ''} Undo takes it back.`);
  }
  return ok;
}

export function stopBuild() {
  if (buildAbortController?.buildId) stoppedBuilds.add(buildAbortController.buildId);
  buildAbortController?.abort();
}

/* ---------- history and peek ---------- */
export async function loadHistory() {
  const graph = await api.get('/api/history/graph');
  if (S.history && JSON.stringify(S.history) === JSON.stringify(graph)) return;   // the same history: nothing to redraw (the players of the blocks would blink)
  S.history = graph;
  notify();
  tellCutOff(graph.cutOff);
}

const cutOffSaid = new Set();

/** A merge or a promote that an earlier run stopped in the middle of is said once, at the first history after the open, until the person says it was seen. */
async function tellCutOff(list) {
  for (const cut of cutOffToSay(list, cutOffSaid)) {
    const on = new Date(cut.at).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });
    const buttons = [{ label: 'Later', value: 'later' }, { label: 'Show History', value: 'history' }, { label: 'I have seen this', value: 'seen', primary: true }];
    const answer = await ask(`A ${cut.kind} was cut off`, cutOffSentence(cut, on), buttons);
    if (answer === 'history') document.querySelector('#btabs button[data-t="hist"]')?.click();
    if (answer !== 'seen') continue;   // it is said again at the next open
    try { await api.post('/api/health/recover', { seq: cut.seq, action: 'accept' }); } catch (e) { if (!cutOffAlreadySeen(e)) toast(e.message); }
    await loadHistory().catch(() => {});
  }
}

/** Looks at another state: the song of that state is parsed and shown read-only; nothing on the server changes. */
function peekReturnState() {
  return { doc: S.doc, sel: S.sel, selSet: new Set(S.selSet), selLink: S.selLink, selRev: S.selRev, groups: { ...S.groups }, pins: new Set(S.pins), stack: [...S.stack], moduleStack: [...S.moduleStack], modulePath: S.modulePath, moduleDoc: S.moduleDoc, moduleFlat: S.moduleFlat, songDiagnostics: S.songDiagnostics, projectLog: [...S.projectLog], build: { ...S.build, status: { ...S.build.status }, takes: { ...S.build.takes }, log: [...S.build.log], queued: S.build.queued ? new Set(S.build.queued) : undefined, completed: S.build.completed ? new Set(S.build.completed) : undefined, live: S.build.live ? { ...S.build.live } : undefined } };
}

export async function enterPeek(ref) {
  const files = await api.get(`/api/history/peek?ref=${encodeURIComponent(ref)}`);
  // the song that is open, or, when the revision has other songs, one of those (issue 145)
  const songs = peekSongs(files, S.path);
  let path = songs[0];
  if (!path) { toast('That state has no song.'); return false; }
  if (path !== S.path && songs.length > 1) {
    const { ask, el } = await import('./ui.js');
    const pick = el('select', { 'aria-label': 'Song' }, songs.map((song) => el('option', { value: song, textContent: song })));
    const buttons = [{ label: 'Cancel', value: false }, { label: 'Look at it', value: true, primary: true }];
    if (!(await ask('Look only', `${S.path} is not in that state. Which of its songs do you want to look at?`, buttons, [pick]))) return false;
    path = pick.value;
  }
  const text = files[path];
  const doc = await api.post('/api/doc/parse', { text, path, ref });   // the server reads the files of that state for the song, not the ones of today (issue 150)
  S.peek = { ref, returnState: S.peek?.returnState || peekReturnState() };
  S.doc = doc;
  setBarBeats(doc.project?.beatsPerBar, ClipBars.of(doc.project).even);
  S.selSet.clear();
  S.sel = null;
  notify();
  return true;
}

/** Looks at the song of an AI proposal in the real views, read-only: the proposed text is parsed and shown, nothing on the server changes and nothing is saved. */
export async function enterAiPeek(taskId, path) {
  const { text } = await api.get(`/api/ai/tasks/${taskId}/text?path=${encodeURIComponent(path)}`);
  const doc = await api.post('/api/doc/parse', { text, path });
  S.peek = { ref: 'AI proposal', ai: taskId, targetPath: path, audio: new Set(), returnState: S.peek?.returnState || peekReturnState() };
  S.build = { ...S.build, running: false, only: null, status: {}, takes: {}, log: S.build.log || [] };   // what is shown as built belongs to the real project, not to the proposal
  S.doc = doc;
  S.selSet.clear();
  S.sel = null;
  await applyAiBuild(await api.get(`/api/ai/tasks/${taskId}`).catch(() => null));
  notify();
  return true;
}

/** Shows what the build check of a proposal found per block (built, failed, with audio to play) on the blocks of the read-only preview. */
export async function applyAiBuild(task) {
  if (!S.peek?.ai || !task?.build) return;
  S.peek.audio = new Set((task.build.blocks || []).filter((b) => b.audio).map((b) => b.block));
  for (const b of task.build.blocks || []) {
    const detail = task.build.details?.find((item) => item.block === b.block);
    S.build.status[b.block] = { status: b.status, message: detail?.message };
    if (['failed', 'skipped'].includes(b.status) && S.peek.buildLogVersion !== task.build.version) appendBuildLog(`${b.block}: ${b.status}: ${detail?.message || task.build.message || ''}`);
  }
  S.peek.buildLogVersion = task.build.version;
  notify();
}

export async function leavePeek() {
  editPeekGeneration++;
  if (!S.peek) return;
  const previous = S.peek.returnState;
  S.peek = null;
  if (previous) { Object.assign(S, previous); }
  else await reloadDoc();
  S.editPeek = null;
  notify();
}

/** Switches the working files to a line; unsaved work in the session is saved or dropped first, on the user's say. */
export async function goLine(line) {
  S.peek = null;
  await api.post('/api/history/go', { line });
  documentHistory.clear();
  activateHistory(true);
  await Promise.all([reloadDoc(), loadHistory()]);
}

export function onBuildProgress(e) {
  if (stale(e)) return;
  const block = e.block ?? e.Block;
  // a Live Preview build (this page's or another page's) does not change the state of the normal build
  const ownSeparate = S.build.separate && e.buildId && e.buildId === buildAbortController?.buildId;
  if (!e.listen && !ownSeparate) S.build.status[block] = { status: e.status ?? e.Status };
  S.build.queued?.add(block);
  S.build.completed?.add(block);
  if (S.build.live) delete S.build.live[block];
  appendBuildLog(`${block}: ${e.status ?? e.Status}`);
  const est = S.build.estimate;
  if (est && (e.status ?? e.Status) === 'rendered') {
    est.rendered += 1;
    const share = est.rendered / Math.max(1, est.blocks);
    if (share >= est.nextReport && share < 1) {
      est.nextReport = Math.min(1, share + 0.25);
      const elapsed = (performance.now() - est.startedAt) / 1000;
      const left = (elapsed / share) * (1 - share);
      appendBuildLog(`About ${Math.round(share * 100)}% of expected renders done; about ${left < 90 ? Math.max(1, Math.round(left)) + ' s' : Math.round(left / 60) + ' min'} to go.`);
    }
  }
  notifySoon();
}

export function select(id, additive = false) {
  if (additive) {
    if (S.selSet.has(id)) S.selSet.delete(id); else S.selSet.add(id);
    S.sel = S.selSet.has(id) ? id : ([...S.selSet].pop() || null);
  } else {
    S.selSet = new Set(id ? [id] : []);
    S.sel = id;
  }
  S.selLink = null;
}

// a theme change draws again: what is drawn on a canvas reads its colours while it draws
document.addEventListener('ample:theme', () => { notify(); dispatchEvent(new Event('resize')); });
