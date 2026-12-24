// The MIDI devices of the page (M25, contract parts 4 and 8): which are there, what the person chose for each, their state, the drums of the pads, and the clock. A song or a project never
// changes any of it. The panel is keys-devices.js. @ample:midi-devices
import { midiActive, midiChannel, midiOutputs, midiPortError, midiPortNames, onMidiClock, onMidiRaw, onMidiState, retryMidi, setMidiRules } from './midi-hub.js';
import { launchkey } from './launchkey.js';
import { midiTransportOn, setMayPlay, transport } from './midi-commands.js';
import { deviceKey, deviceRules, deviceStatus, groupDevices, velocityTable } from '../lib/midi-devices.mjs';
import { cleanPads, padNote } from '../lib/pad-map.mjs';
import { cleanColours, olderKey, padLook } from '../lib/pad-sounds.mjs';
import { S } from './store.js';
import { drums } from './keys-drums.js';
import { mergeKeys } from '../lib/merge-keys.mjs';
import { createClockMeter, createClockSender, settleClock } from '../lib/midi-clock.mjs';

const STORE = 'ample.midi.devices', PADS = 'ample.midi.pads', COLOURS = 'ample.midi.pad-colours', CLOCK = 'ample.midi.clock', MOST = 64, MOST_KITS = 256, SEND_MS = 25;
const read = (key) => { try { const value = JSON.parse(localStorage.getItem(key) || '{}'); return value && typeof value === 'object' ? value : {}; } catch { return {}; } };
const write = (key, value) => { try { localStorage.setItem(key, JSON.stringify(value)); } catch { /* storage can be blocked */ } };
const listeners = new Set();
const tell = () => { for (const listener of [...listeners]) listener(); };

// the choices that counted for all devices are the first values of each
const before = () => {
  let dock = {}; try { dock = JSON.parse(localStorage.getItem('ample.keys.dock') || '{}') ?? {}; } catch { /* none */ }
  return { channel: midiChannel(), buttons: midiTransportOn(), drums: dock.padsFollow !== true };
};
const readDevices = () => Object.fromEntries(Object.entries(read(STORE)).filter(([key, one]) => key.length <= 200 && one && typeof one === 'object').slice(0, MOST));
const readPads = () => Object.fromEntries(Object.entries(read(PADS)).slice(-MOST_KITS).map(([kit, map]) => [kit, cleanPads(map)]));
const readColours = () => Object.fromEntries(Object.entries(read(COLOURS)).slice(-MOST_KITS).map(([kit, map]) => [kit, cleanColours(map)]));
const kept = readDevices(), pads = readPads(), colours = readColours(), copy = (value) => JSON.parse(JSON.stringify(value));
const bases = { [STORE]: copy(kept), [PADS]: copy(pads), [COLOURS]: copy(colours) };
const take = (key, value, next) => { for (const one of Object.keys(value)) delete value[one]; Object.assign(value, next); bases[key] = copy(next); };
/** Another tab can have written since: only what changed here is changed. */
function writeMine(key, value, readNow) { const next = mergeKeys(bases[key], value, readNow()); write(key, next); take(key, value, next); }
window.addEventListener('storage', (event) => {
  if (event.key === STORE) take(STORE, kept, readDevices());
  else if (event.key === PADS) take(PADS, pads, readPads());
  else if (event.key === COLOURS) take(COLOURS, colours, readColours());
  else if (event.key === CLOCK) source = readSource();
  else return;
  rules.clear(); follow(); tell();
});
const readSource = () => { const value = read(CLOCK).source; return typeof value === 'string' ? value : ''; };
let source = readSource();
const heard = new Map(), sent = new Map(), rules = new Map();   // key of a device -> the time of its last message, in and out; the rules as midi-input.mjs reads them

