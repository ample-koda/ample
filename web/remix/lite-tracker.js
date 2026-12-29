// The tracker editor in Remix: the same editor as in the Studio (web/app/tracker), over the files that this browser keeps. It covers the page while it is open. The text of a
// song or a tracker file stays the text of the editor of the page, so Undo there knows its changes too. @ample:lite-tracker
import { loadedOf } from '../lib/tracker-host/reader.mjs';
import { trackerImport } from '../lib/tracker/index.mjs';
import { folderOf, safeStem, samplesOf } from '../lib/tracker-host/paths.mjs';
import { songAround } from '../lib/tracker-host/import-model.mjs';
import { TrackerReading } from '../lib/tracker-host/reading.mjs';
import { documentOfBlock, documentOfFile, documentOfModule } from '../lib/tracker-host/tracker-document.mjs';
import { barBeats, setBarBeatsFromText } from '../lib/meter.mjs';
import { helpersOfText } from '../app/song-helpers.js';
import { ask, pick } from '../app/tracker/dialogs.js';
import { el } from '../app/tracker/dom.js';
import { askImport, readModule } from '../app/tracker/import.js';
import { TrackerView } from '../app/tracker/view.js';
import { isModule, isSong, isText } from './lite-paths.mjs';
import { tempoOf } from './lite-roll-source.mjs';
import { findTrackers } from './lite-tracker-blocks.mjs';

let open = null, shared = null;
const nameOf = (path) => path.slice(path.lastIndexOf('/') + 1);
const stemOf = (path) => nameOf(path).replace(/\.[^.]+$/, '');

/** The files of the project, as the editor reads and writes them. page: see openTheTracker in lite.js. */
function filesOf(page) {
  const { store, projectId } = page;
  const has = async (path) => (await store.listFiles(projectId)).some((f) => f.path.toLowerCase() === path.toLowerCase());
  const bytes = async (path) => {
    if (!(await has(path))) return null;
    const file = await store.readFile(projectId, path);
    return file.kind === 'text' ? new TextEncoder().encode(file.text) : new Uint8Array(await file.blob.arrayBuffer());
  };
  const freePath = async (wanted) => {
    const dot = wanted.lastIndexOf('.'), stem = wanted.slice(0, dot), end = wanted.slice(dot);
    for (let i = 1; i < 100; i++) { const path = i === 1 ? wanted : `${stem}-${i}${end}`; if (!(await has(path))) return path; }
    throw new Error(`There are too many files that are called ${wanted}.`);
  };
  const writeNewFiles = async (files) => {
    for (const { path, bytes: data } of files) {
      if (await has(path)) throw new Error(`"${path}" is there already.`);
      await store.writeFile(projectId, path, isText(path) ? { text: new TextDecoder().decode(data) } : { blob: new Blob([data], { type: 'audio/wav' }) });
    }
    if (files.length > 0) await page.changed();
  };
  return { bytes, freePath, writeNewFiles };
}

/** What a fill line may use of a song. A tracker file that is open alone has no song: 120 BPM, no helpers. */
const songOf = (text) => () => {
  const song = text();
  setBarBeatsFromText(song);
  return { helpers: helpersOfText(song), tempo: tempoOf(song), beatsPerBar: barBeats(), master: BigInt(/^[ \t]*(?:seed|master-seed)\s+(\d+)/m.exec(song)?.[1] ?? '0'), clock: null };
};

/** Writes a module as a text with its samples next to it; gives the path of the text. */
async function writeText(files, module, from) {
  const text = await files.freePath(`trackers/${safeStem(stemOf(from))}.ampletracker`), made = trackerImport.toText(module, stemOf(text));
  await files.writeNewFiles([...made.files.map((f) => ({ path: `trackers/${f.path}`, bytes: f.bytes })), { path: text, bytes: new TextEncoder().encode(made.text) }]);
  return text;
}

/**
 * Asks what is done with a module that came into the project. This page has only the text of a song, so a module gets a new song of its own; tracks are made in the Studio.
 */
