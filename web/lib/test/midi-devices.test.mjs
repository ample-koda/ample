import test from 'node:test';
import assert from 'node:assert/strict';
import { deviceRules, deviceStatus, groupDevices } from '../midi-devices.mjs';
import { createClockMeter, createClockSender, settleClock } from '../midi-clock.mjs';
import { cleanPads, drumOf, padNote, TWO_BY_EIGHT } from '../pad-map.mjs';

const LK = 'Launchkey Mini MK4 37', PORTS = [
  { name: LK, input: true }, { name: `MIDIIN2 (${LK})`, input: true, control: true }, { name: '2- Agjpqy ÉÅ Stage Piano', input: true }, { name: `MIDIOUT2 (${LK})`, output: true, control: true },
];
test('two ports of a keyboard are one device', () => {
  const [mini, piano, gone] = groupDevices(PORTS, { synth: { label: 'Synth' } });
  assert.deepEqual([mini.label, mini.inputs.length, mini.outputs.length, mini.control], [LK, 2, 1, `MIDIIN2 (${LK})`]);
  assert.equal(piano.label, 'Agjpqy ÉÅ Stage Piano');   // the number is of Windows
  assert.deepEqual([gone.label, gone.there], ['Synth', false]);
});
test('two devices of one kind stay two, and one without a name has a word', () => {
  assert.deepEqual(groupDevices([{ name: 'Keys', input: true }, { name: '2- Keys', input: true }]).map((d) => d.label), ['Keys', '2- Keys']);
  assert.equal(groupDevices([{ name: '', input: true }])[0].label, 'Unnamed device');
});
test('a state for every device', () => {
  const [mini] = groupDevices(PORTS), bad = groupDevices(PORTS.map((p) => (p.control && p.input ? { ...p, error: 'busy' } : p)))[0],
    busy = groupDevices([{ name: 'a', input: true, error: 'busy' }])[0];
  assert.equal(deviceStatus({ there: false }), 'notConnected');
  assert.equal(deviceStatus({ there: false }, { midiOn: false }), 'unknown');   // it can be plugged in
  assert.equal(deviceStatus(mini, { use: 'off' }), 'off');
  assert.equal(deviceStatus(mini, { midiOn: false }), 'ready');
  assert.equal(deviceStatus(mini, { since: 199 }), 'active'); assert.equal(deviceStatus(mini, { since: 200 }), 'connected');
  assert.equal(deviceStatus(mini, { sentSince: 0 }), 'sending');
  assert.equal(deviceStatus(bad), 'partial');   // the keys play, the buttons do not
  assert.equal(deviceStatus(busy), 'busy');
  assert.equal(deviceStatus(mini, { profile: 'failed' }), 'failed');
});
test('the choices of before are the first ones of a device, and a saved text is held to its ranges', () => {
  assert.deepEqual([deviceRules(null, { channel: 3, drums: false, buttons: false })].map((r) => [r.channel, r.drums, r.buttons]), [[3, false, false]]);
  const held = deviceRules({ use: 'format', keys: 'loud', channel: 99, delay: -9999, drums: 'yes', sendClock: true });
  assert.deepEqual([held.use, held.keys, held.channel, held.delay, held.drums, held.sendClock], ['notes', 'linear', 16, -500, true, true]);
});
test('the pads', () => {
  assert.deepEqual([TWO_BY_EIGHT[0], TWO_BY_EIGHT[8], TWO_BY_EIGHT[15]], [{ place: 9, note: 40 }, { place: 1, note: 36 }, { place: 8, note: 47 }]);
  const map = cleanPads({ 36: { drum: 'snare' }, 37: { pitch: 49 }, 38: { drum: '../x' }, 300: { pitch: 1 }, x: null });
  assert.deepEqual(map, { 36: { drum: 'snare' }, 37: { pitch: 49 } });
  assert.deepEqual([padNote(map, 36), padNote(map, 37), padNote(map, 40)], [38, 49, 40]);
  assert.deepEqual([drumOf(map, 36, true), drumOf(map, 37, false), drumOf({}, 44, true), drumOf({}, 52, true)], ['snare', 'Crash', 'hat', null]);
});
test('the clock that is sent: start, 24 a beat, a jump, stop', () => {
  let clock = 1000;
  const log = [], sender = createClockSender({ now: () => clock, send: (bytes, at) => log.push([bytes[0], at]) });
  sender.tick({ playing: true, beat: 0, tempo: 125 });   // 480 ms a beat: 20 ms a clock
  assert.deepEqual(log.splice(0), [[0xfa, 1000], ...[0, 20, 40, 60, 80, 100].map((ms) => [0xf8, 1000 + ms])]);
  clock += 24; sender.tick({ playing: true, beat: 0.05, tempo: 125 });
  assert.deepEqual(log.splice(0).map(([, at]) => at), [1120]);
  clock += 24; sender.tick({ playing: true, beat: 8, tempo: 125 });   // somebody jumped
  assert.deepEqual(log.splice(0).map(([byte]) => byte), [0xfc, 0xf2, 0xfb, ...Array(6).fill(0xf8)]);
  sender.tick({ playing: false, beat: 8, tempo: 125 }); sender.tick({ playing: false, beat: 8, tempo: 125 });
  assert.deepEqual(log.splice(0).map(([byte]) => byte), [0xfc]);   // once
});
test('a song that is seen a moment after it started still sends Start, and every clock since', () => {
  const log = [], sender = createClockSender({ now: () => 1000, send: (bytes, at) => log.push([bytes[0], at]) });
  sender.tick({ playing: true, beat: 0.125, tempo: 125 });   // 60 ms late: clocks 0 to 3 at once, then 4 to 8 to the end of the 100 ms
  assert.deepEqual(log, [[0xfa, 1000], ...[0, 0, 0, 0, 20, 40, 60, 80, 100].map((ms) => [0xf8, 1000 + ms])]);
});
test('the clock that comes in and who leads', () => {
  const meter = createClockMeter();
  for (let i = 0; i <= 24; i++) meter.hear(i * 20);
  assert.equal(meter.bpm(480), 125);
  assert.equal(meter.bpm(981), null);   // lost
  assert.deepEqual(settleClock({ source: 'synth', send: { synth: true, drum: true } }), { settings: { source: 'synth', send: { synth: false, drum: true } }, stopped: 'synth' });
  assert.deepEqual(settleClock({ source: '', send: { synth: true } }).stopped, null);
});
