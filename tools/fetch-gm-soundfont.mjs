#!/usr/bin/env node
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { appendFileSync, closeSync, createReadStream, createWriteStream, existsSync, mkdirSync, openSync, readFileSync, writeFileSync, readSync, readdirSync, renameSync, rmSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { Readable, Transform } from 'node:stream';
import { pipeline } from 'node:stream/promises';

const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const INTO_REPOSITORY = process.argv.includes('--into');
const PACKS = process.env.AMPLE_PACK_OUT || (INTO_REPOSITORY ? join(ROOT, 'audio-packs') : join(process.env.AMPLE_HOME || process.env.LOCALAPPDATA || join(process.env.HOME || process.env.USERPROFILE || '.', 'AppData', 'Local'), 'ample', 'audio-packs'));
const OUT = join(PACKS, 'licensed', 'musescore-general');
const BASE = 'https://ftp.osuosl.org/pub/musescore/soundfont/MuseScore_General/';
const ASSETS = ['MuseScore_General.sf2', 'MuseScore_General_License.md', 'MuseScore_General_Sample_Sources.csv'];
const MAX_SF2_BYTES = 512 * 1024 * 1024;
const EXPECTED_SHA256 = 'ee51d2c4b1525e70f19a45909c4fd7a2e26d91d115fa89dbf5a6bc413d8b9bf3';
const METRICS = join(OUT, 'fetch-gm-soundfont-metrics.tsv');

async function measured(step, action) {
  const started = new Date();
  const clock = performance.now();
  let status = 'ok';
  try { return await action(); }
  catch (error) { status = 'failed'; throw error; }
  finally {
    const elapsedMs = Math.max(0, Math.round(performance.now() - clock));
    appendFileSync(METRICS, `${started.toISOString()}\t${step}\t${status}\t${elapsedMs}\n`, 'utf8');
  }
}

async function download(name, expected) {
  const target = join(OUT, name);
  const partial = `${target}.part`;
  if (existsSync(target)) {
    if (!name.endsWith('.sf2')) return { name, status: 'kept-existing', bytes: statSync(target).size, hash: '' };
    const hash = await hashFile(target);
    if (expected && hash === expected) return { name, status: 'verified-existing', bytes: statSync(target).size, hash };
    throw new Error(`${name} exists but does not match the pinned digest; leaving it untouched`);
  }
  const response = await fetch(BASE + name, { redirect: 'error' });
  if (!response.ok || !response.body) throw new Error(`download failed (${response.status}) for ${name}`);
  const declared = Number(response.headers.get('content-length') ?? 0);
  const cap = name.endsWith('.sf2') ? MAX_SF2_BYTES : 16 * 1024 * 1024;
  if (declared > cap) throw new Error(`${name} exceeds its size bound`);
  const hash = createHash('sha256');
  let bytes = 0;
  mkdirSync(dirname(target), { recursive: true });
  try {
    const meter = new Transform({ transform(chunk, _encoding, callback) {
      bytes += chunk.length;
      if (bytes > cap) return callback(new Error(`${name} exceeds its size bound`));
      hash.update(chunk);
      callback(null, chunk);
    } });
    await pipeline(Readable.fromWeb(response.body), meter, createWriteStream(partial, { flags: 'wx' }));
    const digest = hash.digest('hex');
    if (expected && digest !== expected) throw new Error(`${name} digest does not match the pinned value`);
    if (name.endsWith('.sf2')) {
      const handle = openSync(partial, 'r');
      const head = Buffer.alloc(12);
      try { readSync(handle, head, 0, head.length, 0); } finally { closeSync(handle); }
      if (head.toString('ascii', 0, 4) !== 'RIFF' || head.toString('ascii', 8, 12) !== 'sfbk') throw new Error('downloaded asset is not an SF2 bank');
    }
    renameSync(partial, target);
    return { name, status: 'downloaded', bytes, hash: digest };
  } catch (error) {
    if (existsSync(partial)) rmSync(partial);
    throw error;
  }
}

async function hashFile(file) {
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(file)) hash.update(chunk);
  return hash.digest('hex');
}

