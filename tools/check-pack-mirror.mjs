#!/usr/bin/env node
// #2791 (found in #2778): every pack of audio-packs/packs-index.json that the mirror carries must be on get.ample-koda.dev/mirror/audio-packs-2/ with the size of
// the index. The mirror is left behind when a pack is added or changed and nobody uploads it (14 of 15 were missing), so `ample packs install --mirror` failed
// with a 404. Run it before a release (docs/release.md); it needs the network, the test does not (the fetch is passed in).
// Only the licensed tier is left out: its zips are not mirrored. The size is the Content-Length of a HEAD request; a server that sends none is a failure,
// because a size that cannot be checked is not a pass. The SHA-256 is not read (it would download 270 MB); the program checks it on install.
// Usage: node tools/check-pack-mirror.mjs [--index <packs-index.json>] [--base <url>]
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const MIRROR_URL = 'https://get.ample-koda.dev/mirror/audio-packs-2/';
export const LEFT_OUT_TIER = 'licensed';

/** The packs the mirror must carry: every pack of the index but those of the licensed tier. */
export const mirrored = (index) => index.filter((pack) => pack.tier !== LEFT_OUT_TIER);

/**
 * Asks the mirror for every pack it must carry.
 * @param {Array<{id: string, tier: string, asset: string, bytes: number}>} index The packs-index.json entries.
 * @param {string} base The mirror folder URL, with the trailing slash.
 * @param {(url: string, init: object) => Promise<{status: number, headers: {get: (name: string) => string | null}}>} fetchFn The fetch to use.
 * @returns {Promise<{checked: number, problems: string[]}>} The packs checked and one line for each that is missing or has another size.
 */
export async function checkMirror(index, base, fetchFn) {
  const problems = [];
  const packs = mirrored(index);
  for (const pack of packs) {
    const url = base + encodeURIComponent(pack.asset);
    let response;
    try { response = await fetchFn(url, { method: 'HEAD', redirect: 'follow' }); }
    catch (error) { problems.push(`${pack.id}: ${url} could not be asked (${error.message})`); continue; }
    if (response.status !== 200) { problems.push(`${pack.id}: ${url} answers ${response.status}`); continue; }
    const length = response.headers.get('content-length');
    if (length === null || length === '') { problems.push(`${pack.id}: ${url} gives no Content-Length, the size cannot be checked`); continue; }
    if (Number(length) !== pack.bytes) problems.push(`${pack.id}: ${url} is ${length} bytes, the index says ${pack.bytes}`);
  }

  return { checked: packs.length, problems };
}

async function main(argv) {
  const option = (name) => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
  const index = JSON.parse(fs.readFileSync(option('--index') ?? path.join(root, 'audio-packs', 'packs-index.json'), 'utf8'));
  const base = option('--base') ?? MIRROR_URL;
  const { checked, problems } = await checkMirror(index, base.endsWith('/') ? base : base + '/', fetch);
  for (const line of problems) console.log(`check-pack-mirror: ${line}`);
  console.log(`check-pack-mirror: ${checked - problems.length} of ${checked} packs are on ${base} with the size of the index`);
  return problems.length === 0 ? 0 : 1;
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = await main(process.argv.slice(2));
