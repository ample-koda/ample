// The keys of AMPLE in one place (GUI flow 10): a registry of commands (id, label, what it does), the key sets (web/lib/key-sets.mjs; the workflow of the person says which one),
// the keys of the person on top of them (localStorage `ample.keymap`: { "<command id>": ["Ctrl+K"] }; the keys sheet has a Change button per command), the sheet that lists
// them (? or F1) and the command palette (Ctrl+Shift+P).
import { el, toast } from './ui.js';
import { S, flat, readOnly } from './store.js';
import { behaviour, onBehaviour, setBehaviour } from './workflow.js';
import { clashes, commandId, KEY_SETS, KEY_SET_TITLES, keyText, scopeOf, scopesMeet, setKeysOf } from '../lib/key-sets.mjs';
import { emptyText, findEntries } from '../lib/command-search.mjs';
import { arrange } from '../lib/thing-menu.mjs';
import { openLeft } from './layout.js';
import { frame } from './phone-frame.js';
import { V } from './views.js';
import { leavesSpace } from './keep-focus.js';

export { keyText };

const commands = new Map();
const STORE = 'ample.keymap';
const readOverrides = () => { try { return JSON.parse(localStorage.getItem(STORE) || '{}') || {}; } catch { return {}; } };

/**
 * One command. `words` are other names people look for it by. `why` gives the reason it cannot run now, or null. `late` lets the control that has the focus go first (a plain key,
 * or a key an editor also has). `allow` says whether a key press counts. `fixed` is a key another part looks up itself (the roll): it is listed, and cannot be changed here.
 * @param {{ id: string, label: string, group?: string, keys?: string[], words?: string[], scope?: string, why?: () => string|null, late?: boolean,
 *   allow?: (event: KeyboardEvent) => boolean, fixed?: boolean, keySets?: Object, run: () => void }} command
 */
export function registerCommand(command) { commands.set(command.id, { group: 'General', keys: [], words: [], ...command }); }
export const listCommands = () => [...commands.values()];

// The actions of the thing that is chosen in the view that has the focus: the palette lists them with the name of the thing in front (the same rows as its menu).
const thingProviders = new Map();
/** `provider()` gives `{ name, plan, items }` of the chosen thing of a view, or null when the view is not the one in front. */
export function registerThingActions(id, provider) { thingProviders.set(id, provider); }
function thingEntries() {
  const out = [];
  for (const provider of thingProviders.values()) {
    const thing = provider();
    if (!thing) continue;
    for (const action of arrange(thing.plan, thing.items).actions) {
      const item = action.item ?? {};
      if (item.colour || !item.fn) continue;
      const why = item.reason || (item.disabled ? 'Not possible now' : readOnly() && item.edits ? 'The song is read-only' : null);
      const hint = action.inside || action.keys || 'action';
      out.push({ label: `${thing.name}: ${action.name}`, words: [action.inside, 'menu'], hint, kind: 'action', why, run: () => (why ? toast(why) : item.fn()) });
    }
  }
  return out;
}
/** The set of keys that holds now: `ample` or `nectar`. */
export const keySet = () => behaviour('keys.profile');
/** The keys a command has when the person changed nothing: those of the set, else the ones it was registered with. */
export const firstKeysOf = (id) => {
  const command = commands.get(commandId(id));
  return command?.keySets?.[keySet()] ?? setKeysOf(keySet(), id) ?? command?.keys ?? [];
};
/** The keys a command answers to: the person's own, else those of the set. */
export function keysOf(id) { const own = readOverrides()[commandId(id)]; return Array.isArray(own) ? own : firstKeysOf(id); }
/** The keys of a command for in a sentence or a tooltip: " (Ctrl+B)", or nothing when it has none. */
export const keyHint = (id) => { const [first] = keysOf(id); return first ? ` (${first})` : ''; };
/** Whether a key press is one of the keys of a command. With anyShift a held Shift does not matter. */
export function pressed(id, event, { anyShift = false } = {}) {
  const text = keyText(event);
  return keysOf(id).some((key) => key === text || (anyShift && event.shiftKey && key === text.replace('Shift+', '')));
}
const keyListeners = new Set();
/** Runs the listener when the keys changed (another set, an own key); gives back what ends it. */
export function onKeys(listener) { keyListeners.add(listener); return () => keyListeners.delete(listener); }
const tellKeys = () => { for (const listener of [...keyListeners]) listener(); };
/** The screen is the keys sheet: remap one command (an empty list switches it off, null gives the keys of the set back). */
export function setKeys(id, keys) {
  const all = readOverrides();
  if (keys === null) delete all[commandId(id)]; else all[commandId(id)] = keys;
  try { localStorage.setItem(STORE, JSON.stringify(all)); } catch { /* storage may be blocked */ }
  tellKeys();
}
const scopeOfCommand = (id) => commands.get(id)?.scope ?? scopeOf(id);
/** Another command (or an always-there key) that already answers to this key text where this command works, or null. */
export function keyConflict(id, key) {
  const other = listCommands().find((c) => c.id !== id && !c.fixed && keysOf(c.id).includes(key) && scopesMeet(scopeOfCommand(c.id), scopeOfCommand(id)));
  if (other) return other.label;
  const fixed = FIXED.find(([k]) => k.split(' / ').includes(key));
  return fixed ? fixed[1] : null;
}
/** The commands that share a key with another one (a person's own keys can do that after an older save), by id. */
const clashing = () => new Set(clashes(listCommands().filter((c) => !c.fixed).map((c) => c.id), keysOf, scopeOfCommand).flatMap((c) => c.ids));
const owners = [];
/** A view with keys of its own: owns(event) says whether it takes this key now, and then no shortcut of the page runs. */
export function keysBelongTo(owns) { owners.push(owns); }
let capturing = null;   // while a key is being chosen for a command: (event) => void
/** Runs a command, by the id of this page or by the name both Studios have for it ("view-rack"). `how.show`: a view is shown, never folded away. */
export function runCommand(id, how = {}) {
  const command = commands.get(commandId(id));
  if (!command) return false;
  const why = command.why?.();
  if (why) { toast(why); return true; }
  try { Promise.resolve(command.run(how)).catch((error) => { if (!error?.toasted) toast(error?.message || String(error)); }); } catch (error) { toast(error?.message || String(error)); }
  return true;
}