export async function importLiteModule(page, path) {
  const files = filesOf(page), bytes = await files.bytes(path);
  if (!bytes) throw new Error(`${path} is not in this project.`);
  const { module, facts } = await readModule(bytes, nameOf(path)), choice = await askImport(nameOf(path), facts, { modes: ['original', 'edit', 'inspect'], onlyNew: true, extras: false });
  if (!choice) { page.toast(`${path} is in the project; nothing else was done with it.`); return; }
  if (choice.mode === 'inspect') {
    await page.openFile(path);
    await openLiteTracker(page);
    return;
  }
  const file = choice.mode === 'edit' ? await writeText(files, module, path) : path, song = await files.freePath(`${safeStem(stemOf(path))}.amplet`);
  const text = songAround({ title: safeStem(stemOf(path)), file, subsong: choice.subsong, facts });
  await files.writeNewFiles([{ path: song, bytes: new TextEncoder().encode(text) }]);
  await page.openFile(song);
  page.toast(`Made ${song}, which plays ${file}.`);
}

function hostOf(page, block) {
  const files = filesOf(page), path = page.path(), song = isSong(path), reading = new TrackerReading(files.bytes), listeners = new Set(), before = [], after = [];
  const fillSong = songOf(() => (song ? page.text() : '')), tell = () => listeners.forEach((f) => f());
  const put = (text) => { page.put(text); tell(); };
  const clock = (rate) => {
    const { tempo, beatsPerBar } = fillSong(), tempoMilli = Math.round(tempo * 1000);
    return { rate, samplesPerBar: Math.floor(beatsPerBar * 60 * rate * 1000 / tempoMilli), beatsPerBar, tempoMilli };
  };
  const now = () => (block ? findTrackers(page.text()).find((b) => b.name === block) ?? null : null);
  const shell = {
    reading, song: fillSong, sampleFile: files.bytes, freePath: files.freePath, writeNewFiles: files.writeNewFiles, name: block ?? nameOf(path), path, folder: folderOf(path),
    sampleFolder: samplesOf(path).replace(/-samples$/, ''),
    state: async (loaded, rate) => {
      const found = now();
      return { loaded, clock: clock(rate), block: found ? { params: found.params, written: found.params, sections: found.sections, notes: false, parts: found.parts } : null };
    },
    onChange: (f) => { listeners.add(f); return () => listeners.delete(f); },
    undo: () => { if (before.length > 0) { after.push(page.text()); put(before.pop()); } },
    redo: () => { if (after.length > 0) { before.push(page.text()); put(after.pop()); } },
    save: async () => (await page.flush())?.ok !== false,
    showSource: (line) => { closeLiteTracker().then(() => page.goto(line + 1)); },
    readOther: async (other) => {
      const data = await files.bytes(other);
      if (!data) return null;
      const load = isModule(other) ? await reading.moduleFile(data, other) : await reading.text(new TextDecoder().decode(data), { folder: folderOf(other), samples: samplesOf(other), song: fillSong });
      if (!load.module) throw new Error(load.message);
      return load.module;
    },
    close: () => reading.close(),
  };
  const writes = {
    readOnly: () => false, text: () => page.text(),
    apply: async (next, added) => { await files.writeNewFiles(added); before.push(page.text()); if (before.length > 200) before.shift(); after.length = 0; put(next); return true; },
  };
  const makeText = (module, from) => writeText(files, module, from);
  const ofModule = (file, editable) => ({
    ...shell, kind: 'module', name: nameOf(file), path: file, folder: folderOf(file), sampleFolder: samplesOf(file), readOnly: () => true, text: () => '', apply: async () => false,
      makeEditable: editable,
    showSource: null,
    read: async (_, signal) => {
      const data = await files.bytes(file);
      if (!data) throw new Error(`${file} is not in this project.`);
      return documentOfModule(file, await reading.moduleFile(data, file, signal));
    },
  });
  if (isModule(path)) return ofModule(path, async (module) => { const text = await makeText(module, path); await page.openFile(text); return text; });
  if (!song) {
    return { ...shell, ...writes, kind: 'file', read: async (text, signal) => documentOfFile(text, path,
      await reading.text(text, { folder: folderOf(path), samples: samplesOf(path), song: fillSong, signal })) };
  }
  const found = now(), file = found.params.file ?? '';
  if (!found.source && isModule(file)) {
    return ofModule(file, async (module) => {
      const text = await makeText(module, file), line = findTrackers(page.text()).find((b) => b.name === block)?.lines.file;
      if (!line) throw new Error(`The block ${block} names no file any more.`);
      before.push(page.text());
      put(`${page.text().slice(0, line.from)}${JSON.stringify(text)}${page.text().slice(line.to)}`);
      return block;
    });
  }
  return {
    ...shell, ...writes, kind: 'block', folder: '', sampleFolder: `trackers/${safeStem(block)}`,
    read: async (text, signal) => {
      const at = findTrackers(text).find((b) => b.name === block);
      if (!at) return null;
      const asked = documentOfBlock(text, at.line, () => ({ module: null, message: '' }));
      if (!asked) return null;
      const load = await reading.text(asked.text, { folder: '', samples: at.params.samples || `${block}-samples`, song: fillSong, signal });
      return documentOfBlock(text, at.line, () => load);
    },
  };
}

