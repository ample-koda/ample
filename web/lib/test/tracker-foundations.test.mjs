// The tempo map, scales, loops and voice choices of AMPLE Tracker in JavaScript, against spec-tests/tracker/foundations.json: the same answers
// that FoundationsTests.cs asks of C#.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { logsLog2 } from '../tracker/foundations/logs.mjs';
import { TempoMeterMap, tempoEntry, meterEntry } from '../tracker/foundations/tempo-meter-map.mjs';
import { TuningTable } from '../tracker/foundations/tuning-table.mjs';
import { DualLoopCursor, loopSpec } from '../tracker/foundations/dual-loop-cursor.mjs';
import { VoiceFate, voiceLifecycleOnDuplicate, voiceLifecycleOnNewNote, voiceLifecycleSteal, voiceView } from '../tracker/foundations/voice-lifecycle.mjs';
import { rational, RationalK } from '../tracker/model/rational.mjs';
import { DuplicateAction, DuplicateCheck, NewNoteAction } from '../tracker/model/instrument.mjs';
import { numHex, numInt, numParse, numShortest32 } from '../tracker/foundations/num.mjs';

const data = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker/foundations.json', import.meta.url), 'utf8'));
const mapOf = (m) => TempoMeterMap.create(
  m.tempos.map((t) => tempoEntry(t.bar, rational(...t.beat), t.tempo, t.ramp)),
  m.meters.map((x) => meterEntry(...x)), m.rate);
const near = (value, right, by) => assert.ok(Math.abs(value - right) <= by, `${value} is not ${right}`);

test('KG-01 bars and places start at the frames of exact fractions', () => {
  for (const m of data.maps) {
    const map = mapOf(m);
    m.bars.forEach((at, i) => assert.equal(map.barStart(i + 1), at, `${m.name}, bar ${i + 1}`));
    for (const [bar, micro, at] of m.places) assert.equal(map.frameOf(bar, micro), at, `${m.name}, ${bar} + ${micro}`);
  }
});

test('KG-01 a map tells the tempo inside a ramp and refuses a wrong start', () => {
  const map = mapOf(data.maps[1]);
  assert.equal(map.isConstant, false);
  assert.deepEqual([map.tempoAt(0), map.tempoAt(map.barStart(17))], [125, 140]);
  // a bar starts on a whole frame, up to half a frame beside the end of the ramp, which falls by 0.00014 a frame
  near(map.tempoAt(map.barStart(29)), 90, 0.0002);
  near(map.tempoAt(Math.floor((map.barStart(25) + map.barStart(29)) / 2)), 115, 0.001);
  assert.equal(mapOf(data.maps[2]).beatsInBar(8), 3.5);
  assert.throws(() => TempoMeterMap.create([tempoEntry(2, RationalK.One, 1250000)], [meterEntry(1, 4, 4)], 48000), RangeError);
  assert.throws(() => TempoMeterMap.create([tempoEntry(1, RationalK.One, 1250000)], [meterEntry(1, 4, 3)], 48000), RangeError);
});

// security finding 203: halving and doubling never ended for these
test('KG-01 the logarithm ends for every number', () => {
  assert.deepEqual([0, Infinity, -1, -Infinity, NaN].map(logsLog2), [-Infinity, Infinity, NaN, NaN, NaN]);
  assert.equal(logsLog2(Number.MIN_VALUE), -1074);
  near(logsLog2(Number.MAX_VALUE), 1024, 1e-9);
  assert.equal(logsLog2(8), 3);
});

test('KG-02 a place of a frame gives the frame back', () => {
  for (const m of data.maps) {
    const map = mapOf(m);
    let random = 1;
    for (let i = 0; i < 10000; i++) {
      random = (Math.imul(random, 1664525) + 1013904223) >>> 0;
      const frame = i * 700 + random % 700, p = map.place(frame);
      assert.equal(map.frameOf(p.bar, p.microbeats), frame);
    }
  }
});

test('KG-03 scales have the right ratios and a wrong line is named', () => {
  for (const t of data.tunings.equal) {
    const table = TuningTable.equal(t.steps, t.ratio);
    for (const [step, right] of t.values) near(table.ratio(step) / right, 1, 1e-14);
  }
  const { good, bad } = data.tunings, read = TuningTable.parseScala(good.text);
  assert.equal(read.error, '');
  assert.equal(read.table.name, good.name);
  good.ratios.forEach((r, i) => near(read.table.ratio(i) / r, 1, 1e-14));
  const again = TuningTable.parseScala(read.table.toScala()).table;
  for (let i = 0; i < 7; i++) near(again.cents(i), read.table.cents(i), 1e-6);
  for (const b of bad) {
    const { table, error, line } = TuningTable.parseScala(b.text);
    assert.equal(table, null);
    assert.ok(error);
    assert.equal(line, b.line, b.text);
  }
});

test('KG-04 a cursor walks as a pointer does and many steps are one', () => {
  for (const c of data.cursors) {
    const cursor = new DualLoopCursor(), far = new DualLoopCursor();
    cursor.start(loopSpec(...c.spec), c.start);
    far.start(loopSpec(...c.spec), c.start);
    let waiting = 0;
    const catchUp = () => {
      far.advance(c.whole, c.fraction, waiting);
      waiting = 0;
    };
    c.seen.forEach(([at, back], n) => {
      if (n === c.release) {
        catchUp();
        cursor.release();
        far.release();
      }
      assert.deepEqual([cursor.position, cursor.backward ? 1 : 0], [at, back], `${c.name}, step ${n}`);
      if (n % 7 === 0) {
        catchUp();
        assert.deepEqual([far.position, far.fraction, far.backward], [cursor.position, cursor.fraction, cursor.backward]);
      }
      cursor.advance(c.whole, c.fraction, 1);
      waiting++;
    });
  }
});

test('KG-04 the neighbours in a loop, and the voice that goes first', () => {
  const cursor = new DualLoopCursor();
  cursor.start(loopSpec(30, 10, 20), 19);
  assert.deepEqual([-1, 1, 2, -19].map((o) => cursor.neighbour(o)), [18, 10, 11, 0]);
  cursor.start(loopSpec(30, 10, 20, true), 19);
  assert.deepEqual([1, 2].map((o) => cursor.neighbour(o)), [19, 18]);
  const loud = voiceView(true, false, false, 60, 60, 1, 1, 0, 5), soft = { ...loud, level: 9 }, old = { ...soft, age: 50 };
  assert.equal(voiceLifecycleSteal([loud, soft, old]), 2);
  assert.equal(voiceLifecycleSteal([loud, { ...loud, sounds: false }, old]), 1);
  assert.equal(voiceLifecycleSteal([]), -1);
  assert.equal(voiceLifecycleOnNewNote(NewNoteAction.Continue), VoiceFate.Stay);
  assert.equal(voiceLifecycleOnDuplicate(loud, 60, 9, 1, DuplicateCheck.Note, DuplicateAction.Fade), VoiceFate.Fade);
});

test('numbers are written as short as they can be and read back', () => {
  for (const { value } of data.floats) assert.equal(Math.fround(numParse(numShortest32(value))), value);
  assert.deepEqual([0.1, 1e-7, 16777216].map(numShortest32), ['0.1', '0.0000001', '16777216']);
  assert.equal(numHex('12G'), -1);
  assert.equal(numInt('99999999999', 7), 7);
});
