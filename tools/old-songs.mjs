// The old-song corpus (#2518): songs of the language versions a released AMPLE reads, rendered by that release; the hash of their PCM is kept in
// spec-tests/old-songs/manifest.tsv with where it came from. The check renders every song with the current CLI and fails when one sounds different, so a
// change that moves the sound of an old song is seen before a release: gate it behind a new `ample N`, or, when it is meant, refresh from a release.
//   node tools/old-songs.mjs --check                       render with the current CLI build (tools/cli-build.mjs) and compare with the rows of THIS platform
//   node tools/old-songs.mjs --refresh <ample.exe> --release <tag> --asset <name> --asset-sha256 <sha> [--platform win-x64] [--songs a.amplet,b.amplet]
//       render with a downloaded release (check the asset against the release manifest first) and replace the rows of that platform; with --songs only the rows of
//       those songs, so a song of a newer language gets its row from the first release that reads it and every other row stays
// One row per (song, platform): the platform is `win-x64`, `linux-x64`, `linux-arm64`, `osx-arm64` ... from process.platform and process.arch. The legacy
// reading of the maths is per platform by design (libm differs: the FFT twiddles of convolution and pitch bend), so a song may have another hash on
// another platform; --check says so as information and never fails on it. --refresh replaces only the rows of its platform (default: this machine's).
// A song with no row for the current platform is a note on a desk and a failure in CI (CI or GITHUB_ACTIONS), unless the manifest says
// `#not-recorded<TAB><platform><TAB><reason>` for that platform (the line stays through a --refresh of another platform).
// The songs are frozen: a song is never edited; a reading that needs another song gets a new file (and a row from a release that reads it).
import { execFile } from 'node:child_process';
import { createHash } from 'node:crypto';
import { cpSync, existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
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

/** The platform of this machine as the release assets name it: win-x64, linux-x64, linux-arm64, osx-arm64. */
export const currentPlatform = (platform = process.platform, arch = process.arch) => `${{ win32: 'win', darwin: 'osx' }[platform] ?? platform}-${arch}`;

const NOT_RECORDED = '#not-recorded';

/** Reads the manifest: one row per (song, platform), the columns of COLUMNS. */
export function readManifest(text) {
  const lines = text.replace(/\r\n/g, '\n').split('\n').filter((l) => l && !l.startsWith('#'));
  if (lines[0] !== COLUMNS.join('\t')) throw new Error(`manifest.tsv: the header is not ${COLUMNS.join(' ')}`);
  const rows = lines.slice(1).map((line, i) => {
    const cells = line.split('\t');
    if (cells.length !== COLUMNS.length) throw new Error(`manifest.tsv line ${i + 2}: ${cells.length} columns, ${COLUMNS.length} expected`);
    return Object.fromEntries(COLUMNS.map((c, k) => [c, cells[k]]));
  });
  const seen = new Set();
  for (const r of rows) {
    const key = `${r.song}\t${r.platform}`;
    if (seen.has(key)) throw new Error(`manifest.tsv: two rows for ${r.song} on ${r.platform}`);
    seen.add(key);
  }
  return rows;
}

/** The platforms the manifest marks as not recorded: a Map of platform to its reason. */
export function readNotRecorded(text) {
  const out = new Map();
  for (const line of text.replace(/\r\n/g, '\n').split('\n').filter((l) => l.startsWith(`${NOT_RECORDED}\t`))) {
    const [, platform, reason] = line.split('\t');
    if (!platform || !reason?.trim()) throw new Error(`manifest.tsv: "${line}": write ${NOT_RECORDED}<TAB>platform<TAB>reason`);
    out.set(platform, reason.trim());
  }
  return out;
}

/** The manifest text: rows sorted by song, then platform. */
export function formatManifest(rows, notRecorded = new Map()) {
  const sorted = [...rows].sort((x, y) => (x.song < y.song ? -1 : x.song > y.song ? 1 : x.platform < y.platform ? -1 : x.platform > y.platform ? 1 : 0));
  const marks = [...notRecorded].sort().map(([platform, reason]) => `${NOT_RECORDED}\t${platform}\t${reason}\n`).join('');
  return `# written by node tools/old-songs.mjs --refresh; do not edit by hand\n${marks}${COLUMNS.join('\t')}\n${sorted.map((r) => COLUMNS.map((c) => r[c]).join('\t')).join('\n')}\n`;
}

/** A refresh of one platform: its old rows go, the new ones come, every other platform's rows stay. */
export const replacePlatform = (rows, platform, fresh) => [...rows.filter((r) => r.platform !== platform), ...fresh];

/**
 * What a check says. `list` are the songs of the folder; `rows` the manifest; `notRecorded` its not-recorded platforms.
 * Gives `gone` (rows of songs the folder does not have: always a failure), `missing` (songs without a row for this platform), `skipped` (why a missing
 * song is no failure: the platform is marked not recorded), `mine` (the rows to compare), `disagree` (songs whose platforms have different hashes: information).
 */
export function planCheck(rows, notRecorded, list, platform, { ci = false } = {}) {
  const gone = [...new Set(rows.filter((r) => !list.includes(r.song)).map((r) => r.song))].sort();
  const mine = rows.filter((r) => r.platform === platform && list.includes(r.song));
  const missing = list.filter((s) => !mine.some((r) => r.song === s));
  const reason = notRecorded.get(platform);
  const failures = [];
  const notes = [];
  if (gone.length) failures.push(`the manifest has rows for songs the folder does not have: ${gone.join(', ')}`);
  if (missing.length && reason) notes.push(`${missing.length} song(s) have no row for ${platform}: the manifest marks the platform as not recorded (${reason})`);
  else if (missing.length) {
    const text = `${missing.length} song(s) have no row for ${platform}: ${missing.join(', ')}; refresh them on this platform with a release (see the top of tools/old-songs.mjs)`;
    (ci ? failures : notes).push(text);
  }
  const disagree = [];
  for (const song of list) {
    const per = rows.filter((r) => r.song === song);
    if (new Set(per.map((r) => r.pcm_sha256)).size > 1) disagree.push({ song, hashes: per.map((r) => ({ platform: r.platform, pcm_sha256: r.pcm_sha256 })) });
  }
  return { gone, missing, mine, failures, notes, disagree };
}

/** The same for a few songs: only their rows of that platform go. */
export const replaceSongs = (rows, platform, fresh) => [...rows.filter((r) => r.platform !== platform || !fresh.some((f) => f.song === r.song)), ...fresh];

const run = (file, args, cwd) => new Promise((done, fail) => execFile(file, args, { cwd, maxBuffer: 64 * 1024 * 1024 },
  (error, stdout, stderr) => (error ? fail(Object.assign(error, { stdout, stderr })) : done(stdout))));

/**
 * Renders one song in a folder of its own (no cache from another song) and gives the hash of its PCM. `files` is the folder copied next to the song
 * as files/ (the corpus's own; tools/exact-songs.mjs passes this corpus's, so the sound files exist once).
 */
export async function render(command, args, song, dir = CORPUS, files = join(dir, 'files')) {
  const work = mkdtempSync(join(tmpdir(), 'ample-old-'));
  try {
    writeFileSync(join(work, 'song.amplet'), readFileSync(join(dir, song)));
    // the sound files of the songs (`file files/hits.wav`): the folder files/ of the corpus, next to the song, so a song reads it as a project file
    if (existsSync(files)) cpSync(files, join(work, 'files'), { recursive: true });
    await run(command, [...args, 'build', 'song.amplet', '--out', 'song.wav'], work);
    return pcmHash(readFileSync(join(work, 'song.wav')));
  } finally { rmSync(work, { recursive: true, force: true }); }
}

/** Renders every song, four at a time, in the order of `list`; a song that fails gives `FAILED <last line of its output>`. */
export async function renderAll(command, args, list, dir = CORPUS, files = join(dir, 'files')) {
  const out = new Array(list.length);
  let next = 0;
  const fail = (e) => `FAILED ${String(e.stderr || e.stdout || e.message).trim().split('\n').pop()}`;
  const worker = async () => {
    for (let i = next++; i < list.length; i = next++) out[i] = await render(command, args, list[i], dir, files).catch(fail);
  };
  await Promise.all(Array.from({ length: Math.min(4, list.length) }, worker));
  return out;
}

const option = (argv, name) => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };

