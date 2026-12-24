// Per-project Studio state that travels with the project (GET/POST /api/project/ui-state, kept in .ample/ui-state.json): MIDI-learn bindings and parameter snapshots.
// Values saved earlier in this browser's localStorage are moved into it once. Reads are synchronous after loadUiState() has resolved; writes are batched. @ample:ui-state
import { api } from './api.js';
import { S, subscribe } from './store.js';
import { mergeKeys } from '../lib/merge-keys.mjs';

let state = null, base = {}, loading = null, timer = 0, of = null, watches = false;   // base: what was read or written last; of: the project it belongs to
const OLD = { learn: 'ample.midi.learn', snapshots: 'ample.snapshots' }, reloads = new Set();
const copy = (value) => JSON.parse(JSON.stringify(value));
const read = async () => { try { return (await api.get('/api/project/ui-state')) || {}; } catch { return {}; /* none yet */ } };

/** Hears that another project was opened in this page: what was read belongs to the one before. */
export const onUiProject = (listener) => { reloads.add(listener); return () => reloads.delete(listener); };
function follow() {
  const now = S.project?.id ?? null;
  if (now === of || now === null) return;
  const other = of !== null;
  of = now;
  if (!other) return;   // the first one
  clearTimeout(timer); timer = 0; state = null; base = {}; loading = null;   // nothing of the old project is written into the new one
  for (const listener of [...reloads]) listener();
}

/** Loads the state (once per project) and migrates the old localStorage values. Resolves to the object. */
export function loadUiState() {
  if (!watches) { watches = true; subscribe(follow); }
  follow();
  if (loading) return loading;
  const mine = (async () => {
    const server = await read();
    if (loading !== mine) return loadUiState();   // another project came in between
    base = copy(server); state = { ...server, ...(state || {}) };
    let moved = false;
    for (const [key, old] of Object.entries(OLD)) {
      try {
        const text = localStorage.getItem(old);
        if (text && state[key] === undefined) { state[key] = JSON.parse(text); moved = true; }
        if (text) localStorage.removeItem(old);
      } catch { /* unreadable or blocked: nothing to move */ }
    }
    if (moved) save();
    return state;
  })();
  loading = mine;
  return loading;
}
/** The value of a key (undefined before the load has finished). */
export const getUiKey = (key) => state?.[key];
/** Sets a key and writes what changed soon (a burst of changes is one write). */
export function setUiKey(key, value) {
  state ||= {};
  state[key] = value;
  save();
}
/** Another tab can have written since: only what this page changed is changed. */
async function write() {
  if (!state) return;
  const project = of, saved = await read();
  if (project !== of || !state) return;
  const next = mergeKeys(base, state, saved, 2), mine = copy(state);
  try { await api.post('/api/project/ui-state', next); } catch { return; /* the next write has these changes too */ }
  if (project === of) base = mine;   // what another tab wrote is not known here, so it is never taken for something that was removed here
}
let writing = Promise.resolve();
const writeNext = () => { writing = writing.then(write, write); return writing; };
function save() { clearTimeout(timer); timer = setTimeout(writeNext, 400); }
export const flushUiState = () => { clearTimeout(timer); return writeNext(); };
