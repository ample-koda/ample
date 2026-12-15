import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { sfzVoice } from '../sfz-voice.mjs';
import { parseSfz } from '../sfz-twin.mjs';
import { EXACT } from '../sample-math.mjs';

// The table of spec-tests/sfz-voice/cases.json: the C# test SfzVoiceTests reads the same one
const table = JSON.parse(readFileSync(new URL('../../../spec-tests/sfz-voice/cases.json', import.meta.url), 'utf8'));

function flat(v) {
  const out = { filters: v.voice?.filters.length ?? 0, mods: v.voice?.mods.length ?? 0 };
  const f = v.voice?.filters[0];
  v.voice?.filters.slice(1).forEach((x, k) => { for (const key of ['type', 'slope', 'cutoff', 'resonance', 'gainDb']) out[`filter${k + 2}.${key}`] = x.spec[key]; });
  if (f) { out['filter.env'] = f.env; for (const [k, x] of Object.entries(f.spec)) out[`filter.${k}`] = x; }
  if (v.amp) for (const [k, x] of Object.entries(v.amp)) out[`amp.${k}`] = x;
  v.voice?.envelopes.forEach((e, i) => { if (e?.adsr) for (const [k, x] of Object.entries(e.adsr)) out[`env${i + 1}.${k}`] = x; });
  v.voice?.envelopes.forEach((e, i) => {
    if (!e?.multi) return;
    const at = `env${i + 1}.`;
    out[at + "points"] = e.multi.points.length; out[at + "sustain"] = e.multi.sustainPoint; out[at + "loop"] = `${e.multi.loopStart}:${e.multi.loopEnd}`;
    out[at + "loopCount"] = e.multi.loopCount ?? 0;
    out[at + "bipolar"] = e.bipolar ? "bipolar" : "unipolar";
    e.multi.points.forEach((p, j) => { out[`env${i + 1}.point${j}`] = `${Number(p.ms.toPrecision(12))}:${Number(p.level.toPrecision(12))}`; });
  });
  v.voice?.lfos.forEach((l, i) => { if (l) for (const [k, x] of Object.entries(l)) out[`lfo${i + 1}.${k}`] = x; });
  v.voice?.mods.forEach((m, i) => {
    // a slot with a controller adds what it has: the scaling source (via), the smoothing, the step and three points of its table
    const extra = [m.via && `via=${m.via}`, m.smoothMs && `smooth=${m.smoothMs}`, m.stepCc && `step=${m.stepCc}`,
      m.table && `table=${[0, 64, 127].map((k) => Number(m.table[k].toPrecision(6))).join(',')}`].filter(Boolean).join(' ');
    out[`mod${i}`] = `${m.source}>${m.destination}:${Number(m.amount.toPrecision(12))}${extra ? ` ${extra}` : ''}`;
  });
  v.envMoves?.forEach((m, i) => {
    const step = m.stepCc ? ` step=${m.stepCc}` : '';
    const table = m.table ? ` table=${[0, 64, 127].map((k) => Number(m.table[k].toPrecision(6))).join(',')}` : '';
    out[`move${i}`] = `${m.slot}.${m.field}<cc${m.cc}:${Number(m.amount.toPrecision(12))}${step}${table}`;
  });
  out.moves = v.envMoves?.length ?? 0;
  for (const [n, value] of Object.entries(v.voice?.ccDefaults ?? {})) out[`cc.default.${n}`] = value;
  v.velGain?.forEach((g, i) => { out[`velGain.${i}`] = g; });
  return out;
}

for (const c of table.cases) {
  test(`sfz voice: ${c.name}`, () => {
    const curves = c.curveText ? parseSfz(`${c.curveText} <region> sample=a.wav`, () => '').curves : null, warnings = [];
    const got = sfzVoice(new Map(Object.entries(c.opcodes).map(([k, v]) => [k, String(v)])), warnings, curves, EXACT);   // the engine's maths (SfzVoice.cs)
    if (c.warnings !== undefined) assert.equal(warnings.length, c.warnings, `${c.name}: ${warnings.join(' | ')}`);
    if (c.expect === null) { assert.equal(got?.voice ?? null, null); assert.equal(got?.amp ?? null, null); return; }
    const out = flat(got);
    for (const [key, want] of Object.entries(c.expect)) {
      if (typeof want === 'number') assert.ok(Math.abs(out[key] - want) < 1e-9, `${key}: ${out[key]} is not ${want}`);
      else assert.equal(out[key], want, key);
    }
  });
}
