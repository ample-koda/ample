// The old-song corpus (#2518): the manifest and the folder agree, and the PCM hash reads only the data chunk. The render itself runs in check-all.
import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createHash } from 'node:crypto';
import { CORPUS, MANIFEST, currentPlatform, formatManifest, planCheck, pcmHash, readManifest, readNotRecorded, render, replacePlatform, replaceSongs, songs } from './old-songs.mjs';

test('every song of the corpus has a row with its provenance, one per platform, and every row a song', () => {
  const rows = readManifest(readFileSync(MANIFEST, 'utf8'));
  assert.deepEqual([...new Set(rows.map((r) => r.song))].sort(), songs());
  assert.equal(new Set(rows.map((r) => `${r.song} ${r.platform}`)).size, rows.length, 'two rows for one song and platform');
  for (const r of rows) {
    assert.match(r.pcm_sha256, /^[0-9a-f]{64}$/, r.song);
    assert.match(r.asset_sha256, /^[0-9a-f]{64}$/, r.song);
    assert.match(r.release, /^ample-v[0-9]+\.[0-9]+\.[0-9]+$/, r.song);
    assert.ok(r.asset && r.platform && r.command, r.song);
  }
});

/** The newest language each release reads. */
const READS = { 'ample-v0.2.2': 2, 'ample-v0.3.1': 3, 'ample-v0.3.2': 3 };

