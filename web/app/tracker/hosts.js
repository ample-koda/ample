// Where the module that the tracker editor shows comes from, and how a change gets back there: a block of the open song, a tracker file, or a module file that is only
// looked at. The twin of src/Ample.Serendipity/Tracker/TrackerHosts.cs. @ample:tracker-hosts
import { api, ApiError, getToken } from '../api.js';
import { applyText, edit, flat, readOnly, redo, S, subscribe, undo } from '../store.js';
import { fillSong, projectBytes, sourceOfBlock, trackerClock, trackerState } from '../tracker-source.js';
import { ask } from '../ui.js';
import { trackerImport } from '../../lib/tracker/index.mjs';
import { folderOf, safeStem, samplesOf } from '../../lib/tracker-host/paths.mjs';
import { TrackerReading } from '../../lib/tracker-host/reading.mjs';
import { documentOfBlock, documentOfFile, documentOfModule } from '../../lib/tracker-host/tracker-document.mjs';

const SAVE_AFTER = 400, TRY_AGAIN_AFTER = 2000, TRY_AGAIN_AT_MOST = 60_000;
const clean = (v) => String(v ?? '').trim().replace(/^"(.*)"$/s, '$1');
const stemOf = (path) => path.slice(path.lastIndexOf('/') + 1).replace(/\.[^.]+$/, '');

/** Whether a file is there. */
async function exists(path) {
  try { await api.get(`/api/project/hash?path=${encodeURIComponent(path)}`); return true; } catch (error) { if (error instanceof ApiError && error.status === 404) return false; throw error; }
}

/** A path for a new file that no file of the project has: name.wav, name-2.wav … */
export async function freePath(wanted) {
  const dot = wanted.lastIndexOf('.'), stem = wanted.slice(0, dot), end = wanted.slice(dot);
  for (let i = 1; i < 100; i++) { const path = i === 1 ? wanted : `${stem}-${i}${end}`; if (!(await exists(path))) return path; }
  throw new Error(`There are too many files that are called ${wanted}.`);
}

/** Puts new files in the project; one that is there already is never written over. */
export async function writeNewFiles(files) {
  for (const { path, bytes } of files) {
    const query = new URLSearchParams({ name: path.slice(path.lastIndexOf('/') + 1), dir: folderOf(path), onConflict: 'refuse' });
    await api.postBinary(`/api/project/upload?${query}`, bytes);
  }
}

/** Makes a text of a module, next to a folder with its samples: gives the path of the text. */
export async function makeText(module, name) {
  const stem = safeStem(name), path = await freePath(`trackers/${stem}.ampletracker`), folder = stemOf(path), made = trackerImport.toText(module, folder);
  await writeNewFiles(made.files.map((f) => ({ path: `trackers/${f.path}`, bytes: f.bytes })));
  await api.put('/api/file', { path, text: made.text });
  return path;
}

const isSong = (f) => /\.(?:amplet|ample)$/i.test(f.path) && !f.path.startsWith('.ample/');
/** The song around the tracker: its blocks can give sound, notes and instruments. `text` puts a new text of the open song in its place, as one step for Undo. */
const around = {
  song: () => S.path, text: () => S.doc?.text ?? '', put: async (text) => Boolean(await applyText(text)), canWrite: () => !readOnly(),
  songs: async () => { const files = await api.get('/api/project/files'), all = files.filter(isSong).map((f) => f.path);
    return [...all.filter((p) => p === S.path), ...all.filter((p) => p !== S.path)]; },
  // the version belongs to the open song; a change that was prepared from an older text is refused by the server
  call: (body, signal) => api.post('/api/tracker/song', body.song === S.path ? { ...body, baseVersion: S.doc?.version } : body, signal),
  bars: async (body, signal) => {
    const answer = await fetch('/api/tracker/song', { method: 'POST', signal, headers: { 'Content-Type': 'application/json', 'X-Ample-Token': getToken() },
      body: JSON.stringify({ ...body, action: 'bars' }) });
    if (!answer.ok) throw new ApiError({ title: 'The sound could not be made.', ...await answer.json().catch(() => ({})), status: answer.status });
    return new Uint8Array(await answer.arrayBuffer());
  },
};

