// MIDI Learn (M25, contract part 9): a control of a MIDI device works a knob on the screen or an action. The steps are in web/lib/learn-flow.mjs (waiting, heard, a control that is in use, assigned
// with an undo), the mappings and how a knob counts in web/lib/midi-learn-model.mjs. A mapping of a parameter is kept in the project (ui-state.json), one of an action with the person; the
// project wins. Shift + right-click on a knob, a long press or L learns; on a knob that has a mapping it opens its details. Only knobs on the screen move, without a jump, and a movement is
// one write and one undo step. The table is keys-mappings.js. @ample:midi-learn
import { midiActive, midiPortNames, onMidiControl, onMidiPress, onMidiRaw, onMidiState, setMidi } from './midi-hub.js';
import { whyNot } from '../lib/caps.mjs';
import { toast } from './ui.js';
import { loadUiState, getUiKey, onUiProject, setUiKey } from './ui-state.js';
import { mergeKeys } from '../lib/merge-keys.mjs';
import { RELEASED, createLearnState, createPress, createTakeover, ccKey, targetKey, toControl, toParameter } from '../lib/midi-learn-model.mjs';
import { createLearnFlow } from '../lib/learn-flow.mjs';
import { controlName, controlLabel } from '../lib/control-names.mjs';
import { deviceLabel } from '../lib/midi-devices.mjs';
import { actionName, runCommand } from './midi-commands.js';
import { learnPrompt } from './controls/learn-prompt.js';

const GLOBAL = 'ample.midi.global', COMMIT_MS = 400, TICK_MS = 100;
const savedOnes = () => { try { return localStorage.getItem(GLOBAL); } catch { return null; } };
const project = createLearnState(null), person = createLearnState(savedOnes());
const maps = { project, global: person };
const changed = new Set();   // who draws the mappings
const live = new Map();   // target key -> Set of { element, target, at, move, commit, isConnected }
const timers = new Map(), takeovers = new Map(), presses = new Map(), down = new Set();   // down: the controls that hold a momentary action
let lastPort = '', loaded = false;
onMidiRaw((port, bytes, out) => { if (!out && bytes[0] < 0xf0) lastPort = port; });

const save = (scope) => {
  if (scope === 'project') setUiKey('learn', JSON.parse(project.serialize()));
  else {
    const next = JSON.stringify(mergeKeys(personBase, JSON.parse(person.serialize()), JSON.parse(createLearnState(savedOnes()).serialize())));   // another tab can have written since
    try { localStorage.setItem(GLOBAL, next); } catch { /* storage can be blocked */ }
    takePerson(next);
  }
};
let personBase = JSON.parse(person.serialize());
function takePerson(text) {
  const now = createLearnState(text);
  person.bindings.clear();
  for (const [key, target] of now.bindings) person.bindings.set(key, target);
  personBase = JSON.parse(person.serialize());
}
window.addEventListener('storage', (event) => { if (event.key === GLOBAL) { takePerson(event.newValue); takeovers.clear(); refresh(); } });
const refresh = () => { paintAll(); for (const listener of [...changed]) listener(); };
const loadBindings = () => {   // started by the first knob on the screen or by MIDI in, never at import (the token is not there yet)
  if (loaded) return;
  loaded = true;
  loadUiState().then(() => {
    const saved = getUiKey('learn');
    if (!saved) return;
    for (const [key, target] of createLearnState(JSON.stringify(saved)).bindings) project.bindings.set(key, target);
    refresh();
  });
};

onUiProject(() => { loaded = false; project.bindings.clear(); takeovers.clear(); loadBindings(); refresh(); });   // the mappings of the project before stay with it

