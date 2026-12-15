import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import { readVectors } from '../../web/lib/dsp-vectors-store.mjs';
import { freshServerPerTest, openApp } from '../../web/tests/support';

freshServerPerTest();

// The browser twins of the synth 2.0 and sampler 2.0 engines, run as modules inside the page, against the vectors the engine made from the same song text
// (web/lib/dsp-vectors/, cases with a song of the kinds synth and sampler; the other kinds have their own specs). The files a song copies into its project are handed over as bytes.
const vectors = readVectors();
const template = (name: string) => JSON.parse(fs.readFileSync(new URL(`../../spec/templates/${name}.json`, import.meta.url), 'utf8')).sections;
const isTwinCase = (name: string, entry: any) => entry.params.song !== undefined && ['synth', 'sampler'].includes(name.split('~')[0]);
const songs = Object.fromEntries(Object.entries<any>(vectors.cases).filter(([name, entry]) => isTwinCase(name, entry)).map(([name, entry]) => {
  const files = Object.fromEntries(Object.entries<string>(entry.params.copyFiles ?? {}).map(([to, from]) => [to, fs.readFileSync(new URL(`../../${from}`, import.meta.url)).toString('base64')]));
  return [name, { params: entry.params, channels: entry.channels, files }];
}));
const LIMIT_DB = { synth: -75, sampler: -120 };

// One test per family of vectors (the part of the name before the first dash: synth~fm, synth~nectar, sampler~sfz, ...), at most CHUNK vectors each, so a new case
// never pushes a single test over its time limit; each test has its own server and prints the distance of every vector it ran.
const CHUNK = 6, TEST_TIMEOUT_MS = 180_000;
const families = new Map<string, string[]>();
for (const name of Object.keys(songs).sort()) {
  const [kind, rest] = name.split('~'), key = `${kind}~${rest.split('-')[0]}`;
  families.set(key, [...(families.get(key) ?? []), name]);
}
const groups: [string, string[]][] = [];
for (const [key, names] of families) for (let i = 0; i < names.length; i += CHUNK) groups.push([names.length > CHUNK ? `${key} ${i / CHUNK + 1}` : key, names.slice(i, i + CHUNK)]);

test('@audio every vector with a song belongs to a group of the song twin test', () => {
  expect(groups.flatMap(([, names]) => names).length).toBe(Object.keys(songs).length);
  expect(Object.keys(songs).length).toBeGreaterThan(20);
});

for (const [title, names] of groups) {
  test(`@audio the song twins in the page against the engine vectors: ${title}`, async ({ page }) => {
    test.setTimeout(TEST_TIMEOUT_MS);
    await openApp(page);
    const chosen = Object.fromEntries(names.map((name) => [name, songs[name]]));
    const table = await page.evaluate(async ({ songs, specs }) => {
      const { renderSongSynth, renderSongSampler } = await import('/lib/dsp-song-render.mjs');
      const { bendSongTake } = await import('/lib/song-bend.mjs');   // the bend step after the block, as PitchBend.Apply of the build (#2789)
      const out: Record<string, number> = {};
      for (const [name, entry] of Object.entries<any>(songs)) {
        const kind = name.split('~')[0], bytes = (text: string) => Uint8Array.from(atob(text), (ch) => ch.charCodeAt(0));
        const files = Object.fromEntries(Object.entries<string>(entry.files).map(([k, v]) => [k, bytes(v)]));
        const bars = entry.params.bars ?? 1;
        const made = kind === 'synth' ? renderSongSynth(entry.params.song, specs.synth, files, 44100, bars) : renderSongSampler(entry.params.song, specs.sampler, files, 44100, bars);
        const rendered = bendSongTake(entry.params.song, kind, made);
        let difference = 0, energy = 0;
        entry.channels.forEach((text: string, c: number) => {
          const ints = new Int16Array(bytes(text).buffer), candidate = rendered.channels[Math.min(c, rendered.channels.length - 1)];
          for (let i = Math.floor(44100 * 0.05); i < ints.length; i++) { const s = ints[i] / 32768, d = candidate[i] - s; difference += d * d; energy += s * s; }
        });
        out[name] = energy > 0 ? 10 * Math.log10(Math.max(difference, 1e-20) / energy) : (difference < 1e-12 ? -300 : 300);   // a silent vector (a block that is off) is matched by silence
      }
      return out;
    }, { songs: chosen, specs: { synth: template('synth'), sampler: template('sampler') } });
    for (const [name, db] of Object.entries(table)) console.log(`${name}: ${Math.round(db * 10) / 10} dB (limit ${LIMIT_DB[name.split('~')[0] as 'synth' | 'sampler']})`);
    for (const [name, db] of Object.entries(table)) {
      expect(Number.isFinite(db), name).toBe(true);
      expect(db, name).toBeLessThanOrEqual(LIMIT_DB[name.split('~')[0] as 'synth' | 'sampler']);
    }
  });
}
