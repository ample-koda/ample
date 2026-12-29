// Where the module that the tracker editor shows comes from, and how a change gets back there: a block of the open song, a tracker file, or a module file that is only
// looked at. The twin of src/Ample.Serendipity/Tracker/TrackerHosts.cs. @ample:tracker-hosts
import { api, ApiError, getToken } from '../api.js';
import { applyText, edit, flat, readOnly, redo, S, subscribe, undo } from '../store.js';
import { fillSong, projectBytes, sourceOfBlock, trackerClock, trackerState } from '../tracker-source.js';
import { ask } from '../ui.js';
import { trackerImport } from '../../lib/tracker/index.mjs';
import { folderOf, safeStem, samplesOf } from '../../lib/tracker-host/paths.mjs';
import { listTrackerCopies, removeTrackerCopy, trackerCopy } from '../../lib/recovery-drafts.mjs';
import { TrackerReading } from '../../lib/tracker-host/reading.mjs';
import { documentOfBlock, documentOfFile, documentOfModule } from '../../lib/tracker-host/tracker-document.mjs';

const SAVE_AFTER = 400, TRY_AGAIN_AFTER = 2000, TRY_AGAIN_AT_MOST = 60_000, COPY_AFTER = 250;
/** How long an answer may take: a connection that hangs gives no error, and everything that waits for it would wait for ever. */
const SAVE_TIME = 20_000, READ_TIME = 10_000;
const clean = (v) => String(v ?? '').trim().replace(/^"(.*)"$/s, '$1');
const stemOf = (path) => path.slice(path.lastIndexOf('/') + 1).replace(/\.[^.]+$/, '');

/** Asks something and gives up after a time. `ask` gets what stops it; what was asked can still have been done. */
async function within(ms, ask) {
  const stop = new AbortController(), timer = setTimeout(() => stop.abort(new Error('the server did not answer in time')), ms);
  try { return await ask(stop); } finally { clearTimeout(timer); }
}

/** Whether the same save can go well later without anybody doing something: no connection or a server that is busy, and not a sign-in, a right or a name that is refused. */
const mayPass = (error) => !(error instanceof ApiError) || error.status === 0 || error.status >= 500 || [408, 423, 425, 429].includes(error.status);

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

/** Asks what happens to changes that were never saved: 'back', 'away', or nothing when the person does not choose now. */
function askAboutCopy(path, kept, saved) {
  const when = new Date(kept.updated).toLocaleString();
  const found = `This browser kept changes in ${path} that were not saved (${when}).`;
  const newer = 'The file was changed after that, by another program or window. If you put your changes back, they replace what is in the file now.';
  const changed = kept.baseText !== saved;
  // what Enter does at once never loses anything: not the changes, and not what is newer in the file
  return ask('Put your changes back?', changed ? `${found}\n\n${newer}` : found, [
    { label: 'Throw them away', value: 'away' },
    { label: 'Not now', value: '', primary: changed, focus: changed },
    { label: 'Put them back', value: 'back', primary: !changed, focus: !changed },
  ]);
}