// ---- the parts of the page that do the same thing each in their own way: duplicate, deselect ----
const parts = new Map();   // scope -> { active(), duplicate(), deselect() }
/**
 * A part of the page says how it does the commands every part has. `active()` tells whether it has the keys now (it was used last); the first part that is active runs.
 * Gives back what ends it.
 */
export function commandsOf(scope, part) { parts.set(scope, part); return () => { if (parts.get(scope) === part) parts.delete(scope); }; }
function inPart(name, none) {
  const part = [...parts.values()].find((p) => p.active?.() && p[name]);
  if (part) return part[name]();
  toast(none);
  return undefined;
}

/** Runs a function of another module; says what is missing when this AMPLE does not have it. */
export async function call(file, name, missing, ...args) {
  let module = null;
  try { module = await import(file); } catch (error) { console.warn('command', file, error); }
  if (typeof module?.[name] !== 'function') { toast(missing); return undefined; }
  return module[name](...args);
}

const typingIn = (target) => target instanceof HTMLElement && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName) || !!target.closest?.('.cm-editor'));
// a key pressed once more folds the panel away; what a person chose by name (`show`) is shown, also when it was there already
const clickTab = (name, show = false) => {
  if ((name === 'mixer' || name === 'playlist') && frame()) { showPart(name, true).catch((error) => toast(error.message)); return; }
  const tab = [...document.querySelectorAll('#btabs button[data-t]')].find((b) => b.dataset.t === name);
  if (!tab) toast('That view is not available here.');
  else if (!show || !tab.classList.contains('on') || document.querySelector('#bottom').classList.contains('min')) tab.click();
  if (tab && !frame()) document.dispatchEvent(new CustomEvent('ample:place'));   // a panel over the work goes, also on a tablet
};
const selectedNode = () => flat().nodes.find((n) => S.selSet?.has?.(n.id) || n.id === S.sel);
// a window of the page over the song (AMPLE Jam, a panel of a block) has Space for itself; in the layout of Nectar those windows float beside the song and Space plays it
const noWindow = () => !document.querySelector(behaviour('layout') === 'nectar' ? 'dialog:modal' : 'dialog[open]');
const onControl = (target) => target instanceof HTMLElement && !leavesSpace(target) && (typingIn(target) || ['BUTTON', 'A'].includes(target.tagName) || !!target.closest?.('[role="slider"]'));
const nectarLayout = () => behaviour('layout') === 'nectar';
const showPart = (part, show = false) => import('./nectar-layout.js').then((m) => (show ? m.showPart : m.togglePart)(part));
// on a phone a view command goes where the button of the bar or rail goes, in every workflow
const partsInPlace = () => nectarLayout() || Boolean(frame());
/** F6 in the lanes: shows, takes or hides the rack; a song without one gets it here when the person has chosen that (rack.open). */
async function showRack(show) {
  await showPart('rack', show);
  if (behaviour('rack.open') !== 'make' || (await import('./nectar-layout.js')).activePart() !== 'rack') return;
  let rack = null;
  try { rack = await import('./rack.js'); } catch (error) { console.warn('rack', error); }   // the place of the rack says what is missing
  if (rack?.hasRack && !rack.hasRack()) await rack.makeRack();
}

