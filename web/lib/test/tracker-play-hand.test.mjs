// The transport of the tracker editor hands its module to the sound worker before it plays (W-UI-61): a Play that comes while the module is on its way waits for it.
// host.state is held back by the test, so the order is the test's and not that of a busy machine.
import test from 'node:test';
import assert from 'node:assert/strict';

const told = [];
class FakeElement {
  constructor() { this.style = { setProperty() {} }; this.classList = { add() {} }; this.attributes = new Map(); }
  append() {}
  setAttribute(name, value) { this.attributes.set(name, value); }
  getAttribute(name) { return this.attributes.get(name) ?? null; }
  removeAttribute(name) { this.attributes.delete(name); }
  addEventListener() {}
}
class FakePort { postMessage() {} }
Object.assign(globalThis, {
  document: { createElement: () => new FakeElement(), activeElement: null },
  localStorage: { getItem: () => null, setItem() {} },
  Worker: class { constructor(url) { this.sound = String(url).endsWith('sound-worker.js'); } postMessage(message) { if (this.sound) told.push(message); } terminate() {} },
  AudioWorkletNode: class { constructor() { this.port = new FakePort(); } connect() {} disconnect() {} },
  MessageChannel: class { constructor() { this.port1 = new FakePort(); this.port2 = new FakePort(); } },
  requestAnimationFrame: () => 1,
  cancelAnimationFrame() {},
});
const { TrackerTransport } = await import('../../app/tracker/view-play.js');

const music = () => ({ patterns: [], samples: [], instruments: [], channels: [], flags: 0, sequences: [{}] });
const loadOf = (module) => ({ module, missing: [] });

// a view with a module, and a host that answers for its state only when the test says so
function held() {
  const asked = [], said = [];
  const document = { module: music(), host: 'h' };
  document.load = loadOf(document.module);
  const controller = { document, module: document.module, idle: Promise.resolve(), editable: true, set() {},
    grid: { sequence: 0, pattern: 0, order: 0, row: 0, octave: 4, editStep: 1, instrument: 1 } };
  const host = { state: (loaded) => new Promise((give, fail) => asked.push({ give: () => give({ block: null, loaded, clock: {} }), fail })) };
  const view = { controller, host, page: {}, heads: { tellMutes() {}, levels() {} }, say: (text) => said.push(text), showPlaying() {}, settings() {}, lineOfCursor() {} };
  const transport = new TrackerTransport(view, async () => ({ sampleRate: 48000, destination: {}, audioWorklet: { addModule: async () => {} } }));
  told.length = 0;
  return { transport, controller, asked, said };
}

const until = async (what) => { for (let i = 0; i < 1000 && !what(); i++) await new Promise((r) => setImmediate(r)); assert.ok(what(), 'it never came'); };
const settle = async () => { for (let i = 0; i < 20; i++) await new Promise((r) => setImmediate(r)); };
const orders = () => told.map((m) => m.do).filter(Boolean);

test('W-UI-61: a second Play while the module is on its way waits for it, and both play after the module', async () => {
  const { transport, asked } = held();
  const first = transport.play('song');
  await until(() => asked.length === 1);
  const second = transport.play('pattern');
  await settle();
  assert.deepEqual(orders(), []);   // nothing may play before the worker has the module
  asked[0].give();
  assert.deepEqual(await Promise.all([first, second]), [true, true]);
  assert.deepEqual(orders(), ['state', 'play', 'play']);
  assert.equal(asked.length, 1);
  transport.close();
});

test('W-UI-61: Play after the text changed, with the change still on its way', async () => {
  const { transport, controller, asked } = held();
  const first = transport.play('song');
  await until(() => asked.length === 1);
  asked[0].give();
  await first;
  told.length = 0;
  controller.document = { ...controller.document, module: music() };
  controller.document.load = loadOf(controller.document.module);
  controller.module = controller.document.module;
  transport.changed();
  const play = transport.play('song');
  await settle();
  assert.deepEqual(orders(), []);
  asked[1].give();
  assert.equal(await play, true);
  assert.deepEqual(orders(), ['state', 'play']);
  transport.close();
});

test('a Play that is overtaken by a newer text plays that text', async () => {
  const { transport, controller, asked } = held();
  const play = transport.play('song');
  await until(() => asked.length === 1);
  controller.document = { ...controller.document, module: music() };
  controller.document.load = loadOf(controller.document.module);
  controller.module = controller.document.module;
  transport.changed();
  await until(() => asked.length === 2);
  asked[0].give();
  await settle();
  assert.deepEqual(orders(), []);
  asked[1].give();
  assert.equal(await play, true);
  assert.deepEqual(orders(), ['state', 'play']);
  transport.close();
});

test('a module that could not be sent is said and tried again at the next Play', async () => {
  const { transport, asked, said } = held();
  const first = transport.play('song');
  await until(() => asked.length === 1);
  asked[0].fail(new Error('no answer'));
  assert.equal(await first, false);
  assert.deepEqual(said, ['no answer']);
  const second = transport.play('song');
  await until(() => asked.length === 2);
  asked[1].give();
  assert.equal(await second, true);
  assert.deepEqual(orders(), ['state', 'play']);
  transport.close();
});
