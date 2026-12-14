// The old-song corpus (#2518): songs of the language versions a released AMPLE reads, rendered by that release; the hash of their PCM is kept in
// spec-tests/old-songs/manifest.tsv with where it came from. The check renders every song with the current CLI and fails when one sounds different, so a
// change that moves the sound of an old song is seen before a release: gate it behind a new `ample N`, or, when it is meant, refresh from a release.
//   node tools/old-songs.mjs --check                       render with the current CLI build (tools/cli-build.mjs) and compare
//   node tools/old-songs.mjs --refresh <ample.exe> --release <tag> --asset <name> --asset-sha256 <sha> [--platform win-x64]
//       render with a downloaded release (check the asset against the release manifest first) and write the manifest
// The songs are frozen: a song is never edited; a reading that needs another song gets a new file (and a row from a release that reads it).
import { execFile } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { cliBuild, describeBuild } from './cli-build.mjs';

const root = fileURLToPath(new URL('..', import.meta.url));
export const CORPUS = join(root, 'spec-tests', 'old-songs');
export const MANIFEST = join(CORPUS, 'manifest.tsv');
export const COLUMNS = ['song', 'pcm_sha256', 'release', 'asset', 'asset_sha256', 'platform', 'command'];

/** The SHA-256 of the samples of a WAV (the data chunk only, so a header field cannot change the hash). */
export function pcmHash(wav) {
  let at = 12;
  while (at + 8 <= wav.length) {
    const id = wav.toString('ascii', at, at + 4), size = wav.readUInt32LE(at + 4);
    if (id === 'data') return createHash('sha256').update(wav.subarray(at + 8, at + 8 + size)).digest('hex');
    at += 8 + size + (size % 2);
  }
  throw new Error('not a WAV file: no data chunk');
}

/** The songs of the corpus, sorted. */
export const songs = (dir = CORPUS) => readdirSync(dir).filter((n) => n.endsWith('.amplet')).sort();

/** Reads the manifest: one row per song, the columns of COLUMNS. */
export function readManifest(text) {
  const lines = text.replace(/\r\n/g, '\n').split('\n').filter((l) => l && !l.startsWith('#'));
  if (lines[0] !== COLUMNS.join('\t')) throw new Error(`manifest.tsv: the header is not ${COLUMNS.join(' ')}`);
  return lines.slice(1).map((line, i) => {
    const cells = line.split('\t');
    if (cells.length !== COLUMNS.length) throw new Error(`manifest.tsv line ${i + 2}: ${cells.length} columns, ${COLUMNS.length} expected`);
    return Object.fromEntries(COLUMNS.map((c, k) => [c, cells[k]]));
  });
}

const run = (file, args, cwd) => new Promise((done, fail) => execFile(file, args, { cwd, maxBuffer: 64 * 1024 * 1024 },
  (error, stdout, stderr) => (error ? fail(Object.assign(error, { stdout, stderr })) : done(stdout))));

/** Renders one song in a folder of its own (no cache from another song) and gives the hash of its PCM. */
export async function render(command, args, song, dir = CORPUS) {
  const work = mkdtempSync(join(tmpdir(), 'ample-old-'));
  try {
    writeFileSync(join(work, 'song.amplet'), readFileSync(join(dir, song)));
    await run(command, [...args, 'build', 'song.amplet', '--out', 'song.wav'], work);
    return pcmHash(readFileSync(join(work, 'song.wav')));
  } finally { rmSync(work, { recursive: true, force: true }); }
}

/** Renders every song, four at a time, in the order of `list`. */
async function renderAll(command, args, list) {
  const out = new Array(list.length);
  let next = 0;
  const worker = async () => {
    for (let i = next++; i < list.length; i = next++) out[i] = await render(command, args, list[i]).catch((e) => `FAILED ${String(e.stderr || e.stdout || e.message).trim().split('\n').pop()}`);
  };
  await Promise.all(Array.from({ length: Math.min(4, list.length) }, worker));
  return out;
}

const option = (argv, name) => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };

async function main(argv) {
  if (argv.includes('--refresh')) {
    const exe = option(argv, '--refresh'), release = option(argv, '--release'), asset = option(argv, '--asset'), sha = option(argv, '--asset-sha256');
    const platform = option(argv, '--platform') ?? 'win-x64';
    if (!exe || !release || !asset || !/^[0-9a-f]{64}$/.test(sha ?? '')) throw new Error('--refresh needs <ample.exe> --release <tag> --asset <name> --asset-sha256 <64 hex>');
    const list = songs(), hashes = await renderAll(resolve(exe), [], list);
    const failed = list.filter((s, i) => hashes[i].startsWith('FAILED'));
    if (failed.length) throw new Error(`the release could not build: ${failed.join(', ')} (a song it cannot read does not belong in the corpus)`);
    const rows = list.map((s, i) => [s, hashes[i], release, asset, sha, platform, 'ample build song.amplet --out song.wav'].join('\t'));
    writeFileSync(MANIFEST, `# written by node tools/old-songs.mjs --refresh; do not edit by hand\n${COLUMNS.join('\t')}\n${rows.join('\n')}\n`);
    console.log(`old-songs: ${list.length} song(s) rendered by ${release} (${asset}); wrote ${MANIFEST}`);
    return 0;
  }
  if (!argv.includes('--check')) { console.log(readFileSync(fileURLToPath(import.meta.url), 'utf8').split('\n').slice(0, 7).join('\n')); return 1; }
  const build = cliBuild();
  console.log(`old-songs: ${describeBuild(build)}`);
  const rows = readManifest(readFileSync(MANIFEST, 'utf8')), list = songs();
  const missing = list.filter((s) => !rows.some((r) => r.song === s)), gone = rows.filter((r) => !list.includes(r.song)).map((r) => r.song);
  if (missing.length || gone.length) {
    console.error(`old-songs: the manifest and the folder differ (no row: ${missing.join(', ') || '-'}; no song: ${gone.join(', ') || '-'})`);
    return 1;
  }
  const hashes = await renderAll('dotnet', [build.dll], rows.map((r) => r.song));
  // OLD_SONGS_REPORT: the hash of every song, one "song<TAB>sha256" line each, so two machines can compare their lists (.github/workflows/engine-arm64.yml)
  if (process.env.OLD_SONGS_REPORT) writeFileSync(process.env.OLD_SONGS_REPORT, rows.map((r, i) => `${r.song}\t${hashes[i]}\n`).join(''));
  const changed = rows.filter((r, i) => hashes[i] !== r.pcm_sha256).map((r, i) => `${r.song}: ${hashes[rows.indexOf(r)].slice(0, 16)}, ${r.release} gave ${r.pcm_sha256.slice(0, 16)}`);
  if (changed.length) {
    console.error(`old-songs: ${changed.length} old song(s) sound different than the release that read them:\n  ${changed.join('\n  ')}\n`
      + 'Gate the change behind a new ample N, or (when it is meant) refresh: see the top of tools/old-songs.mjs.');
    return 1;
  }
  console.log(`old-songs: ${rows.length} song(s) render as their release did`);
  return 0;
}

if (process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url))) {
  main(process.argv.slice(2)).then((code) => process.exit(code), (error) => { console.error(error.message); process.exit(1); });
}
