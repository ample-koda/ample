import test from 'node:test';
import assert from 'node:assert/strict';
import { floatAll, keepFloatMode, setFloatAll, setFloatForBlock } from '../float-all.mjs';
import { pause } from '../yield-slice.mjs';
import { sendAudioBuffers } from '../clientside-mix.mjs';

// the shape of the preview's resolve: a block sets its own mode, its dependencies are resolved, then its own DSP reads the mode
const makeResolver = (songMode, blocks, memo = new Map()) => {
  const seen = [];
  const resolve = (id) => keepFloatMode(async () => {
    const block = blocks[id];
    setFloatForBlock(songMode, block.takes);
    if (memo.has(id)) return memo.get(id);
    for (const dep of block.deps || []) await resolve(dep);
    seen.push([id, floatAll()]);   // the DSP of this block
    memo.set(id, id);
    return id;
  });
  return { resolve, seen, memo };
};

test('a takes 16 block over a takes float source, and the reverse, runs its own DSP in its own mode', async () => {
  setFloatAll(false);
  const a = makeResolver('none', { eff: { takes: '16', deps: ['src'] }, src: { takes: 'float' } });
  await a.resolve('eff');
  assert.deepEqual(a.seen, [['src', true], ['eff', false]]);
  const b = makeResolver('all', { eff: { takes: 'float', deps: ['src'] }, src: { takes: '16' } });
  await b.resolve('eff');
  assert.deepEqual(b.seen, [['src', false], ['eff', true]]);
});

test('a memoized dependency does not leave its mode behind for the block that asked', async () => {
  setFloatAll(false);
  const blocks = { top: { takes: '16', deps: ['src', 'src'] }, src: { takes: 'float' } };
  const r = makeResolver('none', blocks);
  await r.resolve('top');
  assert.deepEqual(r.seen, [['src', true], ['top', false]]);
  assert.equal(floatAll(), false);
});

test('two renders that take turns while they wait each keep their own mode', async () => {
  setFloatAll(false);
  const spin = () => { const end = performance.now() + 14; while (performance.now() < end); };
  const render = (takes) => keepFloatMode(async () => {
    setFloatForBlock('none', takes);
    const modes = [];
    for (let i = 0; i < 3; i++) { spin(); await pause(); modes.push(floatAll()); }
    return modes;
  });
  const [float, sixteen] = await Promise.all([render('float'), render('16')]);
  assert.deepEqual(float, [true, true, true]);
  assert.deepEqual(sixteen, [false, false, false]);
});

const audio = (values) => ({ sampleRate: 48000, channels: [Float32Array.from(values)] });
const send = (levels, a = 0.8, b = 0.8) => sendAudioBuffers([{ audio: audio([a]), index: 0 }, { audio: audio([b]), index: 1 }], { levels, floatTakes: true });
const db = (x) => 10 ** (x / 20);

test('a float send keeps the headroom of the build: two inputs of 0.8 add to 1.6 through and at +0 dB on the send', async () => {
  const r = await send('0 0');
  assert.ok(Math.abs(r.through.channels[0][0] - 1.6) < 1e-6);
  assert.ok(Math.abs(r.send.channels[0][0] - 1.6) < 1e-4);
});

test('a float send reads levels as the build does: hundredths, -12 dB default, -60 dB and lower send nothing, +12 dB at most', async () => {
  const near = (got, want) => assert.ok(Math.abs(got - want) < 1e-4 * Math.max(1, want), `${got} vs ${want}`);
  near((await send('12.5 -60')).send.channels[0][0], 0.8 * db(12));
  near((await send('-12.5 -61')).send.channels[0][0], 0.8 * db(-12.5));
  assert.equal((await send('-60 -60')).send.channels[0][0], 0);
  near((await send('+12 -6')).send.channels[0][0], 0.8 * db(12) + 0.8 * db(-6));
  near((await send('')).send.channels[0][0], 1.6 * db(-12));   // missing levels: -12 dB
  near((await send('99 0', 0.1, 0)).send.channels[0][0], 0.1 * db(12));   // above +12 dB is held at +12
  near((await send('0 0', 3, 0)).through.channels[0][0], 3);   // a value above 1.0 is not limited
});

test('a send that is not float stays on the limiter path', async () => {
  const r = await sendAudioBuffers([{ audio: audio([0.8]), index: 0 }, { audio: audio([0.8]), index: 1 }], { levels: '0 0' });
  assert.ok(r.through.channels[0][0] < 1);
});