registerCommand({ id: 'palette', label: 'Command palette: go to a block or run a command (Ctrl+K stays Koda)', words: ['search', 'find a command'], run: () => openPalette() });
registerCommand({ id: 'help.keys', label: 'Show the keys', words: ['shortcuts', 'keyboard'], run: () => openSheet() });
registerCommand({ id: 'view.playlist', group: 'Views', label: 'Playlist (the arrangement)', words: ['timeline', 'song view', 'tracks'],
  run: ({ show } = {}) => (partsInPlace() ? showPart('playlist', show) : clickTab('arr', show)) });
registerCommand({ id: 'view.sequencer', group: 'Views', label: 'Channel rack (the sequencer of the selected block, or the rack of the song)',
  words: ['sequencer', 'step sequencer', 'patterns', 'drum steps'],
  run: ({ show } = {}) => {
    if (partsInPlace()) return showRack(show);
    document.dispatchEvent(new CustomEvent('ample:place', { detail: 'rack' }));
    return import('./sequencer.js').then((m) => m.openRack({ show }));
  } });
registerCommand({ id: 'view.tracker', group: 'Views', label: 'Tracker of the selected block (or the first one)', words: ['pattern editor', 'module'], run: () => {
  const node = selectedNode()?.tpl === 'tracker' ? selectedNode() : flat().nodes.find((n) => n.tpl === 'tracker');
  if (!node) { toast('There is no tracker block in this song.'); return undefined; }
  return import('./tracker.js').then((m) => m.openTracker(node.id));
} });
registerCommand({ id: 'view.jam', group: 'Views', label: 'AMPLE Jam of the selected clip', words: ['piano roll', 'notes', 'midi editor'], run: async () => {
  return call('./roll-views.js', 'openRollFor', 'Select a MIDI clip first.');
} });
// the search of the library that is shown: the Components tab has its own (#clib-q); the block library's search is hidden then and took the key for nothing (bug 19)
const shownSearch = () => ['#nectar-browser input[type="search"], #nectar-browser input', '#clib-q', '#lib-q']
  .flatMap((q) => [...document.querySelectorAll(q)]).find((box) => box.offsetParent !== null) ?? null;
/** Puts the cursor in the search box of the library, and first shows the library when another tab of the left panel is open or the panel is closed. */
export function focusLibrarySearch(text = null) {
  if (V.mode === 'nectar') document.dispatchEvent(new CustomEvent('ample:show-part', { detail: 'browser' }));
  else if (nectarLayout() && text === null) {   // another view than the lanes: the sounds have a tab in the left panel there
    openLeft();
    call('./sound-browser.js', 'focusSounds', 'The sounds are not part of this AMPLE yet.');
    return;
  }
  let box = shownSearch();
  if (!box) {
    openLeft();
    document.querySelector('#ltabs button[data-l="lib"]')?.click();
    box = shownSearch() ?? document.querySelector('#lib-q');
  }
  if (!box) return;
  if (text !== null) { box.value = text; box.dispatchEvent(new Event('input', { bubbles: true })); }
  box.focus();
  box.select?.();
}
registerCommand({ id: 'view.browser', group: 'Views', label: 'Block library: search', words: ['browser', 'plugins', 'instruments', 'sounds', 'samples'], run: () => focusLibrarySearch() });
registerCommand({ id: 'view.mixer', group: 'Views', label: 'Mixer', words: ['faders', 'volume', 'levels'], 
  run: ({ show } = {}) => (partsInPlace() ? showPart('mixer', show) : clickTab('mixer', show)) });

