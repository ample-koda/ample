// Pitch bend of the live instruments (bend-source.mjs): a source that counts frames shows how fast it is read, and that nothing changes at rest.
import test from 'node:test';
import assert from 'node:assert/strict';
import { bendable, createBendReader } from '../bend-source.mjs';

/** A processor that gives the frames 0, 1, 2, ... on the left and their negative on the right. */
class Counter extends bendable(class {}) {
  constructor() { super(); this.next = 0; }

  process(_inputs, outputs, parameters) {
    if (this.bent || parameters?.detune?.[0]) return this.bend(outputs, parameters);
    const [left, right] = outputs[0];
    for (let i = 0; i < left.length; i++) { left[i] = this.next; if (right) right[i] = -this.next; this.next++; }
    return true;
  }
}
const block = (n = 128) => [[new Float32Array(n), new Float32Array(n)]];
const play = (processor, cents) => { const out = block(); processor.process([], out, { detune: [cents] }); return out[0]; };

test('without a bend the processor fills the output itself', () => {
  const counter = new Counter();
  for (let i = 0; i < 3; i++) assert.equal(play(counter, 0)[0][5], i * 128 + 5);
  const out = block();
  counter.process([], out);   // a host that gives no parameters
  assert.equal(out[0][0][0], 384);
  assert.equal(counter.next, 512);   // nothing is read ahead
});

test('an octave up reads two frames for one, an octave down half a frame', () => {
  for (const [cents, rate] of [[1200, 2], [-1200, 0.5]]) {
    const bent = new Counter();
    play(bent, cents);   // the rate goes there over one block
    const [left, right] = play(bent, cents);
    for (let i = 1; i < 128; i++) assert.ok(Math.abs(left[i] - left[i - 1] - rate) < 1e-3, `${cents}: ${left[i - 1]} to ${left[i]}`);
    assert.equal(right[64], -left[64]);
  }
});

test('the rate goes to the bend over one block, without a step', () => {
  const bent = new Counter(), [left] = play(bent, 1200);
  for (let i = 3; i < 128; i++) {
    const step = left[i] - left[i - 1], before = left[i - 1] - left[i - 2];
    assert.ok(step >= before - 1e-3 && step - before < 0.05, `${i}: ${before} then ${step}`);
  }
});

test('back at rest it gives whole frames again, one after the other', () => {
  const bent = new Counter();
  play(bent, 700); play(bent, 700); play(bent, 0);
  const [left] = play(bent, 0);
  for (let i = 0; i < 128; i++) assert.equal(left[i], left[0] + i);
  assert.ok(Number.isInteger(left[0]));
});

test('a long bend does not run out of room', () => {
  const read = createBendReader((left, right, to) => { left.fill(1, to, to + 128); right.fill(1, to, to + 128); }), out = new Float32Array(128);
  read.read(out, null, 128, 9000);   // held to two octaves
  for (let i = 0; i < 500; i++) { read.read(out, null, 128, 9000); assert.ok(out.every((v) => v === 1)); }
});

test('the parameter is one value a block and rests at 0', () => {
  assert.deepEqual(Counter.parameterDescriptors, [{ name: 'detune', defaultValue: 0, minValue: -2400, maxValue: 2400, automationRate: 'k-rate' }]);
});
