// The tracker editor in the Studio: it fills the workspace, as the sequencer does. It opens for a tracker block, a tracker file, or a module file that is only looked at.
// The editor itself is in tracker/view.js; here is what belongs to this page: its menus, file picker, player, tabs and songs. @ample:tracker
import { api, getToken } from './api.js';
import { flat, flushEditor, readOnly, S, subscribe } from './store.js';
import { $, ask, el, showMenu, toast } from './ui.js';
import { keysBelongTo } from './keymap.js';
import { homeView, registerView, setView, V } from './views.js';
import { MODULE_EXTENSIONS, TRACKER_EXTENSIONS } from '../lib/file-types.mjs';

/** What is open: { view, what, mark, song }. */
let open = null, asked = 0;

const word = (v) => String(v ?? '').trim().replace(/^"(.*)"$/s, '$1');
const extensionOf = (path) => (/\.[^./]+$/.exec(path)?.[0] ?? '').toLowerCase();
export const isTrackerPath = (path) => [...TRACKER_EXTENSIONS, ...MODULE_EXTENSIONS].includes(extensionOf(path));
const nodeOf = (id) => flat().nodes.find((n) => n.id === id && n.tpl === 'tracker');

// what decides which module a block shows: when it is another one, the editor opens again
function markOf(id, source) {
  const node = nodeOf(id);
  return node ? JSON.stringify([word(node.params.file), source(node.title).trim() !== '']) : null;
}

/** The editor that is open: its block or path, or null. */
export const trackerInfo = () => (open ? { what: open.what, view: open.view, shown: V.mode === 'trk' } : null);

// F8 stops the module and not the search of the library, as long as the grid has the focus
keysBelongTo((event) => Boolean(open?.view.grid.owns(event)));

/** A sound of an installed pack: { name, bytes }, or null. */
async function packSound() {
  const { files } = await api.get('/api/packs/files');
  if (files.length === 0) { toast('No audio pack is installed. Install one with: ample packs install <pack>.'); return null; }
  const search = el('input', { type: 'search', 'aria-label': 'Search the packs', placeholder: 'Search' }), list = el('select', { size: 12, 'aria-label': 'Sound of a pack' });
  const show = () => {
    const words = search.value.toLowerCase().split(/\s+/).filter(Boolean), fits = files.filter((f) => words.every((w) => f.toLowerCase().includes(w)));
    list.replaceChildren(...fits.map((value) => el('option', { value, textContent: value.slice('pack:'.length) })));
    list.selectedIndex = fits.length > 0 ? 0 : -1;
  };
  search.oninput = show;
  show();
  if (!(await ask('A sound of a pack', 'It is copied next to the module, so the song goes on without the pack.',
    [{ label: 'Use it', value: true, primary: true }, { label: 'Cancel', value: false }], [search, list])) || !list.value) return null;
  const at = list.value.lastIndexOf('/'), name = list.value.slice(at + 1), query = new URLSearchParams({ folder: list.value.slice(0, at), name });
  const answer = await fetch(`/api/sampleset/file?${query}`, { headers: { 'X-Ample-Token': getToken() } });
  if (!answer.ok) throw new Error(`${name} could not be read from the pack.`);
  return { name: `${name.replace(/\.wav$/i, '')}.wav`, bytes: new Uint8Array(await answer.arrayBuffer()) };
}

