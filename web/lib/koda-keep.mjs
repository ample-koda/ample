// The files of a Koda proposal that are not the song, put in the browser as unsaved text. Out of web/app so that it is tested without a browser.
// ctx: { api, storage (like localStorage), project: () => ({ id, opening }), Unavailable: the error that the person is told }
//
// The rule: taking a proposal in, or taking it back, never replaces work that is newer than what was read. Each kind of work has its own proof of "still what I read":
//   a recovery draft (shared by the tabs): the stamp of the write (recovery-drafts.mjs), never the text
//   a working copy on the server: its version
//   a file that is not there: the server makes it only when it is not there, and takes it away only for who made it, while it is empty and untouched
import { getRecoveryDraft, isSameDraft, rememberCopied, replaceRecoveryDraft, takeBackRecoveryDraft } from './recovery-drafts.mjs';
import { makeNewFile, removeNewFile } from './working-copy.mjs';

const nameOf = (path) => String(path).split('/').pop();
const wc = (path) => `/api/wc?path=${encodeURIComponent(path)}`;
// the server said no (it did nothing), as against an answer that did not come (it may have done it)
const refused = (error) => typeof error?.code === 'string' && /^AMP\d+$/.test(error.code);

/**
 * Puts the proposed text of each file in the browser as unsaved text of that file (the same recovery draft the source editor keeps): nothing is written to the project, the file opens with the
 * text marked unsaved, and Save all keeps it or closing the tab throws it away. A file that does not exist yet is made empty first (so it can be opened), its text is the draft.
 * Returns the paths, or null when one of them cannot be read as text (then the normal Accept is used). A file that changed since, or a write that fails, is
 * said, and what already came in is put back: never a part of a proposal in silence (KP-102).
 */
export async function keepAsUnsaved(ctx, task, changes) {
  const { api, storage, project, Unavailable } = ctx;
  // the project of this page, once: every draft below is written for it. A page has one project for its whole life (another one opens in a tab and a server of
  // its own); should that ever change while this runs, nothing more is written
  const { id = '', opening } = project() ?? {};
  const sameProject = () => (project()?.id || '') === id && project()?.opening === opening;
  const files = [];
  try {
    // everything is read before anything is written: what cannot be read as text goes through Accept, with nothing left behind
    const known = await api.get('/api/project/files');
    for (const c of changes) {
      const text = (await api.get(`/api/ai/tasks/${task.id}/text?path=${encodeURIComponent(c.path)}`)).text;
      if (typeof text !== 'string') return null;
      const exists = known.some((f) => f.path === c.path);
      const had = exists ? await api.get(wc(c.path)) : null;
      const base = exists ? (await api.get(`/api/file?path=${encodeURIComponent(c.path)}`)).text ?? '' : '';
      files.push({ path: c.path, text, base, had, draft: getRecoveryDraft(storage, id, c.path) });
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
      if (!sameProject()) throw new Error('the project was opened again while the proposal came in');
      // before anything of this file is made: a draft that came or changed since it was read is the work of another tab
      if (!isSameDraft(storage, id, f.path, f.draft)) throw new Error(OTHER_DRAFT);
      if (!f.had) {
        f.asked = true;   // from here the file may exist, whatever answer comes back
        try { f.created = (await makeNewFile(api, f.path)).created; } catch (error) {
          if (refused(error)) f.asked = false;
          throw error.code === 'AMP5280' ? new Error('it was made in the meantime') : error;
        }
      }
      // the look and the write in one step: the answer of the server came in between
      f.stamp = replaceRecoveryDraft(storage, id, f.path, f.draft, f.text, f.base, Date.now());
      if (f.stamp === null) throw new Error(OTHER_DRAFT);
      // the working copy too: the tab shows the unsaved mark, a build reads it. For the version that was read, so nothing newer is replaced
      let base = f.had?.version;
      if (!f.had) {
        // the copy of the file that was just made: clean and empty, or somebody else is in it already
        const now = await api.get(wc(f.path));
        if (now.dirty || now.text !== '') throw new Error('another window has unsaved text in it');
        base = now.version;
      }
      f.copyAsked = true;
      const { version } = await api.put('/api/wc', { path: f.path, text: f.text, baseVersion: base, ...(f.had ? {} : { fileText: '' }) });
      f.made = version;
      rememberCopied(storage, id, f.path, opening, version);
    }
  } catch (error) {
    const left = await takeBack(ctx, id, put);
    const rest = left.length ? ` Look at ${left.map(nameOf).join(', ')}: that could not be put back.` : ' Nothing was changed.';
    throw new Unavailable(`${nameOf(put.at(-1).path)} could not come into the editor: ${error?.message || error}.${rest}`);
  }
  return files.map((f) => f.path);
}

const OTHER_DRAFT = 'it has unsaved text of another tab, or of this page before an update: open it, save or discard that, and ask again';

/**
 * Puts the files back as they were before a proposal came in; gives those where that did not work, or where it cannot be known. Only what this operation made
 * goes: a draft with its stamp, a working copy with its version, a new file that the server still knows as made here, empty and untouched.
 */
async function takeBack({ api, storage }, id, files) {
  const left = [];
  for (const f of files) {
    // only the draft that was written here goes back; another one there now is the newer work of another tab, and stays
    if (f.stamp) takeBackRecoveryDraft(storage, id, f.path, f.stamp, f.draft);
    try {
      if (f.had) {
        if (!f.copyAsked) continue;
        const now = await api.get(wc(f.path));
        // only the version that was made here goes back: the same text can be of another window
        if (f.made !== undefined && now.version === f.made && now.text !== f.had.text) await api.put('/api/wc', { path: f.path, text: f.had.text, baseVersion: f.made });
        if (f.made === undefined && now.version !== f.had.version && now.text === f.text) left.push(f.path);   // the answer to the write was lost, or another window has this text
        continue;
      }
      if (!f.asked) continue;   // the server was not asked for the file, or said no: nothing of it was made here
      if (f.copyAsked) {
        const now = await api.get(wc(f.path));
        if (f.made !== undefined && now.version === f.made) await api.post('/api/wc/revert', { path: f.path, baseVersion: f.made });
        else if (now.dirty) { left.push(f.path); continue; }   // unsaved text that is not provably of here: it stays, with its file
      }
      if (!f.created) {
        // the answer to the making did not come: it is there or it is not, and when it is, nothing says that it was made here
        if ((await api.get('/api/project/files')).some((known) => known.path === f.path)) left.push(f.path);
        continue;
      }
      if (!(await removeNewFile(api, f.path, f.created)).removed) left.push(f.path);
    } catch { left.push(f.path); }
  }
  return left;
}