async function main(argv) {
  if (argv.includes('--refresh')) {
    const exe = option(argv, '--refresh'), release = option(argv, '--release'), asset = option(argv, '--asset'), sha = option(argv, '--asset-sha256');
    const platform = option(argv, '--platform') ?? currentPlatform();
    if (!exe || !release || !asset || !/^[0-9a-f]{64}$/.test(sha ?? '')) throw new Error('--refresh needs <ample.exe> --release <tag> --asset <name> --asset-sha256 <64 hex>');
    const some = option(argv, '--songs')?.split(',').map((s) => s.trim()).filter(Boolean) ?? null, all = songs(), unknown = (some ?? []).filter((s) => !all.includes(s));
    if (some && (!some.length || unknown.length)) throw new Error(`--songs: ${unknown.length ? `not in the corpus: ${unknown.join(', ')}` : 'no song named'}`);
    const list = some ?? all, hashes = await renderAll(resolve(exe), [], list);
    const failed = list.filter((s, i) => hashes[i].startsWith('FAILED'));
    if (failed.length) throw new Error(`the release could not build: ${failed.join(', ')} (a song of a newer language needs its own release: --songs)`);
    const fresh = list.map((song, i) => ({ song, pcm_sha256: hashes[i], release, asset, asset_sha256: sha, platform, command: 'ample build song.amplet --out song.wav' }));
    const text = existsSync(MANIFEST) ? readFileSync(MANIFEST, 'utf8') : '';
    const kept = text ? readManifest(text) : [];
    const notRecorded = text ? readNotRecorded(text) : new Map();
    if (!some) notRecorded.delete(platform);   // a platform that now has rows is recorded
    writeFileSync(MANIFEST, formatManifest((some ? replaceSongs : replacePlatform)(kept, platform, fresh), notRecorded));
    const others = kept.filter((r) => r.platform !== platform).length;
    console.log(`old-songs: ${list.length} song(s) rendered by ${release} (${asset}) for ${platform}; wrote ${MANIFEST} (rows of other platforms kept: ${others})`);
    return 0;
  }
  if (!argv.includes('--check')) { console.log(readFileSync(fileURLToPath(import.meta.url), 'utf8').split('\n').slice(0, 7).join('\n')); return 1; }
  const build = cliBuild();
  console.log(`old-songs: ${describeBuild(build)}`);
  const manifest = readFileSync(MANIFEST, 'utf8');
  const rows = readManifest(manifest), notRecorded = readNotRecorded(manifest), list = songs(), platform = currentPlatform();
  const ci = Boolean(process.env.CI || process.env.GITHUB_ACTIONS);
  const plan = planCheck(rows, notRecorded, list, platform, { ci });
  for (const n of plan.notes) console.log(`old-songs: note: ${n}`);
  if (plan.failures.length) {
    console.error(`old-songs: ${plan.failures.join('; ')}`);
    return 1;
  }
  const hashes = await renderAll('dotnet', [build.dll], plan.mine.map((r) => r.song));
  // OLD_SONGS_REPORT: the hash of every song, one "song<TAB>sha256" line each, so two machines can compare their lists (.github/workflows/engine-arm64.yml)
  if (process.env.OLD_SONGS_REPORT) writeFileSync(process.env.OLD_SONGS_REPORT, plan.mine.map((r, i) => `${r.song}\t${hashes[i]}\n`).join(''));
  // the platforms disagreeing for a song is information: the legacy maths is per platform by design (docs/determinism.md)
  for (const d of plan.disagree) console.log(`old-songs: info: ${d.song} differs per platform: ${d.hashes.map((h) => `${h.platform} ${h.pcm_sha256.slice(0, 16)}`).join(', ')}`);
  const changed = plan.mine.map((r, i) => [r, hashes[i]]).filter(([r, h]) => h !== r.pcm_sha256)
    .map(([r, h]) => `${r.song}: ${h.slice(0, 16)}, ${r.release} on ${platform} gave ${r.pcm_sha256.slice(0, 16)}`);
  if (changed.length) {
    console.error(`old-songs: ${changed.length} old song(s) sound different than the release that read them:\n  ${changed.join('\n  ')}\n`
      + 'Gate the change behind a new ample N, or (when it is meant) refresh: see the top of tools/old-songs.mjs.');
    return 1;
  }
  console.log(`old-songs: ${plan.mine.length} song(s) render as their release did on ${platform}`);
  return 0;
}

if (process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url))) {
  main(process.argv.slice(2)).then((code) => process.exit(code), (error) => { console.error(error.message); process.exit(1); });
}
