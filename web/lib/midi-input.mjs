// What the messages of the MIDI ports become for the page (M25, LK3 and LK5): notes with their channel, the pedal, the wheel, modulation and pressure go to
// the players, a controller to the knobs that learned it, start and stop to the transport, and a port that is for buttons and lights to its device. Remembers
// what is held per port, so that a port that goes away leaves no note behind. Pure: no Web MIDI.
import { bendValue } from './virtual-keys.mjs';

/** General MIDI: the pads of a keyboard play drums on this channel. */
export const DRUM_CHANNEL = 10;
const PEDAL = 64, MODULATION = 1, SOUND_OFF = 120, NOTES_OFF = 123;

/**
 * emit(type, number, value, channel): 'on', 'off', 'sustain' (127 or 0), 'bend' (-1 to 1), 'modulation' (0 to 127), 'pressure' (number is the pitch, -1 the whole channel),
 * 'control' (any other controller that nothing used: a take keeps it).
 * control(cc, value, channel): any other controller; returns true when something used it (then the modulation strip gives no vibrato).
 * press(note, velocity, channel): a key or pad goes down (velocity 0: it goes up); returns true when it works something it learned, and then it plays no note.
 * program(program, channel): a program change; front(): a view that has the keyboard now and plays the notes itself ({ hear('on' | 'off' | 'program', number, velocity) }), or null;
 * transport('start' | 'continue' | 'stop', name of the port); clock(name): one of the 24 clocks of a beat;
 * rules(name): what the person chose for the device of that port, or null: { use: 'notes' | 'controls' | 'off', channel (0 for all), drums (channel 10 plays the drums, else the block),
 * drum(note): the drum a pad was given,
 * buttons (start and stop count), keys and pads: 128 velocities }; without it `channel()` holds for all; device(name, message): a message of a port that `isDevice(name)` says is not music.
 */
export function createMidiInput({ emit, program = () => {}, front = () => null, control = () => false, press = () => false, transport = () => {}, clock = () => {}, device = () => {}, isDevice = () => false, channel = () => 0, rules = () => null }) {
  const ports = new Map();   // port id -> { held: channel * 128 + note -> { pitch, channel } as it plays, pedals, moved: channels with a wheel or a strip away from its rest }
  const stateOf = (id) => { if (!ports.has(id)) ports.set(id, { held: new Map(), pedals: new Set(), moved: new Set() }); return ports.get(id); };
  const release = (state, only = 0) => {
    for (const [key, plays] of [...state.held]) if (!only || Math.floor(key / 128) === only) { state.held.delete(key); ends(plays); }
  };
  const ends = (plays) => { if (plays.front) plays.front.hear('off', plays.pitch, 0); else emit('off', plays.pitch, 0, plays.channel); };
  return {
    /** One message of readLive (midi-message.mjs) from the port `{ id, name }`. */
    hear(port, message) {
      if (!message) return;
      if (isDevice(port.name)) { device(port.name, message); return; }
      const { kind, number, value, channel: on } = message, rule = rules(port.name), wanted = rule?.channel ?? channel();
      const state = stateOf(port.id), key = on * 128 + number;
      if (kind === 'off' && state.held.has(key)) {
        const plays = state.held.get(key);
        if (plays.front && state.pedals.has(on)) { plays.up = true; return; }   // the players hold a note under the pedal themselves, the view does not
        state.held.delete(key); ends(plays); return;
      }   // also after another choice
      if (rule?.use === 'off') return;
      if (kind === 'clock') { clock(port.name); return; }
      if (kind === 'start' || kind === 'continue' || kind === 'stop') { if (rule?.buttons !== false) transport(kind, port.name); return; }
      if (!on || (wanted && on !== wanted)) return;
      if (rule?.use === 'controls' && !['control', 'on', 'off'].includes(kind)) return;
      if (kind === 'on') {
        if (press(number, value, on) || rule?.use === 'controls') return;   // a pad or a key that learned something
        const view = front();
        if (state.held.get(key)?.front) { ends(state.held.get(key)); state.held.delete(key); }   // struck again under the pedal
        if (view) {
          state.held.set(key, { pitch: number, channel: on, front: view, up: false });
          view.hear('on', number, (on === DRUM_CHANNEL ? rule?.pads : rule?.keys)?.[value] ?? value);
          return;
        }
        const pad = on === DRUM_CHANNEL, isDrum = pad && rule?.drums !== false;   // pads that are no drums play as keys
        const plays = { pitch: isDrum ? rule?.drum?.(number) ?? number : number, channel: pad && !isDrum ? 0 : on };
        state.held.set(key, plays);
        emit('on', plays.pitch, (pad ? rule?.pads : rule?.keys)?.[value] ?? value, plays.channel);
      } else if (kind === 'off') { if (!press(number, 0, on)) emit('off', number, 0, on); }
      else if (kind === 'bend') { const bent = bendValue(value & 0x7f, value >> 7); if (bent) state.moved.add(on); emit('bend', 0, bent, on); }
      else if (kind === 'program') { front()?.hear('program', value, 0); program(value, on); }
      else if (kind === 'pressure') { const plays = state.held.get(key); if (!plays?.front) emit('pressure', plays?.pitch ?? number, value, plays?.channel ?? on); }
      else if (kind === 'channel-pressure') { if (value) state.moved.add(on); emit('pressure', -1, value, on); }
      else if (kind === 'control' && number === PEDAL) { 
        if (value >= 64) state.pedals.add(on); else {
          state.pedals.delete(on);
          for (const [held, plays] of [...state.held]) if (plays.up && plays.channel === on) { state.held.delete(held); ends(plays); }
        }
        emit('sustain', 0, value >= 64 ? 127 : 0, on);
      }
      else if (kind === 'control' && (number === SOUND_OFF || number === NOTES_OFF)) release(state, on);
      else if (kind === 'control' && !control(number, value, on)) {
        if (number !== MODULATION) { emit('control', number, value, on); return; }
        if (value) state.moved.add(on);
        emit('modulation', 0, value, on);
      }
    },
    /** The port is gone (unplugged, or MIDI in went off): everything it held is let go. */
    gone(id) {
      const state = ports.get(id);
      if (!state) return;
      ports.delete(id);
      for (const on of state.pedals) emit('sustain', 0, 0, on);
      release(state);
      for (const on of state.moved) { emit('bend', 0, 0, on); emit('modulation', 0, 0, on); emit('pressure', -1, 0, on); }
    },
    ids: () => [...ports.keys()],
  };
}
