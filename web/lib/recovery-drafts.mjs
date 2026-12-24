const keyFor = (projectId, path) => `ample.source-draft:${projectId}:${path}`;

/** `applied`: the opening of the project (GET /api/project) in which the server has had this text as the working copy, or nothing when it never did. */
export function saveRecoveryDraft(storage, projectId, path, text, baseText, updated, applied) {
  const previous = getRecoveryDraft(storage, projectId, path);
  storage.setItem(keyFor(projectId, path), JSON.stringify({ path, text, baseText: previous?.baseText ?? baseText, updated, ...(applied ? { applied } : {}) }));
}

/** Whether the server went on from a draft: it has had the text and lost nothing since, so another text there is a later one (an undo, a revert), and the draft is no unsaved work any more. */
export const isOvertaken = (draft, opening, current) => !!opening && draft?.applied === opening && draft.text !== current;

export function getRecoveryDraft(storage, projectId, path) {
  try {
    const draft = JSON.parse(storage.getItem(keyFor(projectId, path)) || 'null');
    return draft && draft.path === path && typeof draft.text === 'string' && Number.isFinite(draft.updated) ? { ...draft, baseText: typeof draft.baseText === 'string' ? draft.baseText : '' } : null;
  } catch { return null; }
}

export function listRecoveryDrafts(storage, projectId) {
  const prefix = `ample.source-draft:${projectId}:`, drafts = [];
  try {
    for (let index = 0; index < storage.length; index++) {
      const key = storage.key(index);
      if (!key?.startsWith(prefix)) continue;
      try {
        const draft = JSON.parse(storage.getItem(key));
        if (draft?.path && typeof draft.text === 'string' && Number.isFinite(draft.updated)) drafts.push({ ...draft, baseText: typeof draft.baseText === 'string' ? draft.baseText : '' });
      } catch { /* one damaged browser entry does not hide the others */ }
    }
  } catch { return []; }
  return drafts.sort((a, b) => b.updated - a.updated);
}

export function removeRecoveryDraft(storage, projectId, path) {
  storage.removeItem(keyFor(projectId, path));
}
