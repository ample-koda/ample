import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { synth2OrTake } from '../synth2-take-fallback.mjs';
import { previewSynth2, SYNTH2_PRE_ROLL_BARS } from '../clientside-synth2.mjs';

// review P2-1: a held note that started 7 bars before the window; the twin refuses it ("7 bars (limit 2)")
const specs = JSON.parse(fs.readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const held = (signal) => previewSynth2({
  load: async () => { throw new Error('no files here'); }, workers: 1, signal,
  lines: ['synth lead {', '  osc 1 { wave saw }', '  amp { release 50 ms }', '}'], header: 0, block: 'lead', specs, rate: 4000, samplesPerBar: 8000, beatsPerBar: 4, bpm: 120,
  notes: [{ bar: 1, beat: 0, beats: 40, pitch: 48, velocity: 100 }], firstBar: 8, bars: 1, maxPreRollBars: SYNTH2_PRE_ROLL_BARS,
});

test('a synth 2.0 the twin refuses plays its built take, with the reason', async () => {
  const asked = [];
  const audio = { sampleRate: 4000, channels: [new Float32Array(4)] };
  const out = await synth2OrTake({ block: 'lead', take: 't1', render: () => held(), loadTake: async (take, reason) => { asked.push([take, reason]); return audio; } });
  assert.equal(out, audio);
  assert.equal(asked.length, 1);
  assert.equal(asked[0][0], 't1');
  assert.match(asked[0][1], /7 bars before the range .*limit 2/);
});

test('without a take the refusal is the error: build the block first, with the reason', async () => {
  let loaded = false;
  await assert.rejects(synth2OrTake({ block: 'lead', take: null, render: () => held(), loadTake: async () => { loaded = true; } }),
    (error) => /^Build lead first: Synth preview: notes from 7 bars before the range/.test(error.message));
  assert.equal(loaded, false);
});

test('an aborted start stays an abort: no take is loaded and no build is asked for', async () => {
  const stop = new AbortController();
  let loaded = false;
  const render = async () => { stop.abort(); return held(stop.signal); };
  await assert.rejects(synth2OrTake({ block: 'lead', take: 't1', signal: stop.signal, render, loadTake: async () => { loaded = true; } }),
    (error) => error.name === 'AbortError' && !/Build/.test(error.message));
  assert.equal(loaded, false);
});

test('an aborted start without a take stays an abort too, not a request to build', async () => {
  const stop = new AbortController();
  const render = async () => { stop.abort(); return held(stop.signal); };
  await assert.rejects(synth2OrTake({ block: 'lead', take: null, signal: stop.signal, render, loadTake: async () => assert.fail('take loaded') }),
    (error) => error.name === 'AbortError' && !/Build/.test(error.message));
});

test('a twin that plays is used as it is', async () => {
  const audio = { sampleRate: 4000, channels: [] };
  assert.equal(await synth2OrTake({ block: 'lead', take: 't1', render: async () => audio, loadTake: async () => assert.fail('take loaded') }), audio);
});

test('the Fuse chain makes a synth 2.0 through the fallback, with the session signal and the cost limit (start, window move, clip)', () => {
  const chain = fs.readFileSync(new URL('../../app/live-chain.js', import.meta.url), 'utf8');
  const make = chain.slice(chain.indexOf('async function makeLocal('), chain.indexOf('/** A local block changed'));
  assert.match(make, /item\.voice !== 'synth2'/);
  assert.match(make, /synth2OrTake\(\{[\s\S]*take: takeOf\(item\.id\) \|\| item\.take, signal,[\s\S]*renderLocal\(item, \{[^}]*signal \}\)/);
  // startSession, moveWindow and chainClipBuffer all make their local blocks through makeLocal
  for (const name of ['async function startSession(', 'function moveWindow(', 'export async function chainClipBuffer(']) {
    const body = chain.slice(chain.indexOf(name), chain.indexOf('\n}\n', chain.indexOf(name)));
    assert.match(body, /makeLocal\((mine|s), item\)/, name);
  }
  // a Stop, a newer start and the end of a session abort its renders
  assert.match(chain, /function dispose\(s\) \{\n {2}s\.stop\?\.abort\(\);/);
  assert.match(chain, /preparing\?\.abort\(\);\n {2}const stop = \(preparing = new AbortController\(\)\);/);
  const local = fs.readFileSync(new URL('../../app/live-local.js', import.meta.url), 'utf8');
  assert.match(local, /await previewSynth2\(\{[\s\S]*?signal, costLimit: PREVIEW_COST_LIMIT_S,/);
});
