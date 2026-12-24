import test from 'node:test';
import assert from 'node:assert/strict';
import { createDisplayCenter } from '../display-center.mjs';
import { createFramePump, runFramePump } from '../frame-pump.mjs';
import { clampPlace, fittingStep, stepOf } from '../simulator-size.mjs';
import { withChoice } from '../launchkey-profiles.mjs';

function rig() {
  let clock = 0, asked = 0, beat = 0;
  const pumps = [];
  const feed = {
    block: () => 'bass', beatsPerBar: () => 4, tempo: () => { asked++; return 120; }, beat: () => beat, playing: () => false, recording: () => false, countIn: () => 0, level: () => [0, 0],
    waiting: () => null, isPlaying: () => false,
  };
  const center = createDisplayCenter({ feed, now: () => clock, run: (parts) => { const pump = createFramePump(parts); pumps.push(pump); return pump; } });
  const screen = (more = {}) => ({ width: 128, height: 64, sent: 0, cleared: 0, send() { this.sent++; return true; }, clear() { this.cleared++; }, ...more });
  return { center, pumps, screen, asked: () => asked, turn(at) { clock += 50; beat = at; center.poll(); for (const pump of pumps) pump.tick(); } };
}

test('without a screen nothing is read', () => {
  const { center, asked, screen } = rig();
  center.poll(); center.director.splash('', 'Connected', 'Mini');
  assert.equal(asked(), 0);
  const pump = center.add(screen()), then = asked();
  assert.ok(then > 0);
  center.remove(pump); center.poll();
  assert.equal(asked(), then);
  assert.equal(center.active, false);
});
test('a screen that does not answer holds up no other', () => {
  const { center, pumps, screen, turn } = rig(), page = screen({ width: 160, height: 80 }), dead = screen({ answers: true, ownText: true });
  center.add(page); center.add(dead);
  for (let i = 0; i < 40; i++) turn(i);
  assert.equal(page.sent, 40);
  assert.equal(dead.sent, 20);   // 2 s on a clock of 100 ms: it may draw without a word
  assert.deepEqual(pumps.map((pump) => pump.onClock), [false, true]);
});
test('the logo waits for the device and not for the simulator', () => {
  const { center, pumps, screen, turn } = rig(), page = screen(), device = screen({ answers: true, ownText: true });
  center.add(page); center.add(device);
  turn(0); pumps[1].ready();   // at 50 ms: the resting screen was taken
  center.director.splash('Version 1', 'Connected', 'Mini');
  for (let i = 1; i <= 8; i++) turn(i);   // the page has the logo, the device is silent for 400 ms
  assert.equal(center.director.splashWaits, true);
  pumps[1].ready(); turn(9);
  assert.equal(center.director.splashWaits, false);
  assert.equal(center.director.model.since, 450);   // the time of the answer, and not of the start (50) or of this look (500)
});
test('the modes decide who draws', () => {
  const { center, screen, turn } = rig(), page = screen(), device = screen({ ownText: true });
  center.add(page); center.add(device);
  turn(0); assert.equal(device.sent, 1);
  center.mode = 'text'; turn(1);
  assert.deepEqual([device.sent, device.cleared], [1, 1]);   // its own letters
  center.mode = 'mixed'; turn(2); assert.equal(device.sent, 1);   // at rest as well
  center.director.knob('bass', 'Drive', '3 dB', 0.3, [], 'drive'); turn(3); assert.equal(device.sent, 2);
  center.onDevice = false; assert.equal(center.deviceMode, 'off');
});
test('a pump on the timers of the page sleeps while nothing changes', () => {
  const waiting = [], output = { width: 128, height: 64, send: () => true, clear() {} };
  let clock = 0;
  const pump = runFramePump({ output, now: () => clock, after: (act, ms) => waiting.push({ act, ms }), cancel() {} });
  pump.show({ kind: 'blank', since: 0 }, 'picture', null);
  waiting.pop().act();
  assert.equal(waiting.at(-1).ms, 50);
  clock = 50; waiting.pop().act();
  assert.equal(waiting.length, 0);   // the same picture: nothing is planned
  pump.close(); pump.show({ kind: 'blank', since: 0 }, 'picture', null);
  assert.equal(waiting.length, 0);
});
test('the simulator has whole steps on every scale and stays in reach', () => {
  assert.equal(stepOf(384, 128, 1), 3); assert.equal(stepOf(384, 128, 1.5), 5); assert.equal(stepOf(10, 128, 1), 2); assert.equal(stepOf(9999, 128, 1), 10);   // 576 / 128 = 4.5
  assert.equal(fittingStep(5, 128, 390, 1), 2); assert.equal(fittingStep(5, 128, 390, 3), 5); assert.equal(fittingStep(5, 160, 1200, 1), 5);
  assert.deepEqual(clampPlace(5000, 5000, 400, 300, 1000, 800), { left: 940, top: 760 });
  assert.deepEqual(clampPlace(-5000, -20, 400, 300, 1000, 800), { left: -340, top: 0 });
});
test('a profile is kept once per device', () => {
  const first = withChoice({}, 'USB MIDI Interface', 'launchkey-mk4');
  assert.deepEqual(withChoice(first, 'MIDIIN2 (USB MIDI Interface)', 'plain'), { 'MIDIIN2 (USB MIDI Interface)': 'plain' });
  assert.deepEqual(withChoice(first, 'MIDIIN2 (USB MIDI Interface)', 'auto'), {});
});