/** What works a target: [{ scope, key }], the project first. */
const controlsOf = (target) => Object.entries(maps).flatMap(([scope, map]) => [...map.bindings].filter(([, value]) => targetKey(value) === targetKey(target)).map(([key]) => ({ scope, key })));
const lookup = (key) => project.bindings.get(key) ?? person.bindings.get(key) ?? null;
const nameOf = (target) => (target.command ? actionName(target.command) : target.chosen ? `knob ${target.chosen} of the chosen block` : target.name);
/** A target as the steps of learning see it. */
const shaped = (target) => ({ key: targetKey(target), name: nameOf(target), shape: target.command ? 'action' : target.shape ?? 'knob', target });
let isNamed = () => false;
/** Says of which devices the names on the controls are known (launchkey.js). */
export const setNamedDevices = (rule) => { isNamed = rule; };
const at = (key) => { const device = deviceLabel(lastPort), named = isNamed(device); return { key, name: controlName(key, named), label: controlLabel(key, named, device) }; };

// ---- learning ----
const flow = createLearnFlow({ now: () => performance.now(), holds: (scope, key) => { const target = maps[scope].bindings.get(key); return target ? shaped(target) : null; } });
let clock = 0, shownPhase = '';
function apply(acts) {
  for (const act of acts) {
    const map = maps[act.scope];
    if (act.do === 'remove') map.bindings.delete(act.control);
    else if (act.do === 'restore') map.bindings.set(act.control, held ?? act.target.target);
    else {
      held = map.bindings.get(act.control) ?? null;   // with its range and its takeover, for the undo
      const { shape, ...target } = act.target.target;
      if (!map.bind(act.control, { ...target, device: deviceLabel(lastPort), ...(act.encoding ? { encoding: act.encoding } : { press: act.press }) })) {
        flow.undo();   // nothing was mapped: no message that says so
        toast('There are 512 mappings, the most there can be. Remove one first.');
        continue;
      }
      takeovers.delete(act.control);
    }
    save(act.scope);
  }
  if (acts.length || flow.phase !== shownPhase) { shownPhase = flow.phase; prompt.show(flow); refresh(); }
  if (flow.phase === 'idle') { clearInterval(clock); clock = 0; } else if (!clock) clock = setInterval(() => apply(flow.tick()), TICK_MS);
  return acts;
}
let held = null;
const prompt = learnPrompt({ replace: () => apply(flow.replace()), cancel: () => apply(flow.cancel()), undo: () => apply(flow.undo()) });
/** Waits for a control for this target ({ block, name, shape } or { command }); switches MIDI in on when it is off. */
async function learn(target) {
  if (!midiActive()) {
    try { await setMidi(true); } catch (error) { toast(error?.message || whyNot('midi')); return; }
  }
  apply(flow.learn(shaped(target)));
}
document.addEventListener('keydown', (event) => {
  if (event.key !== 'Escape') return;
  if (picking) { event.stopPropagation(); pick(false); }
  else if (['waiting', 'heard', 'conflict'].includes(flow.phase)) { event.stopPropagation(); apply(flow.cancel()); }
}, true);
// the button MIDI Learn: the next knob that is clicked is the one to map
let picking = false;
const knobsOn = new WeakMap();   // the elements of a knob -> its target
function pick(on) {
  picking = on;
  if (on) prompt.ask('Click the knob to map. Esc cancels.', () => pick(false)); else prompt.show(flow);
  refresh();
}
document.addEventListener('pointerdown', (event) => {
  if (!picking) return;
  for (let element = event.target; element; element = element.parentElement) {
    if (!knobsOn.has(element)) continue;
    event.preventDefault(); event.stopImmediatePropagation();   // it is chosen, not turned
    pick(false); learn(knobsOn.get(element));
    return;
  }
}, true);

