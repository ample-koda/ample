import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { MdaDeEss, mdaDeEssShort } from '../mda-deess.mjs';

const corpus = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/deesser-mda/cases.json', import.meta.url), 'utf8'));

// the input of a case, as the harness and MdaDeEssCorpusTests make it: int16 samples / 32768 (a saw, LCG noise, silence from `stop`)
export function caseInput(c) {
  const l = new Float32Array(c.frames), r = new Float32Array(c.frames);
  let s = c.seed >>> 0;
  for (let i = 0; i < c.frames; i++) {
    s = (Math.imul(s, 1664525) + 1013904223) >>> 0;
    const saw = Math.trunc((i % c.period) * 20000 / c.period) - 10000;
    const nz = ((s >>> 16) & 0xffff) - 32768;
    l[i] = (i < c.stop ? saw + Math.trunc(nz * c.noise / 100) : 0) / 32768;
    r[i] = (i < c.stop ? Math.trunc(saw / 2) - Math.trunc(nz * c.noise / 200) : 0) / 32768;
  }
  return [l, r];
}

const bits = (x) => { const b = new DataView(new ArrayBuffer(4)); b.setFloat32(0, x, true); return b.getUint32(0, true); };
const hex = (u) => '0x' + u.toString(16).padStart(8, '0');
function fnv(arrays) {
  let h = 2166136261;
  for (const a of arrays) for (const x of a) h = Math.imul((h ^ bits(x)) >>> 0, 16777619) >>> 0;
  return h >>> 0;
}

for (const c of corpus.cases) {
  test(`the twin is the compiled mda De-ess bit for bit: ${c.name}`, () => {
    const d = new MdaDeEss(c.threshold, c.frequency, c.drive);
    assert.equal(hex(bits(d.threshold)), c.thr, 'thr');
    assert.equal(hex(bits(d.drive)), c.gai, 'gai');
    assert.equal(hex(bits(d.filter)), c.fil, 'fil');
    const [l, r] = caseInput(c), out = new Float32Array(c.frames);
    for (let at = 0; at < c.frames; at += 333) d.process(l.subarray(at), r.subarray(at), out.subarray(at), Math.min(333, c.frames - at), at);   // any buffer
    assert.equal(hex(fnv([out, out])), c.hash);
  });
}

test('the limit works: loud highs come down, the silent tail is cleared to zero', () => {
  const c = corpus.cases.find((x) => x.name === 'silence-after-a-note');
  const [l, r] = caseInput(c), out = new Float32Array(c.frames), d = new MdaDeEss(c.threshold, c.frequency, c.drive);
  d.process(l, r, out, c.frames, 0);
  assert.equal(out[c.frames - 1], 0);
  assert.equal(mdaDeEssShort(0.5 / 32768), 1);
  assert.equal(mdaDeEssShort(-0.5 / 32768), -1);
  assert.equal(mdaDeEssShort(2), 32767);
});

test('a block of the twin makes no new arrays', () => {
  const d = new MdaDeEss(-40, 6000, 6), a = Float32Array.from({ length: 128 }, (_, i) => Math.sin(i) * 0.3), o = new Float32Array(128);
  const before = process.memoryUsage().arrayBuffers;
  for (let k = 0; k < 5000; k++) d.process(a, a, o, 128, k * 128);
  assert.ok(process.memoryUsage().arrayBuffers - before < 4096);
});

test('the deesser core with model mda is the twin, in 16-bit samples, in each channel and in any buffer', async () => {
  const { DeesserCore } = await import('../dynamics-core.mjs');
  const c = corpus.cases.find((x) => x.name === 'mda-preset');
  const [l, r] = caseInput(c), core = new DeesserCore(44100, 2), outL = new Float32Array(c.frames), outR = new Float32Array(c.frames);
  core.configure({ model: 'mda', threshold: `${c.threshold} dB`, frequency: `${c.frequency} Hz`, drive: `${c.drive} dB` });
  for (let at = 0; at < c.frames; at += 128) core.process([l, r], [outL, outR], at, Math.min(c.frames, at + 128));
  const d = new MdaDeEss(c.threshold, c.frequency, c.drive), y = new Float32Array(c.frames);
  d.process(l, r, y, c.frames, 0);
  for (let i = 0; i < c.frames; i++) {
    assert.equal(outL[i], mdaDeEssShort(y[i]) / 32768);
    assert.equal(outR[i], outL[i]);
  }
  core.configure({ model: 'mda', threshold: '-50 dB', frequency: '3000 Hz', drive: '0 dB' });   // a knob turned keeps the state
  assert.notEqual(core.mda.st[2], 0);
});
