// The system Back button on a phone (mobile-ui MUI05, D6): everything that lies on top (menu, window, panel, sheet, full-screen editor) is one layer with one
// history entry, so Back closes the top one instead of leaving the app. Pure bookkeeping, no DOM.
// A new layer gets its entry at once. An entry that goes is given back a moment later: a menu that closes while its window opens then leaves the
// history as it was, and two layers that close together go back in one step (two calls of history.back() in one turn may count as one).
// browser: { push(), go(n) }. opened(d) and closed(d) keep the stack; popstate() -> the layer to close for a real Back press, or null.
export function createDialogHistory(browser, later = (run) => setTimeout(run, 0)) {
  const stack = [];
  let pushed = 0;    // entries of ours in the history
  let leaving = 0;   // entries of a go() that has not arrived yet
  let queued = false;
  const sync = () => {
    queued = false;
    if (leaving) return;
    while (pushed < stack.length) { browser.push(); pushed++; }
    if (pushed > stack.length) { leaving = pushed - stack.length; browser.go(-leaving); }
  };
  const schedule = () => { if (!queued) { queued = true; later(sync); } };
  return {
    opened(d) {
      if (stack.includes(d)) return;
      stack.push(d);
      // one layer more than there are entries: its entry at once, so a Back press never comes before it
      if (!leaving && pushed === stack.length - 1) { browser.push(); pushed++; } else schedule();
    },
    closed(d) {
      const at = stack.indexOf(d);
      if (at < 0) return;
      stack.splice(at, 1);
      schedule();
    },
    popstate() {
      if (leaving) { pushed -= leaving; leaving = 0; schedule(); return null; }
      if (!pushed) return null;
      pushed--;
      const d = stack.pop() ?? null;
      schedule();
      return d;
    },
    get depth() { return stack.length; },
  };
}

/** What a Back button does to a dialog: the same as Escape (a cancel event the dialog may refuse), then close. */
export function backAction(dialog) {
  const event = new Event('cancel', { cancelable: true });
  dialog.dispatchEvent(event);
  if (!event.defaultPrevented && dialog.open) dialog.close();
  return !dialog.open;
}
