import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { channelCurves, channelList, channelOf, channelShown, channelText, channelsMove, firstCurveValue, sendLevel, wholeCurve } from '../mix-channels.mjs';
import { mixAudioBuffers, sendAudioBuffers } from '../clientside-mix.mjs';
import { laneSettings, mixerGraph, sendGraph } from '../live-mixer.mjs';
import { movingMixFader } from '../live-chain-model.mjs';
import { sameSamples } from './sample-compare.mjs';

const shared = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/channel-curves.json', import.meta.url), 'utf8'));

test('the numbers per sample are those of the shared file', () => {
  for (const c of shared.cases) {
    const curves = channelCurves(c.params, c.input, { samplesPerBar: shared.samplesPerBar, firstBar: c.firstBar }, shared.rate);
    for (const side of ['gain', 'left', 'right']) {
      if (c[side]) assert.deepEqual(c.at.map((i) => curves[side](i)), c[side], `${c.name}: ${side}`); else assert.equal(curves[side], null, `${c.name}: ${side}`);
    }
    if (c.gain) assert.equal(curves.gain(c.at[0]), c.gain[0], `${c.name}: a jump back reads the place it lands on`);
  }
});
test('the levels of a send and the gain of a whole mix are those of the shared file', () => {
  for (const c of shared.sends) { const level = sendLevel(c.params, c.input, { samplesPerBar: shared.samplesPerBar, firstBar: c.firstBar }, shared.rate);
    assert.deepEqual(c.at.map((i) => (typeof level === 'function' ? level(i) : level)), c.level, c.name); }
  for (const c of shared.wholes) { const whole = wholeCurve(c.params, c.type === 'bus', { samplesPerBar: shared.samplesPerBar, firstBar: c.firstBar }, shared.rate);
    // sample-compare-ok: the values of a curve at a few places
    assert.deepEqual(c.at.map((i) => whole(i)), c.whole, c.name); }
});
test('the first value of a curve', () => {
  assert.deepEqual(['auto(1:-4 dB, 9:-12 dB)', 'lfo(2, -18, 0)', 'env(1, 1, 2, 1, -60, -3)', '-6 dB'].map(firstCurveValue), ['-4', '-18', '-60', '0']);
});
test('a send with a curve, offline', async () => {
  const send = async (options) => (await sendAudioBuffers([{ audio: { sampleRate: 1000, channels: [new Float32Array(2000).fill(0.5)] }, index: 0 }],
    { floatTakes: true, timing: { samplesPerBar: 1000, firstBar: 1 }, ...options }));
  sameSamples((await send({ level1: 'auto(1:-6, 3:-6)' })).send.channels[0], (await send({ levels: '-6' })).send.channels[0]);
  assert.equal((await send({ level1: 'auto(1:-60, 3:0)' })).send.channels[0][0], 0);
  sameSamples((await send({ level1: 'auto(1:-60, 3:0)' })).through.channels[0], (await send({ levels: '-6' })).through.channels[0]);
});
// a graph that notes what is asked of it: the curve of a param is the Q15 function over 32768, added to a number that is 0
const graphs = () => {
  const waves = [], param = (at) => ({ at, value: 1, cancelScheduledValues() {}, setTargetAtTime(v) { this.value = v; }, setValueAtTime(v) { this.value = v; } });
  const node = (at) => ({ gain: param(at), connect(n) { return n; }, disconnect() {}, channelCount: 2 });
  const context = { currentTime: 0, sampleRate: 1000, createGain: () => node('gain'), createChannelSplitter: () => node('split'), createChannelMerger: () => node('merge') };
  const curveNode = () => { const one = { param: null, wave: null, connect(to) { one.param = to; }, set({ wave }) { one.wave = wave(); },
    clear() { one.wave = null; }, dispose() {} }; waves.push(one); return one; };
  return { waves, context, options: { clock: { position: () => 0, loop: () => 4, firstBar: () => 1 }, curveNode, tempo: 240 } };   // 240 BPM: a bar is 1000 samples at 1000 Hz
};
test('the live graph of a mixer plays the numbers of the shared file', () => {
  for (const c of shared.cases.filter((one) => one.firstBar === 1)) {
    const { waves, context, options } = graphs();
    mixerGraph(context, 2, options).update(c.params);
    const got = waves.map((w) => c.at.map((i) => w.wave(i) * 32768));
    assert.deepEqual(got, ['gain', 'left', 'right'].filter((side) => c[side]).map((side) => c[side]), c.name);
    assert.ok(waves.every((w) => w.param.value === 0), 'the number under a curve is 0');
  }
  for (const c of shared.wholes.filter((one) => one.firstBar === 1)) {
    const { waves, context, options } = graphs();
    mixerGraph(context, 1, { ...options, bus: c.type === 'bus' }).update(c.params);
    // sample-compare-ok: the values of a curve at a few places
    assert.deepEqual(c.at.map((i) => waves[0].wave(i) * 32768), c.whole, c.name);
  }
  for (const c of shared.sends.filter((one) => one.firstBar === 1 && one.curve)) {
    const { waves, context, options } = graphs();
    sendGraph(context, 4, options).update(c.params);
    assert.deepEqual(waves.map((w) => c.at.map((i) => w.wave(i) * 32768)), [c.level], c.name);
  }
});
test('a value that is turned over a curve holds, and the curve comes back', () => {
  const { waves, context, options } = graphs(), graph = mixerGraph(context, 2, options);
  graph.update({ gain2: 'auto(1:0, 3:-6)' });
  graph.update({ gain2: '-9 dB' });
  assert.equal(waves[0].wave, null);
  graph.update({ gain2: 'auto(1:0, 3:-6)' });
  assert.equal(waves[0].wave(500) * 32768, 28682);
  graph.update({ gain2: 'auto(1:0, 3:-6)', mutes: 'off on' });
  assert.equal(waves[0].wave, null, 'a mute goes before a curve');
});
test('what counts for an input, and the names', () => {
  for (const c of shared.texts) for (const kind of ['gain', 'pan', 'level']) if (c[kind]) assert.deepEqual(c[kind].map((_, k) => channelText(c.params, kind, k + 1)), c[kind], c.name);
  for (const [name, kind, input] of shared.names) assert.deepEqual(channelOf(name), kind === null ? null : { kind, input }, name);
  for (const text of shared.refused) assert.throws(() => channelCurves({ gain2: text }, 2, { samplesPerBar: 1000, firstBar: 1 }, 1000), Error, text);
});
test('a list of parameters names an own value only when it is written or its input has a cable', () => {
  assert.equal(channelShown('fader', {}), true);
  assert.equal(channelShown('gain3', {}, [1, 2]), false);
  assert.equal(channelShown('gain2', {}, [1, 2]), true);
  assert.equal(channelShown('gain3', { gain3: '-6 dB' }), true);
});

