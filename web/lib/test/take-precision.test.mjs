import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { FLOAT_INSTRUMENTS, SECTION_FLOAT, FLOAT_NATIVE, TAKE_TABLE, blockMode, firstRounding, floatModeOf, makesFloat } from '../take-precision.mjs';

const root = new URL('../../../', import.meta.url);
const specTypes = fs.readdirSync(new URL('spec/templates/', root)).filter((f) => f.endsWith('.json')).map((f) => f.slice(0, -5)).sort();

test('the table has an entry for every block type of the spec and no other', () => {
  assert.deepEqual(Object.keys(TAKE_TABLE).sort(), specTypes);
});

test('the table is the one of TakePrecision.cs: same 16-bit list, same float blocks', () => {
  const cs = fs.readFileSync(new URL('src/Ample.Audio/Engine/TakePrecision.cs', root), 'utf8');
  const list = cs.slice(cs.indexOf('SixteenBit =') , cs.indexOf('];', cs.indexOf('SixteenBit =')));
  // a type that stays in the C# SixteenBit list but got its own float path later (FloatNative, the bridge) is float in the table
  const overridden = new Set(FLOAT_NATIVE);
  const csSixteen = [...list.matchAll(/"([a-z0-9-]+)"/g)].map((m) => m[1]).filter((t) => !overridden.has(t)).sort();
  const jsSixteen = Object.entries(TAKE_TABLE).filter(([, e]) => e.writes === 'pcm16').map(([t]) => t).sort();
  assert.deepEqual(jsSixteen, csSixteen);
  for (const type of ['mixer', 'bus', 'volume', 'synth']) assert.match(cs, new RegExp(`table\\["${type}"\\]`));
  const fromFour = [...cs.slice(cs.indexOf('FloatFromFour =')).split(';')[0].matchAll(/"([a-z0-9-]+)"/g)].map((m) => m[1]);
  assert.deepEqual(fromFour, ['cut', 'join', 'reverse', 'fade', 'crossfade', 'send', 'splitter', 'silence', 'shift', 'trim']);
  const floating = Object.entries(TAKE_TABLE).filter(([, e]) => e.writes === 'float').map(([t]) => t).sort();
  assert.deepEqual(floating, ['bus', ...fromFour, ...FLOAT_INSTRUMENTS, ...SECTION_FLOAT, ...FLOAT_NATIVE, 'mixer', 'synth', 'volume'].sort());
});

test('makesFloat answers per type, sections and mode like TakePrecision.Makes', () => {
  const cases = [
    ['mixer', false, 'legacy', true], ['bus', false, 'all', true], ['volume', false, 'none', false], ['synth', false, 'legacy', false],
    ['synth', false, 'all', true],
    ['compressor', true, 'all', true], ['compressor', false, 'all', true], ['limiter', true, 'legacy', false],
    ['gate', false, 'all', true], ['physical', false, 'all', true], ['physical', false, 'legacy', false],
    ['synth', true, 'legacy', true], ['synth', true, 'all', true], ['synth', true, 'none', false], ['reverb', true, 'all', true], ['choir', true, 'all', false],
    ['eq', true, 'legacy', false], ['no-such-block', true, 'all', false],
  ];
  for (const [type, sections, mode, want] of cases) assert.equal(makesFloat(type, sections, mode), want, `${type} ${sections} ${mode}`);
});

test('the mode follows the two flags of the project, in either spelling', () => {
  assert.equal(floatModeOf({ floatTakes: false, floatAll: false }), 'none');
  assert.equal(floatModeOf({ floatTakes: true, floatAll: false }), 'legacy');
  assert.equal(floatModeOf({ FloatTakes: true, FloatAll: true }), 'all');
  assert.equal(floatModeOf(undefined), 'none');
});

test('a float chain names the first block that rounds to 16 bit', () => {
  assert.equal(firstRounding(['volume', 'choir', 'mixer'], 'all'), 'choir');
  assert.equal(firstRounding(['choir', 'choir'], 'all'), null);
  assert.equal(firstRounding(['volume', 'mixer', 'bus'], 'all'), null);
  assert.equal(firstRounding(['volume', 'plugin-effect'], 'none'), null);
});

test('a block word replaces the mode of the song for that block', () => {
  assert.equal(blockMode('all', '16'), 'none');
  assert.equal(blockMode('none', 'float'), 'all');
  assert.equal(blockMode('legacy', null), 'legacy');
  assert.equal(blockMode('all', '"16"'), 'none');
  assert.equal(blockMode('all', 'other'), 'all');
});
