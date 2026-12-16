// The browser twins against their own defaults (#2625), the twin of tests/Ample.Engine.Tests/ParameterSweepTests.cs:
// for every effect and mix block with an offline reference, every number and choice parameter is rendered once with its default
// written out (must equal leaving it out) and once with another value (must change the audio or the report).
// Same probe and key as the C# sweep. Every finding needs a row with a reason in twin-parameter-sweep.tsv.
// TWIN_SWEEP_WRITE=1 rewrites the table, keeping the reasons that still match and marking the rest "unchecked".
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { OFFLINE_REFERENCES, PARITY_REFERENCES, CONFORMANCE_TEMPO } from '../dsp-references.mjs';
import { sectionSpecs } from '../dsp-conformance.mjs';
import { compressorAudio } from '../clientside-compressor.mjs';
import { trimAudio } from '../clientside-trim.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const tablePath = fileURLToPath(new URL('./twin-parameter-sweep.tsv', import.meta.url));
const Unchecked = 'unchecked';
const Rate = 16000, Bar = 2 * Rate;   // 120 bpm, 4/4: two seconds a bar
const signal = (hz, swell, phase) => Float32Array.from({ length: 2 * Bar },
  (_, i) => Math.round(14000 * Math.abs(Math.sin(Math.PI * (i + phase) / (Rate * swell))) * Math.sin(2 * Math.PI * hz * (i + phase) / Rate)) / 32768);
const probe = () => ({ sampleRate: Rate, channels: [signal(220, 0.25, 0), signal(330, 0.3, 4000)] });
const key = () => ({ sampleRate: Rate, channels: [signal(90, 0.4, 0)] });
const Skipped = new Set(['enabled', 'channels', 'crop']);
const NoAudioInput = new Set(['Instruments', 'Sources']);

const hash = (result) => {
  const h = createHash('sha256');
  const audio = result.audio ?? result;
  for (const c of audio.channels) h.update(Buffer.from(c.buffer, c.byteOffset, c.byteLength));
  h.update(String(result.report ?? ''));
  return h.digest('hex');
};

/** As the C# sweep feeds them: the compressor gets the key, trim is hashed with its report. */
const References = {
  ...OFFLINE_REFERENCES, ...PARITY_REFERENCES,
  compressor: (audio, params, tempo, firstBar, extra) => compressorAudio(audio, params, key(), undefined, null, tempo, firstBar, extra),
  trim: (audio, params, tempo, firstBar) => trimAudio(audio, params, tempo, firstBar || 1),
};

/** Another value inside the range: a quarter of the range away from the default, or another option. */
function otherValue(p) {
  if (p.kind === 'choice') return (p.options || []).find((o) => String(o).toLowerCase() !== String(p.default).toLowerCase());
  if (p.kind !== 'number' || typeof p.min !== 'number' || typeof p.max !== 'number' || p.max <= p.min) return undefined;
  const m = /^[-+.\d]+/.exec(String(p.default).trim()), known = !!m && !Number.isNaN(Number(m[0]));
  const value = known ? Number(m[0]) : 0, unit = p.unit ?? (known ? String(p.default).trim().slice(m[0].length).trim() : '');
  const step = (p.max - p.min) / 4;
  let o = !known ? p.min + (p.max - p.min) / 2 : value + step <= p.max ? value + step : value - step;
  if (typeof p.step === 'number' && p.step > 0) o = p.min + Math.round((o - p.min) / p.step) * p.step;
  if (known && Math.abs(o - value) < 1e-9) return undefined;
  const num = String(Number(o.toFixed(4)));
  return unit ? num + ' ' + unit : num;
}

const short = (e) => String(e?.message ?? e).split('\n')[0].slice(0, 60);

async function sweep() {
  const found = new Map();
  let swept = 0;
  for (const block of Object.keys(References).sort()) {
    let template;
    try { template = JSON.parse(readFileSync(root + 'spec/templates/' + block + '.json', 'utf8')); } catch { found.set(block + '\t*', 'no template'); continue; }   // a missing template fails, it does not shrink the sweep
    if (NoAudioInput.has(template.category)) continue;
    const render = async (params) => hash(await References[block](probe(), params, CONFORMANCE_TEMPO, 1, { specs: sectionSpecs(block), seed: 1 }));
    let plain;
    try { plain = await render({}); } catch (e) { found.set(block + '\t*', 'does not render: ' + short(e)); continue; }
    for (const p of template.parameters || []) {
      if (Skipped.has(p.name) || p.affectsOutput === false) continue;
      swept++;
      const broken = [];
      if (String(p.default ?? '').trim()) {
        try { if (await render({ [p.name]: String(p.default) }) !== plain) broken.push('default written differs'); } catch { broken.push('default does not render'); }
      }
      const o = otherValue(p);
      if (o !== undefined) {
        try { if (await render({ [p.name]: o }) === plain) broken.push(`value ${o} changes nothing`); } catch { broken.push(`value ${o} does not render`); }
      }
      if (broken.length) found.set(block + '\t' + p.name, broken.join('; '));
    }
  }
  return { found, swept };
}

function readTable() {
  const listed = new Map();
  for (const line of readFileSync(tablePath, 'utf8').split('\n')) {
    if (!line.trim() || line.startsWith('#')) continue;
    const [type, name, finding, reason] = line.split('\t');
    listed.set(type + '\t' + name, { finding, reason: (reason ?? '').trim() });
  }
  return listed;
}

test('every browser twin parameter changes the sound, or its table row says why', { timeout: 300_000 }, async () => {
  const { found, swept } = await sweep();
  assert.ok(swept >= 150, `only ${swept} parameters were swept`);   // an empty sweep proves nothing
  const listed = readTable();
  if (process.env.TWIN_SWEEP_WRITE === '1') {
    let text = '# type\tparameter\tfinding\treason (test: twin-parameter-sweep.test.mjs; C# twin: tests/Ample.Engine.Tests/parameter-sweep.tsv)\n';
    for (const [k, finding] of [...found].sort(([a], [b]) => a.localeCompare(b))) {
      const row = listed.get(k);
      text += `${k}\t${finding}\t${row && row.finding === finding && row.reason ? row.reason : Unchecked}\n`;
    }
    writeFileSync(tablePath, text);
  }
  const wrong = [];
  for (const [k, finding] of found) {
    const row = listed.get(k), name = k.replaceAll('\t', '.');
    if (!row) wrong.push(`new: ${name}: ${finding}`);
    else if (row.finding !== finding) wrong.push(`changed: ${name}: ${finding} (listed: ${row.finding})`);
    else if (!row.reason || row.reason === Unchecked) wrong.push(`no reason: ${name}`);
  }
  for (const k of listed.keys()) if (!found.has(k)) wrong.push(`fixed, remove the row: ${k.replaceAll('\t', '.')}`);
  assert.deepEqual(wrong, []);
});