const tables = new Map(), table = (name) => { if (!tables.has(name)) tables.set(name, name === 'linear' ? null : velocityTable(name)); return tables.get(name); };
// the pads of a kit are kept for the project, the song and the block; those an older version kept by the block alone count until the song has its own
const keyOf = (kit) => (kit ? `${S.project?.id ?? ''}|${S.path ?? ''}|${kit}` : '');
const olderOf = (key) => { const older = olderKey(key); return older && older.slice(older.lastIndexOf('|') + 1); };
const kitOf = (all, key) => all[key] ?? all[olderOf(key) ?? ''] ?? {};
const nowOf = (all) => { const key = keyOf(drums.name() ?? ''); return key ? kitOf(all, key) : all[''] ?? {}; };
function keepKit(all, key, map) {
  delete all[key];   // the newest stands last
  if (Object.keys(map).length || (key && all[olderOf(key)])) all[key] = map;   // none is a choice too, where the older ones would count again
}
/** The drum of a pad in the kit that plays now. */
const drumOf = (note) => padNote(nowOf(pads), note);
/** How a pad looks with a sound or a colour of its own; null for that of its drum. Asked for every pad when a device is painted. */
const lookOf = (note) => {
  const colour = nowOf(colours)[note] ?? null, drum = drumOf(note);
  return colour !== null || drum > 81 ? padLook(drums.block(), drum, colour, drums.isGone(drum)) : null;
};
launchkey.setDrumOf(drumOf, lookOf);
setMidiRules((port) => {
  const key = deviceKey(port);
  if (!rules.has(key)) {
    const chosen = deviceRules(kept[key], before()); rules.set(key, { ...chosen, keys: table(chosen.keys), pads: table(chosen.pads),
      drum: drumOf }); }
  return rules.get(key);
});
const portsNow = () => {
  const outputs = midiOutputs().map((port) => port.name), names = midiPortNames();
  return [...names.map((name) => ({ name, input: true, control: launchkey.partOf(name)?.role === 'control', error: midiPortError(name) })),
    ...outputs.map((name) => ({ name, output: true, control: launchkey.partOf(name)?.role === 'control' }))];
};
const saveDevices = () => { writeMine(STORE, kept, readDevices); rules.clear(); follow(); tell(); };

export const devices = {
  /** The devices that are there and those of before, each with its choices and its state. */
  list() {
    const at = performance.now();
    return groupDevices(portsNow(), kept).map((device) => {
      const chosen = deviceRules(kept[device.key], before()), known = device.inputs.concat(device.outputs).some((name) => launchkey.partOf(name));
      const profile = known && launchkey.on ? (launchkey.status.startsWith('Stopped') ? 'failed' : 'ok') : 'ok';
      const status = deviceStatus(device, { use: chosen.use, midiOn: midiActive(), since: at - (heard.get(device.key) ?? -Infinity), sentSince: at - (sent.get(device.key) ?? -Infinity), profile });
      return { ...device, ...chosen, launchkey: known, status };
    });
  },
  change(key, patch) {
    const now = devices.list().find((one) => one.key === key);
    kept[key] = { ...(kept[key] ?? {}), label: now?.label ?? kept[key]?.label ?? key, ...patch };
    if (patch.sendClock && source === key) kept[key].sendClock = false;   // a device leads or follows
    saveDevices();
  },
  forget(key) {
    const old = kept[key], led = source === key;
    delete kept[key];
    if (led) devices.setSource(''); else saveDevices();
    return () => { if (old) kept[key] = old; if (led) devices.setSource(key); else saveDevices(); };
  },
  retry: retryMidi,
  /** Who leads the tempo: '' for AMPLE, else a device. A device that leads gets no clock: gives the name of the one that lost it, and the way back. */
  get source() { return source; },
  setSource(key) {
    const old = source, send = Object.fromEntries(Object.entries(kept).map(([one, chosen]) => [one, chosen.sendClock === true])), { settings, stopped } = settleClock({ source: key, send });
    source = key; meter = createClockMeter(); write(CLOCK, { source });
    if (stopped) kept[stopped].sendClock = settings.send[stopped];
    saveDevices();
    return { stopped, undo() { source = old; write(CLOCK, { source }); if (stopped) kept[stopped].sendClock = true; saveDevices(); } };
  },
  /** The tempo of the clock that comes in, or null. */
  clockTempo: () => meter.bpm(performance.now()),
  /** What the pads of a drums block of this song are kept under ('' for General MIDI). */
  kitKey: keyOf,
  /** The drums of the pads for a kit (its kitKey). */
  padsOf: (key) => (key ? kitOf(pads, key) : pads[''] ?? {}),
  setPads(key, map) { keepKit(pads, key, cleanPads(map)); writeMine(PADS, pads, readPads); tell(); },
  /** The colours that were chosen for the pads of a kit: { note: id }. */
  coloursOf: (key) => (key ? kitOf(colours, key) : colours[''] ?? {}),
  setColours(key, map) { keepKit(colours, key, cleanColours(map)); writeMine(COLOURS, colours, readColours); tell(); },
  /** The look of a pad: { cell, name, colour, lit, dim }. */
  padLook: (note) => padLook(drums.block(), drumOf(note), nowOf(colours)[note] ?? null, drums.isGone(drumOf(note))),
  /** Another kit gets the pads and colours of a kit, when it has none of its own. */
  copyKit(from, to) {
    if (from === to) return;
    if (!pads[to] && pads[from]) devices.setPads(to, { ...pads[from] });
    if (!colours[to] && colours[from]) devices.setColours(to, { ...colours[from] });
  },
  onChange(listener) { listeners.add(listener); return () => listeners.delete(listener); },
  /** Whether start and stop of a device work the page: with a clock source only of that one. */
  mayPlay: (port) => !source || !port || deviceKey(port) === source,
};

