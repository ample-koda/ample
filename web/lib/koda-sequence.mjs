// What Koda does when the sequencer editor is open and the proposal changes the sequence that is kept in the song: only that sequence changed (it is put in the editor, the person saves it),
// or more changed (the editor has to be closed first). Pure: no DOM. @ample:koda
import { blockRanges } from './template-model.mjs';
import { readEmbedded } from './embedded-seq.mjs';

/** The sequence that the proposal keeps in a block, or null (it keeps none there, or the block is not in both songs). base: the song text now; proposed: the song text of the proposal. */
export function proposedSequence(base, proposed, block) {
  const after = blockRanges(proposed).find((r) => r.name === block);
  return after && blockRanges(base).some((r) => r.name === block) ? readEmbedded(proposed, after.start) : null;
}

/** Whether two song texts say the same (the line ends at the end of the text do not count). */
export const sameSong = (a, b) => String(a).replace(/\s+$/, '') === String(b).replace(/\s+$/, '');
