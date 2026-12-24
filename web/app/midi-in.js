// MIDI in from the browser (Web MIDI): a keyboard on USB or a virtual MIDI cable (loopMIDI and the like) shows up as an input. Every message is read
// (web/lib/midi-message.mjs) and given to web/lib/midi-input.mjs, which knows what it is for. Listening follows plugged and unplugged devices. The outputs are
// for the lights and the display of a device that is known (launchkey.js); system exclusive messages need a permission of their own. @ample:midi-in
import { capabilities, whyNot } from '../lib/caps.mjs';
import { createMidiInput } from '../lib/midi-input.mjs';
import { readLive } from '../lib/midi-message.mjs';

/** True when this browser can do MIDI at all (Chrome and Edge do, over https or localhost). */
export const midiAvailable = () => capabilities().midi;
const nameOf = (port) => port.name || port.id || 'Unnamed device';

/**
 * Starts listening to every MIDI input. Throws a message the user can read. `handlers` are those of createMidiInput, and onChange(names) when the ports change.
 * onRaw(name, bytes) hears every message as it is. `sysex` asks the browser for system exclusive messages as well (its own question to the person); onSysex(name, bytes) hears them. Returns
 * { names(), outputs() -> [{ name, send(bytes) }], inject(name, message): a message as if it came from that port, stop() }.
 */
export async function startMidiIn({ sysex = false, onChange = () => {}, onSysex = () => {}, onRaw = () => {}, ...handlers }) {
  if (!midiAvailable()) throw new Error(whyNot('midi'));
  let access;
  try { access = await navigator.requestMIDIAccess(sysex ? { sysex: true } : undefined); } catch (error) {
    const refused = ['NotAllowedError', 'SecurityError'].includes(error?.name);
    throw new Error(refused ? 'MIDI is blocked for this page. Allow it in the lock menu of the address bar.' : `No MIDI access: ${error?.message || 'unknown reason'}`);
  }
  const input = createMidiInput(handlers);
  const errors = new Map();   // name of a port -> why it could not be opened (another program has it)
  const live = () => [...access.inputs.values()].filter((port) => port.state !== 'disconnected');
  const names = () => live().map(nameOf);
  const attach = () => {
    const inputs = live(), ids = new Set(inputs.map((port) => port.id));
    for (const id of input.ids()) if (!ids.has(id)) input.gone(id);
    for (const port of inputs) port.onmidimessage = (event) => {
      onRaw(nameOf(port), event.data);
      if (event.data[0] === 0xf0) onSysex(nameOf(port), event.data); else input.hear({ id: port.id, name: nameOf(port) }, readLive(event.data));
    };
    for (const port of inputs) {
      port.open?.().then(() => { if (errors.delete(nameOf(port))) onChange(names()); }, () => { if (!errors.has(nameOf(port))) { errors.set(nameOf(port), 'busy'); onChange(names()); } });
    }
    onChange(names());
  };
  attach();
  access.onstatechange = attach;
  return {
    names,
    /** Why a port could not be opened, or undefined; and another try for all of them. */
    errorOf: (name) => errors.get(name),
    retry: attach,
    outputs: () => [...(access.outputs?.values() ?? [])].filter((port) => port.state !== 'disconnected').map((port) => ({ name: nameOf(port), send: (bytes, at) => port.send(bytes, at) })),
    inject(name, message) { const port = live().find((p) => nameOf(p) === name); input.hear({ id: port?.id ?? name, name }, message); },
    stop() {
      access.onstatechange = null;
      for (const port of access.inputs.values()) port.onmidimessage = null;
      for (const id of input.ids()) input.gone(id);
    },
  };
}