let meter = createClockMeter(), timer = 0;
const senders = new Map();   // key of a device -> its clock
onMidiClock((port) => { if (deviceKey(port) === source) meter.hear(performance.now()); });
/** The clock runs while a device gets it. */
function follow() {
  const outputs = midiActive() ? midiOutputs() : [], wanted = new Map();
  for (const [key, chosen] of Object.entries(kept)) {
    if (chosen.sendClock !== true || chosen.use === 'off' || key === source) continue;
    const port = outputs.find((one) => deviceKey(one.name) === key && launchkey.partOf(one.name)?.role !== 'control');
    if (port) wanted.set(key, port);
  }
  for (const [key, sender] of senders) if (!wanted.has(key)) { sender.stop(); senders.delete(key); }
  for (const [key, port] of wanted) {
    if (!senders.has(key)) senders.set(key, createClockSender({ now: () => performance.now(),
      send(bytes, at) { try { port.send(bytes, Math.max(0, at + (kept[key]?.delay ?? 0))); } catch { /* unplugged */ } } }));
  }
  if (senders.size && !timer) {
    timer = setInterval(() => { const state = { playing: transport.playing(), beat: transport.position(), tempo: transport.tempo() };
      for (const sender of senders.values()) sender.tick(state); }, SEND_MS);
  } else if (!senders.size) { clearInterval(timer); timer = 0; }
}
// the clock, our lights and our pictures are no sign of someone playing
onMidiRaw((port, bytes, out) => {
  const isOurs = out && launchkey.partOf(port)?.role === 'control';
  if (bytes[0] < 0xf8 && !isOurs) (out ? sent : heard).set(deviceKey(port), performance.now());
});
onMidiState((on) => {
  if (on) for (const device of groupDevices(portsNow())) if (!kept[device.key] && Object.keys(kept).length < MOST) kept[device.key] = { label: device.label, ...deviceRules(null, before()) };
  if (on) writeMine(STORE, kept, readDevices);
  if (!on) { for (const sender of senders.values()) sender.stop(); senders.clear(); }
  rules.clear(); follow(); tell();
});
launchkey.onChange(tell);
setMayPlay(devices.mayPlay);