async function verify() {
  if (EXPECTED_SHA256 === 'PENDING_DOWNLOAD_HASH') throw new Error('SoundFont digest has not yet been pinned in this tool');
  for (const name of ASSETS) await measured(`verify-${name.endsWith('.sf2') ? 'soundfont' : 'provenance'}`, async () => {
    if (!existsSync(join(OUT, name))) throw new Error('required asset is missing');
  });
  const file = join(OUT, ASSETS[0]);
  const size = statSync(file).size;
  const handle = openSync(file, 'r');
  const head = Buffer.alloc(12);
  try { readSync(handle, head, 0, head.length, 0); } finally { closeSync(handle); }
  const digest = await hashFile(file);
  if (size > MAX_SF2_BYTES || head.toString('ascii', 0, 4) !== 'RIFF' || head.toString('ascii', 8, 12) !== 'sfbk' || digest !== EXPECTED_SHA256)
    throw new Error('SoundFont size, signature or pinned digest check failed');
  process.stdout.write(`Verified MuseScore General bank: ${size} bytes, 1 SoundFont, 2 provenance files.\n`);
}

// The audio packs the Lite demos play from the library (a demo of web/remix/demos that carries no assets of its own and names pack:<tier>/<id> on a line
// that is not a comment): fetched from the audio-packs-2 release, checked against the SHA-256 of audio-packs/packs-index.json, kept when they are there.
const PACK_RELEASE = 'https://github.com/ample-koda/ample/releases/download/audio-packs-2/';

function demoPacks() {
  const demos = join(ROOT, 'web', 'remix', 'demos');
  const catalog = JSON.parse(readFileSync(join(demos, 'catalog.json'), 'utf8'));
  const found = new Set();
  for (const demo of catalog) {
    if (demo.assets?.length || !existsSync(join(demos, demo.id, 'song.amplet'))) continue;
    for (const line of readFileSync(join(demos, demo.id, 'song.amplet'), 'utf8').split(/\r?\n/)) {
      if (line.trimStart().startsWith('#')) continue;
      for (const match of line.matchAll(/pack:(free|licensed)\/([a-z0-9-]+)/g)) found.add(`${match[1]}/${match[2]}`);
    }
  }
  return [...found].sort();
}

// whether a program can be started here (asked before a download, so a missing tool says its name instead of ENOENT halfway)
function hasProgram(name) {
  try {
    execFileSync(name, ['-v'], { stdio: 'ignore' });
    return true;
  } catch (error) {
    return error.code !== 'ENOENT';
  }
}

async function fetchPack(entry, index) {
  const [tier, id] = entry.split('/');
  const pack = index.find((p) => p.tier === tier && p.id === id);
  if (!pack || !/^[a-z0-9-]+\.zip$/.test(pack.asset) || !/^[0-9a-f]{64}$/.test(pack.sha256)) throw new Error(`${entry} is not a pack of packs-index.json`);
  const folder = join(PACKS, tier, id);
  const marker = join(PACKS, tier, `${id}.sha256`);
  if (existsSync(folder) && existsSync(marker) && readFileSync(marker, 'utf8').trim() === pack.sha256) return `kept ${entry}`;
  const zip = join(PACKS, tier, `${id}.zip.part`);
  mkdirSync(join(PACKS, tier), { recursive: true });
  const response = await fetch(PACK_RELEASE + pack.asset, { redirect: 'follow' });
  if (!response.ok || !response.body) throw new Error(`download failed (${response.status}) for ${pack.asset}`);
  if (Number(response.headers.get('content-length') ?? 0) > 512 * 1024 * 1024) throw new Error(`${pack.asset} exceeds its size bound`);
  try {
    await pipeline(Readable.fromWeb(response.body), createWriteStream(zip, { flags: 'w' }));
    if (await hashFile(zip) !== pack.sha256) throw new Error(`${pack.asset} digest does not match packs-index.json`);
    const stage = join(PACKS, tier, `${id}.stage`);
    rmSync(stage, { recursive: true, force: true });
    mkdirSync(stage, { recursive: true });
    if (process.platform === 'win32') execFileSync('tar', ['-xf', zip, '-C', stage]); else execFileSync('unzip', ['-q', '-o', zip, '-d', stage]);
    if (!existsSync(join(stage, id))) throw new Error(`${pack.asset} does not hold the folder ${id}/`);
    rmSync(folder, { recursive: true, force: true });
    renameSync(join(stage, id), folder);
    rmSync(stage, { recursive: true, force: true });
    writeFileSync(marker, `${pack.sha256}\n`, 'utf8');
    return `installed ${entry}`;
  } finally {
    rmSync(zip, { force: true });
  }
}

