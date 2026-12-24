// Patterns and sounds of one module for another, the settings of the editor, the keys on a phone, and which files Remix and the Studio know as trackers.
// The corpus spec-tests/tracker-ui/take.json is shared with TrackerTakeTests.cs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { signsOf } from '../../app/tracker/pads.js';
import { normalSettings } from '../../app/tracker/settings.js';
import { cleanPath, isModule, isText, isTracker } from '../../remix/lite-paths.mjs';
import { trackerEdit } from '../tracker/index.mjs';
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { SampleEncoding, trackerSample } from '../tracker/model/sample.mjs';
import { cellCodec } from '../tracker/text/facade.mjs';
import { cellAt } from '../tracker-host/cells.mjs';
import { gridState } from '../tracker-host/grid-model.mjs';
import { safeStem } from '../tracker-host/paths.mjs';
import { envelopeText, keyRanges, planTake, readNumbers, wavOf } from '../tracker-host/take.mjs';
import { fixtureSample, loadSong, moduleOfText, songText } from './tracker-songs.mjs';

const word = (bytes, at) => new DataView(bytes.buffer, bytes.byteOffset).getInt16(at, true);

test('I-13 a sample goes out as 16 bits, and one of 8 bits at its full level', () => {
  const sixteen = wavOf({ ...trackerSample(), encoding: SampleEncoding.Pcm16, data: new Int16Array([0, 32767, -32768, 5]), frames: 2, channels: 2, c5Rate: 22_050 });
  assert.equal(sixteen.length, 44 + 8);
  assert.deepEqual([44, 46, 48, 50].map((at) => word(sixteen, at)), [0, 32767, -32768, 5]);
  assert.equal(new DataView(sixteen.buffer).getUint32(24, true), 22_050);
  const eight = wavOf({ ...trackerSample(), encoding: SampleEncoding.Pcm8, data: new Int8Array([0, 127, -128]), frames: 3, channels: 1, c5Rate: 8363 });
  assert.deepEqual([44, 46, 48].map((at) => word(eight, at)), [0, 127 * 256, -32768]);
});

test('I-13 keys that play one sample at one distance are one range', () => {
  const map = Array.from({ length: 120 }, (_, i) => ({ note: i + 1, sample: i < 60 ? 1 : 2 }));
  assert.deepEqual(keyRanges(map), [{ from: 1, to: 60, sample: 1, shift: 0 }, { from: 61, to: 120, sample: 2, shift: 0 }]);
  map[10] = { note: 0, sample: 0 };
  map[70] = { note: 73, sample: 2 };
  assert.deepEqual(keyRanges(map).map((r) => [r.from, r.to, r.shift]), [[1, 10, 0], [12, 60, 0], [61, 70, 0], [71, 71, 2], [72, 120, 0]]);
  assert.deepEqual(keyRanges(null), []);
});

test('I-13 an envelope is written as the text has it', () => {
  const points = [{ tick: 0, value: 64 }, { tick: 20, value: 0 }];
  assert.equal(envelopeText({ on: true, carry: false, loop: null, sustain: { start: 1, end: 1 }, releaseNode: null, points }), 'on sustain 1..1 { 0:64 20:0 }');
  assert.equal(envelopeText({ on: false, carry: true, loop: { start: 0, end: 1 }, sustain: null, releaseNode: 1, points }), 'carry loop 0..1 release 1 { 0:64 20:0 }');
});

test('I-13 a pattern of another module comes in with what it plays, under new numbers', async () => {
  const { module: into } = loadSong('two'), { module: from } = loadSong('nna'), taken = [];
  const plan = await planTake(into, from, [0], [], 'trackers/two', async (wanted) => { taken.push(wanted); return wanted; }, (path) => path.replace('trackers/two/', ''));
  assert.deepEqual(plan.files.map((f) => f.path), taken);
  assert.ok(taken.length >= 1);
  assert.equal(plan.commands.at(-1).op, 'paste');
  // what the plan says is done by the editor of the core
  const samples = new Map(plan.files.map((f) => [f.path.replace('trackers/two/', ''), f.bytes]));
  const sounds = (path) => (samples.has(path) ? { wav: samples.get(path), sha256: '' } : fixtureSample(path));
  const done = plan.commands.reduce((text, command) => {
    const made = trackerEdit.apply(text, command, sounds);
    assert.deepEqual(made.issues.filter((i) => i.severity === 2), [], JSON.stringify(command));
    return trackerEdit.patched(text, made.patches);
  }, songText('two'));
  const { module } = moduleOfText(done, sounds);
  assert.equal(module.patterns.length, into.patterns.length + 1);
  const cell = cellAt(module, into.patterns.length, 0, 1);
  assert.equal(cell.note, cellAt(from, 0, 0, 1).note);
  assert.equal(cell.instrument, module.instruments.length);   // nna has one instrument, so it is the last one
  assert.equal(module.instruments.at(-1).name, 'Lead');
  assert.deepEqual(cellAt(module, 0, 0, 1), cellAt(into, 0, 0, 1));
});