// keys that work without this registry: every editor has its own step back and its own save, so they stay the same everywhere (listed on the sheet so they can be found)
const FIXED = [
  ['Ctrl+Enter', 'Code editor: apply and build what Live Preview listens to'],
  ['Ctrl+Shift+Enter', 'Code editor: run the waiting Live Preview build now'],
  ['Ctrl+Shift+Space', 'Code editor: Live Preview, listen or stop'],
  ['Ctrl+S', 'Save'],
  ['Ctrl+Shift+S', 'Save all'],
  ['Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z', 'Undo / redo'],
  ['Esc', 'Close the window that was used last'],
];

// Build with its key was fixed until 2026-12-23 and stood beside an own key of `build`; a person who had chosen an own key keeps both
const KEPT = 'ample.keymap.build';
function keepBuildKey() {
  try {
    if (localStorage.getItem(KEPT)) return;
    localStorage.setItem(KEPT, '1');
    const own = readOverrides();
    if (Array.isArray(own.build) && !own.build.includes('Ctrl+B')) setKeys('build', [...own.build, 'Ctrl+B']);
  } catch { /* storage may be blocked */ }
}

/** The commands of the song and of the transport. main.js gives the functions behind its own buttons, so there is no second version of them. */
export function registerSongCommands({ playOrStop, build, stop }) {
  const noSong = () => (S.path ? null : 'Open a song first.');
  const soon = 'This is not part of this AMPLE yet.';
  const bar = (name) => () => call('./transport-bar.js', name, soon);
  const song = (name) => () => call('./song-commands.js', name, soon);
  const add = (id, group, label, words, run, more = {}) => registerCommand({ id, group, label, words, run, ...more });
  add('play-pause', 'Song', 'Play or stop the song', ['start', 'pause', 'listen'], playOrStop, { late: true, allow: (e) => noWindow() && !onControl(e.target) });
  add('build', 'Song', 'Build the song', ['render', 'compile'], build, { late: true, allow: noWindow });
  add('stop', 'Song', 'Stop', ['halt', 'silence'], stop);
  add('pattern-song', 'Song', 'Play the pattern or the song', ['pattern mode', 'song mode', 'loop the pattern'], bar('togglePatternSong'), { late: true });
  add('record', 'Song', 'Record', ['recording', 'midi', 'microphone', 'take'], bar('armRecord'), { late: true, why: noSong });
  add('metronome', 'Song', 'Metronome', ['click', 'tempo'], bar('toggleMetronome'));
  add('count-in', 'Song', 'Count-in', ['countdown', 'click', 'tempo'], bar('toggleCountIn'));
  add('tempo', 'Song', 'Set the tempo', ['bpm', 'speed', 'beats per minute'], song('focusTempo'), { why: noSong });
  add('typing-keyboard', 'Song', 'Play notes with the computer keyboard', ['typing keyboard', 'piano', 'notes'], () => call('./typing-keys.js', 'toggleTypingKeys', soon));
  add('new-song', 'File', 'New song', ['create', 'new project', 'template'], song('newSong'));
  add('new-song-template', 'File', 'New song from template...', ['beat', 'template'], song('newSongFromTemplate'));
  add('open-project', 'File', 'Open a project...', ['projects', 'folder', 'load'], song('openProjectList'));
  add('save', 'File', 'Save', ['write', 'store'], song('saveSong'), { why: noSong });
  add('save-all', 'File', 'Save all', ['write', 'store'], song('saveAllFiles'));
  add('save-new-version', 'File', 'Save a new version (song_2, song_3 ...)', ['version', 'copy', 'save as'], song('saveNewVersion'), { why: noSong });
  add('export-wav', 'File', 'Export the song as WAV...', ['export', 'render', 'bounce', 'audio', 'download'], song('exportWav'), { why: noSong });
  add('export-mp3', 'File', 'Export the song as MP3...', ['export', 'render', 'bounce', 'audio', 'download'], song('exportMp3'), { why: noSong });
  add('export-options', 'File', 'WAV export options...', ['export', 'bit depth', 'dither', 'limiter'], song('exportOptions'));
  add('import-project', 'File', 'Bring a song from another program (MIDI and audio)...', ['import', 'migrate', 'midi', 'stems', 'wav'],
    () => call('./migrate-song.js', 'openMigration', soon));
  add('undo', 'Edit', 'Undo', ['step back'], song('undoStep'), { keys: [] });
  add('redo', 'Edit', 'Redo', ['step forward'], song('redoStep'), { keys: [] });
  add('duplicate', 'Edit', 'Duplicate the selection', ['copy', 'repeat', 'clone'], () => inPart('duplicate', 'Select something first (Ctrl+A).'), { late: true });
  add('deselect', 'Edit', 'Deselect', ['clear the selection', 'select nothing'], () => inPart('deselect', 'Nothing is selected.'), { late: true });
  add('close-windows', 'Views', 'Close the loose windows', ['close all', 'windows'], song('closeWindows'));
  add('workflow-settings', 'Settings', 'Workflow, layout and keys...', ['ample', 'nectar', 'preferences', 'mouse', 'settings'],
    () => call('./workflow-settings.js', 'openWorkflowSettings', soon));
  add('project-settings', 'Settings', 'Project settings...', ['preferences', 'options'], song('openProjectSettings'));
  // the tabs of the bottom panel, by the names they have on the page
  for (const tab of document.querySelectorAll('#btabs button[data-t]')) {
    const name = tab.dataset.t, label = tab.textContent.trim();
    if (['mixer', 'arr'].includes(name)) continue;   // they have a command of their own
    add(`tab.${name}`, 'Views', label, name === 'log' ? ['build log', 'errors'] : name === 'hist' ? ['versions', 'undo list'] : [], ({ show } = {}) => clickTab(name, show));
  }
}

