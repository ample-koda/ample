// The exact-song corpus (#2519): the songs, the manifest and the pure logic of tools/exact-songs.mjs. The render itself runs in check-all.
import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { CORPUS, FILES, MANIFEST, differences, familyOf, formatManifest, planCheck, readManifest, recordRows } from './exact-songs.mjs';
import { CORPUS as OLD_CORPUS, render, songs } from './old-songs.mjs';
import { MATH_TYPES } from '../web/lib/ample-steps.mjs';

const hash = (c) => c.repeat(64);
const row = (song, pcm = hash('a')) => ({ song, pcm_sha256: pcm });
/** The version the corpus was made at. The songs are frozen with their pinned PCM, so a newer current version (ample 4) leaves them on ample 3. */
const CORPUS_VERSION = 3;
const current = Number(/public const int Current = (\d+);/.exec(readFileSync(new URL('../src/Ample.Language/AmpleVersions.cs', import.meta.url), 'utf8'))[1]);

/** A float song (`float-<topic>.amplet`): ample 3 without `takes 16`; it belongs to no block family of the old songs. */
const isFloat = (song) => song.startsWith('float-');

/** The blocks of a song: the type of each header at column 0 and the lines up to its closing brace. */
const blocks = (text) => [...text.matchAll(/^([a-z][\w-]*) [\w-]+[^\n]*\{\n([\s\S]*?)^\}/gm)].map((m) => ({ type: m[1], body: m[2] }));

test('every song has its row, and the manifest has one row per song with no platform column', () => {
  const text = readFileSync(MANIFEST, 'utf8');
  assert.equal(text.split('\n').find((l) => l && !l.startsWith('#')), 'song\tpcm_sha256');
  assert.deepEqual(readManifest(text).map((r) => r.song), songs(CORPUS));
});

test('there is one exact song for each block family of the old songs, named after it', () => {
  const families = [...new Set(songs(OLD_CORPUS).map(familyOf))].sort();
  assert.deepEqual(songs(CORPUS).filter((s) => !isFloat(s)), families.map((f) => `${f}-exact.amplet`).sort());
  assert.equal(familyOf('drums-a1-m78.amplet'), 'drums');
  assert.equal(familyOf('import-audio-48k-a2.amplet'), 'import-audio-48k');
  assert.equal(familyOf('autotune-psola-a1.amplet'), 'autotune-psola');
});

test('the old-family songs state takes 16 (the pinned 16-bit PCM), the float-* songs do not (float takes of ample 3)', () => {
  for (const song of songs(CORPUS)) {
    const header = readFileSync(join(CORPUS, song), 'utf8').split('\n')[0];
    assert.equal(/\btakes 16\b/.test(header), !isFloat(song), `${song}: takes 16 in the header does not match its kind`);
    assert.doesNotMatch(header, /\btakes float\b/, song);
  }
  assert.ok(songs(CORPUS).filter(isFloat).length >= 3);
});

