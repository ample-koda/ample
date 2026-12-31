import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { addBeat, isSolo, muteEdit, rackOf, soloEdit, stepEdit, versionOf, withEdit } from '../lite-rack.mjs';
import { BEAT_BODY, beatTemplate, songTemplate } from '../lite-templates.mjs';

const song = (body, version = 4, more = '') => `composition "T" { ample ${version}  tempo 120  master-seed 1${more} }\n${body}`;
const drums = (lines) => song(`drums beat at 1 for 4 {\n  kit ample-circuit\n${lines}\n}\n`);
const changedCharacters = (a, b) => [...a].filter((c, i) => c !== b[i]).length;

test('the Beat is one rack of four rows with sixteen empty steps', () => {
  const [rack, ...others] = rackOf(beatTemplate('My song'));
  assert.equal(others.length, 0);
  assert.deepEqual(rack.voices.map((v) => v.name), ['kick', 'clap', 'hat', 'snare']);
  assert.equal(rack.width, 16);
  assert.equal(rack.beat, 4);
  assert.equal(rack.why, '');
  assert.ok(rack.voices.every((v) => v.steps === '.'.repeat(16)));
});

test('the Beat is the text both Studios have', () => {
  const body = fs.readFileSync(new URL('../../../src/Ample.Storage/Projects/Templates/beat.body.txt', import.meta.url), 'utf8').replace(/\r\n/g, '\n');
  assert.equal(BEAT_BODY.trim(), body.trim());
});

test('a click changes exactly one character and a second click gives the text back', () => {
  const before = beatTemplate('My song'), edit = stepEdit(rackOf(before)[0], 2, 5), after = withEdit(before, edit);
  assert.equal(edit.text, 'x');
  assert.equal(after.length, before.length);
  assert.equal(changedCharacters(before, after), 1);
  assert.equal(rackOf(after)[0].voices[2].steps, '.....x..........');
  assert.equal(withEdit(after, stepEdit(rackOf(after)[0], 2, 5)), before);
});

test('a brace behind an escaped quote does not end the block', () => {
  const before = drums('  description "a \\" } b"\n  pattern kick:x.......x.......');
  assert.deepEqual(rackOf(before).map((r) => r.voices.map((v) => v.name)), [['kick']]);
});

test('steps of more than one character stay as they are written', () => {
  const before = drums('  pattern kick:x?30%...r3...x7.......@l-2 hat:x.x.x.x.x.x.x.x.');
  const after = withEdit(before, stepEdit(rackOf(before)[0], 0, 1));
  assert.match(after, /kick:x\?30%x\.\.r3/);
  assert.match(after, /@l-2 hat:/);
});

test('a hit in front of a digit does not take the digit as its strength', () => {
  const before = drums('  pattern kick:.5..............');
  const after = withEdit(before, stepEdit(rackOf(before)[0], 0, 0)), row = rackOf(after)[0].voices[0];
  assert.equal(row.steps.slice(0, 3), 'x5.');
});

test('a short grid is written out before one of its repeats changes', () => {
  const before = drums('  pattern hat:x.');
  const after = withEdit(before, stepEdit(rackOf(before)[0], 0, 3));
  assert.match(after, /hat:x\.xxx\.x\.x\.x\.x\.x\./);
});

test('a named pattern becomes a grid', () => {
  const before = drums('  pattern beat-A'), after = withEdit(before, stepEdit(rackOf(before)[0], 0, 1));
  assert.match(after, /pattern kick:xx\.\.\.\.\.\.x/);
});

test('the lines form stays the lines form', () => {
  const before = drums('  pattern {\n    kick  x... .... x... ....\n    hat   x.x. x.x. x.x. x.x.\n  }');
  const rack = rackOf(before)[0];
  assert.equal(rack.block, true);
  const after = withEdit(before, stepEdit(rack, 0, 1));
  assert.match(after, /pattern \{\n/);
  assert.equal(rackOf(after)[0].voices[0].steps, 'xx......x.......');
  assert.equal(rackOf(after)[0].voices[1].steps, 'x.x.x.x.x.x.x.x.');
});

test('mute and solo are written as options', () => {
  const before = beatTemplate('T'), muted = withEdit(before, muteEdit(rackOf(before)[0], 1));
  assert.equal(rackOf(muted)[0].voices[1].mute, true);
  const alone = withEdit(before, soloEdit(rackOf(before)[0], 0));
  assert.equal(isSolo(rackOf(alone)[0], 0), true);
  assert.equal(isSolo(rackOf(withEdit(alone, soloEdit(rackOf(alone)[0], 0)))[0], 0), false);
});

test('a beat with several patterns is a rack per pattern, and a click changes one character of that one', () => {
  const before = drums('  patterns "verse=kick:x...x...x...x... hat:..x...x...x...x. / fill=kick:x.x.x.x.x.x.x.x."\n  song "verse*3 fill"');
  const racks = rackOf(before);
  assert.deepEqual(racks.map((r) => [r.pattern, r.voices.map((v) => v.name)]), [['verse', ['kick', 'hat']], ['fill', ['kick']]]);
  assert.equal(racks[0].order, 'verse 3 times, fill');
  const after = withEdit(before, stepEdit(racks[1], 0, 1));
  assert.equal(after.length, before.length);
  assert.equal(changedCharacters(before, after), 1);
  assert.match(after, /fill=kick:xxx\.x/);
  assert.match(after, /verse=kick:x\.\.\.x/);
  const muted = withEdit(before, muteEdit(racks[0], 1));
  assert.match(muted, /hat:\.\.x\.\.\.x\.\.\.x\.\.\.x\.@m \/ fill=/);
  assert.equal(rackOf(muted).length, 2);
});

test('the plain pattern and the named ones stand beside each other', () => {
  const racks = rackOf(drums('  pattern kick:x...............\n  patterns fill=kick:xxxxxxxxxxxxxxxx'));
  assert.deepEqual(racks.map((r) => r.pattern), ['', 'fill']);
});

test('what the rack cannot change it says, and a comment is no block', () => {
  assert.equal(rackOf(song('# drums beat at 1 for 4 {\n# }\n')).length, 0);
  assert.match(rackOf(drums('  gain -3 dB'))[0].why, /no pattern line/);
});

test('a song without drums gets a beat on a free input of the mixer, or on one more', () => {
  const starter = songTemplate('T'), made = addBeat(starter), after = withEdit(starter, made.edit);
  assert.equal(made.name, 'beat');
  assert.match(after, /inputs 5\n {2}gains "0 0 0 0 0"/);
  assert.match(after, /from beat\.audio -> audio5\n\}/);
  assert.equal(rackOf(after)[0].voices.length, 4);
  const room = song('synth beat at 1 for 2 {\n  wave saw\n}\nmixer m {\n  inputs 4\n  from beat.audio -> audio1\n}\nmaster out {\n  from m.audio -> audio\n}\n');
  const second = withEdit(room, addBeat(room).edit);
  assert.match(second, /drums beat2 at 1 for 2 \{/);
  assert.match(second, /inputs 4\n/);
  assert.match(second, /from beat2\.audio -> audio2\n\}/);
});

test('a song with nothing to connect a beat to keeps its text and says why', () => {
  assert.equal(addBeat(song('')).edit, null);
  assert.match(addBeat(song('master out {\n}\n')).why, /no mixer/);
  assert.equal(versionOf(song('', 3)), 3);
  assert.equal(versionOf('composition "x" { tempo 90 }'), 1);
  assert.equal(addBeat(song('', 1)).edit, null);
});
