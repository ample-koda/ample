import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { addSection, applyPreset, blockSections, envelopeCurve, filterDb, lfoLevel, number, PRESETS, references, removeSection } from '../synth-editing.mjs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const song = 'composition "s" { ample 1  tempo 100 }\n\nsynth lead {\n  gain -6 dB\n  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 800 Hz }\n'
  + '  lfo 1 { shape sine  rate 2 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n}\n';
const lines = song.split('\n'), header = 2;

test('the sections of a block are read from its lines', () => {
  assert.deepEqual(blockSections(lines, header).map((s) => s.path), ['osc1', 'filter1', 'lfo1', 'mod1']);
});

test('a section is added with the next number and removed again', () => {
  const added = addSection(lines, header, 'osc');
  assert.ok(added.lines.includes('  osc 2 { wave saw  level -6 dB }'));
  assert.equal(removeSection(added.lines, header, 'osc2').lines.join('\n'), song);
  assert.ok(addSection(lines, header, 'nothing').error);
});

test('a section that shares its line is not removed blindly', () => {
  const shared = song.replace('  osc 1 { wave saw }\n', '  osc 1 { wave saw }  gain 1\n').split('\n');
  assert.ok(removeSection(shared, header, 'osc1').error);
});

test('every preset replaces the sections and reads as a patch', () => {
  for (const name of Object.keys(PRESETS)) {
    const next = applyPreset(lines, header, name);
    assert.equal(next.error, undefined, name);
    assert.ok(blockSections(next.lines, header).length > 0, name);
    const out = renderSynth2Channels({
      lines: next.lines, header, block: 'lead', specs: template.sections, notes: [{ bar: 1, beat: 0, beats: 1, pitch: 60, velocity: 100 }],
      rate: 22050, firstBar: 1, bars: 1, samplesPerBar: 22050, bpm: 100,
    });
    assert.ok(out.left.some((v) => v !== 0), `${name} sounds`);
  }
});

test('the curves have the right shape', () => {
  const adsr = envelopeCurve(10, 100, 0.5, 200);
  assert.equal(adsr.length, 5);
  assert.deepEqual([adsr[1][1], adsr[2][1], adsr[4][0]], [1, 0.5, 1]);
  assert.ok(Math.abs(lfoLevel('saw', 0.999) - 1) < 0.01);
  assert.ok(filterDb('lowpass', 1000, 0.1, 100) > filterDb('lowpass', 1000, 0.1, 10000));
  assert.ok(filterDb('highpass', 1000, 0.1, 100) < filterDb('highpass', 1000, 0.1, 10000));
  assert.equal(number('600 ms', 0), 600);
});

test('the browser render of a block that needs the key input is refused', () => {
  const text = song.replace('from lfo1', 'from follow').split('\n');
  assert.throws(() => renderSynth2Channels({
    lines: text, header, block: 'lead', specs: template.sections, notes: [], rate: 22050, firstBar: 1, bars: 1, samplesPerBar: 22050,
  }), /key/);
});

test('a value in kHz or seconds is read in Hz or ms', () => {
  assert.equal(number('2 kHz', 0), 2000);
  assert.equal(number('1.5 s', 0), 1500);
  assert.equal(number('600 ms', 0), 600);
  assert.equal(number('800 Hz', 0), 800);
});

test('a section that a mod slot uses is not removed', () => {
  const r = removeSection(lines, header, 'lfo1');
  assert.equal(r.lines, undefined);
  assert.match(r.error, /mod1/);
  assert.ok(removeSection(lines, header, 'mod1').lines);
});

test('a preset does not wipe text that shares a line with the sections', () => {
  const l = song.replace('amount 20 % }\n', 'amount 20 % }  gain -3 dB\n').split('\n');
  const r = applyPreset(l, header, 'Pluck');
  assert.equal(r.lines, undefined);
  assert.ok(r.error);
});

test('a preset does not leave a section behind that follows other text on its line', () => {
  const l = song.replace('  osc 1 { wave saw }\n', '  gain -3 dB  osc 1 { wave saw }\n').split('\n');
  const r = applyPreset(l, header, 'Pluck');
  assert.equal(r.lines, undefined);
  assert.ok(r.error);
});

test('a section after a ; is found, and after a } only from ample 2 on (as the parser reads it)', () => {
  const body = ['synth s {', '  osc 1 { wave saw }  osc 2 { wave sine }', '  filter 1 {', '    cutoff 800 Hz', '  }  lfo 1 { rate 2 Hz }', '  env 1 { attack 5 ms }; mod 1 { from lfo1 }', '}'];
  const one = ['composition "x" { ample 1  tempo 100  master-seed 1 }', ...body], two = ['composition "x" { ample 2  tempo 100  master-seed 1 }', ...body];
  assert.deepEqual(blockSections(one, 1).map((s) => s.path), ['osc1', 'filter1', 'env1', 'mod1']);
  assert.deepEqual(blockSections(two, 1).map((s) => s.path), ['osc1', 'osc2', 'filter1', 'lfo1', 'env1', 'mod1']);
});

test('a comment or quoted text in a mod slot does not keep a section, a real use does', () => {
  const commented = song.replace('  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n',
    '  osc 2 { wave square }\n  mod 1 {\n    # was osc2, osc1\n    from lfo1  to filter1.cutoff  amount 20 %\n  }\n').split('\n');
  assert.ok(removeSection(commented, header, 'osc2').lines, 'a comment is not a use');
  assert.match(removeSection(commented, header, 'lfo1').error, /mod1/);
  assert.ok(!references({ params: [{ name: 'to', value: '"osc1" filter1.cutoff' }], sections: [] }, 'osc1'), 'quoted text is not a use');
  assert.ok(!references({ params: [{ name: 'to', value: 'filter10.cutoff' }], sections: [] }, 'filter1'));
  assert.ok(references({ params: [{ name: 'to', value: 'osc1.pitch' }], sections: [] }, 'osc1'));
});

test('a quoted source or destination still keeps its section (the patch reader drops the quotes)', () => {
  for (const [slot, path] of [
    ['mod 1 { from "lfo1"  to filter1.cutoff  amount 20 % }', 'lfo1'],
    ['mod 1 { from lfo1  to "filter1.cutoff"  amount 20 % }', 'filter1'],
    ['mod 1 { from env1  to osc1.pitch  via "lfo1"  amount 20 % }', 'lfo1'],
  ]) {
    const text = song.replace('  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n', `  env 1 { attack 5 ms }\n  ${slot}\n`).split('\n');
    assert.match(removeSection(text, header, path).error ?? '', /mod1/, slot);
  }
  const named = { kind: 'mod', path: 'mod1', sections: [], params: [
    { name: 'from', value: 'lfo2' }, { name: 'to', value: 'osc2.pitch' }, { name: 'label', value: '"lfo1 to osc1"' }] };
  assert.equal(references(named, 'lfo1'), false);
  assert.equal(references(named, 'osc1'), false);
  assert.equal(references(named, 'LFO2'), false);
  assert.equal(references(named, 'osc2'), true);
});
