// The browser twins of the sources (click, import-audio, ambience) read their values as the engine does: quotes off, half to even, the meter's beats,
// whole numbers where the engine takes an int, and the 16-bit samples back without a step lost.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { secondsOf, samplesOf } from '../loop-place.mjs';
import { signedOffset, placeImportedAudio } from '../clientside-import-audio.mjs';
import { processAmbienceBuffer } from '../clientside-ambience.mjs';
import { clickBars } from '../clientside-click.mjs';
import { keepsStereo } from '../voice-sampler.mjs';
import { fxValues, buildChannels } from '../dsp-song-sources.mjs';

test('seconds are read like AudioCut.Seconds', () => {
  assert.equal(secondsOf('"1.5 s"'), 1.5);
  assert.equal(secondsOf('2s'), 2);
  assert.equal(secondsOf(' .25 '), 0.25);
  assert.equal(secondsOf('-1'), null);
  assert.equal(secondsOf('1.5abc'), null);
  assert.equal(secondsOf(''), null);
});

test('a length and an offset round half to even, and a beat is a beat of the meter', () => {
  assert.equal(samplesOf('0.25', 10, 40), 2);   // 2.5 samples: Math.Round gives 2
  assert.equal(signedOffset('0.25', 40, 10), 2);
  assert.equal(signedOffset('0.35', 40, 10), 4);   // 3.5
  assert.equal(signedOffset('"1 beat"', 88200, 44100, 4), 22050);
  assert.equal(signedOffset('1 beat', 66150, 44100, 3), 22050);
  assert.equal(signedOffset('-2 beats', 88200, 44100, 4), -44100);
  assert.equal(signedOffset('1.2.3', 88200, 44100), 0);
});

test('the crop of import-audio rounds half to even', () => {
  const channel = Float32Array.from({ length: 20 }, (_, i) => i / 32768);
  const placed = placeImportedAudio({ sampleRate: 10, channels: [channel] }, { start: '0.25' }, 10, 1, { firstBar: 1, bars: 1 }, 1, 10);
  assert.equal(Math.round(placed.channels[0][0] * 32768), 2);
});

test('ambience reads quoted numbers and gives the 16-bit samples back exactly', () => {
  const input = [new Float32Array(3000).fill(30000 / 32768)];
  const plain = processAmbienceBuffer(input, { variation: '0' }, 1n, 1000, 1000, 0)[0];
  assert.equal(plain[0], Math.fround(30000 / 32768));
  assert.equal(plain[999], Math.fround(30000 / 32768));
  const long = Float32Array.from({ length: 4000 }, (_, i) => Math.round(Math.sin(i / 7) * 20000) / 32768);
  const a = processAmbienceBuffer([long], { segment: '0.6', crossfade: '0.2', variation: '50' }, 5n, 1000, 2000, 0)[0];
  const b = processAmbienceBuffer([long], { segment: '"0.6"', crossfade: '"0.2"', variation: '"50"' }, 5n, 1000, 2000, 0)[0];
  const c = processAmbienceBuffer([long], {}, 5n, 1000, 2000, 0)[0];
  assert.deepEqual(b, a);
  assert.notDeepEqual(a, c);
});

test('click takes per_beat as a whole number and without its quotes', () => {
  // the clicks of a bar as the frames where a burst starts and its first sample (a short text, so a failure prints quickly)
  const bars = (params) => {
    const s = clickBars(params, 1, 88200, 44100);
    return [...s.keys()].filter((i) => s[i] !== 0 && (i === 0 || s[i - 1] === 0) && (i < 2 || s[i - 2] === 0)).map((i) => i + ':' + s[i]).join(' ');
  };
  assert.equal(bars({ per_beat: '4x' }), bars({}));
  assert.equal(bars({ per_beat: '"4"' }), bars({ per_beat: '4' }));
  assert.notEqual(bars({ per_beat: '4' }), bars({}));
  assert.equal(bars({ accent: '"off"' }), bars({ accent: 'off' }));
  assert.notEqual(bars({ accent: 'off' }), bars({}));
});

const header = (channels, rate, bits) => {
  const b = new Uint8Array(48), view = new DataView(b.buffer);
  b.set([82, 73, 70, 70], 0);
  view.setInt16(22, channels, true); view.setInt32(24, rate, true); view.setInt16(34, bits, true);
  return b;
};

test('a file stays stereo only with two channels, 16 bits and the rate of the build', () => {
  assert.equal(keepsStereo(header(2, 44100, 16), 44100), true);
  assert.equal(keepsStereo(header(2, 48000, 16), 44100), false);
  assert.equal(keepsStereo(header(2, 44100, 24), 44100), false);
  assert.equal(keepsStereo(header(1, 44100, 16), 44100), false);
  assert.equal(keepsStereo(header(2, 22050, 16), 22050), true);
});

test('the values of a vector song block are read without its links', () => {
  const song = 'composition "v" { ample 1 }\n\nambience fx at 1 for 1 {\n  from x.audio -> audio\n  file recordings/a.wav\n  segment 0.6\n}\n';
  assert.deepEqual(fxValues(song, 'ambience'), { file: 'recordings/a.wav', segment: '0.6' });
  const pcm = new Uint8Array(48), view = new DataView(pcm.buffer);
  pcm.set([82, 73, 70, 70, 0, 0, 0, 0, 87, 65, 86, 69, 102, 109, 116, 32, 16, 0, 0, 0], 0);
  view.setInt16(20, 1, true); view.setInt16(22, 2, true); view.setInt32(24, 44100, true); view.setInt32(28, 44100 * 4, true);
  view.setInt16(32, 4, true); view.setInt16(34, 16, true); pcm.set([100, 97, 116, 97], 36); view.setInt32(40, 4, true);
  view.setInt16(44, 1000, true); view.setInt16(46, -2000, true);
  assert.deepEqual(buildChannels(pcm, 44100).map((c) => [...c]), [[1000 / 32768], [-2000 / 32768]]);
  assert.equal(buildChannels(pcm, 22050).length, 1);
});