test('the songs state their version, and none is newer than the release that rendered it reads', () => {
  const rows = readManifest(readFileSync(MANIFEST, 'utf8'));
  for (const song of songs()) {
    const text = readFileSync(new URL(`../spec-tests/old-songs/${song}`, import.meta.url), 'utf8');
    const version = /\{ ample ([0-9]+) /.exec(text)?.[1];
    assert.ok(version, `${song}: no ample N`);
    assert.ok(song.includes(`-a${version}`), `${song}: the name does not say ample ${version}`);
    for (const r of rows.filter((x) => x.song === song)) {
      assert.ok(READS[r.release], `${song}: write in this test which language ${r.release} reads`);
      assert.ok(Number(version) <= READS[r.release], `${song}: ${r.release} reads up to ample ${READS[r.release]}`);
    }
  }
});

test('the hash covers the samples only: another header field gives the same hash', () => {
  const wav = (rate) => {
    const b = Buffer.alloc(44 + 4);
    b.write('RIFF', 0); b.writeUInt32LE(40, 4); b.write('WAVE', 8); b.write('fmt ', 12); b.writeUInt32LE(16, 16); b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22);
    b.writeUInt32LE(rate, 24); b.writeUInt32LE(rate * 2, 28); b.writeUInt16LE(2, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(4, 40);
    b.writeInt16LE(1000, 44); b.writeInt16LE(-1000, 46);
    return b;
  };
  const samples = Buffer.alloc(4); samples.writeInt16LE(1000, 0); samples.writeInt16LE(-1000, 2);
  assert.equal(pcmHash(wav(44100)), createHash('sha256').update(samples).digest('hex'));
  assert.equal(pcmHash(wav(44100)), pcmHash(wav(48000)));
  assert.throws(() => pcmHash(Buffer.from('RIFF....WAVEjunk')), /no data chunk/);
});

test('the sound files of the songs are in files/, each used by a song, and a song reads them as files/<name> of its project', () => {
  const have = readdirSync(join(CORPUS, 'files')).sort();
  const used = new Set();
  for (const song of songs()) {
    for (const m of readFileSync(join(CORPUS, song), 'utf8').matchAll(/^\s*(?:file\s+|channel\s.*\sfile=)(\S+)/gm)) {
      if (m[1].startsWith('pack:')) continue;   // a pack the machine has installed (gm: pack:musescore-general)
      assert.match(m[1], /^files\/[\w.-]+\.(?:wav|sf2)$/, `${song}: a sound file of the corpus is files/<name>.wav or .sf2`);
      assert.ok(have.includes(m[1].slice(6)), `${song}: ${m[1]} is not in files/`);
      used.add(m[1].slice(6));
    }
    // a set is a folder with sound files
    for (const m of readFileSync(join(CORPUS, song), 'utf8').matchAll(/^\s*set\s+files\/([\w-]+)$/gm)) {
      assert.ok(have.includes(m[1]) && readdirSync(join(CORPUS, 'files', m[1])).some((n) => n.endsWith('.wav')), `${song}: files/${m[1]} is no folder with sounds`);
      used.add(m[1]);
    }
  }
  assert.deepEqual([...used].sort(), have, 'a file that no song reads');
});

test('a render gives the song its files/ folder next to song.amplet (a copy per render, the corpus is not touched)', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'old-songs-test-'));
  try {
    mkdirSync(join(dir, 'files'));
    writeFileSync(join(dir, 'files', 'a.wav'), 'x');
    writeFileSync(join(dir, 'one.amplet'), 'composition "x" { ample 1 }');
    // a stand-in for the ample binary: writes a WAV whose samples are the size of files/a.wav, so the hash says the file was there
    const script = join(dir, 'fake.mjs');
    writeFileSync(script, "import { readFileSync, writeFileSync } from 'node:fs';\nconst n = readFileSync('files/a.wav').length;\n"
      + "const b = Buffer.alloc(44 + n * 2); b.write('RIFF', 0); b.write('WAVE', 8); b.write('data', 36); b.writeUInt32LE(n * 2, 40); writeFileSync('song.wav', b);\n");
    const withFiles = await render('node', [script], 'one.amplet', dir);
    rmSync(join(dir, 'files'), { recursive: true });
    await assert.rejects(render('node', [script], 'one.amplet', dir), 'without files/ the stand-in cannot read it');
    assert.match(withFiles, /^[0-9a-f]{64}$/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

// ---- one row per (song, platform) ----
const row = (song, platform, pcm = 'a'.repeat(64)) => ({ song, pcm_sha256: pcm, release: 'ample-v0.2.2', asset: `${platform}.zip`, asset_sha256: 'b'.repeat(64), platform, command: 'c' });
const hash = (c) => c.repeat(64);

test('the platform is named as the release assets name it', () => {
  assert.equal(currentPlatform('win32', 'x64'), 'win-x64');
  assert.equal(currentPlatform('linux', 'arm64'), 'linux-arm64');
  assert.equal(currentPlatform('darwin', 'arm64'), 'osx-arm64');
});

test('a refresh replaces the rows of its platform only, and the manifest is sorted by song then platform', () => {
  const rows = [row('b.amplet', 'win-x64', hash('1')), row('a.amplet', 'win-x64', hash('1')), row('a.amplet', 'linux-x64', hash('2'))];
  const next = replacePlatform(rows, 'linux-x64', [row('a.amplet', 'linux-x64', hash('3')), row('b.amplet', 'linux-x64', hash('3'))]);
  assert.deepEqual(next.map((r) => `${r.song} ${r.platform} ${r.pcm_sha256[0]}`).sort(), ['a.amplet linux-x64 3', 'a.amplet win-x64 1', 'b.amplet linux-x64 3', 'b.amplet win-x64 1']);
  const text = formatManifest(next);
  assert.deepEqual(readManifest(text).map((r) => `${r.song} ${r.platform}`), ['a.amplet linux-x64', 'a.amplet win-x64', 'b.amplet linux-x64', 'b.amplet win-x64']);
  assert.throws(() => readManifest(formatManifest([row('a.amplet', 'win-x64'), row('a.amplet', 'win-x64')])), /two rows for a\.amplet on win-x64/);
});

test('a refresh of a few songs leaves every other row, also of the same platform', () => {
  const rows = [row('a.amplet', 'linux-x64', hash('1')), row('b.amplet', 'linux-x64', hash('1')), row('b.amplet', 'win-x64', hash('2'))];
  const next = replaceSongs(rows, 'linux-x64', [row('b.amplet', 'linux-x64', hash('3')), row('c.amplet', 'linux-x64', hash('3'))]);
  assert.deepEqual(next.map((r) => `${r.song} ${r.platform} ${r.pcm_sha256[0]}`).sort(), ['a.amplet linux-x64 1', 'b.amplet linux-x64 3', 'b.amplet win-x64 2', 'c.amplet linux-x64 3']);
});

/** The songs that hold what a step from ample 3 to 4 changes: without them a step that forgets an old song is not seen. */
test('the corpus has an old song for each new reading of ample 4 that a clip or a sequencer can hear', () => {
  const text = (song) => readFileSync(join(CORPUS, song), 'utf8'), old = songs().filter((s) => /-a[123]/.test(s));
  const holds = (name, found) => { for (const v of [2, 3]) assert.ok(old.some((s) => s.includes(`-a${v}`) && found(text(s))), `${name}: no song of ample ${v}`); };
  holds('bends, a tied note', (t) => /;bend=-?\d+;tie=/.test(t));
  holds('bends, outside 4/4', (t) => /meter (?!4\/4)\d+\/\d+/.test(t) && /midi-clip[^}]*;bend=/.test(t));
  holds('loop-count', (t) => /notes \w+\.notes \|>[^}]*\n {2}loop [2-9]/.test(t));
  holds('helper-bars', (t) => /meter 3\/4/.test(t) && /helper [^}]*\dbars?/.test(t));
  // 24 bits: ample 1 and 2 had no float path
  const deep = (t) => /import-audio[^}]*\n {2}offset [-\d.]/.test(t) && /files\/steps-24\.wav/.test(t);
  assert.ok(old.some((s) => s.includes('-a3') && deep(text(s))), 'file-start: no song of ample 3');
  assert.ok(old.some((s) => s.includes('-a3') && /^delay \w+ \{/m.test(text(s)) && /^midi-clip \w+ at 1 for 1 /m.test(text(s))), 'ring-out: no song of ample 3');
  holds('level-decimals', (t) => /^ {2}volume -?\d+\.\d/m.test(t) && /^gm /m.test(t));
});