/** What the editor needs of this page. */
async function page() {
  const [{ openProjectFilePicker }, { liveAudioContext }, { playbackOutput }, player, { setMidiFront }] = await Promise.all([
    import('./filepicker.js'), import('./live-play.js'), import('./playback-volume.js'), import('./player.js'), import('./midi-hub.js'),
  ]);
  // the notes of the keyboard, and its program changes as 'program' with the program as the pitch, while wants() says that the pattern has the keyboard
  const onMidi = (hear, wants) => setMidiFront({ hear, wants });
  return {
    menu: (x, y, items) => showMenu(x, y, items, { plan: 'plain' }), output: playbackOutput, onMidi, pack: packSound,
    file: async ({ accept }) => (await openProjectFilePicker('', accept, 'file')) || null,
    record: (use) => import('./recorder.js').then((m) => m.openRecorder({ title: 'Record a sample', useLabel: 'Use as sample', onUse: use })),
    context: async () => { const context = liveAudioContext(); if (context.state !== 'running') await context.resume(); return context; },
    starting: () => player.stop(), sounding: () => player.notifyPlayer(),
    playInSong: () => { open?.view.transport.stop(); $('#btn-preview').click(); },
    exportSound,
    openExport: (view) => import('./tracker/export.js').then((m) => m.openTrackerExport(view)),
    plugins: () => { setView('blocks'); $('#plugins').scrollIntoView({ block: 'nearest' }); },
    reopen: (what) => openTracker(what),
    song: () => S.path, koda: (about, question, changes) => import('./koda.js').then((m) => m.askAbout(about, question, changes)).catch((error) => toast(error.message)),
  };
}

/** The sound of the module, made by the server: { blob, name, warnings }. The editor has saved what it holds before this. */
async function exportSound(view, { name, format, stems, wholeBars, floats }, signal) {
  const { host } = view, text = host.kind === 'block', path = text ? null : host.path;
  await view.controller.idle;
  if (text) await flushEditor();
  const what = host.block ? { song: open.song, block: host.block } : { path }, body = JSON.stringify({ ...what, format, stems, wholeBars, bits16: !floats });
  const answer = await fetch('/api/tracker/export/sound', { method: 'POST', signal, body, headers: { 'Content-Type': 'application/json', 'X-Ample-Token': getToken() } });
  if (!answer.ok) throw new Error((await answer.json().catch(() => null))?.detail ?? 'The sound could not be made.');
  const said = answer.headers.get('X-Ample-Warnings');
  return { blob: await answer.blob(), name: `${name}.${stems === 'none' ? format : 'zip'}`, warnings: said ? JSON.parse(decodeURIComponent(said)) : [] };
}

async function hostOf(what, bytes) {
  const { blockHost, fileHost, makeText, moduleHost } = await import('./tracker/hosts.js'), say = (text) => (open?.view ? open.view.say(text) : toast(text));
  if (!isTrackerPath(what)) return blockHost(what, say);
  if (TRACKER_EXTENSIONS.includes(extensionOf(what))) return fileHost(what, say);
  const name = what.slice(what.lastIndexOf('/') + 1).replace(/\.[^.]+$/, '');
  if (bytes) return moduleHost(what, null, null, bytes);   // a file from outside the project: only a look
  return moduleHost(what, readOnly() ? null : async (module) => {
    const path = await makeText(module, name);
    toast(`Made ${path}. The original file stays as it is.`);
    return path;
  });
}

/**
 * Opens the editor for a block of the song (its id) or for a file of the project. place ({ pattern, row, channel } or { line }) is where it goes to.
 * bytes: a module from outside the project that is only looked at; what is then its name. Returns the view, or null when it did not open.
 */
export async function openTracker(what, place = null, bytes = null) {
  const mine = ++asked;
  if (!bytes && !open?.look && open?.what === what && open.mark === (await markNow(what))) {
    if (mine !== asked) return null;
    setView('trk');
    if (place) open.view.goTo(place); else open.view.focus();
    return open.view;
  }
  if (!(await closeTracker(false)) || mine !== asked) return null;
  let view = null;
  try {
    const [{ TrackerView }, host, around, mark] = await Promise.all([import('./tracker/view.js'), hostOf(what, bytes), page(), markNow(what)]);
    if (mine !== asked) { await host.close(); return null; }
    view = new TrackerView(host, around);
    open = { view, what, mark, song: S.path, look: bytes !== null };
  } catch (error) { toast(error.message); return null; }
  setView('trk');
  const ok = await view.open(place);
  if (open?.view !== view) return null;
  if (!ok && view.controller.problem) view.say(view.controller.problem);
  return view;
}

/** Opens the editor with its export window next to it: the losses can be looked at in the pattern. */
export async function exportTracker(what) {
  const view = await openTracker(what);
  if (view) (await import('./tracker/export.js')).openTrackerExport(view);
}

