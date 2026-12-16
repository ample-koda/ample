import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { decodeSynthSamples, synthFileNames, loadedSynthFiles, MAX_FILE_BYTES } from '../voice-files.mjs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

const table = JSON.parse(readFileSync(new URL('../../../spec-tests/synth-files/cases.json', import.meta.url), 'utf8'));
const tone = readFileSync(new URL('../../../tools/dsp-fixtures/tone-table.wav', import.meta.url));
const toneBytes = new Uint8Array(tone.buffer, tone.byteOffset, tone.byteLength);

// the file of a case of the table (the C# test SynthFileTests builds the same bytes)
function build(c) {
  const parts = [], u16 = (v) => [v & 255, v >> 8], u32 = (v) => [v & 255, (v >> 8) & 255, (v >> 16) & 255, (v >>> 24) & 255], text = (s) => [...s].map((ch) => ch.charCodeAt(0));
  if (!c.noFmt) parts.push(text('fmt '), u32(16), u16(c.format), u16(c.channels), u32(44100), u32(88200), u16(2), u16(c.bits));
  if (c.list > 0) parts.push(text('LIST'), u32(c.list), new Array(c.list + (c.list & 1)).fill(7));
  const data = c.samples.flatMap((s) => u16(s & 0xffff));
  if (!c.noData) parts.push(text('data'), u32(c.claim ?? data.length), data);
  const body = [text('WAVE'), ...parts].flat();
  return Uint8Array.from([...text(c.riff ?? 'RIFF'), ...u32(body.length), ...body]);
}

for (const c of table.cases) {
  test(`synth file: ${c.name}`, () => {
    const bytes = build(c);
    if (c.refused) assert.throws(() => decodeSynthSamples(bytes, 'f.wav', 'fx'), (e) => e.message.includes(c.refused) && e.message.startsWith('fx: the file f.wav'));
    else sameSamples([...decodeSynthSamples(bytes)].map((v) => v * 32768), c.expect);
  });
}

test('the size is counted before anything is decoded, with the engine cap', () => {
  const cs = readFileSync(new URL('../../../src/Ample.Audio/Engine/Synth2.cs', import.meta.url), 'utf8');
  assert.equal(MAX_FILE_BYTES, 64 * 1024 * 1024);
  assert.match(cs, /MaxFileBytes = 64L \* 1024 \* 1024;/);
  const big = new Uint8Array(MAX_FILE_BYTES + 1);
  big.set(toneBytes.slice(0, 44));
  assert.throws(() => decodeSynthSamples(big, 'big.wav', 'fx'), /larger than 64 MiB/);
  const header = Uint8Array.from(toneBytes.slice(0, 44));
  new DataView(header.buffer).setUint32(40, 0xffffffff, true);
  assert.equal(decodeSynthSamples(header).length, 0);
});

test('the names of a patch are listed once and loaded into tables and samples', () => {
  const files = { tables: { 1: 'a.wav' }, samples: { 2: 'a.wav' }, operatorTables: { 1: 'a.wav' }, operatorSamples: { 3: 'a.wav' } };
  assert.deepEqual(synthFileNames(files), ['a.wav']);
  const out = loadedSynthFiles(files, { 'a.wav': toneBytes }, undefined, EXACT);
  assert.deepEqual(Object.keys(out.tables), ['a.wav']);
  assert.equal(out.samples[2].frames.length, 8192);
  assert.equal(out.operatorSamples[3].frames.length, 8192);
  assert.throws(() => loadedSynthFiles(files, {}, undefined, EXACT), /not found/);
});
