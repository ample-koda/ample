import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { AUTOMATABLE } from '../automation-model.mjs';

// the parameters that follow curves since 2026-12-07 can be drawn in the automation editor, with the range of their template
const CURVES = {
  bus: ['gain', 'fader'], mixer: ['fader'], 'midi-render': ['gain'], synth: ['detune', 'attack', 'decay', 'sustain', 'release'], bitcrusher: ['bits', 'downsample'],
  sampler: ['release'], duck: ['release'], limiter: ['release'], flanger: ['feedback'], ringmod: ['ratio'], deesser: ['threshold', 'ratio'], compressor: ['knee'],
};

test('every parameter that follows a curve can be drawn, with the range of its template', () => {
  for (const [type, names] of Object.entries(CURVES)) {
    const template = JSON.parse(readFileSync(new URL('../../../spec/templates/' + type + '.json', import.meta.url), 'utf8'));
    for (const name of names) {
      const range = AUTOMATABLE[type]?.[name], spec = template.parameters.find((p) => p.name === name);
      assert.ok(range, type + ' ' + name + ' is drawable');
      assert.deepEqual([range.min, range.max], [spec.min, spec.max], type + ' ' + name + ' range');
    }
  }
  assert.equal(AUTOMATABLE.limiter.lookahead, undefined, 'lookahead does not follow curves');
});