// #2522: one pack that cannot be fetched (a hiccup of the release host, a wrong digest) fails only that pack. Each pack is tried a few times; the
// packs that still fail are named in a warning and the step goes on, so the browser tests of the other demos run and only the demos of that pack fail.
// The SoundFont itself stays a hard failure: every General MIDI test needs it.
export async function fetchEach(entries, fetchOne, { attempts = 3, pause = (ms) => new Promise((done) => setTimeout(done, ms)), log = () => {} } = {}) {
  const installed = [];
  const failed = [];
  for (const entry of entries) {
    for (let attempt = 1; ; attempt++) {
      try {
        installed.push(`${entry}: ${await fetchOne(entry)}`);
        break;
      } catch (error) {
        if (attempt >= attempts) {
          failed.push({ entry, reason: error.message });
          break;
        }
        log(`Demo pack ${entry}: attempt ${attempt} of ${attempts} failed (${error.message}); trying again`);
        await pause(2000 * attempt);
      }
    }
  }
  return { installed, failed };
}

// the folders and marker files of the demo packs under the pack folder (relative to the repository with --into), one per line: the paths of the CI cache of
// the demo packs, so a run takes them from the cache and the marker check downloads only a pack whose digest changed
export function packCachePaths(packs, folder = 'audio-packs') {
  return packs.flatMap((entry) => {
    const [tier, id] = entry.split('/');
    return [`${folder}/${tier}/${id}`, `${folder}/${tier}/${id}.sha256`];
  });
}

async function main() {
  const mode = process.argv[2];
  if (mode === '--pack-cache-paths') {
    const folder = INTO_REPOSITORY ? 'audio-packs' : PACKS.split(String.fromCharCode(92)).join('/');
    process.stdout.write(`${packCachePaths(demoPacks(), folder).join('\n')}\n`);
    return;
  }

  if (!['--download', '--verify'].includes(mode)) {
    process.stderr.write('Usage: node tools/fetch-gm-soundfont.mjs --download|--verify [--into] | --pack-cache-paths\n');
    process.exitCode = 2;
    return;
  }

  try {
    mkdirSync(OUT, { recursive: true });
    if (mode === '--verify') {
      await measured('verify-bank', verify);
      return;
    }

    const results = [];
    for (const name of ASSETS) results.push(await measured(`download-${name.endsWith('.sf2') ? 'soundfont' : 'provenance'}`, () => download(name, name.endsWith('.sf2') ? EXPECTED_SHA256 : null)));
    const sf2 = results[0];
    process.stdout.write(`Installed MuseScore General bank: ${sf2.bytes} bytes, 1 SoundFont, 2 provenance files.\n`);
    const index = JSON.parse(readFileSync(join(ROOT, 'audio-packs', 'packs-index.json'), 'utf8'));
    const packs = demoPacks();
    if (packs.length && process.platform !== 'win32' && !hasProgram('unzip')) {
      throw new Error(`unzip is not installed; it unpacks the demo packs (${packs.join(', ')}). Install it (apt-get install unzip) and run this again.`);
    }

    const each = await fetchEach(packs, (entry) => measured(`pack-${entry.replace('/', '-')}`, () => fetchPack(entry, index)),
      { log: (line) => process.stdout.write(`${line}\n`) });
    for (const line of each.installed) process.stdout.write(`Demo pack ${line}\n`);
    for (const { entry, reason } of each.failed) {
      // a GitHub annotation on the run; the demos of this pack fail in the browser tests, the other demos run
      process.stdout.write(`::warning title=Demo pack not fetched::${entry}: ${reason}\n`);
    }
    process.stdout.write(`Demo packs: ${each.installed.length} ready, ${each.failed.length} not fetched.\n`);
  } catch (error) {
    process.stderr.write(`SoundFont ${mode === '--verify' ? 'verification' : 'download'} failed: ${error.message}\n`);
    process.exitCode = 1;
  }
}

// run as a program; imported by its test, it only gives its functions
if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) await main();