const shared = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker-ui/take.json', import.meta.url), 'utf8'));
for (const one of shared.cases) {
  test(`I-13 ${one.name}`, async () => {
    const text = (name) => `${shared.texts[name].join('\n')}\n`, { module: into } = moduleOfText(text(one.into)), { module: from } = moduleOfText(text(one.from));
    const plan = await planTake(into, from, one.patterns, one.instruments, 'new', async (path) => path, (path) => path.replace('new/', ''));
    let block = null;
    assert.deepEqual(plan.commands.map((command) => {
      if (command.op !== 'paste') return command;
      const { block: cells, ...rest } = command;
      block = cellCodec.readBlock(cells, TrackerFormat.It);
      return rest;
    }), one.commands);
    for (const [row, channel, wanted] of one.cells) {
      const { issue, cell } = cellCodec.readCell(wanted, TrackerFormat.It);
      assert.equal(issue, null);
      // sample-compare-ok: one cell
      assert.deepEqual(block.cells[row * block.channels + channel - 1], cell);
    }
    assert.deepEqual(plan.files.map((f) => [f.path, f.bytes.length]), one.files);
    assert.deepEqual(plan.notes, one.notes);
  });
}

test('I-13 a file name is made of any text', () => {
  for (const [text, name] of shared.names) assert.equal(safeStem(text), name);
});

test('U-15 the settings of the corpus', () => {
  for (const { given, kept } of shared.settings) {
    const { keys, ...rest } = given, now = normalSettings({ ...rest, ownKeys: keys });
    assert.deepEqual({ scheme: now.scheme, chordChannels: now.chordChannels, fontSize: now.fontSize, keys: now.ownKeys }, kept);
  }
});

test('I-13 numbers as a person writes them', () => {
  assert.deepEqual(readNumbers('0+2..4', 0, 9), [0, 2, 3, 4]);
  assert.deepEqual(readNumbers('4, 1+1', 0, 9), [1, 4]);
  assert.deepEqual(readNumbers('', 0, 9), []);
  for (const wrong of ['x', '3..1', '10', '-1', '1..', '99999999999']) assert.equal(readNumbers(wrong, 0, 9), null, wrong);
});

test('U-15 settings that make no sense become the usual ones', () => {
  const usual = normalSettings(null);
  assert.deepEqual([usual.scheme, usual.hear, usual.fontSize, usual.chordChannels], ['ample', true, 13, 4]);
  for (const odd of ['text', 7, [], { scheme: 'other', fontSize: 'x', chordChannels: null, ownKeys: 'y' }]) assert.deepEqual(normalSettings(odd), usual);
  const kept = normalSettings({ scheme: 'it', fontSize: 100, chordChannels: 0, hear: false, ownKeys: { 'no-such': 'Ctrl+K', stop: 'Ctrl+W F9' } });
  assert.deepEqual([kept.scheme, kept.fontSize, kept.chordChannels, kept.hear, kept.ownKeys], ['it', 24, 1, false, { stop: 'F9' }]);
});

test('W-UI-58 the keys of a phone are the signs that the column takes', () => {
  const { module } = loadSong('two'), at = (column) => signsOf(gridState({ column }), module).join('');
  assert.ok(at(1).startsWith('0123456789'));   // the instrument
  assert.ok(!at(1).includes('Z'));
  assert.ok(at(3).includes('A') && at(3).includes('Z'));   // an effect of IT is a letter
  assert.equal(at(4), '0123456789ABCDEF');   // its value is hexadecimal
});

test('X-08 what Remix knows as a tracker', () => {
  for (const name of ['a.mod', 'b.S3M', 'c.xm', 'd.it', 'trackers/e.mptm', 'f.nst', 'g.m15', 'h.stk', 'i.WOW']) {
    assert.deepEqual([isModule(name), isTracker(name), isText(name)], [true, true, false], name);
  }
  assert.deepEqual([isModule('a.ampletracker'), isTracker('a.ampletracker'), isText('a.ampletracker')], [false, true, true]);
  assert.equal(isTracker('a.amplet'), false);
  assert.equal(cleanPath('trackers/old module.it'), 'trackers/old module.it');
});
