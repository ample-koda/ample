// Keeps what is done in the sequencer (issue 24). A sequence that is in the song is written there a moment after every change, as every other editor of AMPLE does; the file of a sequence
// is only written by Save, by Play and on the way out. Until then a draft in this browser holds the text and the edits that are on their way, so a reload loses nothing. Another window
// that changed the same sequence is never written over: the person is asked. The rules are in lib/seq-draft.mjs. @ample:sequencer
import { ask, el, toast } from './ui.js';
import { S, dirty as songDirty } from './store.js';
import { textEdits } from './text-edits.js';
import { draftKey, draftPlan, draftPrefix, outsideChange, packDraft, readDraft, sameText, savedWords } from '../lib/seq-draft.mjs';

const DELAY = 300;   // quick clicks are one write and one step of Undo in the song
const reloaded = () => ['reload', 'back_forward'].includes(performance.getEntriesByType('navigation')[0]?.type);
/** The name of this window. A reload keeps it; a window that was duplicated copies the session storage, so it gets a name of its own. */
const tab = (() => {
  try {
    const kept = reloaded() ? sessionStorage.getItem('ample.sq.tab') : null;
    const name = kept || Math.random().toString(36).slice(2, 12);
    sessionStorage.setItem('ample.sq.tab', name);
    return name;
  } catch { return 'only'; }
})();
const OPEN = 'ample.sq.open';

/**
 * @param {object} host the sequencer: Q (its state), queue (its edits), dirty(), locked(), inSong() (the text the song holds, or null), write(staged), take(text, pattern) (puts a text in the
 *   editor as one step of Undo) and paint() (draws the state in the bar)
 */
