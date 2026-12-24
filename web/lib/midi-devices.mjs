// The MIDI ports of the machine as devices (M25, contract part 4): the two ports of one keyboard are one line, a state is a word, and the choices are kept per device. Pure: no Web MIDI.
import { portPart } from './launchkey.mjs';

/** The states of a device and their words. */
export const STATUS_WORDS = {
  notConnected: 'Not connected', ready: 'Ready', connected: 'Connected', active: 'Receiving', sending: 'Sending', off: 'Off', busy: 'In use by another program', partial: 'Partly supported',
  failed: 'Stopped', unknown: 'MIDI in is off',
};
export const USES = [['notes', 'Plays notes', 'Its keys and pads play'], ['controls', 'Controls only', 'Its knobs and buttons work; it plays no notes'], ['off', 'Off', 'Nothing of it is used']];
/** How hard a key sounds. */
export const TOUCHES = [['linear', 'As played'], ['soft', 'Soft'], ['hard', 'Hard'], ['fixed', 'Fixed 100']];
export const PAD_PRESSURES = [['volume', 'Volume'], ['filter', 'Filter'], ['pitch', 'Pitch'], ['roll', 'Roll'], ['none', 'None']];
const MOST_DEVICES = 64, clamp = (value, low, high) => Math.max(low, Math.min(high, value));

/** What a device does until the person chooses: `before` holds the choices of the time when they counted for every device. */
export const deviceDefaults = (before = {}) => ({
  use: 'notes', drums: before.drums !== false, keys: 'linear', pads: 'linear', channel: clamp(Math.round(Number(before.channel) || 0), 0, 16), buttons: before.buttons !== false,
  sendClock: false, delay: 0,
});
/** The choices of a device with every value held to its range (a saved text is data from outside). */
export function deviceRules(saved, before) {
  const without = deviceDefaults(before), one = saved && typeof saved === 'object' ? saved : {}, of = (list, value, fallback) => (list.some(([id]) => id === value) ? value : fallback);
  const flag = (name) => (typeof one[name] === 'boolean' ? one[name] : without[name]);
  return {
    use: of(USES, one.use, without.use), drums: flag('drums'), keys: of(TOUCHES, one.keys, without.keys), pads: of(TOUCHES, one.pads, without.pads),
    channel: Number.isInteger(one.channel) ? clamp(one.channel, 0, 16) : without.channel, buttons: flag('buttons'), sendClock: flag('sendClock'),
    delay: Number.isFinite(one.delay) ? clamp(Math.round(one.delay), -500, 500) : 0,
  };
}

/** The name of the device a port belongs to: without the "MIDIIN2 (...)" of a second port. A number that Windows puts before it ("2- Keys") stays: it can be a second one of the same kind. */
export const deviceLabel = (port) => (/^MIDI(?:IN|OUT)\d+\s*\((.*?)\)?$/i.exec(port)?.[1] ?? port).replace(/\s+DAW(?: (?:In|Out|Port))?$/i, '').trim() || port || 'Unnamed device';
const plain = (label) => label.replace(/^\d+- (?=\S)/, '');
/** What a device is kept by: the same for all its ports, whatever the case. */
export const deviceKey = (port) => (portPart(deviceLabel(port)).device || deviceLabel(port)).toLowerCase();

/**
 * The devices of a list of ports. ports: [{ name, input, output, control (a port of buttons and lights), error }]; known: the devices of before, { key: { label } }.
 * Gives [{ key, label, there, inputs: [name], outputs: [name], control: name | null, errors: [{ port, error, control }] }]: those that are there in the order of the ports, then the others.
 */
export function groupDevices(ports, known = {}) {
  const found = new Map();
  for (const port of ports) {
    const key = deviceKey(port.name);
    if (!found.has(key)) found.set(key, { key, label: deviceLabel(port.name), there: true, inputs: [], outputs: [], control: null, errors: [] });
    const device = found.get(key);
    if (port.input && !device.inputs.includes(port.name)) device.inputs.push(port.name);
    if (port.output && !device.outputs.includes(port.name)) device.outputs.push(port.name);
    if (port.control) device.control ??= port.name; else device.label = deviceLabel(port.name);
    if (port.error) device.errors.push({ port: port.name, error: port.error, control: port.control === true });
  }
  const names = new Set([...found.values()].map((device) => device.label));
  for (const device of found.values()) if (!names.has(plain(device.label))) device.label = plain(device.label);   // the only one: the number says nothing
  const gone = Object.entries(known).filter(([key]) => !found.has(key)).map(([key, one]) => ({ key, label: one.label || key, there: false, inputs: [], outputs: [], control: null, errors: [] }));
  return [...found.values(), ...gone].slice(0, MOST_DEVICES);
}

/** The state of a device; since: milliseconds since its last message, or Infinity; profile: 'ok', 'text only' (something of it does not work) or 'failed'. */
export function deviceStatus(device, { use = 'notes', midiOn = true, since = Infinity, sentSince = Infinity, profile = 'ok' } = {}) {
  if (!device.there && midiOn) return 'notConnected';
  if (use === 'off') return 'off';
  if (!device.there) return 'unknown';   // the ports are only known while MIDI in is on
  if (device.errors.length) return device.errors.every((one) => one.control) && device.inputs.length > 1 ? 'partial' : 'busy';
  if (profile === 'failed') return 'failed';
  if (!midiOn) return 'ready';
  if (since < 200) return 'active';
  if (sentSince < 200) return 'sending';
  return profile === 'ok' ? 'connected' : 'partial';
}

/** What a velocity becomes: 128 values. The twin of VelocityCurves (src/Ample.Serendipity/MidiLive/VelocityCurves.cs), held to spec-tests/twins/velocity-curves.json. */
export function velocityTable(name) {
  return Array.from({ length: 128 }, (_, v) => {
    if (v === 0) return 0;
    const hit = (v - 1) / 126, sounds = name === 'soft' ? 1 + 126 * Math.sqrt(hit) : name === 'hard' ? 1 + 126 * hit * hit : name === 'fixed' ? 100 : v;
    return clamp(Math.floor(sounds + 0.5), 1, 127);
  });
}
