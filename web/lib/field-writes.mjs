// The number fields of one small window that all write into the same text (sound-box.js). Each write starts from the text that the one before it made, and drawing the fields again never
// touches one in which a person has typed since. No DOM. @ample:rack

/**
 * @param {() => void} show draws the fields again from the text; it asks `free` for each
 * @returns {{ typing(key: string): void, leave(key: string): void, free(key: string): boolean, write(key: string, work: () => unknown): Promise<void> }}
 *   typing: something was typed in a field; leave: the field lost the keyboard without a change; free: whether it may be drawn; write: runs work after the writes before it
 */
export function fieldWrites(show) {
  const TYPING = {}, held = new Map();   // the field -> TYPING, or the write that has its value
  let chain = Promise.resolve();
  return {
    typing: (key) => { held.set(key, TYPING); },
    leave: (key) => { if (held.get(key) === TYPING) held.delete(key); },
    free: (key) => !held.has(key),
    write(key, work) {
      const mine = {};
      held.set(key, mine);
      const done = chain.then(work).finally(() => {
        if (held.get(key) === mine) held.delete(key);   // typed in again meanwhile: that stays
        show();
      });
      chain = done.catch(() => {});
      return done;
    },
  };
}
