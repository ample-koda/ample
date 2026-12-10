// An .sfz file as the kit of a drums block in the browser (twin of SfzReader with asDrumKit and the kit pass of SampledInstruments): the General MIDI names, the
// ampeg envelope, polyphony, off_by with off_time, and the stereo samples (each side from ample 2 on). The sample for sample check is the sfz-kit vectors.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { sfzDrumKit, MissingFile } from '../sfz-twin.mjs';
import { setFromData } from '../drum-sample-set.mjs';
import { kitPlay } from '../drum-kits.mjs';
import { sameSamples } from './sample-compare.mjs';

const FIXTURES = new URL('../../../spec-tests/drum-kit-folders/project/', import.meta.url), KIT = 'samples/sfzkit/kit.sfz';

function kitData(rate = 44100) {
  const files = {};
  for (let asked = 0; asked < 50; asked++) {
    try { return sfzDrumKit({ files, rate }, KIT); } catch (error) {
      if (!(error instanceof MissingFile)) throw error;
      files[error.path] = new Uint8Array(readFileSync(new URL(error.path, FIXTURES)));
    }
  }
  throw new Error('too many files');
}

const play = (pattern, data = kitData()) => kitPlay({ kit: KIT, params: { kit: KIT, pattern: `"${pattern}"`, tempo: '120' }, seed: 1, sampleRate: 44100, firstBar: 1, bars: 1,
  activeBars: [1], folderSets: new Map([[KIT, data]]) });

test('an .sfz kit names its regions by the General MIDI drum map and reads velocity, round robin, tune, volume, envelope and choke opcodes', () => {
  const data = kitData(), byName = (name) => data.regions.filter((r) => r.name === name && !r.isRelease);
  assert.deepEqual([...new Set(data.regions.map((r) => r.name))], ['kick', 'snare', 'hat-open', 'hat', 'crash', 'tom', 'key60']);
  assert.deepEqual(byName('kick').map((r) => [r.velLo, r.velHi, r.gainQ15]), [[0, 20641, 32768], [20899, 32768, 27571]]);   // hivel 80, lovel 81, volume -1.5 dB
  assert.deepEqual(byName('snare').map((r) => [r.sequence, r.tune]), [[1, 30], [2, -70]]);   // tune 30 cents; transpose -1 is 100 cents down
  // 2 ms and 50 ms at 44100 Hz, sustain 50.5 % of 32768 rounded half to even
  assert.deepEqual(byName('snare')[0].envelope, { attack: 88, decay: 2205, sustain: 16548, release: 0, hold: 0 });
  assert.deepEqual([byName('hat-open')[0].group, byName('hat')[0].offBy, byName('crash')[0].polyphony], [2, 2, 1]);
  assert.equal(data.chokeFadeMs, 20);   // off_time 0.02 s
  assert.equal(data.stereoSamples, true);   // tom.wav has two channels: mixed to one
  assert.equal(data.regions.filter((r) => r.isRelease).length, 1);
});

test('the closed hat cuts the open hat by off_by with the off_time fade, and polyphony 1 drops the second crash', () => {
  const { left } = play('hat-open:x.x............. hat:..x............. crash:x.x.............');
  const step = Math.trunc(44100 * 2 / 16), open = left.filter((h) => h.voice === 'hat-open'), crash = left.filter((h) => h.voice === 'crash');
  assert.equal(open[0].length, 2 * step);   // cut where the closed hat starts
  assert.equal(open[0].fade, 882);   // 20 ms at 44100 Hz, not the 7 ms of a kit without off_time
  assert.equal(crash.length, 1);
});

test('a hit of the release region is never picked, and a voice the map does not name plays under key<n>', () => {
  const { left } = play('kick:x............... key60:x...............');
  assert.equal(left.find((h) => h.voice === 'kick').samples.length, 11025);   // the 0.25 s kick, not the 0.1 s release sample
  assert.equal(left.find((h) => h.voice === 'key60').samples.length, 4408);   // 2205 frames at 22050 Hz, resampled to 44100 Hz
});

test('the stereo tom of an .sfz kit plays each side from ample 2 on, and its left side in ample 1 (twin of SampledInstruments.SfzStereo)', () => {
  const data = kitData(), tom = data.regions.find((r) => r.name === 'tom');
  assert.ok(tom.right && tom.right.some((v, i) => v !== tom.samples[i]));   // tom.wav has two different sides
  assert.equal(setFromData(data, 1, 2).stereo, true);
  assert.equal(setFromData(data, 1, 1).stereo, false);
  const take = (version) => kitPlay({ kit: KIT, params: { kit: KIT, pattern: '"tom:x..............."', tempo: '120' }, seed: 1, sampleRate: 44100, firstBar: 1, bars: 1,
    activeBars: [1], folderSets: new Map([[KIT, data]]), context: { version } });
  const two = take(2), one = take(1);
  assert.ok(two.right, 'ample 2: two channels');
  sameSamples([...two.right.find((h) => h.voice === 'tom').samples.slice(0, 2000)], [...tom.right.slice(0, 2000)]);
  assert.ok(!one.right, 'ample 1: one channel, the left side');
  sameSamples([...one.left.find((h) => h.voice === 'tom').samples.slice(0, 2000)], [...tom.samples.slice(0, 2000)]);
});