const shared = (reading) => ({
  reading, song: fillSong, around,
  sampleFile: (path) => projectBytes(path),
  freePath, writeNewFiles,
  /** The module of another file of the project, a module file or a text, or null when it is not there. */
  readOther: async (path) => {
    if (/\.ampletracker$/i.test(path)) {
      const { text } = await api.get(`/api/file?path=${encodeURIComponent(path)}`), load = await reading.text(text, { folder: folderOf(path), samples: samplesOf(path), song: fillSong });
      if (!load.module) throw new Error(load.message);
      return load.module;
    }
    const bytes = await projectBytes(path);
    return bytes && (await reading.moduleFile(bytes, path)).module;
  },
});

/** The module inside a tracker file, for a block or alone: its text here, saved a moment after the last change. */
export async function fileHost(path, say, node = null) {
  const reading = new TrackerReading(projectBytes), listeners = new Set(), before = [], after = [];
  let { text, version } = await api.get(`/api/file?path=${encodeURIComponent(path)}`), timer = 0, saving = Promise.resolve(true), saved = text, conflict = null, closed = false, wait = 0;
  const tell = () => listeners.forEach((f) => f());
  const whichStays = async (theirs) => {
    const choice = await ask('The file was changed somewhere else', `${path} was written by another program or window while you were changing it here.`, [
      { label: 'Take theirs', value: 'theirs' }, { label: 'Keep mine', value: 'mine', primary: true },
    ]);
    if (choice !== 'theirs' && choice !== 'mine') return false;   // no answer: the next save asks again
    ({ version } = theirs);
    saved = theirs.text;
    if (choice === 'theirs') { before.push(text); after.length = 0; ({ text } = theirs); tell(); }
    return choice === 'mine';
  };
  // one question at a time; who comes while it is open waits for the same answer
  const settle = (theirs) => { conflict ??= whichStays(theirs).finally(() => { conflict = null; }).then((mine) => mine && save()); return conflict; };
  const save = () => {
    clearTimeout(timer);
    timer = 0;
    saving = saving.then(async () => {
      try {
        // a change that comes while this one is on its way is written after it, here: another save() would wait for the end of this one, and this one for it
        while (text !== saved) {
          const sent = text;
          ({ version } = await api.put('/api/file', { path, text: sent, baseVersion: version }));
          saved = sent;
        }
        if (wait > 0) say(`${path} is saved.`);
        wait = 0;
        return true;
      } catch (error) {
        let why = error;
        if (error instanceof ApiError && error.status === 409) {
          // nothing may leave this catch: a queue that ends in an error never saves again
          try { settle(await api.get(`/api/file?path=${encodeURIComponent(path)}`)).catch((e) => say(e.message)); return false; } catch (lost) { why = lost; }
        }
        if (!closed) {   // tried again by itself, later each time; said once and not at every try
          if (wait === 0) say(`${path} is not saved yet: ${why.message}. It is tried again by itself.`);
          wait = Math.min(wait * 2 || TRY_AGAIN_AFTER, TRY_AGAIN_AT_MOST);
          if (timer === 0) timer = setTimeout(save, wait);
        }
        return false;
      }
    });
    return saving;
  };
  const put = (next) => { text = next; clearTimeout(timer); timer = setTimeout(save, SAVE_AFTER); tell(); };
  const changed = async () => {   // another program wrote it: with nothing open here, that is simply the new text
    for (;;) {
      const queue = saving;
      await queue;
      if (conflict || closed) return;
      const had = version, now = await api.get(`/api/file?path=${encodeURIComponent(path)}`).catch(() => null);
      if (conflict || closed || !now) return;
      if (saving !== queue || version !== had) continue;   // a save went on meanwhile: this answer can be from before it
      if (now.version === version || now.text === text) { ({ version } = now); return; }
      reading.forget();
      if (text === saved) { ({ text, version } = now); saved = text; tell(); } else await settle(now);
      return;
    }
  };
  const online = () => { if (text !== saved && !conflict) save(); };
  // the page goes while a change is not in the file: the browser asks first, and meanwhile it is written
  const leaving = (event) => { if (text === saved) return; event.preventDefault(); if (!conflict) save(); };
  document.addEventListener('ample:files-changed', changed);
  window.addEventListener('online', online);
  window.addEventListener('beforeunload', leaving);
  return {
    ...shared(reading), kind: 'file', name: path.slice(path.lastIndexOf('/') + 1), path, folder: folderOf(path), sampleFolder: samplesOf(path).replace(/-samples$/, ''),
    readOnly: () => false, text: () => text,
    read: async (now, signal) => documentOfFile(now, path, await reading.text(now, { folder: folderOf(path), samples: samplesOf(path), song: fillSong, signal })),
    apply: async (next, files) => { await writeNewFiles(files); before.push(text); if (before.length > 200) before.shift(); after.length = 0; put(next); return true; },
    undo: () => { if (before.length > 0) { after.push(text); put(before.pop()); } else say('There is nothing to undo.'); },
    redo: () => { if (after.length > 0) { before.push(text); put(after.pop()); } else say('There is nothing to redo.'); },
    onChange: (f) => { listeners.add(f); return () => listeners.delete(f); },
    state: (loaded, rate) => (node ? trackerState(node(), node().params, { rate, bars: 0 }).then((s) => ({ ...s, loaded })) : Promise.resolve({ block: null, loaded, clock: trackerClock(rate) })),
    save,
    /** Writes what is left and waits for the answer to a conflict; false when there still is a change that is not in the file. */
    leave: async () => { await save(); while (conflict) await conflict; return text === saved; },
    /** The person lets go of what could not be written. */
    letGo: () => { saved = text; },
    close: async () => {
      document.removeEventListener('ample:files-changed', changed);
      window.removeEventListener('online', online);
      window.removeEventListener('beforeunload', leaving);
      closed = true;   // from here nothing is tried again later
      await save();
      reading.close();
    },
  };
}

