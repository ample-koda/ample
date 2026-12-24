import test from 'node:test';
import assert from 'node:assert/strict';
import { asText, createMidiLog, rowOf } from '../midi-log.mjs';

const row = (id, ...bytes) => rowOf(id, id / 10, 'Mini', bytes, false, 2);
test('a message in words, with its bytes', () => {
  assert.deepEqual(row(0, 0x90, 60, 100), { id: 0, at: 0, out: false, device: 'Mini', channel: 1, kind: 'on', type: 'Note on', data: 'C4  velocity 100', bytes: '90 3C 64' });
  assert.equal(row(0, 0xe0, 0, 72).data, '+13 % (+0.25 st)');   // 9216 is 1024 of 8191 above the middle
  assert.equal(row(0, 0xe0, 0, 0).data, '-100 % (-2.00 st)'); assert.equal(row(0, 0xe0, 0, 64).data, 'middle');
  assert.equal(row(0, 0xf0, 1, 2, 0xf7).data, '4 bytes'); assert.equal(row(0, 0xf2, 16, 0).data, 'beat 5'); assert.equal(row(0, 0xb1, 7, 1).channel, 2);
});
test('the oldest go first, the clock is left out unless it is asked for, and the filter counts what it hides', () => {
  const log = createMidiLog(5);
  for (let i = 0; i < 8; i++) log.add(i % 2 ? row(i, 0xf8) : row(i, 0x90, i, 1));
  assert.deepEqual(log.shown().rows.map((r) => r.id), [4, 6]); assert.equal(log.shown().hidden, 3);
  assert.deepEqual(log.shown({ clock: true }).rows.map((r) => r.id), [3, 4, 5, 6, 7]);
  assert.deepEqual(log.shown({ clock: true }, 5).rows.map((r) => r.id), [3, 4]);   // the table stands still
  assert.deepEqual(log.shown({ clock: true }, 8, 2).rows.map((r) => r.id), [6, 7]);
  assert.deepEqual(log.shown({ find: 'f#-1' }).rows.map((r) => r.id), [6]);
});
test('a picture for a display is left out as the clock is, and only its start is kept', () => {
  const picture = [0xf0, 0, 0x20, 0x29, 2, 0x13, 9, 0x20, ...new Array(1216).fill(1), 0xf7], log = createMidiLog();
  log.add(rowOf(0, 0, 'Mini', picture, true));
  assert.equal(log.shown().rows.length, 0);
  const [one] = log.shown({ clock: true }).rows;
  assert.deepEqual([one.type, one.data, one.bytes.length], ['Display', '1225 bytes', 64 * 3 - 1 + 2]);
});
test('as text a cell is one cell', () => { assert.equal(asText([{ ...row(0, 0x90, 60, 100), device: 'a\tb' }]).split('\n')[1].split('\t').length, 7); });
