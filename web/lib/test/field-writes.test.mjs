import test from 'node:test';
import assert from 'node:assert/strict';
import { fieldWrites } from '../field-writes.mjs';

const later = () => new Promise((done) => setTimeout(done, 5));

// two fields of one text; a write reads the text when it runs and takes a while, as an edit of the song does
function rig() {
  const text = { level: 0, swing: 0 }, boxes = { level: '0', swing: '0' };
  const writes = fieldWrites(() => { for (const key of Object.keys(boxes)) if (writes.free(key)) boxes[key] = String(text[key]); });
  const type = (key, value) => { writes.typing(key); boxes[key] = value; };
  const enter = (key) => { const value = Number(boxes[key]); return writes.write(key, async () => { const was = { ...text }; await later(); Object.assign(text, was, { [key]: value }); }); };
  return { text, boxes, writes, type, enter };
}

test('what is typed in a field while another one is being written stays, and is written too', async () => {
  const { text, boxes, type, enter } = rig();
  type('level', '-6');
  const first = enter('level');
  type('swing', '20');
  await first;
  assert.deepEqual(boxes, { level: '-6', swing: '20' });
  await enter('swing');
  assert.deepEqual(text, { level: -6, swing: 20 });
});

test('two writes at once both count: the second starts from the text of the first', async () => {
  const { text, type, enter } = rig();
  type('level', '-6'); const first = enter('level');
  type('swing', '20'); const second = enter('swing');
  await Promise.all([first, second]);
  assert.deepEqual(text, { level: -6, swing: 20 });
});

test('a value typed in the same field during its write is kept, and a field that was left is drawn again', async () => {
  const { boxes, writes, type, enter } = rig();
  type('level', '-6'); const first = enter('level');
  type('level', '-9');
  await first;
  assert.equal(boxes.level, '-9');
  writes.leave('level');
  assert.equal(writes.free('level'), true);
});

test('a write that fails gives the field back and the next one runs', async () => {
  const { boxes, writes, text, type, enter } = rig();
  type('level', '-6');
  await assert.rejects(writes.write('level', async () => { throw new Error('no'); }), /no/);
  assert.equal(boxes.level, '0');
  type('swing', '20'); await enter('swing');
  assert.equal(text.swing, 20);
});