/** A module file: it is looked at and played, never written. editable() makes a text of it, or null when that cannot be done here. */
export function moduleHost(path, editable, node = null, bytes = null) {
  const reading = new TrackerReading(projectBytes);
  return {
    ...shared(reading), kind: 'module', name: path.slice(path.lastIndexOf('/') + 1), path, folder: folderOf(path), sampleFolder: samplesOf(path),
    /** The file itself, for the export of the original. */
    moduleBytes: async () => bytes ?? projectBytes(path),
    readOnly: () => true, text: () => '',
    read: async (_, signal) => {
      const file = bytes ?? await projectBytes(path, signal);
      if (!file) throw new Error(`${path} is not in the project.`);
      return documentOfModule(path, await reading.moduleFile(file, path, signal));
    },
    apply: async () => false, undo: undo, redo: redo, makeEditable: editable, onChange: () => () => {},
    state: (loaded, rate) => (node ? trackerState(node(), node().params, { rate, bars: 0 }).then((s) => ({ ...s, loaded })) : Promise.resolve({ block: null, loaded, clock: trackerClock(rate) })),
    save: async () => true, close: () => reading.close(),
  };
}

const nodeOfBlock = (id) => flat().nodes.find((n) => n.id === id && n.tpl === 'tracker');

/** The source of a tracker block of the open song. */
function sourceHost(id) {
  const reading = new TrackerReading(projectBytes), path = S.path;
  const line = (text) => {   // the block by its name, also in a text that the store has not read yet
    if (text === S.doc.text) return S.doc.blocks.find((b) => b.name === id)?.line ?? -1;
    return text.split('\n').findIndex((l) => new RegExp(`^\\s*tracker\\s+${id.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?=[\\s{]|$)`).test(l));
  };
  return {
    ...shared(reading), kind: 'block', name: id, block: id, path, folder: '', sampleFolder: `trackers/${safeStem(id)}`,
    readOnly: () => readOnly() || S.path !== path || S.moduleStack.length > 0, text: () => S.doc?.text ?? '',
    read: async (text, signal) => {
      const at = line(text);
      if (at < 0) return null;
      const asked = documentOfBlock(text, at, () => ({ module: null, message: '' }));
      if (!asked) return null;
      const samples = clean(nodeOfBlock(id)?.params.samples) || `${id}-samples`, load = await reading.text(asked.text, { folder: '', samples, song: fillSong, signal });
      return documentOfBlock(text, at, () => load);
    },
    apply: async (next, files) => { await writeNewFiles(files); return Boolean(await applyText(next)); },
    undo, redo, onChange: (f) => { let seen = S.doc?.text; return subscribe(() => { if (S.path === path && S.doc?.text !== seen) { seen = S.doc?.text; f(); } }); },
    state: (loaded, rate) => { const node = nodeOfBlock(id); return trackerState(node, node.params, { rate, bars: 0 }).then((s) => ({ ...s, loaded })); },
    save: async () => true, close: () => reading.close(),
  };
}