// ---- a control moves ----
const isPress = (key, value) => { if (!presses.has(key)) presses.set(key, createPress()); return presses.get(key)(value); };
const takeoverOf = (key, target) => {
  const of = `${targetKey(target)} ${target.encoding} ${target.takeover} ${target.min} ${target.max} ${target.invert}`;
  if (takeovers.get(key)?.of !== of) takeovers.set(key, { of, takeover: createTakeover(target.encoding, target.takeover) });
  return takeovers.get(key).takeover;
};
/** Moves every knob on the screen of a target; next: where it is (0 to 1) -> where it goes, or null. */
function moveKnobs(target, next) {
  const key = targetKey(target), entries = [...(live.get(key) || [])].filter((entry) => entry.isConnected());
  if (!entries.length) return null;   // its window is closed: nothing to move
  const to = next(entries[0].at());
  if (to === null) return null;
  for (const entry of entries) entry.move(to);
  clearTimeout(timers.get(key));
  timers.set(key, setTimeout(() => { for (const entry of entries) entry.commit(); }, COMMIT_MS));
  return entries[0].at();
}
/** A controller or a pad sent a value; true when it was learned or worked something (a message has one destination). */
function control(key, value, button) {
  if (flow.phase !== 'idle') {
    const before = flow.phase, acts = apply(flow.hear(at(key), value));
    if (['waiting', 'heard', 'conflict'].includes(before)) { isPress(key, value); return acts.length > 0 || flow.phase !== 'waiting'; }   // the press that taught an action does not do it
  }
  const target = lookup(key);
  // a mapping of one device does not listen to another one; when its own is not there any device will do (a system can call one device by two names)
  if (!target || (target.device && target.device !== deviceLabel(lastPort) && mappings.deviceThere(target.device))) return false;
  for (const listener of moved) listener(key, value);
  if (target.command && target.press === 'momentary') {   // on while it is down
    const isDown = value >= (button ? 1 : 64);
    if (isDown && !down.has(key)) { down.add(key); runCommand(target.command); }
    else if (!isDown && down.delete(key) && RELEASED[target.command]) runCommand(RELEASED[target.command]);
    return true;
  }
  if (target.command) { if (isPress(key, value)) runCommand(target.command); return true; }
  if (target.chosen) { turnChosen(target, takeoverOf(key, target), value); return true; }
  if (button || target.press) {   // a pad on a parameter: from one end to the other, at each press or while it is held
    const [low, high] = [toParameter(target, 0), toParameter(target, 1)];
    if (target.press === 'momentary') moveKnobs(target, () => (value > 0 ? high : low));
    else if (isPress(key, value)) moveKnobs(target, (now) => (Math.abs(now - high) < Math.abs(now - low) ? low : high));
    return true;
  }
  const takeover = takeoverOf(key, target);
  const landed = moveKnobs(target, (now) => { const place = takeover.move(value, toControl(target, now)); return place === null ? null : toParameter(target, place); });
  if (landed !== null) takeover.settled(toControl(target, landed));
  return true;
}
// ---- the knobs of whatever block is chosen: the same eight as on a Launchkey ----
let chosen = null;   // { knobs() -> [{ key, norm }], turn(key, norm, final) } of launchkey.js
export const setChosenKnobs = (knobs) => { chosen = knobs; };
const wanted = new Map();   // key of the parameter -> { norm, timer }: written when the control rests
function turnChosen(target, takeover, value) {
  const knob = chosen?.knobs()[target.chosen - 1];
  if (!knob) return;
  const place = takeover.move(value, toControl(target, wanted.get(knob.key)?.norm ?? knob.norm));
  if (place === null) return;
  const norm = toParameter(target, place);
  chosen.turn(knob.key, norm, false);
  takeover.settled(toControl(target, norm));
  clearTimeout(wanted.get(knob.key)?.timer);
  wanted.set(knob.key, { norm, timer: setTimeout(() => { wanted.delete(knob.key); chosen.turn(knob.key, norm, true); }, COMMIT_MS) });
}
const moved = new Set();
onMidiControl((cc, value, channel) => control(ccKey(channel, cc), value, false));
onMidiPress((note, velocity, channel) => control(`n:${channel}:${note}`, velocity, true));
onMidiState((on) => { if (on) loadBindings(); });   // a button works without a knob on the screen

