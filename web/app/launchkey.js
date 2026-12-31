// The Novation Launchkey MK4 in the browser (M25, LK8): when MIDI in is on and the device is there, its pads show and start the clips of Performance, its encoders turn the chosen block and the
// mixer, and Play and Record work the page. Without system exclusive messages (a question of the browser) everything but the display works. What is on the display is in display.js; what
// the device does is in web/lib/launchkey-surface.mjs, its bytes in web/lib/launchkey.mjs. @ample:launchkey
import { S, applyText, edit, flat, notifySelection, sectionsOf, songEdits, tplOf } from './store.js';
import { ampleVersion, center, chosenBlock, display, songName, soundName } from './display.js';
import { zoomArrangement } from './arrangement.js';
import { moveSongLoop } from './song-loop.js';
import { toast } from './ui.js';
import { chainPreview } from './live-chain.js';
import { injectMidi, midiActive, midiOutputs, midiPortNames, midiSysex, onMidiDevice, onMidiNote, onMidiState, onMidiSysex, setMidiParts, setMidiSysex } from './midi-hub.js';
import { chooseBlock, chosenSound, playsOwn, swapSound, takeReview, transport } from './midi-commands.js';
import { mappings, setChosenKnobs, setNamedDevices } from './midi-learn.js';
import { padActions, padSet } from './performance-view.js';
import { SCREEN, SCREEN_HEIGHT, SCREEN_WIDTH, bitmap, drumNote, isBitmapAnswer, readLaunchkey, send as message } from '../lib/launchkey.mjs';
import { SCREENS, profilePort } from '../lib/launchkey-profiles.mjs';
import { createLaunchkeySurface } from '../lib/launchkey-surface.mjs';
import { encoderPage } from '../lib/launchkey-pages.mjs';
import { kitParameter, ownKnobs, turnedProgram } from '../lib/launchkey-sounds.mjs';
import { ownSound } from './keys-sound.js';
import { blockParameters, sends, volumes } from '../lib/launchkey-parameters.mjs';
import { homeOf } from '../lib/launchkey-sections.mjs';
import { blockSections } from '../lib/synth-editing.mjs';
import { DRUM_CHANNEL } from '../lib/midi-input.mjs';
import { ccKey, toControl } from '../lib/midi-learn-model.mjs';
import { barBeats } from '../lib/meter.mjs';
import { songScale } from '../lib/scales.mjs';
import { playbackVolume, setPlaybackVolume } from './playback-volume.js';

const LOW_DB = -60, HIGH_DB = 3.5;   // of the listening volume of the page (it goes to 1.5 times)
const STORE = 'ample.launchkey', POLL_MS = 100;
const COLOURS = { drums: 0xff4fb8, bass: 0xffb02e, lead: 0x2de2ff, pads: 0xb14cff, fx: 0xa6ff2e };   // as the lanes of Perform in the Studio
const read = () => { try { return JSON.parse(localStorage.getItem(STORE) || '{}'); } catch { return {}; } };
const settings = { on: read().on !== false, text: read().text === true };
const keep = () => { try { localStorage.setItem(STORE, JSON.stringify(settings)); } catch { /* storage can be blocked */ } };
const listeners = new Set();
let link = null, blocked = null, status = 'Not connected', timer = 0;   // link: { control, keyboard, part, surface, proven, pump }
const launchkeyPort = (name) => profilePort(display.profiles, name);
const say = (text) => { if (status !== text) { status = text; for (const listener of listeners) listener(); } };

// a block with sections with them, as the text has them: what the encoders turn is in there
const sectioned = (node) => (node?.hasSections ? { ...node, sections: blockSections(String(S.doc?.text ?? '').split(/\r?\n/), node.line) } : node);