test('a not-recorded platform survives the text round trip and needs a reason', () => {
  const text = formatManifest([row('a.amplet', 'win-x64')], new Map([['linux-arm64', 'no release runs there yet']]));
  assert.deepEqual([...readNotRecorded(text)], [['linux-arm64', 'no release runs there yet']]);
  assert.equal(readManifest(text).length, 1);
  assert.throws(() => readNotRecorded('#not-recorded\tlinux-arm64\t\n'), /write #not-recorded/);
});

test('a check compares the rows of this platform; a song without one is a note on a desk and a failure in CI', () => {
  const rows = [row('a.amplet', 'win-x64'), row('b.amplet', 'win-x64'), row('a.amplet', 'linux-x64')];
  const list = ['a.amplet', 'b.amplet'];
  const desk = planCheck(rows, new Map(), list, 'linux-x64');
  assert.deepEqual([desk.mine.map((r) => r.song), desk.missing, desk.failures], [['a.amplet'], ['b.amplet'], []]);
  assert.match(desk.notes[0], /1 song\(s\) have no row for linux-x64: b\.amplet/);
  const ci = planCheck(rows, new Map(), list, 'linux-x64', { ci: true });
  assert.equal(ci.failures.length, 1);
  assert.match(ci.failures[0], /no row for linux-x64: b\.amplet/);
  const marked = planCheck(rows, new Map([['linux-x64', 'not rendered by a release yet']]), list, 'linux-x64', { ci: true });
  assert.deepEqual([marked.failures, marked.notes.length], [[], 1]);
  assert.match(marked.notes[0], /not recorded \(not rendered by a release yet\)/);
  assert.deepEqual(planCheck(rows, new Map(), list, 'win-x64', { ci: true }).failures, [], 'a complete platform passes in CI');
});

test('a row of a song the folder does not have fails, on any platform', () => {
  const plan = planCheck([row('a.amplet', 'win-x64'), row('old.amplet', 'linux-x64')], new Map(), ['a.amplet'], 'win-x64');
  assert.deepEqual([plan.gone, plan.failures.length], [['old.amplet'], 1]);
});

test('platforms that disagree for a song are information, never a failure', () => {
  const rows = [row('a.amplet', 'win-x64', hash('1')), row('a.amplet', 'linux-x64', hash('2')), row('b.amplet', 'win-x64', hash('1')), row('b.amplet', 'linux-x64', hash('1'))];
  const plan = planCheck(rows, new Map(), ['a.amplet', 'b.amplet'], 'linux-x64', { ci: true });
  assert.deepEqual(plan.failures, []);
  assert.deepEqual(plan.disagree.map((d) => [d.song, d.hashes.map((h) => h.platform)]), [['a.amplet', ['win-x64', 'linux-x64']]]);
});

test('the real manifest: every song has a row for win-x64 and linux-x64', () => {
  const rows = readManifest(readFileSync(MANIFEST, 'utf8'));
  for (const platform of ['win-x64', 'linux-x64']) {
    const plan = planCheck(rows, readNotRecorded(readFileSync(MANIFEST, 'utf8')), songs(), platform, { ci: true });
    assert.deepEqual([plan.failures, plan.missing], [[], []], platform);
  }
});
