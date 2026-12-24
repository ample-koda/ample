// Every operation of the edit corpus in JavaScript: the same cases as EditTests.cs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { corpusJson } from './tracker-fixtures.mjs';
import { trackerEdit } from '../tracker/edit/facade.mjs';
import { trackerText } from '../tracker/text/facade.mjs';
import { TrackerSeverity } from '../tracker/model/enums.mjs';

const edits = corpusJson('edits.json');
const sounds = (path) => (path in edits.files ? { wav: new Uint8Array(Buffer.from(edits.files[path], 'base64')), sha256: '' } : null);
const said = (issues) => issues.map((i) => `${i.severity} ${i.code} ${i.message}`).join('\n');
const crlf = (text) => text.replaceAll('\n', '\r\n');
const columns = ['note', 'instrument', 'volume', 'effect', 'param'];

function expected(one) {
  let text = edits.texts[one.text];
  for (const [old, made] of one.changes) {
    const parts = text.split(old);
    assert.equal(parts.length, 2, `the corpus says ${old}, which is not once in the text`);
    text = parts.join(made);
  }
  return text;
}

// The WAV file is taken apart here, not by the reader of the core.
function wave(bytes) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), word = (at) => String.fromCharCode(...bytes.subarray(at, at + 4));
  assert.equal(word(0) + word(8), 'RIFFWAVE');
  assert.equal(view.getUint32(4, true), bytes.length - 8);
  const made = { rate: 0, bits: 0, channels: 0, frames: [], loops: [] };
  for (let at = 12; at + 8 <= bytes.length;) {
    const id = word(at), size = view.getUint32(at + 4, true), from = at + 8;
    if (id === 'fmt ') [made.channels, made.rate, made.bits] = [view.getUint16(from + 2, true), view.getUint32(from + 4, true), view.getUint16(from + 14, true)];
    if (id === 'smpl') {
      for (let i = 0; i < view.getUint32(from + 28, true); i++) {
        const loop = from + 36 + i * 24;
        made.loops.push([view.getUint32(loop + 8, true), view.getUint32(loop + 12, true) + 1, view.getUint32(loop + 4, true) === 1]);
      }
    }
    if (id === 'data') for (let i = 0; i < size; i += made.bits / 8) made.frames.push(made.bits === 8 ? bytes[from + i] - 128 : view.getInt16(from + i, true));
    at += 8 + size + size % 2;
  }
  return made;
}

for (const one of edits.cases) {
  test(`KE-01 ${one.command.op}: ${one.name}`, () => {
    const text = edits.texts[one.text], r = trackerEdit.apply(text, one.command, sounds);
    assert.ok(!r.issues.some((i) => i.severity === TrackerSeverity.Error), said(r.issues));
    assert.equal(trackerEdit.patched(text, r.patches), expected(one));
    const codes = r.issues.map((i) => i.code);
    if (one.free) for (const code of one.issues) assert.ok(codes.includes(code), code);
    else assert.deepEqual(codes, one.issues);
    if (one.selection) assert.deepEqual({ ...r.selection, column1: columns[r.selection.column1], column2: columns[r.selection.column2] }, one.selection);
    assert.deepEqual(r.files.map((f) => f.path).sort(), Object.keys(one.files ?? {}).sort());
    for (const f of r.files) assert.deepEqual(wave(f.bytes), one.files[f.path]);
  });

  test(`KE-02 ${one.command.op}: ${one.name}, with the line ends of Windows`, () => {
    const text = crlf(edits.texts[one.text]), r = trackerEdit.apply(text, one.command, sounds);
    assert.equal(trackerEdit.patched(text, r.patches), crlf(expected(one)));
    let end = 0;
    for (const p of r.patches) {
      assert.ok(p.start >= end && (p.length > 0 || p.replacement.length > 0), 'patches are in order, apart from each other, and do something');
      end = p.start + p.length;
    }
  });

  test(`KE-08 ${one.command.op}: ${one.name}, as JSON and back`, () => {
    const json = trackerEdit.commandToJson(one.command), back = trackerEdit.commandFromJson(json);
    assert.equal(trackerEdit.commandToJson(back), json);
    for (const [key, value] of Object.entries(one.command)) {
      if (key === 'find' || key === 'replace') for (const [k, v] of Object.entries(value)) assert.equal(back[key][k], v);
      else assert.deepEqual(back[key], value);
    }
  });
}