// ---- the song as the surface sees it: the lists are made again when the song or the chosen block changes ----
let lists = {}, madeOf = null, madeFor = null;
const known = new Map();   // key -> parameter, also after another block was chosen: a turn is written when it rests
function knobs(page) {
  const graph = flat();
  if (page === 'plugin' && !graph.nodes.some((n) => n.id === S.sel)) return ownKnobs(ownSound.state.program);   // the keys play the own sound
  if (madeOf !== graph || madeFor !== S.sel) { lists = {}; madeOf = graph; madeFor = S.sel; }
  if (!lists[page]) {
    const node = graph.nodes.find((n) => n.id === S.sel);
    lists[page] = page === 'mixer' ? volumes(graph) : page === 'sends' ? sends(graph) : encoderPage(node?.tpl, blockParameters(sectioned(node), node && S.tpl[node.tpl] && tplOf(node)));
    const kit = page === 'plugin' && kitParameter(node);
    if (kit) lists[page] = [kit, ...lists[page]];
    if (known.size > 2000) known.clear();
    for (const parameter of lists[page]) known.set(parameter.key, parameter);
  }
  return lists[page];
}
let scaleOf = null, scaleFor = null, scaleNow = null;
function scale() {
  const graph = flat();
  if (scaleOf !== graph || scaleFor !== S.sel) {   // asked ten times a second
    scaleOf = graph; scaleFor = S.sel;
    scaleNow = songScale(graph.nodes.filter((n) => n.tpl === 'midi-clip').map((n) => ({ id: n.id, scale: n.params?.scale })), S.sel);
  }
  return scaleNow;
}
function turn(key, norm, final) {
  const now = ownSound.state.program, program = turnedProgram(key, norm, now);
  if (program !== null) {
    if (program !== now) { ownSound.set({ program }); notifySelection(); }   // the next key plays it, and the dock says its name
    return ownKnobs(program).find((knob) => knob.key === key).text;
  }
  const parameter = known.get(key);
  if (!parameter) return null;
  const { write, text } = parameter.at(norm);
  if (!flat().nodes.some((n) => n.id === (write.send?.mixer ?? write.block))) return null;   // another song, or the block is gone
  if (write.send) { if (final) songEdits([{ type: 'send.level', ...write.send }]); }
  else if (final) edit([{ type: 'setParameter', ...write }]).catch(() => {});
  else if (!parameter.steps) chainPreview(write.block, write.name, write.value);   // heard at once when the Fuse chain plays
  return text;
}
/** The parameter that MIDI Learn gave an encoder, as the display shows it, or null for an action and for a block that is not in this song. */
function mapped(i) {
  const target = mappings.targetOf(ccKey(16, 21 + i));
  if (!target || target.command || (target.encoding ?? 'absolute') !== 'absolute') return null;
  let one;
  if (target.chosen) one = knobs('plugin')[target.chosen - 1];
  else {
    const node = flat().nodes.find((n) => n.id === target.block);
    const read = node && S.tpl[node.tpl] && sectioned(node), name = read && homeOf(read, tplOf(node), target.name);
    one = name && blockParameters(read, tplOf(node)).find((p) => p.key.endsWith(`\n${name}`));
  }
  if (!one) return null;
  const place = (target.chosen ? null : mappings.placeOf(target)) ?? one.norm;
  return { key: one.key, title: one.title, name: one.name, norm: toControl(target, place), text: place === one.norm ? one.text : one.at(place).text };
}
const TEMPO = /^((?:composition|project)\s[^{]*\{[^}]*\btempo\s+)\d+(?:\.\d+)?/m;
let drumOf = (note) => note, lookOf = () => null;
const studio = {
  block: chosenBlock,
  song: songName,
  sound: soundName,
  beatsPerBar: barBeats,
  scale,
  knobs,
  turn,
  clips() {
    const set = padSet();
    return set && { ...set, lanes: set.lanes.map((lane) => ({ ...lane, clips: lane.clips.map((clip) => ({ ...clip, colour: COLOURS[lane.name.trim().toLowerCase()] ?? COLOURS.pads })) })) };
  },
  volume(keys) { return keys ? null : { name: 'Studio volume', db: Math.max(LOW_DB, 20 * Math.log10(Math.max(playbackVolume(), 1e-6))), low: LOW_DB, high: HIGH_DB }; },
  setVolume(keys, db) { if (!keys) setPlaybackVolume(db <= LOW_DB ? 0 : 10 ** (db / 20)); },
  take() { const one = takeReview(); return one && { bars: one.bars, playing: one.playing }; },
  toggleTake: () => takeReview()?.toggle() ?? false,
  launch: padActions.launch,
  scene: padActions.scene,
  stopClips: padActions.stop,
  chooseBlock, playsOwn, swapSound,
  chosen: () => chosenSound(songName()),
  moveLoop: moveSongLoop,
  zoom: zoomArrangement,
  drumOf: (note) => drumOf(note),
  lookOf: (note) => lookOf(note),
  given: (i) => mappings.holds(ccKey(16, 21 + i)),   // an encoder that has a mapping is not the block's (p11)
  mapped,
  sections: () => sectionsOf().map((section) => ({ name: section.name, beat: (section.at - 1) * barBeats() })),
  setTempo(bpm) { const text = S.doc?.text; if (text && TEMPO.test(text)) applyText(text.replace(TEMPO, `$1${bpm}`)); },
};

setChosenKnobs({ knobs: () => knobs('plugin'), turn });

// ---- the device ----
/** Whatever goes wrong: the keyboard goes back to its own mode and is left alone until it is plugged in again. */
function guard(act) {
  try { act(); } catch (error) {
    const old = link;
    link = null; blocked = old?.control ?? null; clearInterval(timer);
    takeScreen(old);
    try { old?.send(message.drums(false)); old?.send(message.daw(false)); } catch { /* the port is gone */ }
    console.error('The Launchkey was given back', error);
    say('Stopped. The keys play on.');
  }
}
function release() {
  if (!link) return;
  const old = link;
  takeScreen(old);   // no frame after the goodbye
  guard(() => old.surface.close());
  link = null; clearInterval(timer);
  center.device = null;
}

// ---- its display: one of the screens of the page ----
const allowed = () => settings.text && midiSysex();
const wanted = () => (allowed() ? center.deviceMode : 'off');
function takeScreen(at) { if (!at?.pump) return; const old = at.pump; at.pump = null; center.remove(old); }
let following = false;
/** The display of the device does what was chosen. */
function followDisplay() {
  if (!link || following) return;
  following = true;   // the center says that a screen came or went while this does it
  try {
    const at = link, mode = wanted();
    if (mode !== at.surface.display) { takeScreen(at); guard(() => { at.surface.display = mode; }); }   // the picture goes before the text comes
    if (link !== at || !at.proven || at.pump || (mode !== 'graphics' && mode !== 'mixed')) return;
    const { mini } = at.part, target = mode === 'mixed' ? SCREEN.moment : SCREEN.still;
    at.pump = center.add({
      width: SCREEN_WIDTH, height: SCREEN_HEIGHT, ownText: true, answers: true, refreshMs: 1000,   // the device can cover a picture with a display of its own (p17), and gives no sign of it
      send(canvas) { try { at.send(bitmap(mini, target, canvas)); return !at.gone; } catch { return false; } },
      // while Shift is down the device shows a picture of its own: whether the moment display comes over it is tried, once for each press
      over(canvas) { if (target === SCREEN.still) try { at.send(bitmap(mini, SCREEN.moment, canvas)); at.send(message.show(mini, SCREEN.moment)); } catch { /* the port is gone */ } },
      clear() { try { at.send(message.hide(mini, target)); } catch { /* the port is gone */ } },
    });
  } finally { following = false; }
}
/** The first answer: this is the device, and not only a port with its name. */
function prove() {
  link.proven = true;
  say('Connected');
  center.device = SCREENS[link.part.mini ? 1 : 0];   // tells the simulator, which may follow it
  followDisplay();
  if (!link) return;
  const at = link, device = at.part.device || at.keyboard;
  ampleVersion().then((version) => {   // known after the first time; a device that comes with the page waits for it
    if (link !== at) return;
    center.director.splash(version ? `Version ${version}` : '', 'Connected', device, { arrives: true });
    guard(() => at.surface.welcome(version, device));
  });
}
function poll() {
  if (!link) return;
  guard(() => link?.surface.poll());
}
// the integration is off: a page that ended without a goodbye may have left the device in DAW mode, so it is put back once, without taking it over
let putBack = false;
function putBackOnce(control) {
  const { device } = launchkeyPort(control), output = midiOutputs().find(({ name }) => { const port = launchkeyPort(name); return port?.role === 'control' && port.device === device; });
  if (!output) return;
  putBack = true;
  try { output.send(message.drums(false)); output.send(message.daw(false)); } catch { putBack = false; }
}
function look() {
  const names = midiPortNames(), control = names.find((name) => launchkeyPort(name)?.role === 'control');
  if (blocked && !names.includes(blocked)) blocked = null;
  if (!settings.on && midiActive() && control && !putBack) putBackOnce(control);
  if (link && midiActive() && !names.includes(link.control)) link.gone = true;   // unplugged: nothing can be sent any more (MIDI in that went off can still say goodbye)
  if (!settings.on || !midiActive() || !control) { release(); say(!settings.on ? 'Off' : 'Not connected'); return; }
  if (link && !link.gone && link.control === control) { followDisplay(); return; }
  if (blocked === control) return;
  release();
  const part = launchkeyPort(control), { mini, device } = part, own = (name, role) => { const port = launchkeyPort(name); return port?.role === role && port.device === device; };
  const output = midiOutputs().find((port) => own(port.name, 'control'));
  if (!output) { say('Not connected'); return; }
  const made = {
    control, part, gone: false, proven: false, pump: null,
    keyboard: names.find((name) => own(name, 'keyboard')) ?? device, send: (bytes) => { if (!made.gone) output.send(bytes); },
  };
  made.surface = createLaunchkeySurface({ send: made.send, now: () => performance.now(), mini, display: wanted(), screens: center.director, studio, transport });
  link = made;
  say('No answer yet');
  guard(() => link.surface.connect());
  if (link) timer = setInterval(poll, POLL_MS);
}

/** The settings and the state for the keyboard dock. */
export const launchkey = {
  get on() { return settings.on; },
  /** Whether the person wants the display, and whether the browser allows it. */
  get text() { return settings.text; },
  get displayAllowed() { return allowed(); },
  /** Says which drum a pad plays (midi-devices.js), for its light and its cell. */
  setDrumOf(rule, looks) { drumOf = rule; lookOf = looks; },
  /** The profile a port has now: { role, mini, device } or null. */
  partOf: launchkeyPort,
  /** Looks at the ports again: another profile was chosen for one of them. */
  chooseProfile(port, id) { release(); blocked = null; display.chooseProfile(port, id); setMidiParts(launchkeyPort); look(); for (const listener of listeners) listener(); },
  get status() { return status; },
  /** Whether a Launchkey MK4 is connected (or the integration is in use). */
  get there() { return Boolean(link) || midiPortNames().some((name) => launchkeyPort(name)); },
  onChange(listener) { listeners.add(listener); return () => listeners.delete(listener); },
  setOn(on) { settings.on = on; keep(); if (!on) release(); blocked = null; look(); },
  /** The display needs system exclusive messages: the browser asks the person. A no leaves everything else as it was. */
  async setText(on) {
    settings.text = on; keep();
    release();   // the ports are opened again with another permission
    asking = true;   // MIDI in tells that it is back before a no is known here: that must not ask again
    try { await setMidiSysex(on); } catch (error) { settings.text = false; keep(); toast(error.message || String(error)); } finally { asking = false; }
    look();
    for (const listener of listeners) listener();
  },
};

// what MIDI Learn can take from the profile; the pads in Drum mode are notes and come to it by themselves, Shift stays with the device
const LEARNS = new Set(['knob', 'turn', 'pad', 'button']);
const padDown = new Set();   // pads of the DAW mode that sound as a drum: what was hit as one ends as one
/** The drum that an event of a pad is, or null. */
function asDrum({ type, index, value }) {
  if (type === 'drum' || type === 'drumPress') return {};
  if (type === 'pad' && value > 0) { if (link.surface.padsAreDrums) padDown.add(index); else padDown.delete(index); }
  if (!['pad', 'press'].includes(type) || !padDown.has(index)) return null;
  if (type === 'pad' && value === 0) padDown.delete(index);
  return { number: drumNote(index) };
}
let asking = false;   // the browser is asking the person for system exclusive messages

export function initLaunchkey() {
  mappings.onMove((key, value) => queueMicrotask(() => {   // once the parameter moved
    const at = Array.from({ length: 8 }, (_, i) => ccKey(16, 21 + i)).indexOf(key);
    if (at >= 0 && link) guard(() => link.surface.showMapped(at, value));
  }));
  setMidiParts(launchkeyPort);
  setNamedDevices((device) => Boolean(device && launchkeyPort(device)));   // a mapping can be for any device
  display.onChange(followDisplay);
  onMidiNote((type, pitch) => { if (type === 'on') center.director.key(pitch); });   // a key makes the logo go
  onMidiSysex((name, bytes) => {
    if (!link || (name !== link.control && name !== link.keyboard)) return;   // the guide does not say on which port the answer to a picture comes
    if (!link.proven && name === link.control) prove();
    if (isBitmapAnswer(bytes)) link?.pump?.ready();
  });
  onMidiDevice((name, heard) => {
    if (!link || name !== link.control) return;
    if (!link.proven) prove();
    if (!link) return;
    const event = readLaunchkey(heard);
    if (!event) return;
    const key = heard.kind === 'control' ? ccKey(heard.channel, heard.number) : `n:${heard.channel}:${heard.number}`;
    if (LEARNS.has(event.type) && event.name !== 'shift' && mappings.capture(name, key, heard.kind === 'off' ? 0 : heard.value)) return;
    // the pads in Drum mode are played as if they came from the other port, on channel 10; without a set in Performance the ones in DAW mode too, as the drum of their place
    const drum = asDrum(event);
    if (drum) injectMidi(link.keyboard, { ...heard, channel: DRUM_CHANNEL, number: drum.number ?? heard.number });
    guard(() => link.surface.handle(event));
  });
  onMidiState((on) => {
    look();
    if (on && !asking && settings.on && settings.text && !midiSysex() && midiPortNames().some((name) => launchkeyPort(name))) launchkey.setText(true);
  });
  window.addEventListener('pagehide', release);   // the keyboard is a plain keyboard again when the page closes
  window.addEventListener('pageshow', (event) => { if (event.persisted) look(); });
}