async function markNow(what) {
  if (isTrackerPath(what)) return what;
  const { sourceOfBlock } = await import('./tracker-source.js');
  return markOf(what, sourceOfBlock);
}

// whether the editor can close: what it holds is written, or the person lets it go. Until then it stays on the screen
async function canClose({ view }) {
  for (;;) {
    await view.controller.idle;
    if (await (view.host.leave?.() ?? true)) return true;
    const choice = await ask('The tracker text is not saved', `${view.host.path} could not be written. The changes since the last save are lost when the editor closes.`, [
      { label: 'Close without saving', value: 'close' }, { label: 'Try again', value: 'again' }, { label: 'Stay here', value: 'stay', primary: true }]);
    if (choice === 'close') { view.host.letGo(); return true; }
    if (choice !== 'again') return false;
  }
}

/** Closes the editor; what is not written yet is written first. False when it stays open, because that did not work. */
export async function closeTracker(back = true) {
  const was = open;
  if (was) {
    was.closing ??= canClose(was).finally(() => { was.closing = null; });   // who closes it twice is asked once
    if (!(await was.closing)) return false;
    if (open !== was) return true;
  }
  open = null;
  if (back && V.mode === 'trk') setView(homeView());
  if (was) await was.view.close();
  return true;
}

/** Another song opens: a block of the old one is closed, a file of the project may stay. False when it cannot be left. */
export async function closeTrackerForSongSwitch() {
  if (!open) return true;
  if (!isTrackerPath(open.what)) return closeTracker();
  if (!(await open.view.host.save?.() ?? true) && !(await ask('Switch song', 'The tracker text could not be saved.', [
    { label: 'Stay here', value: false, primary: true }, { label: 'Leave without saving', value: true }]))) return false;
  return true;
}

function render() {
  const root = $('#tk');
  if (!open) {
    root.replaceChildren(el('p', { className: 'note', textContent: 'No tracker is open.' }));
    return;
  }
  const { view } = open;
  if (root.contains(view.element)) { view.grid.layOut(); return; }   // it is there: putting it in again would take the focus out of it
  const back = el('button', { type: 'button', id: 'tk-back', textContent: '‹ Back to the blocks', onclick: () => setView('blocks') });
  const shut = el('button', { type: 'button', id: 'tk-close', textContent: 'Close', title: 'Closes the editor; everything is saved', onclick: () => closeTracker() });
  root.replaceChildren(el('div', { className: 'bmbar tkpagebar' }, [back, el('b', { textContent: view.host.title ?? view.host.name }), el('span', { className: 'sp' }), shut]), view.element);
  view.grid.layOut();
}

// the block that is open can go, or play another module; that shows after the edit that did it, never while the editor writes itself
async function follow() {
  if (!open || open.kept || isTrackerPath(open.what)) return;
  const was = open, leave = async () => { if (!(await closeTracker())) was.kept = true; };   // kept for a change that is not saved: not asked again at every edit
  if (S.path !== was.song) { await leave(); return; }
  if (graphIsWaiting()) return;
  const now = await markNow(was.what);
  if (open !== was || now === was.mark) return;
  if (now === null) { toast(`The block ${was.what} is not in the song any more.`); await leave(); return; }
  if (V.mode !== 'trk') { await leave(); return; }
  await openTracker(was.what);
  if (open === was) was.kept = true;
}

// a text with errors has no blocks for a moment
const graphIsWaiting = () => !S.doc || S.doc.graphBroken;

/** Starts the tracker workspace of the page. */
export function initTracker() {
  registerView('trk', render);
  subscribe(() => { if (open) follow().catch((error) => toast(error.message)); });
  document.addEventListener('ample:view', (e) => {
    if (e.detail === 'trk' || !open) return;
    open.view.transport.stop();
    open.view.host.save?.();
  });
  import('./player.js').then((m) => m.setExternalPlayer({ playing: () => open?.view.playing ?? false, take: () => null, stop: () => { if (open?.view.playing) open.view.transport.stop(); } }));
}
