import assert from 'node:assert/strict';
import test from 'node:test';
import { outputDevice, outputIsGone } from '../output-device.mjs';

const named = (...ids) => ids.map((deviceId) => ({ kind: 'audiooutput', deviceId, label: deviceId }));
const soon = () => new Promise((resolve) => setImmediate(resolve));

// a context whose moves end when the test says so
function context(slow = false) {
  const waiting = [];
  return {
    sink: '', waiting, refuses: new Set(),
    setSinkId(id) {
      return new Promise((resolve, reject) => {
        const end = () => { if (this.refuses.has(id)) reject(new Error(`no ${id}`)); else { this.sink = id; resolve(); } };
        if (slow) waiting.push(end); else end();
      });
    },
  };
}

function page(contexts, kept = '') {
  const store = { id: kept };
  return { store, output: outputDevice({ contexts: () => contexts, read: () => store.id, write: (id) => { store.id = id; } }) };
}

async function settle(...contexts) {
  for (let i = 0; i < 10; i++) { contexts.forEach((c) => c.waiting.splice(0).forEach((end) => end())); await soon(); }
}

test('a list that comes late does not undo a newer choice', async () => {
  const one = context(), { store, output } = page([one], 'usb');
  let give;
  const checked = output.check(() => new Promise((resolve) => { give = resolve; }));
  await output.choose('hdmi');
  give(named('default', 'hdmi'));   // usb is gone, but nobody plays on it any more
  assert.equal(await checked, false);
  assert.deepEqual([output.id, store.id, one.sink], ['hdmi', 'hdmi', 'hdmi']);
});

test('a choice made while the page falls back is the one that stays', async () => {
  const one = context(true), { store, output } = page([one], 'usb');
  const checked = output.check(async () => named('default', 'hdmi'));
  await soon();
  assert.equal(one.waiting.length, 1);
  const chosen = output.choose('hdmi');
  await settle(one);
  assert.equal(await checked, true);
  assert.equal(await chosen, true);
  assert.deepEqual([output.id, store.id, one.sink], ['hdmi', 'hdmi', 'hdmi']);
});

test('of three choices at once the last one is heard everywhere, and the one between is left out', async () => {
  const one = context(true), two = context(true), { output } = page([one, two]);
  const all = Promise.all(['a', 'b', 'c'].map((id) => output.choose(id)));
  await settle(one, two);
  assert.deepEqual(await all, [false, false, true]);
  assert.deepEqual([output.id, one.sink, two.sink], ['c', 'c', 'c']);
});

test('a refusal is thrown, and every context plays where it did', async () => {
  const one = context(), two = context(), { store, output } = page([one, two]);
  await output.choose('usb');
  two.refuses.add('hdmi');
  await assert.rejects(output.choose('hdmi'), /no hdmi/);
  assert.deepEqual([output.id, store.id, one.sink, two.sink], ['usb', 'usb', 'usb', 'usb']);
  assert.equal(await output.choose(''), true);   // a refusal does not stop the next choice
});

test('a context that opens during a choice plays on the chosen device', async () => {
  const contexts = [context(true)], { output } = page(contexts);
  const chosen = output.choose('usb');
  await soon();
  const late = context(true);
  contexts.push(late);
  await settle(...contexts);
  await chosen;
  assert.equal(late.sink, 'usb');
});

test('a list without names says nothing of a device', async () => {
  const { output } = page([], 'usb');
  assert.equal(await output.check(async () => []), false);
  assert.equal(await output.check(async () => [{ kind: 'audiooutput', deviceId: '', label: '' }, { kind: 'audioinput', deviceId: 'mic', label: 'x' }]), false);
  assert.equal(output.id, 'usb');
  assert.equal(outputIsGone(named('default'), 'usb'), true);
});

test('a device that was pulled out is told once', async () => {
  const one = context(), { store, output } = page([one], 'usb');
  const heard = [];
  output.onChange((id) => heard.push(id));
  const gone = async () => named('default');
  assert.deepEqual(await Promise.all([output.check(gone), output.check(gone)]), [true, false]);
  assert.equal(await output.check(gone), false);
  assert.deepEqual([heard, store.id, one.sink], [[''], '', '']);
});

test('a list that cannot be read and a refused way back throw nothing', async () => {
  const one = context(), { output } = page([one], 'usb');
  assert.equal(await output.check(async () => { throw new Error('not allowed'); }), false);
  one.refuses.add('');
  assert.equal(await output.check(async () => named('default')), false);
  assert.equal(output.id, 'usb');
});

test('a kept device that the browser refuses shows the output that is heard, and is kept', async () => {
  const one = context(), { store, output } = page([one], 'usb');
  one.refuses.add('usb');
  await output.open(one);
  assert.deepEqual([output.id, store.id, one.sink], ['', 'usb', '']);
});
