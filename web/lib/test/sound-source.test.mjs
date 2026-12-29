// setSound: one object URL per element, freed when the next sound comes, also when sounds are changed faster than they can be read.
import assert from 'node:assert/strict';
import test from 'node:test';

globalThis.location ??= { href: 'http://127.0.0.1:4000/', pathname: '/', search: '', hash: '' };
globalThis.document ??= { dispatchEvent() {}, cookie: '' };
const { setSound, clearSound, nameOf, readSound, soundSeconds } = await import('../../app/sound-source.js');

class Element extends EventTarget { src = ''; removeAttribute(name) { if (name === 'src') this.src = ''; } }

/** Runs with a fetch whose answers wait until they are let through, and with counted object URLs. */
async function withServer(run) {
  const kept = { fetch: globalThis.fetch, make: URL.createObjectURL, free: URL.revokeObjectURL }, live = new Set(), asked = [];
  let count = 0;
  globalThis.fetch = (address, options) => new Promise((resolve, reject) => {
    options.signal?.addEventListener('abort', () => reject(new DOMException('stopped', 'AbortError')));
    asked.push({ address, options, answer: (status = 200) => resolve({ ok: status < 400, status, blob: async () => ({}) }) });
  });
  URL.createObjectURL = () => { const url = `blob:${++count}`; live.add(url); return url; };
  URL.revokeObjectURL = (url) => { assert.ok(live.delete(url), `${url} was freed twice`); };
  try { await run({ live, asked }); } finally { globalThis.fetch = kept.fetch; URL.createObjectURL = kept.make; URL.revokeObjectURL = kept.free; }
}

test('the token goes in a header, never in the address', () => withServer(async ({ asked }) => {
  const done = setSound(new Element(), '/api/data/1');
  assert.equal(asked[0].address, '/api/data/1');
  assert.ok('X-Ample-Token' in asked[0].options.headers);
  asked[0].answer(); assert.equal(await done, true);
}));

test('ten sounds in a row leave one object URL, and only the last one plays', () => withServer(async ({ live, asked }) => {
  const audio = new Element(), all = Array.from({ length: 10 }, (_, i) => setSound(audio, `/api/data/${i}`));
  asked.reverse().forEach((one) => one.answer());
  assert.deepEqual(await Promise.all(all), [...Array(9).fill(false), true]);   // sample-compare-ok: which of the calls won, not samples
  assert.equal(live.size, 1); assert.ok(live.has(audio.src));
  const next = setSound(audio, '/api/data/next');
  assert.equal(live.size, 0, 'the old one is freed at once');
  asked.at(-1).answer(); await next;
  clearSound(audio); clearSound(audio);
  assert.equal(live.size, 0); assert.equal(audio.src, '');
}));

test('a sound that is refused gives the element its error event and leaves nothing behind', () => withServer(async ({ live, asked }) => {
  const audio = new Element(); let errors = 0;
  audio.addEventListener('error', () => errors++);
  const done = setSound(audio, '/api/data/1'); asked[0].answer(401);
  await assert.rejects(done, /401/);
  assert.equal(errors, 1); assert.equal(live.size, 0);
}));

test('the name of a download is the one of the server, without a folder', () => {
  assert.equal(nameOf("attachment; filename=song.zip; filename*=UTF-8''Mijn%20lied.zip"), 'Mijn lied.zip');
  assert.equal(nameOf('attachment; filename="..\\\\x/song.zip"'), 'song.zip');
  assert.equal(nameOf(null), '');
});

test('the token goes to the API of this server only', () => withServer(async ({ asked }) => {
  const away = ['https://ander.test/x', 'https://ander.test/api/x', '//ander.test/api/x', '/\\ander.test/api/x', 'http://127.0.0.1:4001/api/x', '/login', '/api/../login', 'data:audio/wav,x'];
  for (const address of away) await assert.rejects(readSound(address), /not one of this server/, address);
  assert.equal(asked.length, 0, 'nothing was asked');
  readSound('/api/data/1');
  await Promise.resolve();
  assert.equal(asked[0].address, '/api/data/1');
  assert.equal(asked[0].options.redirect, 'error');
}));

test('the length of a WAV file comes from its head, three at a time, and a large file of another kind has none', async () => {
  const kept = globalThis.fetch, head = new DataView(new ArrayBuffer(65536)), text = (at, word) => [...word].forEach((c, i) => head.setUint8(at + i, c.charCodeAt(0)));
  text(0, 'RIFF'); text(8, 'WAVE'); text(12, 'fmt '); head.setUint32(16, 16, true); head.setUint32(24, 44100, true); head.setUint16(32, 4, true);
  text(36, 'data'); head.setUint32(40, 600 * 176400, true);
  let now = 0, most = 0, count = 0;
  globalThis.fetch = async (address, options) => {
    count++; most = Math.max(most, ++now);
    await new Promise((resolve) => setTimeout(resolve, 5));
    now--;
    assert.equal(options.headers.Range, 'bytes=0-65535');
    const bytes = address.includes('mp3') ? new ArrayBuffer(65536) : head.buffer;
    return { ok: true, status: 206, headers: new Headers({ 'Content-Range': `bytes 0-65535/${600 * 176400 + 44}` }), arrayBuffer: async () => bytes };
  };
  try {
    const all = await Promise.all(Array.from({ length: 10 }, (_, i) => soundSeconds(`/api/project/audio?path=${i}.wav`)));
    assert.deepEqual(all, Array(10).fill(600));
    assert.equal(most, 3);
    assert.equal(await soundSeconds('/api/project/audio?path=big.mp3'), null);
    count = 0;
    assert.equal(await soundSeconds('/api/project/audio?path=gone.wav', () => false), null);
    assert.equal(count, 0, 'a list that is gone reads nothing');
  } finally { globalThis.fetch = kept; }
});