/** The keys of the board; canvas.js asks pressed() for them, so they are listed and can be changed here. */
export function registerBoardCommands(run, why) {
  const add = (id, label, words = []) => registerCommand({
    id, group: 'Board', label, words, late: true, allow: () => false, why: () => why(id), run: () => run(id),
  });
  add('board-delete', 'Delete the selected block or link', ['remove']);
  add('board-delete-links', 'Delete the selected blocks and their links', ['remove']);
  add('board-select-all', 'Select every block');
  add('board-fit', 'Fit the board', ['zoom', 'show all']);
  add('board-group', 'Group the selected blocks');
  add('board-ungroup', 'Ungroup');
  add('board-up', 'Out of the group');
}

/** The keys of AMPLE Jam (web/lib/roll-commands.mjs has the table): on the sheet with the others, run by the roll itself. */
async function registerRollCommands() {
  let table = [];
  try { table = (await import('../lib/roll-commands.mjs')).ROLL_COMMANDS ?? []; } catch { return; }   // no table: the roll has its fixed keys
  for (const c of table) {
    registerCommand({
      id: c.id.startsWith('roll') ? c.id : `roll-${c.id}`, group: 'Piano roll', label: c.label, words: c.words ?? [], scope: 'roll', fixed: true,
      keys: c.keys?.ample ?? [], keySets: c.keys, run: () => {},
    });
  }
}

let overlay = null;
const closeOverlay = () => { capturing = null; overlay?.remove(); overlay = null; };

/** The list of the key sets: choosing one works at once and leaves the person's own keys on top. */
function setChooser(changed) {
  const choice = el('select', { id: 'keyset', 'aria-label': 'Key set' }, KEY_SETS.map((id) => el('option', { value: id, textContent: KEY_SET_TITLES[id], selected: id === keySet() })));
  choice.onchange = () => { setBehaviour('keys.profile', choice.value); openSheet(); document.querySelector('#keyset')?.focus(); };
  const mine = changed === 1 ? '1 key changed by you' : `${changed} keys changed by you`;
  return el('div', { className: 'keyset-row' }, [
    el('label', { htmlFor: 'keyset', textContent: 'Key set' }), choice, el('span', { className: 'note', id: 'keyset-own', textContent: changed ? mine : 'No key changed by you' }),
    el('p', { className: 'note', textContent: 'Keys you changed yourself stay the same in both sets.' }),
  ]);
}

