// The sound output of the page: one choice that every audio context plays on. The browser moves a context in its own time, so choices are done one after the other and the newest
// one wins; what `id` says is what is heard.

const outputs = (list) => list.filter((device) => device.kind === 'audiooutput' && device.deviceId);

/** Whether a device was pulled out. Without a permission the browser names no device at all; that says nothing. */
export const outputIsGone = (list, id) => outputs(list).length > 0 && !outputs(list).some((device) => device.deviceId === id);

/**
 * @param contexts gives the open contexts that can be sent to a device
 * @param read gives the choice that was kept, '' for the output of the system
 * @param write keeps a choice
 */
export function outputDevice({ contexts, read, write }) {
  let device = read(), turn = 0, last = Promise.resolve();
  const listeners = new Set();

  /** Sends every context to a device. False: a newer choice came first. A refusal of the browser is thrown, and the sound stays where it was. */
  function choose(id, keep = true) {
    const mine = ++turn;
    const done = last.then(async () => {
      if (mine !== turn) return false;
      const moved = new Set();
      try {
        // a context that opens meanwhile begins on the device of before: it comes along too
        for (let open = contexts(); open.length; open = contexts().filter((context) => !moved.has(context))) {
          open.forEach((context) => moved.add(context));
          await Promise.all(open.map((context) => context.setSinkId(id)));
        }
      } catch (error) {
        await Promise.allSettled([...moved].map((context) => context.setSinkId(device)));
        throw error;
      }
      device = id;
      if (keep) write(id);
      listeners.forEach((listener) => listener(id));
      return true;
    });
    last = done.catch(() => {});
    return done;
  }

  /** Sends a context that just opened to the device. When the browser refuses, all play on the output of the system; the choice is kept for the next visit. */
  async function open(context) {
    const mine = turn;
    if (!device || !context.setSinkId) return;
    try { await context.setSinkId(device); } catch { if (mine === turn) await choose('', false).catch(() => {}); }
  }

  /** Goes back to the output of the system when the device was pulled out. True when it did. */
  async function check(devices) {
    const mine = turn, id = device;
    if (!id) return false;
    try {
      const list = await devices();
      return mine === turn && outputIsGone(list, id) && await choose('');
    } catch { return false; }   // no list, or the browser refuses: the choice stays, and the next change of the devices asks again
  }

  return { get id() { return device; }, choose, open, check, onChange: (listener) => { listeners.add(listener); return () => listeners.delete(listener); } };
}