edits.refused.forEach((one, n) => test(`KE-03 ${n} ${one.command.op} is refused with ${one.code}`, () => {
  const r = trackerEdit.apply(edits.texts.it, one.command, sounds);
  assert.deepEqual(r.issues.map((i) => [i.code, i.severity]), [[one.code, TrackerSeverity.Error]], said(r.issues));
  assert.ok(r.issues[0].message.length > 0);
  assert.deepEqual([r.patches, r.files, r.selection], [[], [], null]);
}));

test('KE-03 a text with an error where the edit is stays as it is', () => {
  const text = edits.texts.it.replace('fadeout 1024', 'fadeout lots');
  const r = trackerEdit.apply(text, { op: 'instrument-set', instrument: 1, field: 'pan', value: '3' }, sounds);
  assert.deepEqual([r.issues.map((i) => i.code), r.patches], [['AMP7092'], []]);
  assert.ok(trackerEdit.apply(text, { op: 'set', pattern: 0, row: 1, channel: 1, note: 'C-5' }, sounds).patches.length > 0);
});

test('KE-05 volumes are filled in by equal steps', () => {
  const one = edits.cases.find((c) => c.name === 'volumes between'), text = edits.texts.plain;
  const { module } = trackerText.parse(trackerEdit.patched(text, trackerEdit.apply(text, one.command, sounds).patches), sounds);
  assert.deepEqual(module.patterns[0].cells.map((c) => c.volume), [0, 16, 32, 48, 64]);
});

test('KE-06 a note that cannot go up is named', () => {
  const sel = { pattern: 0, row1: 0, channel1: 1, column1: 'note', row2: 7, channel2: 3, column2: 'param' };
  const r = trackerEdit.apply(edits.texts.it.replace('1 G-5 01 v20', '1 B-9 01 v20'), { op: 'transpose', sel, steps: 1 }, sounds);
  assert.deepEqual(r.issues.map((i) => [i.code, i.place.pattern, i.place.row, i.place.channel]), [['AMP7093', 0, 6, 1]]);
  assert.match(r.issues[0].message, /B-9/);
  assert.equal(r.patches.length, 0);
});

edits.bad.forEach((command, n) => test(`KE-08 ${n} what is no command is refused`, () => {
  assert.throws(() => trackerEdit.commandFromJson(JSON.stringify(command)), SyntaxError);
  assert.throws(() => trackerEdit.apply(edits.texts.it, command, sounds), SyntaxError);
}));

test('KE-01 every operation has a case', () => {
  const shown = new Set(edits.cases.map((c) => c.command.op));
  assert.deepEqual(Object.keys(trackerEdit.operations).filter((op) => !shown.has(op)), []);
});

test('sample-replace takes a sample whose file is gone, and its loop stays in the text', () => {
  const folder = new URL('../../../spec-tests/tracker-block/fixtures/', import.meta.url), text = readFileSync(new URL('tiny.ampletracker', folder), 'utf8');
  const samples = (path) => (path.includes('saw') ? null : { wav: new Uint8Array(readFileSync(new URL(path, folder))), sha256: '' });
  const made = trackerEdit.apply(text, { op: 'sample-replace', sample: 2, path: 'samples/pluck.wav' }, samples);
  assert.deepEqual(made.issues, []);
  assert.equal(made.patches[0].replacement, 'sample 2 "saw" file "samples/pluck.wav" rate 44100 volume 64 loop 0..200');
  assert.equal(trackerEdit.apply(text, { op: 'sample-duplicate', sample: 2 }, samples).issues[0].code, 'AMP7092');   // a command that needs its sound is still refused
});
