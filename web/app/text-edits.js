// The edits of a text that the page holds itself before it is applied: a sequence that is open in the sequencer, the lanes of a block. The rules are in
// src/Ample.Language/SongEdits (docs/song-edits.md); nothing of the project changes here. @ample:text-edits
import { api } from './api.js';

/**
 * Makes a list of edits on a text, all of them or none. Throws with the reason when one is refused.
 * @param {string} text the text
 * @param {{type: string}[]} ops the edits, in order
 * @returns {Promise<{text: string, selection: {kind: string, names: string[], index: number} | null, summary: string | null}>} the new text and what is chosen after it
 */
export const textEdits = (text, ops) => api.post('/api/text/song-edits', { text, ops });

/**
 * One thing after another: every task starts when the one before it is done, so an edit always works on the text that the edit before it gave.
 * @returns {{run: <T>(task: () => Promise<T> | T) => Promise<T>, idle: () => Promise<void>, busy: () => boolean}} run a task, wait until nothing waits, whether something waits
 */
export function createQueue() {
  let last = Promise.resolve(), waiting = 0;
  return {
    run(task) {
      waiting++;
      const done = last.then(task).finally(() => { waiting--; });
      last = done.catch(() => {});
      return done;
    },
    async idle() { while (waiting) await last; },
    busy: () => waiting > 0,
  };
}