/** Asks for a file of the project, or takes one of this device into it. */
async function pickFile(page, accept, title) {
  const upload = el('input', { type: 'file', accept: accept.join(','), 'aria-label': 'A file of this device' }), list = el('select', { size: 10, 'aria-label': title });
  const fits = (path) => accept.some((end) => path.toLowerCase().endsWith(end));
  list.append(...(await page.store.listFiles(page.projectId)).map((f) => f.path).filter(fits).map((path) => el('option', { value: path, textContent: path })));
  if (list.options.length > 0) list.selectedIndex = 0;
  const answer = await ask(title, 'A file of this project, or one of this device: it is copied into the project.',
    [{ label: 'Use it', value: true, primary: true }, { label: 'Cancel', value: false }], [list, upload]);
  if (!answer) return null;
  const [local] = upload.files;
  if (!local) return list.value || null;
  if (!fits(local.name)) throw new Error(`Choose a file of one of these kinds: ${accept.join(', ')}.`);
  if (!/\.(wav|flac|mod|s3m|xm|it|mptm|ampletracker)$/i.test(local.name)) return { name: local.name, bytes: new Uint8Array(await local.arrayBuffer()) };
  const files = filesOf(page), end = /\.[^.]+$/.exec(local.name)[0].toLowerCase(),
    path = await files.freePath(`${/^\.(wav|flac)$/.test(end) ? 'samples' : 'trackers'}/${safeStem(stemOf(local.name))}${end}`);
  await files.writeNewFiles([{ path, bytes: new Uint8Array(await local.arrayBuffer()) }]);
  return path;
}

const audio = async () => { shared ??= new AudioContext(); if (shared.state !== 'running') await shared.resume(); return shared; };

/** Opens the editor on the file of the page, or on a tracker block of its song. */
export async function openLiteTracker(page) {
  await closeLiteTracker();
  let block = null;
  if (isSong(page.path())) {
    const blocks = findTrackers(page.text());
    if (blocks.length === 0) { page.toast('This song has no tracker block.'); return null; }
    block = await pick('Which tracker?', blocks.map((b) => b.name));
    if (!block) return null;
    const found = blocks.find((b) => b.name === block), file = found.source ? '' : found.params.file ?? '';
    if (/\.ampletracker$/i.test(file)) { await page.openFile(file); block = null; }
  }
  const host = hostOf(page, block), root = el('div', { id: 'lite-tracker', className: 'lite-tracker', role: 'dialog', 'aria-label': `Tracker: ${host.name}` });
  const view = new TrackerView(host, {
    context: audio, starting: () => page.quiet(), reopen: () => openLiteTracker(page).catch((error) => page.toast(error.message, 'error')),
    file: async ({ accept, title }) => {
      const got = await pickFile(page, accept, title);
      return got === null || typeof got === 'string' ? got : view.takeBytes(got.name, got.bytes);
    },
    openExport: (v) => import('../app/tracker/export.js').then((m) => m.openTrackerExport(v)),
  });
  root.append(el('div', { className: 'tkbar lite-tracker-bar' }, [
    el('b', { textContent: host.name }), el('button', { type: 'button', className: 'tktool', id: 'lite-tracker-close', textContent: 'Close',
      title: 'Back to the text; everything is kept', onclick: () => closeLiteTracker() }),
  ]), view.element);
  // what lies under the editor takes no keys and no clicks while it is open; the windows of the editor itself are added later and stay usable
  const covered = [...document.body.children].filter((e) => !e.inert);
  for (const e of covered) e.inert = true;
  document.body.append(root);
  open = { view, root, covered, back: document.activeElement };
  await view.open();
  return view;
}

/** Closes the editor and writes what is on its way. */
export async function closeLiteTracker() {
  const was = open;
  open = null;
  if (!was) return;
  await was.view.close();
  was.root.remove();
  for (const e of was.covered) e.inert = false;
  document.getElementById('lite-tracker-open')?.focus();
}
