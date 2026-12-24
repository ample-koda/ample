// The wheel and the vibrato of what is played live (live-expression.mjs) on a stand-in for the audio context.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createLiveExpression } from '../live-expression.mjs';

function context() {
  const param = (value = 0) => ({ value, setTargetAtTime(to) { this.value = to; } });
  const node = (more = {}) => ({ to: new Set(), connect(other) { this.to.add(other); return other; }, disconnect(other) { this.to.delete(other); }, start() {}, ...more });
  const nodes = {};
  return {
    nodes,
    currentTime: 0,
    createGain: () => { const n = node({ gain: param(1) }); nodes[nodes.sum ? 'depth' : 'sum'] = n; return n; },
    createConstantSource: () => (nodes.wheel = node({ offset: param() })),
    createOscillator: () => (nodes.wave = node({ frequency: param() })),
  };
}
const source = () => { const heard = []; return { addEventListener: (_, f) => heard.push(f), end: () => heard.forEach((f) => f()) }; };

test('the wheel is cents, 100 a semitone', () => {
  const ctx = context(), live = createLiveExpression(ctx);
  live.bend(2); assert.equal(ctx.nodes.wheel.offset.value, 200);
  live.bend(-12); assert.equal(ctx.nodes.wheel.offset.value, -1200);
  live.rest(); assert.equal(ctx.nodes.wheel.offset.value, 0);
});

test('modulation and pressure open one vibrato: the strongest counts', () => {
  const ctx = context(), live = createLiveExpression(ctx), depth = () => ctx.nodes.depth.gain.value;
  assert.equal(depth(), 0);
  live.modulate(127); assert.equal(depth(), 50);
  live.press(200); assert.equal(depth(), 50);
  live.modulate(0); assert.equal(depth(), 50);
  live.press(0); assert.equal(depth(), 0);
  live.press(127); live.rest(); assert.equal(depth(), 0);
});

test('an instrument with a wheel of its own gets the same, also what stood before it came', () => {
  const live = createLiveExpression(context()), log = [], llama = { bend: (v) => log.push(['bend', v]), modulate: (v) => log.push(['modulate', v]) };
  live.modulate(40);
  live.join(llama); live.join(llama);
  live.bend(2); live.press(90); live.modulate(10); live.rest();
  assert.deepEqual(log, [['bend', 0], ['modulate', 40], ['bend', 2], ['modulate', 90], ['modulate', 90], ['modulate', 0], ['bend', 0]]);
});

test('a source follows once and lets go when it ends', () => {
  const ctx = context(), live = createLiveExpression(ctx), detune = {}, voice = source();
  live.follow(detune, voice); live.follow(detune, voice);
  assert.ok(ctx.nodes.sum.to.has(detune)); assert.equal(live.following, 1);
  voice.end();
  assert.ok(!ctx.nodes.sum.to.has(detune)); assert.equal(live.following, 0);
  live.follow(undefined, source());   // a browser without detune on a sample
  assert.equal(live.following, 0);
});
