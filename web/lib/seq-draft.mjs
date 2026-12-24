// What keeps the work in the sequencer safe between a click and the song (issue 24): a draft in this browser that holds the text and the edits that are still on their way, and the rules
// for when it comes back, when another window wrote first and what the bar says about it. Pure: no DOM, no network, no storage of its own. @ample:sequencer

/** Two texts of a sequence that say the same: the line ends at the end do not count (a song keeps the sequence without them). */
export const sameText = (a, b) => String(a ?? '').trimEnd() === String(b ?? '').trimEnd();

/** Where the drafts of one sequence are kept: a prefix for all windows, and the key of one window. */
export const draftPrefix = ({ project, song, block }) => `ample.seqwork:${project ?? ''}:${song ?? ''}:${block ?? ''}:`;
export const draftKey = (where, tab) => draftPrefix(where) + tab;

/**
 * The draft as it is stored. base is the text that is in the song or the file, text the one in the editor, pending the lists of edits that the server has not answered yet.
 * @returns {string | null} null when there is nothing to keep
 */
export function packDraft({ base, text, pending = [], pattern = null, at = 0 }) {
  if (sameText(base, text) && !pending.length) return null;
  return JSON.stringify({ v: 1, base, text, pending, pattern, at });
}

/** Reads a stored draft; null for anything that is not one. */
export function readDraft(raw) {
  try {
    const d = JSON.parse(raw ?? '');
    if (d?.v !== 1 || typeof d.base !== 'string' || typeof d.text !== 'string' || !Array.isArray(d.pending)) return null;
    const lists = d.pending.every((ops) => Array.isArray(ops) && ops.every((op) => typeof op?.type === 'string'));
    return lists ? { base: d.base, text: d.text, pending: d.pending, pattern: d.pattern ?? null, at: Number(d.at) || 0 } : null;
  } catch { return null; }
}

/**
 * What to do with a draft when the sequence opens: 'drop' when it holds nothing that is not there already, 'restore' when it goes on from the text that is there now and is of this window,
 * 'ask' when somebody else wrote in between or it is the draft of another window. Nothing is ever put back, or thrown away, without a word.
 */
export function draftPlan(draft, now, own) {
  if (!draft || (sameText(draft.text, now) && !draft.pending.length)) return 'drop';
  // what is in the song now can be the text of this draft: the page wrote it on its way out, and only the clicks behind it are left
  return own && (sameText(draft.base, now) || sameText(draft.text, now)) ? 'restore' : 'ask';
}

/**
 * What the sequence in the song means for the open editor.
 * @param {{ now: string | null, snapshot: string, text: string, busy: boolean }} state now: what the song holds, null when it holds none; snapshot: what this editor knows is there; text: what
 * is in the editor
 * @returns {'none' | 'seen' | 'adopt' | 'conflict'} seen: another window wrote the same; adopt: the editor has nothing of its own; conflict: both changed it
 */
export function outsideChange({ now, snapshot, text, busy }) {
  if (now === null || sameText(now, snapshot)) return 'none';
  if (sameText(now, text) && !busy) return 'seen';
  return sameText(text, snapshot) && !busy ? 'adopt' : 'conflict';
}

/**
 * The state of the sequence in words, for the bar.
 * @param {{ embedded: boolean, dirty: boolean, keeping: boolean, error: string, proposal: boolean, conflict: boolean, songDirty: boolean, staged: boolean, locked: boolean }} s
 * @returns {{ id: string, text: string }}
 */
export function savedWords(s) {
  if (s.conflict) return { id: 'conflict', text: 'Not written: another window changed this sequence.' };
  if (s.proposal) return { id: 'proposal', text: 'A proposal: it is not in the song yet.' };
  if (s.error) return { id: 'error', text: `Not written: ${s.error}` };
  if (s.locked) return { id: 'locked', text: 'This block is locked.' };
  if (s.keeping || (s.embedded && s.dirty)) return { id: 'writing', text: 'Writing...' };
  if (s.embedded) return s.songDirty ? { id: 'kept', text: '✓ In the song, not saved yet' } : { id: 'saved', text: '✓ Saved' };
  if (s.dirty) return { id: 'draft', text: 'Not in the file yet: Save writes it. Until then it is kept in this browser.' };
  return s.staged ? { id: 'kept', text: '✓ In the file for playing, not saved yet' } : { id: 'saved', text: '✓ Saved' };
}