test('every exact song reads ample 3, the version of its pinned PCM, and every block that takes the math word says exact', () => {
  assert.ok(current >= CORPUS_VERSION, `the corpus version ${CORPUS_VERSION} is newer than the current version ${current}`);
  for (const song of songs(CORPUS)) {
    const text = readFileSync(join(CORPUS, song), 'utf8');
    assert.equal(Number(/\{ ample ([0-9]+) /.exec(text)?.[1]), CORPUS_VERSION, `${song}: not ample ${CORPUS_VERSION}`);
    assert.doesNotMatch(text, /^\s*math (?!exact\s*$)/m, `${song}: a math word that is not exact`);
    const mine = blocks(text).filter((b) => MATH_TYPES.has(b.type));
    assert.ok(mine.length > 0, `${song}: no block that takes the math word`);
    for (const b of mine) assert.match(b.body, /^\s*math exact\s*$/m, `${song}: a ${b.type} block without math exact`);
  }
  assert.deepEqual(blocks('synth a at 1 {\n  wave saw\n}\nmaster m {\n  math exact\n}\n').map((b) => b.type), ['synth', 'master']);
});

test('the sound files the songs read are the old songs\' files/, and this corpus keeps no copy', () => {
  assert.deepEqual(readdirSync(CORPUS).filter((n) => !n.endsWith('.amplet')).sort(), ['README.md', 'manifest.tsv']);
  const have = readdirSync(FILES);
  for (const song of songs(CORPUS)) {
    for (const m of readFileSync(join(CORPUS, song), 'utf8').matchAll(/^\s*file\s+(\S+)/gm)) {
      if (m[1].startsWith('pack:')) continue;
      assert.match(m[1], /^files\/[\w.-]+\.wav$/, song);
      assert.ok(have.includes(m[1].slice(6)), `${song}: ${m[1]} is not in ${FILES}`);
    }
  }
});

test('a render can take its files/ from another folder than the song\'s', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'exact-songs-test-'));
  try {
    mkdirSync(join(dir, 'songs'));
    mkdirSync(join(dir, 'elsewhere'));
    writeFileSync(join(dir, 'elsewhere', 'a.wav'), 'xyz');
    writeFileSync(join(dir, 'songs', 'one.amplet'), 'composition "x" { ample 3 }');
    // a stand-in for the ample binary: a WAV whose samples are as many as the bytes of files/a.wav
    const script = join(dir, 'fake.mjs');
    writeFileSync(script, "import { readFileSync, writeFileSync } from 'node:fs';\nconst n = readFileSync('files/a.wav').length;\n"
      + "const b = Buffer.alloc(44 + n * 2); b.write('RIFF', 0); b.write('WAVE', 8); b.write('data', 36); b.writeUInt32LE(n * 2, 40); writeFileSync('song.wav', b);\n");
    const three = await render('node', [script], 'one.amplet', join(dir, 'songs'), join(dir, 'elsewhere'));
    writeFileSync(join(dir, 'elsewhere', 'a.wav'), 'xy');
    assert.notEqual(await render('node', [script], 'one.amplet', join(dir, 'songs'), join(dir, 'elsewhere')), three);
    await assert.rejects(render('node', [script], 'one.amplet', join(dir, 'songs')), 'the song\'s own folder has no files/');
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('the manifest round trip is sorted by song, and a second row, a platform column or a bad hash is refused', () => {
  const text = formatManifest([row('b.amplet', hash('1')), row('a.amplet', hash('2'))]);
  assert.deepEqual(readManifest(text), [row('a.amplet', hash('2')), row('b.amplet', hash('1'))]);
  assert.throws(() => readManifest(formatManifest([row('a.amplet'), row('a.amplet')])), /two rows for a\.amplet \(one row per song/);
  assert.throws(() => readManifest('song\tpcm_sha256\tplatform\na.amplet\t' + hash('a') + '\tlinux-x64\n'), /the header is not song pcm_sha256/);
  assert.throws(() => readManifest('song\tpcm_sha256\na.amplet\t' + hash('a') + '\tlinux-x64\n'), /line 2: 3 columns, 2 expected/);
  assert.throws(() => readManifest('song\tpcm_sha256\na.amplet\tABC\n'), /"ABC" is not a SHA-256/);
});

test('a song without a row and a row without a song both fail, on a desk as in CI', () => {
  const plan = planCheck([row('a.amplet'), row('gone.amplet')], ['a.amplet', 'new.amplet']);
  assert.deepEqual(plan.mine.map((r) => r.song), ['a.amplet']);
  assert.equal(plan.failures.length, 2);
  assert.match(plan.failures[0], /rows for songs the folder does not have: gone\.amplet/);
  assert.match(plan.failures[1], /1 song\(s\) have no row: new\.amplet/);
  assert.deepEqual(planCheck([row('a.amplet')], ['a.amplet']).failures, []);
});

test('any other hash is a difference, and a song that failed to build says why', () => {
  const mine = [row('a.amplet', hash('1')), row('b.amplet', hash('2')), row('c.amplet', hash('3'))];
  assert.deepEqual(differences(mine, [hash('1'), hash('4'), 'FAILED AMP2016 method is required']),
    [`b.amplet: ${hash('4').slice(0, 16)}, recorded ${hash('2').slice(0, 16)}`, `c.amplet: FAILED AMP2016 method is required, recorded ${hash('3').slice(0, 16)}`]);
  assert.deepEqual(differences(mine, [hash('1'), hash('2'), hash('3')]), []);
});

test('a record keeps every song, and stops when one could not build', () => {
  assert.deepEqual(recordRows(['a.amplet', 'b.amplet'], [hash('1'), hash('2')]), [row('a.amplet', hash('1')), row('b.amplet', hash('2'))]);
  assert.throws(() => recordRows(['a.amplet', 'b.amplet'], [hash('1'), 'FAILED no such file']), /could not build: b\.amplet \(FAILED no such file\)/);
});