// ---- the knobs on the screen ----
const paint = (element, target, root = element.closest?.('.studio-knob')) => {
  const [first] = controlsOf(target), waiting = ['waiting', 'heard', 'conflict'].includes(flow.phase) && flow.target?.key === targetKey(target),
    mapped = first && maps[first.scope].bindings.get(first.key);
  const words = first ? controlLabel(first.key, isNamed(mapped.device), mapped.device) : '';
  for (const one of root ? [root, element] : [element]) if (first) one.setAttribute('data-midi', words); else one.removeAttribute('data-midi');
  element.classList.toggle('midi-learning', waiting);
  element.classList.toggle('midi-learned', Boolean(first));
  element.title = waiting ? flow.text : [element.dataset.baseTitle, words].filter(Boolean).join('. ');
};
const paintAll = () => { for (const set of live.values()) for (const entry of [...set]) { if (!entry.isConnected()) { set.delete(entry); continue; } paint(entry.element, entry.target); } };

/** Called by a knob that has a `learn` option ({ block, name }). `hooks`: at() and move(place), 0 to 1, commit(), isConnected(). */
export function attachLearn(root, svg, target, hooks) {
  loadBindings();
  const entry = { element: svg, target, ...hooks }, key = targetKey(target);
  if (!live.has(key)) live.set(key, new Set());
  live.get(key).add(entry);
  knobsOn.set(svg, target); const around = svg.closest?.('.studio-knob'); if (around) knobsOn.set(around, target);
  svg.dataset.baseTitle = svg.getAttribute('title') ?? '';
  paint(svg, target);
  const start = () => {
    if (flow.phase !== 'idle' && flow.target?.key === key && ['waiting', 'heard', 'conflict'].includes(flow.phase)) { apply(flow.cancel()); return; }
    const [first] = controlsOf(target);
    if (first) { for (const listener of opening) listener(first); return; }   // one slip does not take a mapping away
    learn(target);
  };
  svg.addEventListener('contextmenu', (event) => { if (event.shiftKey) { event.preventDefault(); start(); } });
  svg.addEventListener('keydown', (event) => { if (event.key === 'l' || event.key === 'L') { event.preventDefault(); start(); } });
  let press = 0;
  svg.addEventListener('pointerdown', (event) => { if (event.pointerType === 'touch') press = setTimeout(() => { press = 0; start(); }, 700); });
  for (const type of ['pointerup', 'pointercancel', 'pointermove']) svg.addEventListener(type, () => { if (press) { clearTimeout(press); press = 0; } });
}
/** Learns a parameter ({ block, name }): the next control that is turned gets it. */
export const learnTarget = (target) => learn(target);
/** The items about MIDI for the menu of a parameter. */
export function learnMenu(target) {
  const [first] = controlsOf(target);
  if (!first) return [{ label: 'MIDI Learn', fn: () => learn(target) }];
  return [
    { label: 'Edit mapping…', fn: () => { for (const listener of opening) listener(first); } }, { label: 'MIDI Learn: another control', fn: () => learn(target) },
    { label: 'Remove mapping', fn: () => {
      const name = controlName(first.key, isNamed(maps[first.scope].bindings.get(first.key)?.device)), undo = mappings.remove(first.scope, first.key);
      toast(`Mapping of ${name} removed.`, { label: 'Undo', run: undo });
    } },
  ];
}
const opening = new Set();
const onSet = (set) => (listener) => { set.add(listener); return () => set.delete(listener); };