/** The file of a block and the settings of the block are two texts, but one row of steps for a person: Undo takes the last thing that was done here. */
export function oneTrail(file, block, song = { undo, redo }) {
  const done = [], back = [], did = (what, good) => { if (good !== false) { done.push(what); back.length = 0; } return good; };
  const step = (from, to, way) => { const what = from.pop(); if (what) to.push(what); return what === 'file' ? file[way]() : song[way](); };   // no step here: the one of the song, as on the board
  return {
    ...file, ...block,
    apply: async (next, files) => did('file', await file.apply(next, files)),
    setBlock: async (values, said) => did('song', await block.setBlock(values, said)),
    around: { ...file.around, put: async (text) => did('song', await file.around.put(text)) },   // a synth that plays an instrument is a change of the song
    undo: () => step(done, back, 'undo'), redo: () => step(back, done, 'redo'),
  };
}

/** What a block of the open song shows: its source, or the file that it plays. */
export async function blockHost(id, say) {
  const node = nodeOfBlock(id);
  if (!node) throw new Error(`There is no tracker block ${id} in this song.`);
  const now = () => nodeOfBlock(id) ?? node, own = {
    block: id,
    showSource: (line) => import('../panels.js').then((m) => m.gotoSource({ ...now(), line })),
    setBlock: (values, done) => edit(values.map(([name, value]) => ({ type: 'setParameter', block: id, name, value }))).then((good) => { if (good !== false) say(`${done}.`); return good; }),
    params: () => now().params,
    sections: () => S.doc?.blocks.find((b) => b.name === id)?.sections ?? [],
  };
  if (sourceOfBlock(node.title).trim() !== '') return { ...sourceHost(id), ...own };
  const file = clean(node.params.file);
  if (file === '') return { ...sourceHost(id), ...own };
  // the music is in a file, so a change of the block alone does not change the text that the editor shows
  own.onBlock = (f) => { let seen = S.doc?.text; return subscribe(() => { if (S.doc?.text !== seen) { seen = S.doc?.text; f(); } }); };
  if (/\.ampletracker$/i.test(file)) return { ...oneTrail(await fileHost(file, say, now), own), title: `${id} (${file})` };
  const editable = async (module) => {
    const path = await makeText(module, stemOf(file));
    await edit([{ type: 'setParameter', block: id, name: 'file', value: JSON.stringify(path) }]);
    say(`Made ${path}. The original file stays as it is, and one Undo in the song goes back to it.`);
    return id;
  };
  return { ...moduleHost(file, editable, now), ...own, title: `${id} (${file})` };
}