const audio = () => ({ sampleRate: 1000, channels: [new Float32Array(2000).fill(0.25)] });
const mix = async (options) => (await mixAudioBuffers([{ audio: audio(), index: 0 }, { audio: audio(), index: 1 }],
  { busGain: '0', timing: { samplesPerBar: 1000, firstBar: 1 }, floatTakes: true, ...options })).channels.map((side) => [...side]);

test('without own values a mix is what it was, and a flat curve is the value', async () => {
  assert.deepEqual(channelList({ gains: '0 -3 -6dB' }, 'gain'), ['0', '-3', '-6dB']);
  assert.deepEqual(await mix({ gain2: 'auto(1:-6, 3:-6)' }), await mix({ gains: '0 -6' }));
  assert.deepEqual(await mix({ gain2: '-6 dB' }), await mix({ gains: '0 -6' }));
  assert.deepEqual(await mix({ pan2: 'auto(1:-12, 3:-12)' }), await mix({ pan: 'c -12' }));
  assert.deepEqual(await mix({ mutes: 'off on', gain2: 'auto(1:0, 3:-6)' }), await mix({ mutes: 'off on' }));
});
test('a level that moves', async () => {
  const [side] = await mix({ gain2: 'auto(1:0, 3:-6)' });
  assert.equal(side[0], 0.5);
  assert.equal(side[500], Math.fround(0.25 + 0.25 * (28682 / 32768)));
});
test('the live graph: a plain own value and a curve are both summed live', () => {
  assert.equal(laneSettings({ gains: '0 -3', gain2: '-9 dB' }, 2)[1].gainDb, -9);
  assert.equal(channelsMove({ gain2: '-9 dB' }), false);
  assert.equal(movingMixFader({ tpl: 'mixer', params: { pan2: 'auto(1:-32, 5:32)' } }, 'mix', []), false);
  assert.equal(movingMixFader({ tpl: 'mixer', params: { gain2: '-9 dB' } }, 'mix', []), false);
});
