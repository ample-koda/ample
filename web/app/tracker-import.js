// Takes tracker modules into the project and the song: the question (tracker/import.js), the files through the server, and the new text of the song as one step of Undo.
// Used by the board, the project panel and "Use in song". @ample:tracker-import-page
import { api } from './api.js';
import { applyText, flushEditor, readOnly, S } from './store.js';
import { toast } from './ui.js';
import { MODULE_EXTENSIONS } from '../lib/file-types.mjs';
import { lostText } from '../lib/tracker-host/import-model.mjs';

/** Whether a file is a tracker module by its name: such a file is asked about before anything is done with it. */
export const isModulePath = (path) => MODULE_EXTENSIONS.includes((/\.[^./]+$/.exec(path)?.[0] ?? '').toLowerCase());

let turn = Promise.resolve();

/** One module: a File of the computer, or { path } of the project. Modules that come together are asked about one after the other. Gives whether something was done. */
export function importModule(what) {
  const mine = turn.then(() => one(what)).catch((error) => { toast(`${nameOf(what)} was not imported: ${error.message}`); return false; });
  turn = mine;
  return mine;
}

const nameOf = (what) => what.name ?? what.path.slice(what.path.lastIndexOf('/') + 1);

async function one(what) {
  const file = nameOf(what), path = what.path ?? null, [{ askImport, readModule }, { projectBytes }] = await Promise.all([import('./tracker/import.js'), import('./tracker-source.js')]);
  const bytes = path ? await projectBytes(path) : new Uint8Array(await what.arrayBuffer());
  if (!bytes) throw new Error('the file is not there any more.');
  const { facts } = await readModule(bytes, file), into = S.doc && !readOnly() && S.moduleStack.length === 0 && /\.(?:amplet|ample)$/i.test(S.path) ? S.path : null;
  const choice = await askImport(file, facts, { song: into ? into.slice(into.lastIndexOf('/') + 1) : null });
  if (!choice) { toast('Nothing was imported.'); return false; }
  if (choice.mode === 'inspect') {
    const { openTracker } = await import('./tracker.js');
    return Boolean(await (path ? openTracker(path) : openTracker(file, null, bytes)));
  }
  await flushEditor();
  if (!choice.newSong && S.path !== into) throw new Error('another song was opened meanwhile. Do it again.');
  toast(`Taking ${file} into the project…`);   // a long module is played through once to know its length: that can take seconds
  const uploaded = path ?? (await api.postBinary(`/api/tracker/upload?${new URLSearchParams({ name: file })}`, bytes)).path;
  const { mode, subsong, lanes, takeTempo, inline, flac } = choice, before = S.doc?.text;
  const place = choice.newSong ? {} : { song: into, baseVersion: S.doc.version, keepSong: true };
  const made = await api.post('/api/tracker/import', { path: uploaded, mode, subsong, lanes, takeTempo, inline, flac, ...place });
  if (choice.newSong) document.dispatchEvent(new CustomEvent('ample:open', { detail: made.song }));
  else if (S.path !== into || S.doc.text !== before || !(await applyText(made.text))) {
    throw new Error(`the song changed meanwhile. Its files are in the folder trackers (${made.files.join(', ') || uploaded}); do it again.`);
  }
  const blocks = made.blocks.slice(0, 4).join(', ') + (made.blocks.length > 4 ? '…' : '');
  toast(`Imported ${file} as ${blocks}.${lostText(made.lost)}`);
  return true;
}
