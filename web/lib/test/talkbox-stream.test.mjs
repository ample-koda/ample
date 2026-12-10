import test from 'node:test';
import assert from 'node:assert/strict';
import { talkboxAudio, matchVoice } from '../clientside-talkbox.mjs';
import { TalkboxStream, LevelEstimate, matchGain, voiceOf } from '../talkbox-stream.mjs';

// a voice that is soft for its first half and loud after it, so the level of the whole voice is not the level of its start
const RATE = 16000, N = 3 * RATE;
const left = Float32Array.from({ length: N }, (_, i) => (i < N / 2 ? 0.05 : 0.5) * Math.sin(2 * Math.PI * 140 * i / RATE) * (0.6 + 0.4 * Math.sin(2 * Math.PI * 3 * i / RATE)));
const right = Float32Array.from({ length: N }, (_, i) => left[i] * 0.8 + 0.02 * Math.sin(2 * Math.PI * 900 * i / RATE));
const sawL = Float32Array.from({ length: N }, (_, i) => 0.5 * (2 * ((110 * i / RATE) % 1) - 1));
const sawR = Float32Array.from({ length: N }, (_, i) => 0.4 * (2 * ((165 * i / RATE) % 1) - 1));
const modulator = { sampleRate: RATE, channels: [left, right] }, carrier = { sampleRate: RATE, channels: [sawL, sawR] };

// the stream in blocks of 128, as the worklet runs it; the voice is the mono mix the worklet makes
function stream(params, gain, block = 128) {
  const box = new TalkboxStream(RATE, params, gain), voice = voiceOf([left, right]);
  const outL = new Float32Array(N), outR = new Float32Array(N), bl = new Float32Array(block), br = new Float32Array(block);
  for (let at = 0; at < N; at += block) {
    const n = Math.min(block, N - at);
    box.process(sawL.subarray(at, at + n), sawR.subarray(at, at + n), voice.subarray(at, at + n), bl, br, n);
    outL.set(bl.subarray(0, n), at); outR.set(br.subarray(0, n), at);
  }
  return { box, channels: [outL, outR] };
}

const shapes = [{}, { level: 'raw' }, { level: 'raw', limit: 'on', ceiling: '6 dB' }, { swap: 'on', quality: '60 %', gain: '-3 dB' }, { wet: '70 %', dry: '30 %', limit: 'on' }];

for (const params of shapes) {
  test(`the live talkbox is the browser render sample for sample (${JSON.stringify(params)})`, async () => {
    const want = await talkboxAudio(modulator, carrier, params);
    const gain = params.level === 'raw' ? undefined : matchGain(voiceOf([left, right]), RATE);
    const { box, channels } = stream(params, gain);
    assert.equal(box.exact, true);
    for (let c = 0; c < 2; c++) for (let i = 0; i < N; i++) if (channels[c][i] !== want.channels[c][i]) assert.fail(`channel ${c} sample ${i}: ${channels[c][i]} != ${want.channels[c][i]}`);
  });
}

test('matchGain is the gain matchVoice applies', () => {
  const voice = voiceOf([left, right]), gain = matchGain(voice, RATE), matched = matchVoice(voice, RATE);
  for (let i = 0; i < N; i += 97) assert.equal(matched[i], Math.fround(voice[i] * gain));
  assert.equal(matchGain(new Float32Array(1000), RATE), null);
});

test('without a measured level the stream estimates it: an approximation within a stated bound', async () => {
  const want = await talkboxAudio(modulator, carrier, {});
  const { box, channels } = stream({}, undefined);
  assert.equal(box.exact, false);
  const second = RATE, db = [];
  for (let s = 0; s < 3; s++) {
    let a = 0, b = 0;
    for (let i = s * second; i < (s + 1) * second; i++) { a += want.channels[0][i] ** 2; b += channels[0][i] ** 2; }
    db.push(10 * Math.log10((b + 1e-12) / (a + 1e-12)));
  }
  // the soft start is brought up by its own level (louder than Build's), the loud end comes back near Build's level
  assert.ok(db[0] > 3, `soft start ${db[0].toFixed(2)} dB`);
  assert.ok(Math.max(...db.map(Math.abs)) < 25, db.join(' '));
});

test('the level estimate follows a steady voice to the level matchVoice gives it', () => {
  const steady = Float32Array.from({ length: 2 * RATE }, (_, i) => 0.03 * Math.sin(2 * Math.PI * 200 * i / RATE));
  const est = new LevelEstimate(RATE), gain = matchGain(steady, RATE);
  for (const v of steady) est.step(v);
  assert.ok(Math.abs(est.gain / gain - 1) < 1e-3, `${est.gain} against ${gain}`);
});

test('a block of the stream makes no new arrays', () => {
  const { box } = stream({}, undefined, 128);
  const a = new Float32Array(128), b = new Float32Array(128), v = Float32Array.from({ length: 128 }, (_, i) => Math.sin(i / 5) * 0.2);
  const before = process.memoryUsage().arrayBuffers;
  for (let k = 0; k < 2000; k++) box.process(a, a, v, b, b, 128);
  assert.ok(process.memoryUsage().arrayBuffers - before < 4096);
});
