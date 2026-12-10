import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { cutTail, previewSongBars, tailBars, tailEnd, tailOn, tailPlays } from '../master-tail.mjs';
import { stepParams } from '../ample-steps.mjs';
import { masterAudioBuffer, mixAudioBuffers } from '../clientside-mix.mjs';
import { songVersion } from '../drum-grid.mjs';

// the cases MasterTailTwinTests.cs runs against MasterTail.cs too
const cases = JSON.parse(readFileSync(new URL('../../../spec-tests/master-tail/cases.json', import.meta.url), 'utf8'));

const channelsOf = (item) => item.channels.map((segments) => {
  const channel = new Int16Array(item.length);
  for (const [from, to, value] of segments) channel.fill(value, from, to);
  return channel;
});

// the first index where two arrays differ, -1 when they are the same (no deepEqual on long arrays)
const firstDifference = (a, b) => {
  if (a.length !== b.length) return Math.min(a.length, b.length);
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return i;
  return -1;
};

test('the master has its tail as the build reads the block: ample 2 by default, ample 1 only with tail on, never with a slice', () => {
  assert.ok(cases.on.length >= 15);
  for (const item of cases.on) {
    const version = item.version ?? songVersion({});
    assert.equal(tailPlays({ tpl: 'master', params: item.params, hasSections: false }, version), item.on, item.name);
  }
});

test('the bars made after the last bar cover the cap', () => {
  for (const item of cases.bars) assert.equal(tailBars(item.rate, item.samplesPerBar), item.bars, `${item.rate} Hz, ${item.samplesPerBar} per bar`);
});

test('the end is where every channel stays quiet for the window, never past the cap or the audio', () => {
  assert.ok(cases.end.length >= 15);
  for (const item of cases.end) assert.equal(tailEnd(channelsOf(item), item.songEnd, item.rate), item.end, item.name);
});

test('the ample 1 step writes tail off where no tail is written; ample 2 and a written tail keep theirs', () => {
  assert.equal(stepParams('master', {}, { version: 1 }).tail, 'off');
  assert.equal(stepParams('master', { tail: 'on' }, { version: 1 }).tail, 'on');
  assert.equal(stepParams('master', {}, { version: 2 }).tail, undefined);
  assert.equal(tailOn({}), true);
  assert.equal(tailPlays({ tpl: 'mixer', params: {} }, 2), false);
});

test('the preview song bars are the end of the last placement, else the largest bars value, else 8', () => {
  assert.equal(previewSongBars([{ parts: [{ at: 3, length: 4 }], params: {} }, { parts: [], params: { bars: '2' } }]), 6);
  assert.equal(previewSongBars([{ parts: [], params: { bars: '12' } }]), 12);
  assert.equal(previewSongBars([{ parts: [], params: {} }]), 8);
});

// a mix of one second of a tone and then a ring that dies out: the preview's master runs over the song and the tail bars and is cut where it is quiet
const rate = 1000, songEnd = 1000;
const ringing = () => {
  const left = new Float32Array(songEnd + 31 * rate);
  for (let i = 0; i < songEnd; i++) left[i] = 0.25 * Math.sin(i / 7);
  for (let i = songEnd; i < songEnd + 400; i++) left[i] = 0.1 * (1 - (i - songEnd) / 400);   // the ring: 400 samples down to nothing
  return { sampleRate: rate, channels: [left] };
};

test('the preview master with its tail is cut where it is quiet; without tailEnd (tail off, a range) it keeps the audio it is given', async () => {
  const params = { limiter: '-1' };   // the float limiter without dither: silence stays 0
  const whole = await masterAudioBuffer(ringing(), params, 240);   // 240 BPM at 1000 Hz: a bar is 1000 samples, so the slice reads whole bars
  const cut = await masterAudioBuffer(ringing(), { ...params, tailEnd: songEnd }, 240);
  assert.ok(cut.channels[0].length > songEnd + 300 && cut.channels[0].length < songEnd + 1000, `cut at ${cut.channels[0].length}`);
  const ints = whole.channels.map((channel) => Int16Array.from(channel, (v) => Math.max(-32768, Math.min(32767, Math.round(v * 32768)))));
  assert.equal(cut.channels[0].length, tailEnd(ints, songEnd, rate));   // the same rule on the 16-bit values of the master
  assert.equal(firstDifference(cut.channels[0], whole.channels[0].subarray(0, cut.channels[0].length)), -1);   // the cut changes no sample
  assert.equal(whole.channels[0].length, songEnd + 31 * rate);
});

test('tail off is the old length: a song mixed without the tail bars and no tailEnd ends at its last bar', async () => {
  const song = { sampleRate: rate, channels: [ringing().channels[0].slice(0, songEnd)] };
  const before = await masterAudioBuffer(song, { limiter: '-1', floatTakes: true }, 240);
  const off = await masterAudioBuffer(song, { limiter: '-1', floatTakes: true, tail: 'off' }, 240);
  assert.equal(before.channels[0].length, songEnd);
  assert.equal(firstDifference(off.channels[0], before.channels[0]), -1);
});

test('a mix is made over the song and the tail bars when frames asks for it; the inputs are silent past their end', async () => {
  const input = { sampleRate: rate, channels: [new Float32Array(songEnd).fill(0.5)] };
  for (const floatTakes of [false, true]) {
    const mix = await mixAudioBuffers([{ audio: input, index: 0 }], { frames: 4000, floatTakes }, undefined);
    assert.equal(mix.channels[0].length, 4000);
    assert.equal(mix.channels[0][3999], 0);
    assert.ok(mix.channels[0][0] !== 0);
    const plain = await mixAudioBuffers([{ audio: input, index: 0 }], { floatTakes }, undefined);
    assert.equal(plain.channels[0].length, songEnd);
  }
});

test('cutTail keeps audio that is loud to its end', () => {
  const loud = { sampleRate: rate, channels: [new Float32Array(2000).fill(0.5)] };
  assert.equal(cutTail(loud, songEnd), loud);
});
