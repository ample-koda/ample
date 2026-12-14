// The DSP conformance vectors on disk (#2483): web/lib/dsp-vectors/index.json plus one shard per block type (web/lib/dsp-vectors/<block>.json), because GitHub
// refuses a file over 100 MB. One reader and one writer for tools/gen-dsp-vectors.mjs, tools/vectors-sync.mjs and web/lib/dsp-conformance.mjs.
// In memory the vectors keep their old shape: { cases, sources, engineOnly, signal, generator, engineHash }.
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

export const VECTORS_DIR = fileURLToPath(new URL('./dsp-vectors/', import.meta.url));
export const MAX_SHARD_BYTES = 50 * 1024 * 1024;
const STORES = ['cases', 'sources', 'engineOnly', 'oddContext'];

/** The block type of a case key: the part before the first "~" or ":" ("synth~fm-algorithm4" -> "synth", "drums:beat-A" -> "drums"). */
export function shardBlockOf(key) { return key.split(/[~:]/)[0]; }

/** The one rule for a shard file name: a-z 0-9 "-" stay; every other character (also "_" and upper case) becomes "_xHH" (below 256) or "_uHHHHHH" (6 hex digits, fixed width), so no two blocks share a name. */
export function shardFileName(block) {
  const name = [...block].map((c) => (/[a-z0-9-]/.test(c) ? c : `_${c.codePointAt(0) < 256 ? 'x' + c.codePointAt(0).toString(16).padStart(2, '0') : 'u' + c.codePointAt(0).toString(16).padStart(6, '0')}`)).join('');
  return `${name || '_empty'}.json`;
}

/** Reads the index and every shard it lists into the merged shape. Null when there is no index. */
export function readVectors(dir = VECTORS_DIR) {
  if (!existsSync(dir + 'index.json')) return null;
  const index = JSON.parse(readFileSync(dir + 'index.json', 'utf8')), { shards, ...meta } = index;
  const merged = { ...meta };
  for (const s of STORES) merged[s] = {};
  for (const { file } of shards) {
    const shard = JSON.parse(readFileSync(dir + file, 'utf8'));
    for (const s of STORES) Object.assign(merged[s], shard[s] || {});
  }
  return merged;
}

/** Only the index (the engine hash and the shard list), without parsing the shards. */
export function readIndex(dir = VECTORS_DIR) { return existsSync(dir + 'index.json') ? JSON.parse(readFileSync(dir + 'index.json', 'utf8')) : null; }

/** Splits the merged shape into shards: [{ block, file, text }] in block order, and the index text. Throws when a shard is over the limit or two blocks share a file. */
export function splitVectors(vectors, limit = MAX_SHARD_BYTES) {
  const byBlock = new Map();
  for (const s of STORES) for (const [key, entry] of Object.entries(vectors[s] || {})) {
    const block = shardBlockOf(key);
    if (!byBlock.has(block)) byBlock.set(block, Object.fromEntries(STORES.map((x) => [x, {}])));
    byBlock.get(block)[s][key] = entry;
  }
  const files = new Map(), shards = [];
  for (const block of [...byBlock.keys()].sort()) {
    const file = shardFileName(block), shard = byBlock.get(block);
    for (const s of STORES) if (!Object.keys(shard[s]).length) delete shard[s];
    if (files.has(file)) throw new Error(`dsp vector blocks "${files.get(file)}" and "${block}" map to the same shard file ${file}`);
    files.set(file, block);
    const text = JSON.stringify(shard), bytes = Buffer.byteLength(text);
    if (bytes > limit) throw new Error(`dsp vector shard ${file} (block "${block}") is ${bytes} bytes, over the limit of ${limit} bytes (GitHub refuses 100 MB)`);
    shards.push({ block, file, bytes, text });
  }
  const { cases, sources, engineOnly, ...meta } = vectors;
  const index = JSON.stringify({ ...meta, shards: shards.map(({ block, file, bytes }) => ({ block, file, bytes })) });
  return { shards, index };
}

/** Writes the shards and the index, and removes shard files the index no longer lists. */
export function writeVectors(vectors, dir = VECTORS_DIR) {
  const { shards, index } = splitVectors(vectors);
  mkdirSync(dir, { recursive: true });
  for (const s of shards) writeFileSync(dir + s.file, s.text);
  const keep = new Set([...shards.map((s) => s.file), 'index.json']);
  for (const f of readdirSync(dir)) if (f.endsWith('.json') && !keep.has(f)) rmSync(dir + f);
  writeFileSync(dir + 'index.json', index);   // last: the index is the commit point, a run that stops earlier leaves the old index
}

/** Fails (returns a message) when a stored shard is over the limit, naming the shard; null when all are within it. */
export function oversizedShard(dir = VECTORS_DIR, limit = MAX_SHARD_BYTES) {
  const index = readIndex(dir);
  for (const { file } of index?.shards || []) {
    const bytes = readFileSync(dir + file).length;
    if (bytes > limit) return `dsp vector shard ${file} is ${bytes} bytes, over the limit of ${limit} bytes (GitHub refuses 100 MB)`;
  }
  return null;
}
