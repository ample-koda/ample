import test from 'node:test';
import assert from 'node:assert/strict';

// api.js reads the page when it loads; the queue needs none of it.
globalThis.location ??= { hash: '', pathname: '/', search: '', origin: 'http://localhost', href: 'http://localhost/' };
globalThis.sessionStorage ??= { getItem: () => null, setItem() {}, removeItem() {} };
globalThis.localStorage ??= globalThis.sessionStorage;
globalThis.history ??= { replaceState() {} };
globalThis.document ??= { querySelector: () => null, addEventListener() {} };
globalThis.window ??= globalThis;
const { createQueue } = await import('../../app/text-edits.js');

test('an edit starts from what the edit before it gave, however long that one takes', async () => {
  const queue = createQueue();
  let text = '', letGo;
  const held = new Promise((done) => { letGo = done; });
  const first = queue.run(async () => { const from = text; await held; text = `${from}a`; });
  const second = queue.run(async () => { text = `${text}b`; });
  assert.equal(queue.busy(), true);
  letGo();
  await Promise.all([first, second]);
  assert.equal(text, 'ab');
  assert.equal(queue.busy(), false);
});

test('an edit that fails tells its own asker and does not stop the next one', async () => {
  const queue = createQueue();
  const failed = queue.run(() => { throw new Error('refused'); });
  const next = queue.run(() => 'made');
  await assert.rejects(failed, /refused/);
  assert.equal(await next, 'made');
});

test('idle waits for what was asked while it waited', async () => {
  const queue = createQueue();
  const made = [];
  queue.run(async () => { made.push(1); queue.run(async () => { made.push(2); }); });
  await queue.idle();
  assert.deepEqual(made, [1, 2]);
});
