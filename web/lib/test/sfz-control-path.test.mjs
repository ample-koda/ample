import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { sfzZones, sfzDrumKit, loadAsked, MissingFile } from '../sfz-twin.mjs';
import { EXACT } from '../sample-math.mjs';

// The default_path of a <control> (spec-tests/sfz-paths/control.json): the C# test SfzControlPathTests reads the same table.
const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/sfz-paths/control.json', import.meta.url), 'utf8'));
const MAP = 'prog/kit.sfz';

// a wav of one channel whose two samples are its number in the list
const wav = (value) => {
  const bytes = new Uint8Array(48), view = new DataView(bytes.buffer), put = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 40, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, 44100, true); view.setUint32(28, 88200, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, 4, true);
  view.setInt16(44, value, true); view.setInt16(46, value, true);
  return bytes;
};
const readers = {
  sampler: (o) => sfzZones({ maths: EXACT, ...o }, MAP, 0).map((z) => z.sample[0]),
  drums: (o) => sfzDrumKit(o, MAP).regions.map((r) => r.samples[0]),
};

for (const [reader, read] of Object.entries(readers)) {
  for (const c of cases) {
    test(`${reader}: ${c.name}`, async () => {
      const project = { [MAP]: new TextEncoder().encode(c.sfz) };
      c.files.forEach((name, i) => { project[name] = wav((i + 1) * 100); });
      const load = async (name) => { if (!project[name]) throw Object.assign(new Error(`${name} is not there`), { status: 404 }); return project[name]; };
      const files = { [MAP]: project[MAP] }, play = async () => { await loadAsked(files, load, () => read({ files, rate: 44100, dry: true })); return read({ files, rate: 44100 }); };
      if (c.refused) await assert.rejects(play(), /outside the allowed folder/);
      else assert.deepEqual(await play(), c.plays.map((name) => (c.files.indexOf(name) + 1) * 100));
    });
  }
}

test('a path up to 4096 characters is read, a longer one is refused, also with many regions (security finding 271)', () => {
  const read = (sfz) => readers.sampler({ files: { [MAP]: new TextEncoder().encode(sfz), 'a.wav': wav(100), 'prog/a.wav': null }, rate: 44100, dry: true });
  const of = (length, regions) => `<control> default_path=../${'./'.repeat((length - 8) / 2)}\n${'<region>sample=a.wav key=60\n'.repeat(regions)}`;
  assert.equal(read(of(4096, 2)).length, 2);
  for (const header of ['<control>', '<global>']) assert.throws(() => read(of(200000, 30000).replace('<control>', header)), /longer than 4096/);
});

test('loadAsked: only a file that need not be there may be missing, and only when the answer is that it is not there', async () => {
  const ask = (maybe) => { const files = {}; return [files, () => { if (files.a === undefined) throw new MissingFile('a', maybe); }]; };
  const fail = (status) => async () => { throw Object.assign(new Error(`status ${status}`), { status }); };
  const [files, read] = ask(true);
  await loadAsked(files, fail(404), read);
  assert.equal(files.a, null);
  await assert.rejects(loadAsked(...((a) => [a[0], fail(500), a[1]])(ask(true))), /status 500/);
  await assert.rejects(loadAsked(...((a) => [a[0], fail(404), a[1]])(ask(false))), /status 404/);
});
