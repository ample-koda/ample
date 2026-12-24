// What the MIDI input of the browser hands on: every kind of message goes to its own handler, and a program change is not the pitch wheel. Run: node --test web/lib/test/midi-in.test.mjs
import assert from 'node:assert/strict';
import { afterEach, beforeEach, test } from 'node:test';

const input = { name: 'fake', onmidimessage: null };
// the page's own window, as caps.mjs and midi-in.js see it
const navigator = { requestMIDIAccess: async () => ({ inputs: new Map([['fake', input]]), onstatechange: null }) };
const before = ['window', 'navigator'].map((name) => [name, Object.getOwnPropertyDescriptor(globalThis, name)]);

beforeEach(() => { for (const [name, value] of [['window', { navigator }], ['navigator', navigator]]) Object.defineProperty(globalThis, name, { value, configurable: true, writable: true }); });
afterEach(() => { for (const [name, was] of before) if (was) Object.defineProperty(globalThis, name, was); else delete globalThis[name]; });

test('every message goes to its own handler', async () => {
  const { startMidiIn } = await import('../../app/midi-in.js');
  const heard = [], hear = (kind) => (...said) => heard.push([kind, ...said]);
  const run = await startMidiIn({ emit: (...said) => heard.push(said), control: (...said) => { heard.push(['learn', ...said]); return true; }, program: hear('program') });
  for (const data of [[0x90, 60, 100], [0x80, 60, 0], [0xb0, 64, 127], [0xb1, 7, 90], [0xc3, 5], [0xd0, 9], [0xe0, 0, 64]]) input.onmidimessage({ data });
  run.stop();
  assert.deepEqual(heard.filter(([kind]) => !['pressure', 'modulation'].includes(kind)).slice(0, 6),
    [['on', 60, 100, 1], ['off', 60, 0, 1], ['sustain', 0, 127, 1], ['learn', 7, 90, 2], ['program', 5, 4], ['bend', 0, 0, 1]]);
});

test('the switch of the page hands a program change to those who ask for it, and the note listeners hear nothing', async () => {
  const { onMidiNote, onMidiProgram, setMidi } = await import('../../app/midi-hub.js');
  const programs = [], notes = [], stop = onMidiProgram((...said) => programs.push(said));
  onMidiNote((...said) => notes.push(said));
  await setMidi(true, false);
  input.onmidimessage({ data: [0xc0, 0] });
  stop();
  input.onmidimessage({ data: [0xc0, 1] });
  await setMidi(false, false);
  assert.deepEqual(programs, [[0, 1]]);
  assert.deepEqual(notes, []);
});

test('a pattern that has the keyboard takes the notes before the players, and each ends where it began', async () => {
  const { createMidiInput } = await import('../midi-input.mjs');
  const played = [], written = [], view = { hear: (...said) => written.push(said) }, port = { id: 'a', name: 'Keys' };
  let has = true;
  const midi = createMidiInput({ emit: (kind, number) => { if (kind === 'on' || kind === 'off') played.push([kind, number]); }, front: () => (has ? view : null) });
  const hear = (kind, number, value, channel = 1) => midi.hear(port, { kind, number, value, channel });
  hear('on', 60, 100); hear('control', 64, 127); hear('off', 60, 0);
  assert.deepEqual(written, [['on', 60, 100]]);   // the pedal holds it
  has = false;
  hear('on', 62, 90);
  hear('control', 64, 0);
  assert.deepEqual(written.at(-1), ['off', 60, 0]);
  has = true;
  hear('off', 62, 0);
  assert.deepEqual(played, [['on', 62], ['off', 62]]);
  hear('on', 36, 80, 10); hear('program', 0, 4);
  assert.deepEqual(written.slice(-2), [['on', 36, 80], ['program', 4, 0]]);
  midi.gone('a');   // pulled out
  assert.deepEqual(written.at(-1), ['off', 36, 0]);
});
