// The exact-song corpus (#2519, #2515 point 6): songs of ample 3 (frozen, also after ample 4 became current) whose blocks write `math exact`, one per block family of
// spec-tests/old-songs. Their PCM must be the same on every platform, so the manifest has ONE row per song and no platform column; the check fails on
// any difference, on any platform. The hashes change only when the exact maths changes on purpose: record again and say why in the commit.
//   node tools/exact-songs.mjs --check     render with the current CLI build (tools/cli-build.mjs) and compare
//   node tools/exact-songs.mjs --record    render with the current CLI build and write the manifest
// The sound files are the old songs' (spec-tests/old-songs/files), copied next to every song as files/; this corpus holds no copy.
import { readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { cliBuild, describeBuild } from './cli-build.mjs';
import { CORPUS as OLD_CORPUS, renderAll, songs } from './old-songs.mjs';

const root = fileURLToPath(new URL('..', import.meta.url));
export const CORPUS = join(root, 'spec-tests', 'exact-songs');
export const MANIFEST = join(CORPUS, 'manifest.tsv');
export const FILES = join(OLD_CORPUS, 'files');
export const COLUMNS = ['song', 'pcm_sha256'];

/** The block family of an old song: its name without the language version and meter (`drums-a1-m78.amplet` is `drums`); the exact song is `<family>-exact.amplet`. */
export const familyOf = (name) => name.replace(/-a\d+(-m\d+)?\.amplet$/, '');

/** Reads the manifest: one row per song (no platform: an exact song sounds the same everywhere). */
export function readManifest(text) {
  const lines = text.replace(/\r\n/g, '\n').split('\n').filter((l) => l && !l.startsWith('#'));
  if (lines[0] !== COLUMNS.join('\t')) throw new Error(`manifest.tsv: the header is not ${COLUMNS.join(' ')}`);
  const rows = lines.slice(1).map((line, i) => {
    const cells = line.split('\t');
    if (cells.length !== COLUMNS.length) throw new Error(`manifest.tsv line ${i + 2}: ${cells.length} columns, ${COLUMNS.length} expected`);
    if (!/^[0-9a-f]{64}$/.test(cells[1])) throw new Error(`manifest.tsv line ${i + 2}: "${cells[1]}" is not a SHA-256`);
    return { song: cells[0], pcm_sha256: cells[1] };
  });
  const seen = new Set();
  for (const r of rows) {
    if (seen.has(r.song)) throw new Error(`manifest.tsv: two rows for ${r.song} (one row per song: there is no platform column)`);
    seen.add(r.song);
  }
  return rows;
}

/** The manifest text, sorted by song. */
export const formatManifest = (rows) => '# written by node tools/exact-songs.mjs --record; do not edit by hand\n'
  + `${COLUMNS.join('\t')}\n${[...rows].sort((x, y) => (x.song < y.song ? -1 : x.song > y.song ? 1 : 0)).map((r) => `${r.song}\t${r.pcm_sha256}`).join('\n')}\n`;

/** What a check compares: a song without a row and a row without a song both fail, on every platform and also on a desk. */
export function planCheck(rows, list) {
  const gone = rows.filter((r) => !list.includes(r.song)).map((r) => r.song).sort();
  const missing = list.filter((s) => !rows.some((r) => r.song === s));
  const failures = [];
  if (gone.length) failures.push(`the manifest has rows for songs the folder does not have: ${gone.join(', ')}`);
  if (missing.length) failures.push(`${missing.length} song(s) have no row: ${missing.join(', ')}; record them (node tools/exact-songs.mjs --record)`);
  return { mine: rows.filter((r) => list.includes(r.song)), failures };
}

/** The songs whose PCM is not the recorded one, as lines to print. */
export const differences = (mine, hashes) => mine.map((r, i) => [r, hashes[i]]).filter(([r, h]) => h !== r.pcm_sha256)
  .map(([r, h]) => `${r.song}: ${h.startsWith('FAILED') ? h : h.slice(0, 16)}, recorded ${r.pcm_sha256.slice(0, 16)}`);

/** The recorded rows of a render: a song that could not build stops the record (a song the CLI cannot read does not belong here). */
export function recordRows(list, hashes) {
  const failed = list.filter((s, i) => hashes[i].startsWith('FAILED'));
  if (failed.length) throw new Error(`these songs could not build: ${failed.map((s) => `${s} (${hashes[list.indexOf(s)]})`).join('; ')}`);
  return list.map((song, i) => ({ song, pcm_sha256: hashes[i] }));
}

async function main(argv) {
  const record = argv.includes('--record');
  if (!record && !argv.includes('--check')) { console.log(readFileSync(fileURLToPath(import.meta.url), 'utf8').split('\n').slice(0, 6).join('\n')); return 1; }
  const build = cliBuild();
  console.log(`exact-songs: ${describeBuild(build)}`);
  const list = songs(CORPUS);
  if (record) {
    const rows = recordRows(list, await renderAll('dotnet', [build.dll], list, CORPUS, FILES));
    writeFileSync(MANIFEST, formatManifest(rows));
    console.log(`exact-songs: ${rows.length} song(s) recorded; wrote ${MANIFEST}`);
    return 0;
  }
  const plan = planCheck(readManifest(readFileSync(MANIFEST, 'utf8')), list);
  if (plan.failures.length) {
    console.error(`exact-songs: ${plan.failures.join('; ')}`);
    return 1;
  }
  const hashes = await renderAll('dotnet', [build.dll], plan.mine.map((r) => r.song), CORPUS, FILES);
  // EXACT_SONGS_REPORT: one "song<TAB>sha256" line per song, so two machines can compare their lists
  if (process.env.EXACT_SONGS_REPORT) writeFileSync(process.env.EXACT_SONGS_REPORT, plan.mine.map((r, i) => `${r.song}\t${hashes[i]}\n`).join(''));
  const changed = differences(plan.mine, hashes);
  if (changed.length) {
    console.error(`exact-songs: ${changed.length} exact song(s) do not give the recorded PCM:\n  ${changed.join('\n  ')}\n`
      + 'math exact must give the same PCM on every platform. When the exact maths changed on purpose, record again (--record) and say why in the commit.');
    return 1;
  }
  console.log(`exact-songs: ${plan.mine.length} song(s) give the recorded PCM`);
  return 0;
}

if (process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url))) {
  main(process.argv.slice(2)).then((code) => process.exit(code), (error) => { console.error(error.message); process.exit(1); });
}
