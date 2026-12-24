import test from 'node:test';
import assert from 'node:assert/strict';
import { mixAudioBuffers } from '../clientside-mix.mjs';
import { mixerGraph } from '../live-mixer.mjs';
import { movingMixFader, planChain } from '../live-chain-model.mjs';
import { faderQ15 } from '../volume-auto.mjs';

// the fader of a bus and a mixer, twin of tests/Ample.Engine.Tests/MixFaderTests.cs (the same cases and the same hand-worked numbers)
const RATE = 16000, timing = { samplesPerBar: RATE, firstBar: 1 };
const flat = (bars = 2) => [{ audio: { sampleRate: RATE, channels: [new Float32Array(bars * RATE).fill(8000 / 32768)] }, index: 0 }];
const mix = async (type, params, extra = {}) => (await mixAudioBuffers(flat(extra.bars), { gains: '0', ...params, busGain: type === 'bus' ? params.gain ?? '0' : '0',
  timing: { ...timing, ...(extra.firstBar ? { firstBar: extra.firstBar } : {}) }, floatTakes: extra.float === true })).channels[0];
// the 16-bit build truncates sample * gain / 32768; the browser keeps the float, so read it back as the build's integer
const int = (v) => Math.floor(v * 32768 + 1e-9);

for (const type of ['bus', 'mixer']) {
  test(`${type}: a fixed fader gives the samples worked out by hand`, async () => {
    assert.equal(faderQ15(4219, true), 5735);    // 54 of 128 = 42.19 %: nectar -15.14 dB
    assert.equal(faderQ15(4219, false), 13825);  // linear -7.50 dB
    assert.equal(int((await mix(type, { fader: '42.19 %', 'fader-curve': 'nectar' }))[100]), 1400);
    assert.equal(int((await mix(type, { fader: '42.19' }))[100]), 3375);
  });

  test(`${type}: a moving fader is a straight line in knob space at every sample`, async () => {
    const linear = await mix(type, { fader: 'auto(1:100, 2:0)' });
    assert.deepEqual([0, 1234, 4000, 12345, RATE + 10].map((i) => int(linear[i])), [8000, 7383, 6000, 1827, 0]);
    const nectar = await mix(type, { fader: 'auto(1:100, 2:0)', 'fader-curve': 'nectar' });
    assert.deepEqual([1234, 4000, 12345].map((i) => int(nectar[i])), [6514, 4031, 583]);
    assert.equal(int((await mix(type, { fader: 'auto(1:100, 2:0)' }, { firstBar: 2, bars: 1 }))[0]), 0);   // read from bar 2 of the song
  });

  test(`${type}: under float takes the fader gives the float samples worked out by hand`, async () => {
    assert.equal((await mix(type, { fader: '42.19 %', 'fader-curve': 'nectar' }, { float: true }))[100], Math.fround(8000 / 32768 * 5735 / 32768));
    const moving = await mix(type, { fader: 'auto(1:100, 2:0)' }, { float: true });
    assert.equal(moving[4000], Math.fround(8000 / 32768 * 24576 / 32768));
    assert.equal(moving[1234], Math.fround(8000 / 32768 * 30242 / 32768));
  });

  test(`${type}: writing the default is the same as leaving it out`, async () => {
    const plain = type === 'bus' ? { gain: '-3' } : {};
    for (const float of [false, true]) {
      const none = await mix(type, plain, { float });
      for (const extra of [{ fader: '100 %' }, { fader: '100' }, { 'fader-curve': 'nectar' }, { 'fader-curve': 'linear' }]) {
        const written = await mix(type, { ...plain, ...extra }, { float });
        const first = none.findIndex((v, i) => v !== written[i]);
        assert.equal(first, -1, `${JSON.stringify(extra)} float ${float}: first difference at ${first}`);
      }
    }
  });
}

test('bus: the fader multiplies the gain, fixed or moving, and a muted bus stays silent', async () => {
  assert.equal(int((await mix('bus', { gain: '-6', fader: '75 %' }))[100]), 3007);   // 16423 * 24576 / 32768 = 12317
  assert.equal(int((await mix('bus', { gain: 'auto(1:0, 2:-6)', fader: '75 %' }))[4000]), 5251);   // 28682 * 24576 / 32768 = 21511
  assert.equal(int((await mix('bus', { gain: '-6', fader: 'auto(1:100, 2:0)' }))[4000]), 3007);
  const muted = await mixAudioBuffers(flat(), { gains: '0', mute: true, busGain: '0', fader: 'auto(1:0, 2:100)', timing });
  assert.equal(muted.channels[0].some((v) => v !== 0), false);
});

test('a fade on the fader is refused', async () => {
  await assert.rejects(() => mix('bus', { fader: 'fadeout(1, 2)' }), /is a knob/);
});

test('the live sum scales its master by a fixed fader; one that moves is summed live too', () => {
  const calls = [];
  const param = () => ({ cancelScheduledValues() {}, setTargetAtTime(v) { calls.push(v); } });
  const node = () => ({ gain: param(), connect(n) { return n; }, disconnect() {}, channelCount: 2 });
  const context = { currentTime: 0, sampleRate: RATE, createGain: node, createChannelSplitter: node, createChannelMerger: node };
  mixerGraph(context, 1).update({ gains: '0', pan: 'c', fader: '75 %' });
  assert.equal(calls.at(-1), 0.75);
  calls.length = 0;
  mixerGraph(context, 1, { bus: true }).update({ gains: '0', pan: 'c', gain: '0', fader: '42.19 %', 'fader-curve': 'nectar' });
  assert.equal(calls.at(-1), 5735 / 32768);

  const nodes = (fader) => [{ id: 'piano', tpl: 'piano', params: {} }, { id: 'b', tpl: 'bus', params: { fader } }, { id: 'lim', tpl: 'compressor', params: {} }];
  const links = [{ from: 'piano', to: 'b', type: 'audio', inName: 'in1' }, { from: 'b', to: 'lim', type: 'audio', inName: 'in' }];
  const takeOf = (id) => ({ piano: 't1', b: 'tb' })[id];
  assert.deepEqual(planChain({ nodes: nodes('60 %'), links, target: 'lim', takeOf }).items.map((i) => [i.id, i.kind]), [['piano', 'source'], ['b', 'sum'], ['lim', 'effect']]);
  assert.deepEqual(planChain({ nodes: nodes('auto(1:100, 3:0)'), links, target: 'lim', takeOf }).items.map((i) => [i.id, i.kind]), [['piano', 'source'], ['b', 'sum'], ['lim', 'effect']]);
  const wired = [...links, { from: 'wobble', to: 'b', type: 'control', inName: 'fader' }];
  assert.equal(movingMixFader({ tpl: 'mixer', params: {} }, 'b', wired), true);
  assert.equal(movingMixFader({ tpl: 'mixer', params: { fader: '50 + 50 * wobble.level' } }, 'b', links), true);
  assert.equal(movingMixFader({ tpl: 'mixer', params: { fader: '50 %' } }, 'b', links), false);
});
