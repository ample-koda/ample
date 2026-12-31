import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { renderKitChannels } from '../drum-kits.mjs';
import { kitOf } from '../clientside-drums.mjs';
import { blockVersion, playParams } from '../drum-grid.mjs';
import { stepParams } from '../ample-steps.mjs';
import { songBlocks } from '../drum-sources.mjs';
import { explicitSource, kitVoiceOf } from '../drum-kit-names.mjs';

// The corpus of tests/Ample.Engine.Tests/KitDefaultTests.cs: from ample 4 `kit 909` without a name plays balanced, an older song keeps modern wherever it names the kit.
const rows = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-voice/kit-default.json', import.meta.url), 'utf8'));
const sha = (samples) => createHash('sha256').update(new Uint8Array(samples.buffer, samples.byteOffset, samples.byteLength)).digest('hex').toUpperCase();
const drumsOf = (text) => text.slice(text.indexOf('drums d ')).split('\n').slice(1);

// the take as the page makes it: the parameters through its own steps, the version of the block and the song around it
function take({ song, ample, seed }) {
  const written = {};
  for (const line of drumsOf(song)) {
    const m = /^ {2}([a-z]+) (.*?)(?:\s+#.*)?$/.exec(line);
    if (m && m[1] !== 'voice') written[m[1]] = m[2];
  }
  const { voices } = songBlocks(song).get('d'), version = blockVersion({ tpl: 'drums', hasSections: voices.length > 0 }, ample);
  const params = playParams(stepParams('drums', written, { version }), version);
  return renderKitChannels({
    kit: kitOf(params), params: { ...params, tempo: 120 }, seed: BigInt(seed), sampleRate: 44100, firstBar: 1, bars: 1, activeBars: [1], float: ample >= 3,
    context: { text: song, voices, block: 'd', version },
  })[0];
}

test('a song that names the 909 without a name plays the kit of its own version in the browser too, wherever it names it', () => {
  assert.equal(rows.length, 30);
  for (const row of rows) assert.equal(sha(take(row)), row.sha256, `${row.name} (ample ${row.ample})`);
});

test('a source takes one voice of a kit with a name', () => {
  assert.deepEqual(kitVoiceOf('909 modern.kick'), { kit: '909 modern', voice: 'kick' });
  assert.equal(kitVoiceOf('909 modern'), null);
  assert.equal(kitVoiceOf('samples/kit.kick'), null);
  assert.equal(explicitSource('909.kick', 3), '909 modern.kick');
  assert.equal(explicitSource('909', 3), '909 modern');
  assert.equal(explicitSource('909.kick', 4), '909.kick');
  assert.equal(explicitSource('synth:pad.kick', 3), 'synth:pad.kick');
});
