// What the messages of the ports become (midi-input.mjs): which player hears them, and that nothing hangs when a port goes away.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createMidiInput } from '../midi-input.mjs';

const KEYS = { id: 'k', name: 'Keys' }, DAW = { id: 'd', name: 'Keys DAW' };
const said = (kind, number, value, channel) => ({ kind, number, value, channel });
function input(more = {}) {
  const log = [];
  return { log, midi: createMidiInput({ emit: (...a) => log.push(a), isDevice: (name) => name.endsWith('DAW'), ...more }) };
}

test('notes, pedal, wheel and pressure keep their channel', () => {
  const { log, midi } = input();
  midi.hear(KEYS, said('on', 60, 100, 1)); midi.hear(KEYS, said('on', 36, 90, 10)); midi.hear(KEYS, said('off', 60, 12, 1));
  midi.hear(KEYS, said('control', 64, 64, 1)); midi.hear(KEYS, said('control', 64, 63, 1));
  midi.hear(KEYS, said('bend', 0, 0, 1)); midi.hear(KEYS, said('bend', 0, 8192, 1));
  midi.hear(KEYS, said('pressure', 36, 40, 10)); midi.hear(KEYS, said('channel-pressure', 0, 50, 1));
  assert.deepEqual(log, [
    ['on', 60, 100, 1], ['on', 36, 90, 10], ['off', 60, 0, 1], ['sustain', 0, 127, 1], ['sustain', 0, 0, 1], ['bend', 0, -1, 1], ['bend', 0, 0, 1],
    ['pressure', 36, 40, 10], ['pressure', -1, 50, 1]]);
});

test('the modulation strip is a vibrato, unless a knob learned it', () => {
  const heard = [], { log, midi } = input({ control: (cc) => { heard.push(cc); return cc === 21; } });
  midi.hear(KEYS, said('control', 1, 80, 1)); midi.hear(KEYS, said('control', 21, 80, 1)); midi.hear(KEYS, said('control', 22, 80, 1));
  assert.deepEqual(heard, [1, 21, 22]);
  assert.deepEqual(log, [['modulation', 0, 80, 1], ['control', 22, 80, 1]]);   // 21 turned a knob
  const taken = input({ control: () => true });
  taken.midi.hear(KEYS, said('control', 1, 80, 1));
  assert.deepEqual(taken.log, []);
});

test('one channel: the others are not heard', () => {
  const { log, midi } = input({ channel: () => 2 });
  midi.hear(KEYS, said('on', 60, 100, 1)); midi.hear(KEYS, said('on', 61, 100, 2));
  assert.deepEqual(log, [['on', 61, 100, 2]]);
});

test('a port for buttons and lights is never music', () => {
  const got = [], { log, midi } = input({ device: (name, message) => got.push([name, message.number]) });
  midi.hear(DAW, said('on', 96, 100, 1));
  assert.deepEqual(log, []); assert.deepEqual(got, [['Keys DAW', 96]]);
});

test('start and stop go to the transport', () => {
  const got = [], { log, midi } = input({ transport: (kind) => got.push(kind) });
  for (const kind of ['start', 'continue', 'stop', 'clock']) midi.hear(KEYS, said(kind, 0, 0, 0));
  assert.deepEqual(got, ['start', 'continue', 'stop']); assert.deepEqual(log, []);
});

test('a port that goes away lets go of its notes, pedal and wheel, and only of its own', () => {
  const { log, midi } = input(), other = { id: 'o', name: 'Other' };
  midi.hear(KEYS, said('on', 60, 100, 1)); midi.hear(KEYS, said('on', 36, 100, 10)); midi.hear(KEYS, said('control', 64, 127, 1)); midi.hear(KEYS, said('bend', 0, 16383, 1));
  midi.hear(other, said('on', 70, 100, 1));
  log.length = 0;
  midi.gone('k');
  assert.deepEqual(log, [['sustain', 0, 0, 1], ['off', 60, 0, 1], ['off', 36, 0, 10], ['bend', 0, 0, 1], ['modulation', 0, 0, 1], ['pressure', -1, 0, 1]]);
  log.length = 0;
  midi.gone('k');
  assert.deepEqual(log, []);
});

test('all notes off (controller 123) lets go of one channel', () => {
  const { log, midi } = input();
  midi.hear(KEYS, said('on', 60, 100, 1)); midi.hear(KEYS, said('on', 36, 100, 10)); log.length = 0;
  midi.hear(KEYS, said('control', 123, 0, 1));
  assert.deepEqual(log, [['off', 60, 0, 1]]);
});

test('the choices of a device: use, touch, drums and what a pad plays', () => {
  const rule = { use: 'notes', channel: 0, drums: true, buttons: true, keys: null, pads: null }, log = [];
  const midi = createMidiInput({ emit: (...m) => log.push(m), transport: (...m) => log.push(m), press: (note) => note === 99, rules: () => rule });
  const port = { id: 'k', name: 'Keys' }, take = () => log.splice(0);
  rule.keys = Array.from({ length: 128 }, () => 100); rule.drum = (note) => (note === 37 ? 49 : note);
  midi.hear(port, { kind: 'on', number: 60, value: 12, channel: 1 }); midi.hear(port, { kind: 'on', number: 37, value: 90, channel: 10 });
  assert.deepEqual(take(), [['on', 60, 100, 1], ['on', 49, 90, 10]]);
  rule.drum = undefined;   // another choice while the pad is down: the note that sounds is the one that ends
  midi.hear(port, { kind: 'pressure', number: 37, value: 40, channel: 10 }); midi.hear(port, { kind: 'off', number: 37, value: 0, channel: 10 });
  assert.deepEqual(take(), [['pressure', 49, 40, 10], ['off', 49, 0, 10]]);
  rule.drums = false;
  midi.hear(port, { kind: 'on', number: 36, value: 90, channel: 10 });
  assert.deepEqual(take(), [['on', 36, 90, 0]]);   // a key like the others
  rule.use = 'off';
  midi.hear(port, { kind: 'off', number: 60, value: 0, channel: 1 }); midi.hear(port, { kind: 'on', number: 62, value: 90, channel: 1 });
  assert.deepEqual(take(), [['off', 60, 0, 1]]);   // what sounds still ends
  rule.use = 'controls';
  midi.hear(port, { kind: 'on', number: 62, value: 90, channel: 1 }); midi.hear(port, { kind: 'bend', number: 0, value: 0, channel: 1 }); midi.hear(port, { kind: 'start' });
  assert.deepEqual(take(), [['start', 'Keys']]);
  rule.use = 'notes'; rule.buttons = false;
  midi.hear(port, { kind: 'on', number: 99, value: 90, channel: 1 }); midi.hear(port, { kind: 'off', number: 99, value: 0, channel: 1 }); midi.hear(port, { kind: 'start' });
  assert.deepEqual(take(), []);   // a pad that learned something plays nothing
});