export function openSheet() {
  closeOverlay();
  const groups = {};
  for (const command of listCommands()) (groups[command.group] ||= []).push(command);
  const bad = clashing(), own = readOverrides();
  const message = el('p', { className: 'note keymsg', role: 'status', 'aria-live': 'polite' });
  const stop = () => { capturing = null; };
  const choose = (c, button) => {
    stop(); message.textContent = '';
    button.textContent = 'Press a key... (Esc: cancel, Backspace: no key)';
    capturing = (event) => {
      event.preventDefault(); event.stopPropagation();
      if (['Control', 'Shift', 'Alt', 'Meta'].includes(event.key)) return;
      if (event.key === 'Escape') { stop(); openSheet(); return; }
      const key = event.key === 'Backspace' ? null : keyText(event);
      const clash = key && keyConflict(c.id, key);
      if (clash) { message.textContent = `${key} is already used by "${clash}". Press another key.`; message.className = 'note keymsg keyconflict'; return; }
      stop(); setKeys(c.id, key ? [key] : []); openSheet();
    };
  };
  const keyRow = (c) => {
    if (c.fixed) {
      const keys = keysOf(c.id);
      return el('div', { className: 'keyrow', 'data-command': c.id }, [el('span', { textContent: c.label }), el('span', { className: 'keys' }, keys.map((k) => el('kbd', { textContent: k })))]);
    }
    const change = el('button', {
      type: 'button', className: 'keychange', textContent: 'Change', 'aria-label': `Change the key of: ${c.label}`, title: 'Choose another key for this command (kept in this browser)',
    });
    change.onclick = () => choose(c, change);
    const tail = [change];
    if (c.id in own) {
      tail.push(el('button', {
        type: 'button', className: 'keyreset', textContent: 'Reset', 'aria-label': `Reset the key of: ${c.label}`, title: `Back to the key of the set ${KEY_SET_TITLES[keySet()]}`,
        onclick: () => { setKeys(c.id, null); openSheet(); },
      }));
    }
    if (bad.has(c.id)) tail.unshift(el('span', { className: 'note keyconflict', textContent: 'also used by another command' }));
    const keys = keysOf(c.id).map((k) => el('kbd', { textContent: k }));
    return el('div', { className: `keyrow${bad.has(c.id) ? ' keyclash' : ''}`, 'data-command': c.id }, [el('span', { textContent: c.label }), el('span', { className: 'keys' }, [...keys, ...tail])]);
  };
  const rows = Object.entries(groups).flatMap(([group, list]) => [el('h4', { textContent: group }), ...list.map(keyRow)]);   // keyremap
  const fixed = ([k, label]) => el('div', { className: 'keyrow' }, [el('span', { textContent: label }), el('span', { className: 'keys' }, [el('kbd', { textContent: k })])]);
  const changed = Object.keys(own).filter((id) => commands.has(id)).length;
  const resetAll = Object.keys(own).length
    ? [el('button', { type: 'button', className: 'keyresetall', textContent: 'Reset all keys', onclick: () => { localStorage.removeItem(STORE); tellKeys(); openSheet(); } })] : [];
  overlay = el('div', { id: 'keysheet', className: 'cmdk-overlay', role: 'dialog', 'aria-label': 'Keys' }, [el('div', { className: 'cmdk-box keysheet' }, [
    el('h3', { textContent: 'Keys' }), setChooser(changed), ...rows, el('h4', { textContent: 'Always there' }), ...FIXED.map(fixed),
    message, el('p', { className: 'note', textContent: 'Your own keys are kept in this browser (ample.keymap). Esc closes this sheet.' }), ...resetAll,
  ])]);
  overlay.addEventListener('mousedown', (e) => { if (e.target === overlay) closeOverlay(); });
  document.body.append(overlay);
}

