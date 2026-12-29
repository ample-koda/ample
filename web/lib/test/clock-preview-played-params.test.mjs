// The preview on the clock of a song with later tempos reads every block as the build does: through the steps of the block's own version
// (playedParams). A block from a module or component file keeps the version of that file (graph.js ampleVersion), so an ample 3 import-audio
// in an ample 4 song counts the offset of a deep WAV the old way (file-start ample-legacy-v0.3.2), and an ample 1 block keeps the platform's maths.
import test from 'node:test';
import assert from 'node:assert/strict';
import { SongClock } from '../song-clock.mjs';
import { importOnClock, ambienceOnClock } from '../file-source-on-clock.mjs';
import { playedParams } from '../ample-steps.mjs';
import { sameSamples } from './sample-compare.mjs';

const rate = 44100;
// a deep (24-bit) recording of 2 s: a ramp, so a shift of the start is visible in every sample
const file = (deep = true) => ({ sampleRate: rate, deep, channels: [Float32Array.from({ length: 2 * rate }, (_, i) => (i % 997) / 997 - 0.5)] });

async function previewOf(tpl, version, body, deep = true) {
  const { previewOnClock } = await import('../clock-preview.mjs');
  const { graphOf, fileSong } = await import('../tempo-map-references.mjs');
  const song = fileSong(tpl, 'tempo 150 at 2', 1, 3, body), graph = graphOf(song), node = graph.nodes.get('fx');
  node.ampleVersion = version;   // written in a module or component file of that version
  const clock = SongClock.ofText(song, rate);
  const made = await previewOnClock({ target: graph.nodes.get('master'), ...graph, notesOf: async () => [], fileOf: async () => file(deep), seedOf: async () => '17',
    versionOf: () => version, clock, rate, songBars: 3, tail: false });
  return { made, node, clock };
}

test('an ample 3 import-audio in a song with later tempos counts the offset of a deep WAV as the build does', async () => {
  const body = '  offset "1 beat"\n';
  const three = await previewOf('import-audio', 3, body), four = await previewOf('import-audio', 4, body);
  assert.ok(three.made && four.made, 'both are made on the clock');
  const want = importOnClock(file(), playedParams(three.node, {}, 3), three.clock, 3, rate, 'audio', 1);
  sameSamples(three.made.channels[0].slice(0, 30000), want.channels[0].slice(0, 30000),
    'the ample 3 block is the build: file-start ample-legacy-v0.3.2 from the steps');
  assert.notDeepEqual(Array.from(three.made.channels[0].slice(0, 30000)), Array.from(four.made.channels[0].slice(0, 30000)),
    'ample 3 and ample 4 differ here (the offset counts the other way), so the test can tell them apart');
});

test('a written file-start word is read the same way with or without the steps', async () => {
  const body = '  offset "1 beat"\n  file-start ample-legacy-v0.3.2\n';
  const four = await previewOf('import-audio', 4, body);
  const want = importOnClock(file(), playedParams(four.node, {}, 4), four.clock, 3, rate, 'audio', 1);
  sameSamples(four.made.channels[0].slice(0, 30000), want.channels[0].slice(0, 30000));
});

// a regression test only: on this input the legacy and the exact maths give the same samples, so it passes with and without the fix
test('an ample 1 ambience keeps the maths of its version on the clock', async () => {
  const one = await previewOf('ambience', 1, '');
  const want = ambienceOnClock(file(), playedParams(one.node, {}, 1), '17', one.clock, 3, rate, 1);
  sameSamples(one.made.channels[0].slice(0, 20000), want.channels[0].slice(0, 20000));
});

test('a negative offset and a 16-bit file: the ample 3 block is the build, and a 16-bit file reads the same in both versions', async () => {
  for (const [offset, deep] of [['"-1 beat"', true], ['"1 beat"', false], ['"-1 beat"', false]]) {
    const body = `  offset ${offset}\n`;
    const three = await previewOf('import-audio', 3, body, deep), four = await previewOf('import-audio', 4, body, deep);
    const want = importOnClock(file(deep), playedParams(three.node, {}, 3), three.clock, 3, rate, 'audio', 1);
    const head = (a) => Array.from(a.channels[0].slice(0, 30000));
    assert.deepEqual(head(three.made), head(want), `offset ${offset}, ${deep ? 24 : 16} bit: the build`);
    if (!deep) assert.deepEqual(head(three.made), head(four.made), `offset ${offset}, 16 bit: the file-start word changes nothing`);
  }
});
