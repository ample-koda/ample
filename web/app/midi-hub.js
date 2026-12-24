// One MIDI in for the whole app: the buttons of the Jam, the Delay Llama window and the keyboard dock all switch the same input, and its notes go to one place (keys-play.js). It is remembered, so it
// comes back on when a window that plays is opened the next time. @ample:midi-in
import { midiAvailable, startMidiIn } from './midi-in.js';

const STORE = 'ample.midi.on', CHANNEL = 'ample.midi.channel';
const stateListeners = new Set(), noteListeners = new Set(), controlListeners = new Set(), transportListeners = new Set(),
  deviceListeners = new Set(), programListeners = new Set(), sysexListeners = new Set(), rawListeners = new Set(), pressListeners = new Set(), clockListeners = new Set();
let rulesOf = () => null;   // what the person chose for the device of a port (midi-devices.js)
let deviceOf = () => null;   // what a port is, by the profiles (launchkey.js)
let run = null, names = [], starting = null, channelNow = null, withSysex = false;

const saved = () => { try { return localStorage.getItem(STORE) === '1'; } catch { return false; } };
const keep = (on) => { try { localStorage.setItem(STORE, on ? '1' : '0'); } catch { /* storage can be blocked */ } };
const tell = () => { for (const listener of stateListeners) listener(Boolean(run), names); };
const listen = (set) => (listener) => { set.add(listener); return () => set.delete(listener); };

/** The channel that is listened to: 0 for all, 1 to 16 for one (remembered). */
export function midiChannel() { if (channelNow === null) { try { channelNow = Number(localStorage.getItem(CHANNEL)) || 0; } catch { channelNow = 0; } } return channelNow; }
export function setMidiChannel(channel) { channelNow = Math.max(0, Math.min(16, Math.round(channel))); try { localStorage.setItem(CHANNEL, String(channelNow)); } catch { /* storage can be blocked */ } tell(); }
export const midiCan = midiAvailable;
export const midiActive = () => Boolean(run);
/** The keyboards that are connected (the port for the buttons and lights of a known device is left out). */
export const midiNames = () => names;
/** Hears the switch (on or off) and the devices that are connected. Returns the way to stop. */
export const onMidiState = listen(stateListeners);
/**
 * Hears the input: (type, number, value, channel) with 'on' and 'off' (pitch, velocity), 'sustain' (0, 127 or 0) for the pedal, 'bend' (0, -1 to 1) for the wheel, 'modulation' (0, 0 to 127)
 * and 'pressure' (the pitch or -1 for the whole channel, 0 to 127). Returns the way to stop.
 */
export const onMidiNote = listen(noteListeners);
/** Hears a controller change (cc 0 to 127 except the sustain pedal, value 0 to 127, channel 1 to 16); a listener that uses it returns true. Returns the way to stop. */
export const onMidiControl = listen(controlListeners);
/** Hears start, continue and stop of a device. Returns the way to stop. */
export const onMidiTransport = listen(transportListeners);
/** Hears the messages of a port that is not music: (name of the port, message of readLive). Returns the way to stop. */
export const onMidiDevice = listen(deviceListeners);
/** Hears a key or a pad (note, velocity or 0 when it goes up, channel); a listener that uses it returns true and it plays no note. */
export const onMidiPress = listen(pressListeners);
/** Hears one of the 24 clocks of a beat: (name of the port). */
export const onMidiClock = listen(clockListeners);
/** Hears every message as it is, in and out: (name of the port, bytes, out). */
export const onMidiRaw = listen(rawListeners);
const raw = (name, bytes, out) => { for (const listener of rawListeners) listener(name, bytes, out); };
/** The outputs of the machine: [{ name, send(bytes, at) }]; a song or project never reaches them. `at` is a time of performance.now(), now without it. */
export const midiOutputs = () => (run?.outputs() ?? []).map((port) => ({ name: port.name, send(bytes, at) { port.send(bytes, at); raw(port.name, bytes, true); } }));
/** Why a port could not be opened, or undefined; and another try. */
export const midiPortError = (name) => run?.errorOf?.(name);
export const retryMidi = () => run?.retry?.();
/** Says what the person chose for the device of a port: rules(name) -> { use, channel, drums, buttons, keys, pads } (midi-input.mjs) or null. */
export function setMidiRules(rules) { rulesOf = rules; }
/** All ports as they are called, also those that are not music. */
export const midiPortNames = () => run?.names() ?? [];
/** A message as if it came from the port `name` (the pads of a device that sends them to its other port). */
export const injectMidi = (name, message) => run?.inject(name, message);
/** Whether system exclusive messages may be sent. */
export const midiSysex = () => Boolean(run) && withSysex;

