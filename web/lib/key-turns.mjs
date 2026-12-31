/**
 * The keys that edit in a view, one after the other. The text changes at once and the view is drawn after it, so a key that comes while an edit is on its way would
 * be read on a drawing of the song as it was: it is held, and pressed again after the view is drawn. A held key is for the thing it was pressed on (`key.on`): the
 * view presses it only when that thing still has the keyboard, and the keys for a thing that the edit itself takes away are thrown out, so that they never hit
 * the neighbour that gets its name.
 *
 * @param {object} view
 * @param {() => Promise<void> | null} view.draw done when the view shows the song as it is now and has given the keyboard back
 * @param {(key: { on: string }) => void} view.press presses a held key again, if what it was pressed on still has the keyboard
 * @param {(error: Error) => void} view.failed told of an edit that throws; the keys after it still go on
 */
export function keyTurns({ draw, press, failed }) {
  let busy = false, held = [];
  return {
    /** Keeps a key for later while an edit is on its way; false: there is none, the key goes on as it is. */
    hold(key) {
      if (busy) held.push(key);
      return busy;
    },
    /** Forgets the held keys (Escape, Undo, a click). */
    drop() { held = []; },
    /**
     * An edit that a key started: the keys after it wait for it.
     * @param {Promise<unknown>} made false when nothing was changed
     * @param {string} [takes] what the edit takes away (`key.on` of the keys that are for it)
     */
    async run(made, takes) {
      busy = true;
      try {
        const changed = await made;
        await draw();
        if (takes && changed !== false) held = held.filter((key) => key.on !== takes);
      } catch (error) { failed(error); }
      busy = false;
      while (!busy && held.length) press(held.shift());   // a held key that edits makes the rest wait again
    },
  };
}
