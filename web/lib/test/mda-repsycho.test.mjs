import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { MdaRePsycho } from '../mda-repsycho.mjs';

const corpus = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/pitch-repsycho/cases.json', import.meta.url), 'utf8'));

// the input of a case, as the harness and MdaRePsychoCorpusTests make it: int16 samples / 32768 (a saw, LCG noise, silence from `stop`)
function caseInput(c) {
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
const make = (c) => new MdaRePsycho(c.semitones, c.decay, c.threshold, c.hold, c.mix, c.quality === 'high');

for (const c of corpus.cases) {
  test(`the twin is the compiled mda RePsycho! bit for bit: ${c.name}`, () => {
    const d = make(c);
    assert.equal(hex(bits(d.threshold)), c.thr, 'thr');
    assert.equal(hex(bits(d.envelope)), c.env, 'env');
    assert.equal(hex(bits(d.tune)), c.tun, 'tun');
    assert.equal(hex(bits(d.high ? d.wet / 2 : d.wet)), c.wet, 'wet');
    assert.equal(hex(bits(d.dry)), c.dry, 'dry');
    assert.equal(d.hold, c.dtim, 'dtim');
    const [l, r] = caseInput(c), ol = new Float32Array(c.frames), or = new Float32Array(c.frames);
    for (let at = 0; at < c.frames; at += 333) d.process(l, r, ol, or, Math.min(333, c.frames - at), at, at);   // any buffer
    let h = 2166136261;
    for (const a of [ol, or]) for (const x of a) h = Math.imul((h ^ bits(x)) >>> 0, 16777619) >>> 0;
    assert.equal(hex(h >>> 0), c.hash);
  });
}

test('a block of the twin makes no new arrays', () => {
  const d = new MdaRePsycho(-12, 0, -20, 50, 100, true), a = Float32Array.from({ length: 128 }, (_, i) => Math.sin(i * 0.3) * 0.6);
  const o1 = new Float32Array(128), o2 = new Float32Array(128), before = process.memoryUsage().arrayBuffers;
  for (let k = 0; k < 5000; k++) d.process(a, a, o1, o2, 128, k * 128);
  assert.ok(process.memoryUsage().arrayBuffers - before < 4096);
});

test('the live core and the preview give the build\'s 16-bit samples, in any buffer, and a knob turned keeps the chunk', async () => {
  const { dynamicsCore } = await import('../dynamics-core.mjs');
  const { repsychoChannels, repsychoShort } = await import('../mda-repsycho.mjs');
  const c = corpus.cases.find((x) => x.name === 'fine-tune-half-mix');
  const params = { method: 'repsycho', semitones: String(c.semitones), decay: `${c.decay} %`, threshold: `${c.threshold} dB`, hold: `${c.hold} ms`, mix: `${c.mix} %`, quality: c.quality };
  const [l, r] = caseInput(c), ref = make(c), yl = new Float32Array(c.frames), yr = new Float32Array(c.frames);
  ref.process(l, r, yl, yr, c.frames, 0);
  const core = dynamicsCore('repsycho', 44100, 2), ol = new Float32Array(c.frames), or = new Float32Array(c.frames);
  core.configure(params);
  for (let at = 0; at < c.frames; at += 128) core.process([l, r], [ol, or], at, Math.min(c.frames, at + 128));
  const [pl, pr] = repsychoChannels([l, r], params);
  for (let i = 0; i < c.frames; i++) {
    assert.equal(ol[i], repsychoShort(yl[i]) / 32768);
    assert.equal(or[i], repsychoShort(yr[i]) / 32768);
    assert.equal(pl[i], ol[i]);
    assert.equal(pr[i], or[i]);
  }
  const time = core.core.time;
  core.configure({ ...params, mix: '50 %' });
  assert.equal(core.core.time, time);
});

test('the live chain takes a pitch with method repsycho when its values are fixed and it lowers', async () => {
  const { liveRePsycho } = await import('../live-chain-model.mjs');
  const node = (params) => ({ tpl: 'pitch', params: { method: 'repsycho', ...params } });
  assert.equal(liveRePsycho(node({ semitones: '-7' })), true);
  assert.equal(liveRePsycho(node({})), true);
  assert.equal(liveRePsycho(node({ semitones: '3' })), false);
  assert.equal(liveRePsycho(node({ mix: 'lfo(50 %, 100 %, 1 bar)' })), false);
  assert.equal(liveRePsycho({ tpl: 'pitch', params: { method: 'wsola', semitones: '-7' } }), false);
});