export function createKeeper({ Q, queue, dirty, locked, inSong, write, take, paint }) {
  let timer = 0, writing = false, left = false;   // left: the page is on its way out
  const pending = [];
  const where = () => ({ project: S.project?.id ?? '', song: S.path, block: Q.blockId });
  const store = (key, text) => { try { if (text === null) localStorage.removeItem(key); else localStorage.setItem(key, text);
    } catch { /* storage may be full or blocked: the song still gets it */ } };

  /** Puts the draft of this window in the storage, or takes it away when everything is where it belongs. Synchronous, so it is there however fast the page goes. */
  function draft() {
    // the browser cuts the edits off that are on their way when the page goes: that is no answer of the server, so the draft of before stays
    if (left || !Q.seq || !Q.blockId) return;
    // a proposal is not the person's own work: without a choice it is gone after a reload, and never comes back as a change that is written by itself
    store(draftKey(where(), tab), packDraft({ base: Q.snapshot, text: (Q.proposal?.before ?? Q.seq).text, pending, pattern: Q.pattern, at: Date.now() }));
  }

  const calm = () => !Q.busy && !Q.liveBusy && !queue.busy() && !writing;
  const waits = () => !Q.seq || !Q.embedded || !!Q.proposal || !!Q.conflict || locked();

  /** Something changed: the draft holds it at once, and the song gets it a moment later. */
  function soon() {
    draft();
    clearTimeout(timer);
    if (!waits() && dirty()) timer = setTimeout(now, DELAY);
    paint();
  }

  /** Writes the sequence into the song, when it is there and nothing stands in the way. A refusal keeps the text and says why. */
  async function now() {
    clearTimeout(timer);
    if (waits() || !dirty()) return;
    if (!calm()) { timer = setTimeout(now, DELAY); return; }
    const opened = Q.opened;
    try { await write(true); } catch (error) { if (Q.opened === opened) Q.keepError = error.message || String(error); }
    if (Q.opened !== opened) return;
    if (dirty() && !Q.keepError) soon(); else { draft(); paint(); }
  }

  /** The song changed under the editor: another window, or a step back in the song. */
  function look() {
    if (!Q.seq || !Q.embedded || writing) return;
    const text = inSong();
    const what = outsideChange({ now: text, snapshot: Q.snapshot, text: Q.seq.text, busy: queue.busy() });
    if (what === 'none') { if (Q.conflict && sameText(text, Q.snapshot)) Q.conflict = null; paint(); return; }
    if (what === 'conflict') { if (Q.conflict?.text !== text) { Q.conflict = { text }; draft(); } paint(); return; }
    Q.snapshot = text; Q.conflict = null; Q.keepError = '';
    if (what === 'adopt') take(text, null); else Q.snapshot = Q.seq.text;
    draft();
    paint();
  }

  /** The file of a sequence holds a text of another window, and this editor shows it: that is the saved text now, so Revert does not write the one of before over it. */
  function outsideSaved(text) { if (!Q.embedded) Object.assign(Q, { original: text, wroteLive: false }); }

  /** The end of a conflict: the text of this editor over the other one, or the other one in this editor (Undo brings this one back). */
  async function settle(mine) {
    if (!Q.conflict) return;
    const { text, version } = Q.conflict;
    Q.conflict = null; Q.keepError = '';
    Q.snapshot = text;
    if (version !== undefined) Q.version = version;
    if (!mine) { Q.proposal = null; take(text, null); outsideSaved(text); }
    draft();
    if (Q.embedded) await now(); else paint();
    paint();
  }

  /** After the sequence opened: the draft of this window comes back by itself, another one is asked about. */
  async function recover() {
    const opened = Q.opened, own = draftKey(where(), tab), prefix = draftPrefix(where());
    let keys = [];
    try { keys = Object.keys(localStorage).filter((key) => key.startsWith(prefix)).sort((a, b) => Number(b === own) - Number(a === own)); } catch { /* storage may be blocked */ }
    for (const key of keys) {
      const kept = readDraft(localStorage.getItem(key)), plan = draftPlan(kept, Q.snapshot, key === own);
      if (plan === 'drop') { store(key, null); continue; }
      if (plan === 'ask') {
        const when = kept.at ? new Date(kept.at).toLocaleString() : 'before';
        const why = sameText(kept.base, Q.snapshot) ? 'They were made in another window.' : 'The sequence was changed since then: using them puts the older version back.';
        const choice = await ask('Changes that were never written', `This sequence has changes of ${when} that are not in the song. ${why}`,
          [{ label: 'Decide later', value: false }, { label: 'Throw away', value: 'drop' }, { label: 'Use them', value: 'use', primary: true }]);
        if (Q.opened !== opened) return;
        if (choice === 'drop') { store(key, null); continue; }
        if (choice !== 'use') continue;
      }
      let text = kept.text, lost = 0;
      // the clicks that the server had not answered when the page went are made now, in their order
      for (const ops of kept.pending) {
        try { text = (await textEdits(text, ops)).text; } catch { lost++; }
        if (Q.opened !== opened) return;
      }
      if (key !== own) store(key, null);
      take(text, kept.pattern);
      toast(lost ? `Your changes are back, but ${lost} of the last clicks could not be made again.` : 'Your changes are back.');
      soon();
      return;
    }
  }

  // the Playlist changed the file of this sequence: the editor shows it, or asks when it has changes of its own
  document.addEventListener('ample:sequence-file', ({ detail }) => {
    if (!Q.seq || Q.embedded || Q.path !== detail.path || writing) return;
    if (dirty() || queue.busy()) Q.conflict = { text: detail.text, version: detail.version };
    else if (!sameText(detail.text, Q.snapshot)) { Q.snapshot = detail.text; Q.version = detail.version; take(detail.text, null); outsideSaved(detail.text); }
    draft();
    paint();
  });
  addEventListener('pagehide', () => { draft(); now().catch(() => {}); left = true; });
  addEventListener('pageshow', () => { left = false; });
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') now().catch(() => {}); });

  return {
    soon, now, look, settle, recover,
    /** An edit goes to the server: the draft holds it until the answer is there. Gives back what ends that. */
    started(ops) { pending.push(ops); draft(); return () => { const at = pending.indexOf(ops); if (at >= 0) pending.splice(at, 1); }; },
    /** A write begins; give back what ends it. While it runs the song that changes is our own doing. */
    writing() { clearTimeout(timer); writing = true; paint(); return () => { writing = false; draft(); look(); }; },
    busy: () => writing,
    /** The text in the song is not the one this editor knows: refuse to write over it. */
    mine() {
      const text = inSong();
      if (text === null || sameText(text, Q.snapshot) || sameText(text, Q.seq.text)) return;
      Q.conflict = { text };
      throw new Error('Another window changed this sequence.');
    },
    /** The editor closes: no timer of it runs on; forget throws the draft away too. */
    stop({ forget = false } = {}) {
      clearTimeout(timer); pending.length = 0;
      if (forget && Q.blockId) store(draftKey(where(), tab), null);
      try { sessionStorage.removeItem(OPEN); } catch { /* storage may be blocked */ }
    },
    /** Remembers that the sequencer of this block is open, so a reload opens it again. */
    opened() { try { sessionStorage.setItem(OPEN, JSON.stringify({ song: S.path, block: Q.blockId })); } catch { /* storage may be blocked */ } },
    words: () => savedWords({
      embedded: Q.embedded, dirty: dirty() || queue.busy(), keeping: writing, error: Q.keepError ?? '', proposal: !!Q.proposal, conflict: !!Q.conflict, songDirty: songDirty(),
      staged: !!Q.wroteLive, locked: locked(),
    }),
  };
}

/** The block whose sequencer was open in this window before the page was read again, once; null when there was none, or it was another song. */
export function openBefore(song) {
  try {
    const kept = JSON.parse(sessionStorage.getItem(OPEN) ?? 'null');
    if (!kept || kept.song !== song || !reloaded()) return null;
    sessionStorage.removeItem(OPEN);
    return kept.block;
  } catch { return null; }
}

/** The state in the bar: the words, and the buttons that go with a problem. */
export function savedState(keeper, { onRetry, onKeep, onTakeBack }) {
  const words = keeper.words();
  const node = el('span', { id: 'sq-saved', className: `sqsaved ${words.id}`, role: 'status' }, [el('span', { textContent: words.text })]);
  node.dataset.state = words.id;
  const button = (id, textContent, onclick) => el('button', { id, textContent, onclick });
  if (words.id === 'error') node.append(button('sq-retry', 'Retry', onRetry));
  if (words.id === 'proposal') node.append(button('sq-proposal-keep', 'Keep it', onKeep), button('sq-proposal-back', 'Take it back', onTakeBack));
  if (words.id === 'conflict') {
    node.append(button('sq-conflict-mine', 'Keep mine', () => keeper.settle(true)), button('sq-conflict-theirs', 'Use the other one', () => keeper.settle(false)));
  }
  return node;
}
