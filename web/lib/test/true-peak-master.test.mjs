// true-peak on of the master (MasterTruePeak.cs, MasterTruePeakTests in C#): the browser twin gives the samples of the build, and without the word nothing changes.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { floatMasterLimit } from '../float-take.mjs';
import { floatExport } from '../float-export.mjs';
import { masterAudioBuffer, masterHoldsTruePeak } from '../clientside-mix.mjs';
import { masterOnClock } from '../mix-on-clock.mjs';
import { truePeakLevels } from '../true-peak.mjs';
import { truePeakTaps, SOUND_LEGACY } from '../sound-words.mjs';
import { sameSamples } from './sample-compare.mjs';

// the input and the sum of The_master_of_the_shared_case_gives_the_samples_of_the_browser_twin
const shared = (frames, amplitude, step) => Float32Array.from({ length: frames }, (_, i) => Math.fround((((i * step) % 20001) - 10000) / 10000 * amplitude));
const SHARED_HASH = 'd54a90025b14982f7d7df66d720cf57e7e4579e72f5468e302f11ea2eb4fdacb';
const quarter = () => Float32Array.from({ length: 12000 }, (_, i) => Math.round(31000 * Math.sin(Math.PI / 2 * i + Math.PI / 4)) / 32768);
const db = (channels) => 20 * Math.log10(Math.max(...channels.map((c) => truePeakLevels(c, 8, 64).reduce((a, b) => Math.max(a, b)))));

test('the float master with true-peak gives the samples of the build', () => {
  const y = floatMasterLimit(-150, 44100, [shared(9000, 1.7, 7919), shared(9000, 1.1, 104729)], true), hash = createHash('sha256');
  for (const channel of y) hash.update(Buffer.from(channel.buffer));
  assert.equal(hash.digest('hex'), SHARED_HASH);
});

for (const [name, options] of [['16-bit', {}], ['float', { floatTakes: true }]]) {
  test(`the ${name} master holds the peaks between the samples only when it says so`, async () => {
    const audio = { sampleRate: 44100, channels: [quarter()] }, play = async (word) => (await masterAudioBuffer(audio, { limiter: '-4 dB', ...word, ...options }, 120)).channels;
    const plain = await play({}), held = await play({ 'true-peak': 'on' });
    assert.ok(db(plain) > -2, `no peak between the samples: ${db(plain)}`);
    assert.ok(db(held) <= -3.9 && db(held) > -4.5, `true peak ${db(held)} against a ceiling of -4 dB`);
    assert.equal(held[0].length, plain[0].length);
    sameSamples(Array.from((await play({ 'true-peak': 'off' }))[0]), Array.from(plain[0]));
  });
}

test('the master on the clock and the export hold them too', async () => {
  const audio = { sampleRate: 44100, channels: [quarter()] };
  assert.ok(db((await masterOnClock(audio, { limiter: '-4 dB', 'true-peak': 'on', tail: 'off' }, 12000)).channels) <= -3.9);
  const bytes = floatExport(audio.channels, 44100, { ceilingCentiDb: -400, depth: 32, truePeak: true });
  assert.ok(db([new Float32Array(bytes.buffer.slice(44))]) <= -3.9);
});

test('the words are read as the build reads them', () => {
  assert.equal(masterHoldsTruePeak({ 'true-peak': '"on"   # held' }), true);
  assert.equal(masterHoldsTruePeak({ 'true-peak': 'off' }), false);
  assert.equal(masterHoldsTruePeak(undefined), false);
  assert.equal(truePeakTaps({}), 32);
  assert.equal(truePeakTaps({ 'true-peak-filter': SOUND_LEGACY }), 16);
});
