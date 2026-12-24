// The keys of the computer play notes, everywhere on the page: the same road as a click on the keyboard on the screen, so a take, Hold and the scale work by themselves.
// The keyboard dock gets a button "Keys: on" and the letters on its keys from here (its own file belongs to the MIDI work). Typing in a text field, the code or a dialog
// plays nothing, and neither does a key with Ctrl, Alt or Meta. @ample:typing-keys
import { el } from './ui.js';
import { behaviour, onBehaviour, setBehaviour } from './workflow.js';
import { keysBelongTo } from './keymap.js';
import { player } from './keys-play.js';
import { closeKeysDock, keysDockOpen, openKeysDock } from './keys-dock.js';
import { TWO_ROWS, capOf, octaveKeysText, octaveStep, typingCaps, typingNote } from '../lib/typing-layout.mjs';

const LAYOUT = TWO_ROWS;   // as the letters of AMPLE Jam; the choice of `typing.layout` is one of the native Studio
const held = new Map();    // the place of a key -> the pitch it plays
let started = false, map = null, button = null, watch = null;

const dock = () => document.querySelector('#keys-dock');
const pianoKeys = () => [...(dock()?.querySelectorAll('.vkb-key[data-pitch]') ?? [])];
const pitches = () => pianoKeys().map((key) => Number(key.dataset.pitch));
const firstPitch = () => { const all = pitches(); return all.length ? Math.min(...all) : 48; };

/** Whether the letters play now: they are on and the keyboard is open. */
export const typingKeysOn = () => keysDockOpen() && behaviour('keys.typing') === 'on';

const writes = (node) => node instanceof Element
  && (node.isContentEditable || Boolean(node.closest('input, textarea, select, [contenteditable="true"], .cm-editor')));
/** A place with note letters of its own: AMPLE Jam while its own typing is on, and the pattern of the tracker. */
const ownLetters = (node) => node instanceof Element && Boolean(node.closest('dialog.mls-panel[data-typing="1"], .tkgrid'));
const inDialog = () => { const modal = document.querySelector('dialog:modal'); return Boolean(modal) && !modal.contains(dock()); };
const quiet = (target) => writes(target) || ownLetters(target) || inDialog();

const light = (pitch, on) => pianoKeys().find((key) => Number(key.dataset.pitch) === pitch)?.classList.toggle('typed', on);

/** Whether this key press is one for the piano. */
function takes(event) {
  if (!typingKeysOn() || event.ctrlKey || event.altKey || event.metaKey || quiet(event.target)) return false;
  return octaveStep(event.code) !== 0 || typingNote(event.code, LAYOUT, firstPitch()) !== null;
}

function letGo(code) {
  const pitch = held.get(code);
  if (pitch === undefined) return;
  held.delete(code);
  player.off(pitch);
  light(pitch, false);
}

/** Ends every note that a key of the computer still holds. */
export function releaseTypingKeys() { for (const code of [...held.keys()]) letGo(code); }

function down(event) {
  if (event.defaultPrevented || !takes(event)) return;
  event.preventDefault();
  event.stopPropagation();   // a letter that plays is no shortcut
  if (event.repeat || held.has(event.code)) return;
  const step = octaveStep(event.code);
  if (step !== 0) {
    releaseTypingKeys();
    dock()?.querySelector(`.vkb-bar [aria-label="Keyboard octave ${step > 0 ? 'up' : 'down'}"]`)?.click();
    return;
  }
  const pitch = typingNote(event.code, LAYOUT, firstPitch());
  held.set(event.code, pitch);
  light(pitch, true);
  player.on(pitch, 100);
}

function paint() {
  if (!button) return;
  const on = typingKeysOn(), typing = on && quiet(document.activeElement);
  button.textContent = on ? 'Keys: on' : 'Keys: off';
  button.setAttribute('aria-pressed', String(on));
  button.classList.toggle('on', on);
  button.classList.toggle('dim', typing);
  button.title = typing ? 'The keys play notes again when you leave the text field'
    : on ? `Your keyboard plays notes. Shortcuts of one letter do not work now. Press ${octaveKeysText(map)} to change the octave.`
      : 'Play notes with the letters of your keyboard';
  paintCaps();
}

function paintCaps() {
  const root = dock();
  if (!root) return;
  for (const old of root.querySelectorAll('.vkb-cap')) old.remove();
  if (!typingKeysOn()) return;
  const keys = new Map(pianoKeys().map((key) => [Number(key.dataset.pitch), key])), all = [...keys.keys()];
  if (!all.length) return;
  for (const cap of typingCaps(LAYOUT, Math.min(...all), Math.max(...all))) {
    keys.get(cap.pitch)?.append(el('i', { className: `vkb-cap ${cap.row}`, textContent: capOf(cap.code, map), 'aria-hidden': 'true' }));
  }
}

// the button and the letters, put into the dock when it opened
function mount() {
  const root = dock(), head = root?.querySelector('.keys-head');
  watch?.disconnect();
  if (!head) { releaseTypingKeys(); button = null; watch = null; return; }
  if (!root.contains(button)) {
    button = el('button', { type: 'button', className: 'vkb-btn keys-typing', onclick: () => setTypingKeys(!typingKeysOn()) });
    head.insertBefore(button, head.querySelector('.keys-sound'));
  }
  const surface = root.querySelector('.vkb-keys');
  watch = new MutationObserver(() => { releaseTypingKeys(); paintCaps(); });   // another range: other keys under the letters
  if (surface) watch.observe(surface, { childList: true });
  paint();
}

/** Switches the letters on (and opens the keyboard, so it shows which letter plays what) or off; the choice is kept. */
export function setTypingKeys(on) {
  if (on && !keysDockOpen()) openKeysDock();
  if (!on) releaseTypingKeys();
  setBehaviour('keys.typing', on ? 'on' : 'off');
  mount();
}
/** The command "Play notes with the computer keyboard" (typing-keyboard). */
export function toggleTypingKeys() { startTypingKeys(); setTypingKeys(!typingKeysOn()); }

/** Closes the keyboard and lets go of every note. */
export function closeTypingKeys() { releaseTypingKeys(); closeKeysDock(); }

/** Listens on the page; once is enough. main.js calls it next to initKeysDock(). */
export function startTypingKeys() {
  if (started) return;
  started = true;
  keysBelongTo(takes);
  window.addEventListener('keydown', down, true);
  window.addEventListener('keyup', (event) => letGo(event.code), true);
  window.addEventListener('blur', releaseTypingKeys);
  document.addEventListener('visibilitychange', releaseTypingKeys);
  document.addEventListener('focusin', paint);
  document.addEventListener('focusout', () => setTimeout(paint, 0));
  onBehaviour(paint);
  // the dock tells the button of the top bar when it opens and closes
  const top = document.querySelector('#btn-keys');
  if (top) new MutationObserver(mount).observe(top, { attributes: true, attributeFilter: ['aria-pressed'] });
  navigator.keyboard?.getLayoutMap?.().then((found) => { map = found; paint(); }).catch(() => { /* the letters of a qwerty keyboard then */ });
  mount();
}
