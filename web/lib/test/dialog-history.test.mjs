import test from 'node:test';
import assert from 'node:assert/strict';
import { backAction, createDialogHistory } from '../dialog-history.mjs';

// a history that only counts, and a clock that runs the waiting work when asked
const rig = () => {
  const log = [], waiting = [];
  const h = createDialogHistory({ push: () => log.push('push'), go: (n) => log.push(n) }, (run) => waiting.push(run));
  return { h, log, tick: () => waiting.splice(0).forEach((run) => run()) };
};

test('a layer gets one history entry, closing it by hand gives it back', () => {
  const { h, log, tick } = rig();
  h.opened('a'); h.opened('a'); tick();
  h.closed('a'); tick();
  assert.deepEqual(log, ['push', -1]);
  assert.equal(h.popstate(), null);  // that popstate is ours
  assert.equal(h.depth, 0);
});

// a phone that is busy drawing what opened runs no timer in time: a Back press then left the app
test('the entry of a layer that opens is there at once, not a timer later', () => {
  const { h, log } = rig();
  h.opened('a'); h.opened('b');
  assert.deepEqual(log, ['push', 'push']);
});

test('a real Back press closes the top layer and the later close does not go back again', () => {
  const { h, log, tick } = rig();
  h.opened('a'); h.opened('b'); tick();
  assert.equal(h.popstate(), 'b');
  h.closed('b'); tick();
  assert.equal(h.popstate(), 'a');
  assert.equal(h.popstate(), null);
  assert.deepEqual(log, ['push', 'push']);
});

test('one layer that takes the place of another leaves the history alone, two that close together go back at once', () => {
  const { h, log, tick } = rig();
  h.opened('menu'); tick();
  h.closed('menu'); h.opened('window'); tick();
  assert.deepEqual(log, ['push']);
  h.opened('panel'); tick();
  h.closed('panel'); h.closed('window'); tick();
  assert.deepEqual(log, ['push', 'push', -2]);
});

test('backAction cancels like Escape, a refused cancel keeps the dialog open', () => {
  const make = (refuse) => {
    const d = new EventTarget();
    d.open = true;
    d.close = () => { d.open = false; };
    d.addEventListener('cancel', (e) => { if (refuse) e.preventDefault(); });
    return d;
  };
  const free = make(false), stuck = make(true);
  assert.equal(backAction(free), true);
  assert.equal(backAction(stuck), false);
  assert.equal(stuck.open, true);
});
