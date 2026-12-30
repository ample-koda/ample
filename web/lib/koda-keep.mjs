// The files of a Koda proposal that are not the song, put in the browser as unsaved text. Out of web/app so that it is tested without a browser.
// ctx: { api, storage (like localStorage), project: () => ({ id, opening }), Unavailable: the error that the person is told }
import { getRecoveryDraft, rememberCopied, removeRecoveryDraft, saveRecoveryDraft } from './recovery-drafts.mjs';
import { makeEmptyFile, putWorkingCopy } from './working-copy.mjs';

const nameOf = (path) => String(path).split('/').pop();

/**
 * Puts the proposed text of each file in the browser as unsaved text of that file (the same recovery draft the source editor keeps): nothing is written to the project, the file opens with the
 * text marked unsaved, and Save all keeps it or closing the tab throws it away. A file that does not exist yet is made empty first (so it can be opened), its text is the draft.
 * Returns the paths, or null when one of them cannot be read as text (then the normal Accept is used). A file that changed since, or a write that fails, is
 * said, and what already came in is put back: never a part of a proposal in silence (KP-102).
 */
export async function keepAsUnsaved(ctx, task, changes) {
  const { api, storage, project, Unavailable } = ctx;
  const files = [];
  try {
    // everything is read before anything is written: what cannot be read as text goes through Accept, with nothing left behind
    const known = await api.get('/api/project/files');
    for (const c of changes) {
      const text = (await api.get(`/api/ai/tasks/${task.id}/text?path=${encodeURIComponent(c.path)}`)).text;
      if (typeof text !== 'string') return null;
      const exists = known.some((f) => f.path === c.path);
      const had = exists ? await api.get(`/api/wc?path=${encodeURIComponent(c.path)}`) : null;
      const base = exists ? (await api.get(`/api/file?path=${encodeURIComponent(c.path)}`)).text ?? '' : '';
      files.push({ path: c.path, text, base, had, draft: getRecoveryDraft(storage, project()?.id || '', c.path) });
    }
  } catch { return null; }
  // changed in another tab since Koda read it: the proposal would take the place of it
  const stale = (await api.get(`/api/ai/tasks/${task.id}`)).staleFiles ?? [];
  const newer = files.find((f) => stale.includes(f.path));
  if (newer) throw new Unavailable(`${nameOf(newer.path)} changed since this proposal was made; nothing was changed. Ask again.`);
  const put = [];
  try {
    for (const f of files) {
      put.push(f);
      if (!f.had) { await makeEmptyFile(api, f.path); f.empty = true; }
      saveRecoveryDraft(storage, project()?.id || '', f.path, f.text, f.base, Date.now());
      f.drafted = true;
      // the working copy too: the tab shows the unsaved mark, a build reads it. For the version that was read, so nothing newer is replaced
      const { version } = f.had ? await api.put('/api/wc', { path: f.path, text: f.text, baseVersion: f.had.version }) : await putWorkingCopy(api, f.path, f.text);
      f.made = version;
      rememberCopied(storage, project()?.id || '', f.path, project()?.opening, version);
    }
  } catch (error) {
    const left = await takeBack(ctx, put);
    const rest = left.length ? ` Look at ${left.map(nameOf).join(', ')}: that could not be put back.` : ' Nothing was changed.';
    throw new Unavailable(`${nameOf(put.at(-1).path)} could not come into the editor: ${error?.message || error}.${rest}`);
  }
  return files.map((f) => f.path);
}

/** Puts the files back as they were before a proposal came in; gives those where that did not work. A new file stays, empty: it is no text of the person. */
async function takeBack({ api, storage, project }, files) {
  const left = [], id = project()?.id || '';
  for (const f of files) {
    // only a draft that was written here goes back: the storage is shared by the tabs
    if (f.drafted && f.draft) saveRecoveryDraft(storage, id, f.path, f.draft.text, f.draft.baseText, f.draft.updated, f.draft.applied);
    else if (f.drafted) removeRecoveryDraft(storage, id, f.path);
    if (!f.had && !f.empty) continue;   // the file was not made here (it came in between, or the write was refused): there is nothing to put back
    try {
      const now = await api.get(`/api/wc?path=${encodeURIComponent(f.path)}`);
      const text = f.had?.text ?? '';
      // only the version that was made here goes back: the same text can be of another window
      if (f.made !== undefined && now.version === f.made && now.text !== text) await api.put('/api/wc', { path: f.path, text, baseVersion: f.made });
      if (!f.had || (f.made === undefined && now.version !== f.had.version && now.text === f.text)) left.push(f.path);   // the answer to the write was lost, or another window has this text
    } catch { left.push(f.path); }
  }
  return left;
}
