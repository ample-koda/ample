const keyFor = (projectId, path) => `ample.source-draft:${projectId}:${path}`;

/** `applied`: the opening of the project (GET /api/project) in which the server has had this text as the working copy, or nothing when it never did. */
export function saveRecoveryDraft(storage, projectId, path, text, baseText, updated, applied) {
  const previous = getRecoveryDraft(storage, projectId, path);
  storage.setItem(keyFor(projectId, path), JSON.stringify({
    path, text, baseText: previous?.baseText ?? baseText, updated, ...(applied ? { applied } : {}), ...(previous?.copied ? { copied: previous.copied } : {}),
  }));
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
