// What a person chose for the tracker editor, kept in this browser: the key scheme, own keys, and how typing behaves. Every open tracker reads the same settings.
// The twin of src/Ample.Serendipity/Tracker/TrackerEditorSettings.cs. @ample:tracker-settings
import { FORBIDDEN, KEY_ROWS, keyClashes, keysOf, SCHEMES } from '../../lib/tracker-host/keys.mjs';
import { ask, choiceRow } from './dialogs.js';
import { el } from './dom.js';
import { line, tool } from './parts.js';

const PLACE = 'ample.tracker', listeners = new Set();
const whole = (v, low, high, usual) => (Number.isFinite(v) ? Math.min(high, Math.max(low, Math.round(v))) : usual);
const keysIn = (text) => String(text ?? '').split(' ').filter(Boolean);
const isKey = (text) => /^(?:(?:Ctrl|Alt|Shift)\+){0,3}(?:[^\s+]|\+|[A-Z][A-Za-z]+|F\d{1,2}|\[\w+\])$/.test(text);
export const SCHEME_NAMES = Object.freeze({ ample: 'AMPLE', openmpt: 'OpenMPT', ft2: 'FastTracker 2', it: 'Impulse Tracker' });

/** Holds the values to known ones: what is stored may be anything. */
export function normalSettings(from) {
  const given = from && typeof from === 'object' ? from : {}, ownKeys = {};
  for (const [id, keys] of Object.entries(given.ownKeys && typeof given.ownKeys === 'object' ? given.ownKeys : {})) {
    if (KEY_ROWS.some((r) => r.id === id)) ownKeys[id] = keysIn(keys).filter((k) => !FORBIDDEN.includes(k)).join(' ');
  }
  return Object.freeze({
    scheme: SCHEMES.includes(given.scheme) ? given.scheme : SCHEMES[0], ownKeys, hear: given.hear !== false, keepTiming: given.keepTiming === true,
    recordOff: given.recordOff === true, wrapOrders: given.wrapOrders === true,
    chordChannels: whole(given.chordChannels, 1, 32, 4), fontSize: whole(given.fontSize, 9, 24, 13), hexRows: given.hexRows === true,
  });
}

let now = null;
function stored() { try { return JSON.parse(localStorage.getItem(PLACE) ?? '{}'); } catch { return {}; } }

/** The settings that every open tracker reads. */
export const trackerSettings = () => (now ??= normalSettings(stored()));

/** Changes some of them. */
export function changeSettings(change) {
  now = normalSettings({ ...trackerSettings(), ...change });
  try { localStorage.setItem(PLACE, JSON.stringify(now)); } catch { /* a private window keeps them until it closes */ }
  listeners.forEach((f) => f(now));
}

/** Calls f after a change; gives back what stops that. */
export function onSettings(f) { listeners.add(f); return () => listeners.delete(f); }

/** Gives a command other keys, unless another command has one of them: why not, or null when it is done. */
export function trySetKeys(id, keys) {
  const list = keysIn(keys), kept = list.find((k) => FORBIDDEN.includes(k)), unknown = list.find((k) => !isKey(k)), { scheme, ownKeys } = trackerSettings();
  if (kept) return `${kept} belongs to Windows or the browser.`;
  if (unknown) return `"${unknown}" is no key. Write for example Ctrl+Up, Shift+F6 or Delete.`;
  const before = keyClashes(scheme, ownKeys), next = { ...ownKeys, [id]: list.join(' ') }, clash = keyClashes(scheme, next).find((c) => !before.includes(c));
  if (clash) return `Another command has that key: ${clash}.`;
  changeSettings({ ownKeys: next });
  return null;
}

/** The window with the settings and the keys. */
export async function openSettings() {
  const s = trackerSettings(), said = el('p', { className: 'tkwrong', role: 'alert', hidden: true });
  const say = (text) => { said.textContent = text ?? ''; said.hidden = !text; };
  const tick = (key, text) => {
    const box = el('input', { type: 'checkbox', checked: s[key], onchange: () => changeSettings({ [key]: box.checked }) });
    return el('label', { className: 'tkcheck' }, [box, document.createTextNode(` ${text}`)]);
  };
  const count = (key, text, low, high) => {
    const box = el('input', { type: 'text', inputMode: 'numeric', value: String(s[key]), 'aria-label': text });
    const put = () => {
      const n = /^\d+$/.test(box.value.trim()) ? Number(box.value) : NaN;
      if (n >= low && n <= high) { say(null); changeSettings({ [key]: n }); } else { say(`${text}: a whole number from ${low} to ${high}.`); box.value = String(trackerSettings()[key]); }
    };
    box.onchange = put;
    return choiceRow(text, box);
  };
  const rows = el('div', { className: 'tkkeys', tabIndex: 0, role: 'group', 'aria-label': 'Keys' });
  const list = () => {
    const { scheme, ownKeys } = trackerSettings();
    rows.replaceChildren(...KEY_ROWS.map((r) => {
      const box = el('input', { type: 'text', value: keysOf(r, scheme, ownKeys), 'aria-label': `Keys of ${r.title}`, spellcheck: false });
      box.onchange = () => { const why = trySetKeys(r.id, box.value.trim()); say(why); if (why) box.value = keysOf(r, trackerSettings().scheme, trackerSettings().ownKeys); };
      box.onkeydown = (e) => { if (e.key === 'Escape') { box.value = keysOf(r, trackerSettings().scheme, trackerSettings().ownKeys); say(null); e.stopPropagation(); e.preventDefault(); } };
      return choiceRow(r.title, box);
    }));
  };
  const scheme = el('select', { 'aria-label': 'Key scheme' }, SCHEMES.map((id) => el('option', { value: id, textContent: SCHEME_NAMES[id], selected: id === s.scheme })));
  scheme.onchange = () => { changeSettings({ scheme: scheme.value }); list(); };
  list();
  await ask('Tracker settings', 'They count for every tracker in this browser.', [{ label: 'Close', value: true, primary: true }], [
    choiceRow('Keys as in', scheme), tick('hear', 'Hear a note that is typed'), tick('keepTiming', 'Notes that are played along keep the ticks they came late'),
    tick('recordOff', 'Letting go of a key that is played along writes the end of the note'),
    tick('wrapOrders', 'The cursor goes on in the next pattern'), tick('hexRows', 'Row numbers in hexadecimal'), count('chordChannels', 'Channels for a chord', 1, 32),
    count('fontSize', 'Size of the text', 9, 24), line('Several keys are divided by spaces. Empty is no key.'), rows,
    tool('Usual keys', 'Put the usual keys back', 'Forgets the keys that you changed', () => { changeSettings({ ownKeys: {} }); say(null); list(); }), said,
  ]);
}
