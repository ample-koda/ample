const keyFor = (projectId, path) => `ample.source-draft:${projectId}:${path}`;

// Every write of a draft gets a stamp of its own. The storage is shared by the tabs, and the text says nothing about who wrote it (two writers can have the same
// text): the stamp says "this very write". A draft without one was written by a page from before stamps: it is never taken for one's own.
const newStamp = () => `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}`;

/** The stamp of the write that made this draft, or null for a draft from a page that wrote none. */
export const draftStamp = (draft) => (typeof draft?.stamp === 'string' && draft.stamp ? draft.stamp : null);

/**
 * `applied`: the opening of the project (GET /api/project) in which the server has had this text as the working copy, or nothing when it never did.
 * Gives the stamp of this write.
 */
export function saveRecoveryDraft(storage, projectId, path, text, baseText, updated, applied) {
  const previous = getRecoveryDraft(storage, projectId, path), stamp = newStamp();
  storage.setItem(keyFor(projectId, path), JSON.stringify({
    path, text, baseText: previous?.baseText ?? baseText, updated, stamp, ...(applied ? { applied } : {}), ...(previous?.copied ? { copied: previous.copied } : {}),
  }));
  return stamp;
}

/**
 * Whether the draft that is there now is the one that was seen before: none then and none now, or the very same write. A draft without a stamp is never the same
 * one: nothing says that it was not written again in between.
 */
export function isSameDraft(storage, projectId, path, seen) {
  const now = getRecoveryDraft(storage, projectId, path);
  if (!now || !seen) return !now && !seen;
  return draftStamp(now) !== null && draftStamp(now) === draftStamp(seen);
}

/**
 * Writes a draft over the one that was seen (or where none was seen), for a writer that is not the editor of the file. When another draft is there by now, that
 * is the work of another tab: nothing is written and null comes back. The look and the write are one step of this tab; another tab can still write in the
 * instant between them, and then its next keystroke writes its text again.
 */
export function replaceRecoveryDraft(storage, projectId, path, seen, text, baseText, updated) {
  return isSameDraft(storage, projectId, path, seen) ? saveRecoveryDraft(storage, projectId, path, text, baseText, updated) : null;
}

/**
 * Takes back a draft that `replaceRecoveryDraft` wrote: only when the draft there is still that very write (`mine`, its stamp). What was there before comes back
 * as it was, or nothing. False when another draft is there now: it stays.
 */
export function takeBackRecoveryDraft(storage, projectId, path, mine, before) {
  const now = getRecoveryDraft(storage, projectId, path);
  if (!now || !mine || draftStamp(now) !== mine) return false;
  if (before) storage.setItem(keyFor(projectId, path), JSON.stringify(before));
  else storage.removeItem(keyFor(projectId, path));
  return true;
}

/**
 * Remembers which working copy on the server holds text of this draft: `opening` is the opening of the project (GET /api/project; the versions start again with the next one).
 * A copy with another version was written by somebody else since, and is not this browser's to replace.
 */
export function rememberCopied(storage, projectId, path, opening, version) {
  const key = keyFor(projectId, path), draft = getRecoveryDraft(storage, projectId, path);
  if (draft) storage.setItem(key, JSON.stringify({ ...draft, copied: { opening, version } }));
}

/** The version of the working copy that this draft made, or null when it made none in this opening of the project. */
export const copiedVersion = (draft, opening) => (opening && draft?.copied?.opening === opening ? draft.copied.version ?? null : null);

/** Whether the server went on from a draft: it has had the text and lost nothing since, so another text there is a later one (an undo, a revert), and the draft is no unsaved work any more. */
export const isOvertaken = (draft, opening, current) => !!opening && draft?.applied === opening && draft.text !== current;

export function getRecoveryDraft(storage, projectId, path) {
  try {
    const draft = JSON.parse(storage.getItem(keyFor(projectId, path)) || 'null');
    return draft && draft.path === path && typeof draft.text === 'string' && Number.isFinite(draft.updated) ? { ...draft, baseText: typeof draft.baseText === 'string' ? draft.baseText : '' } : null;
  } catch { return null; }
}

/** The drafts whose key begins with this, newest first, each with its key. */
function draftsUnder(storage, prefix) {
  const drafts = [];
  try {
    for (let index = 0; index < storage.length; index++) {
      const key = storage.key(index);
      if (!key?.startsWith(prefix)) continue;
      try {
        const draft = JSON.parse(storage.getItem(key));
        if (draft?.path && typeof draft.text === 'string' && Number.isFinite(draft.updated)) {
          drafts.push({ ...draft, key, baseText: typeof draft.baseText === 'string' ? draft.baseText : '' });
        }
      } catch { /* one damaged browser entry does not hide the others */ }
    }
  } catch { return []; }
  return drafts.sort((a, b) => b.updated - a.updated);
}

export function listRecoveryDrafts(storage, projectId) {
  return draftsUnder(storage, `ample.source-draft:${projectId}:`).map(({ key, ...draft }) => draft);
}

export function removeRecoveryDraft(storage, projectId, path) {
  storage.removeItem(keyFor(projectId, path));
}

// The copies of the tracker editor have a key of their own. The source editor shows its drafts without a question and a checkpoint saves
// them, while a copy of the tracker is always asked about; and one text of a file would take the place of the other. Every open editor has
// its own copy, so two tabs do not write over each other. @ample:tracker-copy
const copyPrefix = (projectId) => `ample.tracker-copy:${projectId}:`;

/** What tracker editors kept of a file, newest first. */
export const listTrackerCopies = (storage, projectId, path) => (
  projectId ? draftsUnder(storage, copyPrefix(projectId)).filter((copy) => copy.path === path) : []);

/** Removes a copy, unless another tab has put another text in it since it was read. */
export function removeTrackerCopy(storage, copy) {
  if (textAt(storage, copy.key) === copy.text) storage.removeItem(copy.key);
}

const textAt = (storage, key) => { try { return JSON.parse(storage.getItem(key))?.text ?? null; } catch { return null; } };

/**
 * The copy of one open tracker editor. `storage` gives the storage, because reaching for it can throw too. A browser that keeps nothing
 * (full, switched off) is no reason to stop: then there is no copy, or the last one that fitted.
 */
export function trackerCopy(storage, projectId, path, now = Date.now, newId = () => Math.random().toString(36).slice(2)) {
  let mine = null;   // { key, text } as this editor wrote it last
  const quietly = (what) => { try { what(); } catch { /* storage can be full or unavailable */ } };
  return {
    keep: (text, baseText) => quietly(() => {
      if (!projectId) return;   // it could come back in another project
      const place = storage(), key = mine && textAt(place, mine.key) === mine.text ? mine.key : `${copyPrefix(projectId)}${newId()}`;
      place.setItem(key, JSON.stringify({ path, text, baseText, updated: now() }));
      mine = { key, text };
    }),
    drop: () => {
      if (mine) quietly(() => removeTrackerCopy(storage(), mine));
      mine = null;
    },
    /** Goes on with a copy that was found: it is the one of this editor from here. */
    adopt: ({ key, text }) => { mine = { key, text }; },
  };
}
