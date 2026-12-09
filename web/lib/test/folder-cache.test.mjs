import test from 'node:test';
import assert from 'node:assert/strict';
import { makeFolderCache, dataBytes } from '../folder-cache.mjs';

const folder = (samples, right) => ({ files: [{ name: 'a', samples: new Int16Array(samples), ...(right ? { right: new Int16Array(right) } : {}) }] });

test('bytes of decoded data count left and right', () => {
  assert.equal(dataBytes(folder(10, 5)), 30);
  assert.equal(dataBytes(undefined), 0);
});

test('the byte budget evicts the oldest folder, not only the folder count', async () => {
  const cache = makeFolderCache(100, 6);
  await cache.get('a', async () => folder(30));   // 60 bytes
  await cache.get('b', async () => folder(30));   // 120 > 100: a goes
  assert.equal(cache.size, 1);
  assert.equal(cache.bytes, 60);
  let made = 0;
  await cache.get('b', async () => { made++; return folder(1); });
  assert.equal(made, 0);
});

test('a folder larger than the budget is still kept (the newest)', async () => {
  const cache = makeFolderCache(10, 6);
  const data = await cache.get('big', async () => folder(1000));
  assert.equal(data.files.length, 1);
  assert.equal(cache.size, 1);
});

test('the number of folders stays limited', async () => {
  const cache = makeFolderCache(1 << 30, 3);
  for (const k of 'abcd') await cache.get(k, async () => folder(1));
  assert.equal(cache.size, 3);
});

test('the least recently used folder goes first', async () => {
  const cache = makeFolderCache(1 << 30, 2);
  await cache.get('a', async () => folder(1));
  await cache.get('b', async () => folder(1));
  await cache.get('a', async () => assert.fail('a is kept'));
  await cache.get('c', async () => folder(1));   // b goes
  let made = 0;
  await cache.get('b', async () => { made++; return folder(1); });
  assert.equal(made, 1);
});

test('concurrent loads of one key decode once', async () => {
  const cache = makeFolderCache(1 << 30, 6);
  let made = 0;
  const slow = async () => { made++; await new Promise((r) => setTimeout(r, 10)); return folder(4); };
  const [x, y] = await Promise.all([cache.get('k', slow), cache.get('k', slow)]);
  assert.equal(made, 1);
  assert.equal(x, y);
});

test('a failed load is not kept and can be tried again', async () => {
  const cache = makeFolderCache(1 << 30, 6);
  await assert.rejects(cache.get('k', async () => { throw new Error('x'); }));
  assert.equal((await cache.get('k', async () => folder(1))).files.length, 1);
});