const isDevice = (name) => deviceOf(name)?.role === 'control';
/** Hears the system exclusive messages of every port: (name of the port, bytes). Returns the way to stop. */
export const onMidiSysex = listen(sysexListeners);
/** Says what a port is: part(name) -> { role: 'keyboard' | 'control' } or null. The lists of the devices are made again. */
export function setMidiParts(part) { deviceOf = part; names = midiPortNames().filter((name) => !isDevice(name)); if (run) tell(); }

async function start(sysex) {
  const began = await startMidiIn({
    sysex,
    emit: (...message) => { for (const listener of noteListeners) listener(...message); },
    program: (program, channel) => { for (const listener of programListeners) listener(program, channel); },
    front: () => (front?.wants() ? front : null),
    control: (cc, value, channel) => { let used = false; for (const listener of controlListeners) used = listener(cc, value, channel) === true || used; return used; },
    transport: (kind, name) => { for (const listener of transportListeners) listener(kind, name); },
    device: (name, message) => { for (const listener of deviceListeners) listener(name, message); },
    press: (note, velocity, channel) => { let used = false; for (const listener of pressListeners) used = listener(note, velocity, channel) === true || used; return used; },
    clock: (name) => { for (const listener of clockListeners) listener(name); },
    rules: (name) => rulesOf(name),
    onRaw: (name, bytes) => raw(name, bytes, false),
    onSysex: (name, bytes) => { for (const listener of sysexListeners) listener(name, bytes); },
    isDevice,
    channel: midiChannel,
    onChange: (list) => { names = list.filter((name) => !isDevice(name)); tell(); },
  });
  run = began; withSysex = sysex; names = began.names().filter((name) => !isDevice(name));
}

/** Hears a program change (program 0 to 127, channel 1 to 16). Returns the way to stop. */
export const onMidiProgram = listen(programListeners);
let front = null;
/**
 * A view that takes the notes itself while it has the keyboard (a pattern of the Tracker): wants() says whether it does now, hear('on' | 'off' | 'program', number, velocity) gets them. No
 * player hears those notes; each ends where it began, also when the view lost the keyboard, the pedal held it or the device went. Returns the way to stop.
 */
export function setMidiFront(view) { front = view; return () => { if (front === view) front = null; }; }

// one tab has MIDI in: with two, every key would sound twice
const LOCK = 'ample-midi-in';
let letGo = null, elsewhere = false;
/** Whether another tab has MIDI in. */
export const midiElsewhere = () => elsewhere && !run;
function claim(steal) {
  if (!navigator.locks) return Promise.resolve(true);   // without locks (http on another machine) nothing can be told apart
  return new Promise((done) => {
    navigator.locks.request(LOCK, steal ? { steal: true } : { ifAvailable: true }, (lock) => {
      done(Boolean(lock));
      return lock ? new Promise((free) => { letGo = free; }) : undefined;
    }).catch(() => { done(false); elsewhere = true; if (run) setMidi(false, false); });   // another tab took it
  });
}
/** Switches the MIDI input on or off; take: also when another tab has it. Throws a message the user can read when it cannot be switched on. */
export async function setMidi(on, remember = true, take = false) {
  if (!on) { const old = run; run = null; old?.stop(); names = []; letGo?.(); letGo = null; if (remember) keep(false); tell(); return; }
  if (run) return;
  starting ||= (async () => {
    elsewhere = !await claim(take);
    if (elsewhere) { tell(); throw new Error('MIDI in is used by another tab.'); }
    try { await start(false); } catch (error) { letGo?.(); letGo = null; throw error; }
    if (remember) keep(true);
    tell();
  })().finally(() => { starting = null; });
  await starting;
}
/** What to offer when MIDI in did not come on: the words of the button and what it does. Rejects as setMidi does. */
export const midiAgain = () => (midiElsewhere() ? ['Use it here', () => setMidi(true, true, true)] : ['Try again', () => setMidi(true)]);

/** Asks the browser for system exclusive messages (or gives them up) while MIDI in is on. Throws when the person says no; MIDI in then goes on as it was. */
export async function setMidiSysex(on) {
  if (!run || withSysex === on) return;
  const old = run;
  run = null; old.stop();   // what it held is let go first
  try { await start(on); } catch (error) { await start(false); tell(); throw error; }
  tell();
}

/** Puts the input back on when it was on the last time (quietly: a browser that does not allow it is left alone). */
export function restoreMidi() { if (!run && saved() && midiAvailable()) setMidi(true, false).catch(() => {}); }
export const toggleMidi = () => setMidi(!run);