/** The module inside a tracker file, for a block or alone: its text here, saved a moment after the last change. */
export async function fileHost(path, say, node = null) {
  const reading = new TrackerReading(projectBytes), listeners = new Set(), before = [], after = [];
  let { text, version } = await api.get(`/api/file?path=${encodeURIComponent(path)}`), timer = 0, saving = Promise.resolve(true), saved = text, conflict = null, closed = false, wait = 0;
  // one save at a time: `running` while there is one, `underWay` stops its request, `hurry` lets it begin again at once. `unsure` are the texts that were sent and got no answer: each
  // of them can be in the file
  let running = null, underWay = null, hurry = false, told = '', letGoOf = false;
  const unsure = new Set();
  const tell = () => listeners.forEach((f) => f());
  // what the server has not confirmed is also kept in this browser, for a page that goes without saving
  const project = S.project?.id ?? '', copy = trackerCopy(() => localStorage, project, path);
  let copyTimer = 0;
  const keepCopy = () => {
    clearTimeout(copyTimer);
    copyTimer = 0;
    if (text === saved || letGoOf) copy.drop(); else copy.keep(text, saved);
  };
  const whichStays = async (theirs) => {
    const choice = await ask('The file was changed somewhere else', `${path} was written by another program or window while you were changing it here.`, [
      { label: 'Take theirs', value: 'theirs' }, { label: 'Keep mine', value: 'mine', primary: true },
    ]);
    if (choice !== 'theirs' && choice !== 'mine') return false;   // no answer: the next save asks again
    ({ version } = theirs);
    saved = theirs.text;
    if (choice === 'theirs') { before.push(text); after.length = 0; ({ text } = theirs); tell(); }
    keepCopy();
    return choice === 'mine';
  };
  // one question at a time; who comes while it is open waits for the same answer
  const settle = (theirs) => { conflict ??= whichStays(theirs).finally(() => { conflict = null; }).then((mine) => mine && save()); return conflict; };
  const isOurs = (file) => file.text === text || unsure.has(file.text);
  const holds = (file) => { ({ version } = file); saved = file.text; unsure.clear(); keepCopy(); };
  const tellOnce = (what) => { if (what !== told) say(what); told = what; };
  const done = (ok) => { running = null; return ok; };
  const write = async () => {
    hurry = false;
    for (;;) {
      try {
        // a change that comes while this one is on its way is written after it, here
        while (text !== saved && !letGoOf) {
          const sent = text;
          unsure.add(sent);
          const answer = await within(SAVE_TIME, (stop) => { underWay = stop; return api.put('/api/file', { path, text: sent, baseVersion: version }, stop.signal); });
          holds({ text: sent, version: answer.version });
        }
        if (wait > 0) say(`${path} is saved.`);
        wait = 0;
        told = '';
        return done(true);
      } catch (error) {
        underWay = null;
        let why = error;
        if (error instanceof ApiError && error.status === 409) {
          // nothing may leave this catch: a save that ends in an error would be the last one
          try {
            const theirs = await within(READ_TIME, (stop) => api.get(`/api/file?path=${encodeURIComponent(path)}`, stop.signal));
            if (isOurs(theirs)) { holds(theirs); continue; }   // an earlier save went well and its answer was lost: nobody has to choose
            settle(theirs).catch((e) => say(e.message));
            return done(false);
          } catch (lost) { why = lost; }
        }
        if (closed || letGoOf) return done(false);
        if (hurry) { hurry = false; continue; }
        if (!mayPass(why)) {
          tellOnce(`${path} is not saved: ${why.message}. What you changed is still here. Solve this first; the next change, or closing the tracker, saves it again.`);
          return done(false);
        }
        // tried again by itself, later each time; said once and not at every try
        if (wait === 0) tellOnce(`${path} is not saved yet: ${why.message}. It is tried again by itself.`);
        wait = Math.min(wait * 2 || TRY_AGAIN_AFTER, TRY_AGAIN_AT_MOST);
        if (timer === 0) timer = setTimeout(save, wait);
        return done(false);
      }
    }
  };
  // who asks while a save is under way gets that one: it writes the newest text before it ends
  const save = () => {
    clearTimeout(timer);
    timer = 0;
    running ??= saving = Promise.resolve().then(write);
    return running;
  };
  const put = (next) => { text = next; letGoOf = false; clearTimeout(timer); timer = setTimeout(save, SAVE_AFTER); copyTimer ||= setTimeout(keepCopy, COPY_AFTER); tell(); };
  const changed = async () => {   // another program wrote it: with nothing open here, that is simply the new text
    for (;;) {
      const queue = saving;
      await queue;
      if (conflict || closed) return;
      const had = version, now = await api.get(`/api/file?path=${encodeURIComponent(path)}`).catch(() => null);
      if (conflict || closed || !now) return;
      if (saving !== queue || version !== had) continue;   // a save went on meanwhile: this answer can be from before it
      if (now.version === version || isOurs(now)) { holds(now); return; }
      reading.forget();
      if (text === saved) { ({ text, version } = now); saved = text; tell(); } else await settle(now);
      return;
    }
  };
  // the request that hangs belongs to the connection that was lost
  const online = () => {
    if (text === saved || conflict) return;
    if (!running) { save(); return; }
    hurry = true;
    underWay?.abort(new Error('the connection came back'));
  };
  // the page goes while a change is not in the file: the browser asks first. The save that begins then is only a try: a browser does not wait for it when the page goes all the same
  const leaving = (event) => { if (text === saved) return; event.preventDefault(); if (!conflict) save(); };
  // copies of changes that were never saved: the person says for each what happens to it, and one without an answer stays for the next time
  let putBack = false;
  const recover = async () => {
    let copies = [];
    try { copies = listTrackerCopies(localStorage, project, path); } catch { /* storage can be unavailable */ }
    const forget = (kept) => { try { removeTrackerCopy(localStorage, kept); } catch { /* storage can be unavailable */ } };
    for (const kept of copies) {
      let now, choice;
      // the file can change while the question is open: then the question is another one
      do { now = saved; choice = kept.text === now ? 'same' : await askAboutCopy(path, kept, now); } while (choice === 'back' && now !== saved);
      if (choice === 'same' || choice === 'away') { forget(kept); continue; }
      if (choice === 'back') { putBack = true; copy.adopt(kept); before.push(text); put(kept.text); }
      return;
    }
  };
  document.addEventListener('ample:files-changed', changed);
  window.addEventListener('online', online);
  window.addEventListener('beforeunload', leaving);
  window.addEventListener('pagehide', keepCopy);
  await recover();
  return {
    ...shared(reading), kind: 'file', name: path.slice(path.lastIndexOf('/') + 1), path, folder: folderOf(path), sampleFolder: samplesOf(path).replace(/-samples$/, ''),
    readOnly: () => false, text: () => text,
    read: async (now, signal) => documentOfFile(now, path, await reading.text(now, { folder: folderOf(path), samples: samplesOf(path), song: fillSong, signal })),
    apply: async (next, files) => { await writeNewFiles(files); before.push(text); if (before.length > 200) before.shift(); after.length = 0; put(next); return true; },
    undo: () => { if (before.length > 0) { after.push(text); put(before.pop()); } else say('There is nothing to undo.'); },
    redo: () => { if (after.length > 0) { before.push(text); put(after.pop()); } else say('There is nothing to redo.'); },
    onChange: (f) => { listeners.add(f); return () => listeners.delete(f); },
    state: (loaded, rate) => (node ? trackerState(node(), node().params, { rate, bars: 0 }).then((s) => ({ ...s, loaded })) : Promise.resolve({ block: null, loaded, clock: trackerClock(rate) })),
    /** Whether it opened with changes that were put back: they are a step for Undo. */
    putBack,
    save,
    /** Writes what is left and waits for the answer to a conflict; false when there still is a change that is not in the file. */
    leave: async () => { await save(); while (conflict) await conflict; return text === saved; },
    /** The person lets go of what could not be written. */
    letGo: () => { letGoOf = true; saved = text; clearTimeout(timer); timer = 0; wait = 0; keepCopy(); underWay?.abort(new Error('the change is let go')); },
    close: async () => {
      document.removeEventListener('ample:files-changed', changed);
      window.removeEventListener('online', online);
      window.removeEventListener('beforeunload', leaving);
      closed = true;   // from here nothing is tried again later
      await save();
      window.removeEventListener('pagehide', keepCopy);   // the page can go while that save is under way
      keepCopy();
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
  const done = file.putBack ? ['file'] : [], back = [], did = (what, good) => { if (good !== false) { done.push(what); back.length = 0; } return good; };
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