/** The mappings, for the table. A row is known by its scope and its control. */
export const mappings = {
  /** [{ scope, key, control, device, target, does, place (where its knob on the screen stands, 0 to 1, or null), text (the value of a knob of the chosen block), here (such a knob is there) }] */
  list: () => Object.entries(maps).flatMap(([scope, map]) => [...map.bindings].map(([key, target]) => ({
    scope, key, control: controlName(key, isNamed(target.device)), label: controlLabel(key, isNamed(target.device)), device: target.device ?? '', target,
    place: [...(live.get(targetKey(target)) ?? [])].find((entry) => entry.isConnected())?.at() ?? null, text: target.chosen ? chosen?.knobs()[target.chosen - 1]?.text ?? null : null,
    does: target.command || target.chosen ? nameOf(target) : `${target.name} of ${target.block}`,
    here: Boolean(target.command || target.chosen) || [...(live.get(targetKey(target)) ?? [])].some((entry) => entry.isConnected()),
  }))),
  learn,
  cancel: () => apply(flow.cancel()),
  /** Waits for the click on a knob, or stops waiting. */
  pick: () => pick(!picking),
  get picking() { return picking; },
  /** A control of a port that is not music (the buttons and encoders of a Launchkey): true when it was learned or is mapped, and so is not the profile's now. */
  capture(port, key, value) {
    if (!lookup(key) && !['waiting', 'heard', 'conflict'].includes(flow.phase)) return false;
    lastPort = port;
    return control(key, value, key.startsWith('n:'));
  },
  /** What a control has: { block, name, min, max, invert, ... }, or null; and where the knob on the screen of a target stands, or null. */
  targetOf: (key) => lookup(key),
  placeOf: (target) => [...(live.get(targetKey(target)) ?? [])].find((entry) => entry.isConnected())?.at() ?? null,
  /** Whether a control has a mapping. */
  holds: (key) => lookup(key) !== null,
  /** Whether a target waits for a control, or which phase learning is in. */
  get phase() { return flow.phase; },
  waitsFor: (target) => ['waiting', 'heard', 'conflict'].includes(flow.phase) && flow.target?.key === targetKey(target),
  controlsOf,
  change(scope, key, patch) { if (maps[scope].change(key, patch)) { takeovers.delete(key); save(scope); refresh(); } },
  /** Takes a mapping away; gives the way back. */
  remove(scope, key) {
    const old = maps[scope].bindings.get(key);
    maps[scope].bindings.delete(key); save(scope); refresh();
    return () => { if (old) { maps[scope].bindings.set(key, old); save(scope); refresh(); } };
  },
  /** Moves a mapping to the other scope; an action can be the project's or the person's. */
  move(scope, key) {
    const to = scope === 'project' ? 'global' : 'project', target = maps[scope].bindings.get(key);
    if (!target || !maps[to].bind(key, target)) return;
    maps[scope].bindings.delete(key); save(scope); save(to); refresh();
  },
  clear(scope) {
    const old = new Map(maps[scope].bindings); maps[scope].bindings.clear(); save(scope); refresh();
    return () => { for (const [key, target] of old) maps[scope].bindings.set(key, target); save(scope); refresh(); }; },
  /** Puts the mappings of a preset in the project (parameters) and with the person (actions). Gives how many there was room for. */
  load(items) {
    let used = 0;
    for (const { control: key, ...target } of items) if (maps[target.command ? 'global' : 'project'].bind(key, target)) used++;
    takeovers.clear(); save('project'); save('global'); refresh();
    return used;
  },
  onChange: onSet(changed),
  /** Hears a mapped control that moves: (key, value). */
  onMove: onSet(moved),
  /** Hears that the details of a mapping are asked for: ({ scope, key }). */
  onOpen: onSet(opening),
  deviceThere: (name) => !name || !midiActive() || midiPortNames().some((port) => deviceLabel(port) === name),
};

/** Test and status helpers. */
export const learnState = () => ({ bindings: Object.fromEntries(project.bindings), waiting: ['waiting', 'heard', 'conflict'].includes(flow.phase) ? flow.target.target : null });
export function forgetAllBindings() { project.bindings.clear(); person.bindings.clear(); apply(flow.cancel()); save('project'); save('global'); refresh(); }