export function openPalette() {
  closeOverlay();
  const input = el('input', { id: 'cmdk-q', type: 'text', placeholder: 'Go to a block or run a command...', 'aria-label': 'Command palette', autocomplete: 'off' });
  const list = el('div', { className: 'cmdk-list', role: 'listbox' });
  const said = el('div', { className: 'cmdk-none', role: 'status', 'aria-live': 'polite' });
  let items = [], at = 0;
  const entries = () => [
    ...listCommands().filter((c) => !c.fixed).map((c) => ({
      label: c.label, words: c.words, hint: keysOf(c.id).join(' / ') || c.group, kind: 'command', id: c.id, why: c.why?.() ?? null, run: () => runCommand(c.id, { show: true }),
    })),
    ...flat().nodes.map((n) => ({
      label: n.title || n.id, words: [], hint: `${n.tpl} block`, kind: 'block', why: null,
      run: () => { import('./open-block.js').then((m) => m.revealBlock(n.id)).catch((error) => toast(error.message || String(error))); },
    })),
    ...thingEntries(),
  ];
  const link = (id, textContent, onclick) => el('button', { type: 'button', id, className: 'cmdk-link', textContent, onclick });
  const draw = () => {
    items = findEntries(entries(), input.value).slice(0, 60);
    at = Math.min(at, Math.max(0, items.length - 1));
    list.replaceChildren(...items.map((e, i) => {
      const label = e.found ? `${e.label} (${e.found})` : e.label;
      const row = el('div', { className: `cmdk-item${i === at ? ' on' : ''}${e.why ? ' off' : ''}`,
        role: 'option', 'aria-selected': String(i === at), 'aria-disabled': String(!!e.why), 'data-kind': e.kind });
      if (e.id) row.dataset.command = e.id;
      row.append(el('span', { textContent: label }), el('span', { className: 'note', textContent: e.why || e.hint }));
      row.onmousedown = (ev) => { ev.preventDefault(); choose(i); };
      return row;
    }));
    const typed = input.value.trim();
    said.replaceChildren(...(items.length ? [] : [
      el('p', { textContent: emptyText(typed) }),
      link('cmdk-blocks', `Search the blocks for \u2018${typed}\u2019`, () => { closeOverlay(); focusLibrarySearch(typed); }),
      link('cmdk-all', 'Show all commands', () => { input.value = ''; at = 0; draw(); input.focus(); }),
    ]));
  };
  const choose = (i) => { const item = items[i]; if (!item) return; closeOverlay(); item.run(); };
  input.oninput = () => { at = 0; draw(); };
  input.onkeydown = (e) => {
    if (e.key === 'ArrowDown') at = Math.min(items.length - 1, at + 1);
    else if (e.key === 'ArrowUp') at = Math.max(0, at - 1);
    else if (e.key === 'Enter') { e.preventDefault(); choose(at); return; }
    else return;
    e.preventDefault();
    draw();
    list.children[at]?.scrollIntoView({ block: 'nearest' });
  };
  overlay = el('div', { id: 'cmdk', className: 'cmdk-overlay', role: 'dialog', 'aria-label': 'Command palette' }, [el('div', { className: 'cmdk-box' }, [input, list, said])]);
  overlay.addEventListener('mousedown', (e) => { if (e.target === overlay) closeOverlay(); });
  document.body.append(overlay);
  draw(); input.focus();
}

/** The command a key press starts in this phase, or null. Early is before the control that has the focus sees the key, late is after it left the key alone. */
function commandFor(event, late) {
  const typed = keyText(event), text = typed === 'Shift+Space' ? 'Space' : typed;   // a held Shift never kept Space from playing
  const command = listCommands().find((c) => !!c.late === late && !c.fixed && keysOf(c.id).includes(text) && (c.allow?.(event) ?? true));
  if (!command) return null;
  const plain = !/^(Ctrl\+|F\d|Alt\+F\d)/.test(text);
  if (plain && typingIn(event.target)) return null;   // a plain key (such as ? or R) is text while someone types
  if (plain && event.target instanceof Element && event.target.closest('dialog.mls-panel')) return null;   // AMPLE Jam has its own keys and its own ? card
  return command;
}

export function initKeymap() {
  keepBuildKey();
  void registerRollCommands().then(tellKeys);
  onBehaviour(tellKeys);
  const run = (event, late) => {
    if (event.defaultPrevented || document.querySelector('dialog:modal')) return;
    if (owners.some((owns) => owns(event))) return;
    const command = commandFor(event, late);
    if (!command) return;
    event.preventDefault();
    if (!late) event.stopPropagation();
    runCommand(command.id);
  };
  document.addEventListener('keydown', (event) => {
    if (capturing && overlay) { capturing(event); return; }
    if (event.key === 'Escape' && overlay) { closeOverlay(); event.preventDefault(); event.stopPropagation(); return; }
    run(event, false);
  }, true);
  document.addEventListener('keydown', (event) => run(event, true));
}
