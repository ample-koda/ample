// The module files of the tracker corpus and a way to ask a model for a value by its path (TrackerFixtures.cs does the same in C#).
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { inflateSync } from 'node:zlib';
import { formatReaderRead } from '../tracker/formats/format-reader.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { Bytes } from '../tracker/formats/bytes.mjs';
import { ReadContext } from '../tracker/formats/read-context.mjs';

export const corpusText = (file) => readFileSync(new URL(`../../../spec-tests/tracker/${file}`, import.meta.url), 'utf8').replaceAll('\r\n', '\n');
export const corpusJson = (file) => JSON.parse(corpusText(file));

export const files = corpusJson('files.json');
export const unpack = (text) => new Uint8Array(inflateSync(Buffer.from(text, 'base64')));
export const fileOf = (name) => [...files.files, ...files.refused].find((f) => f.name === name);
export const bytesOf = (name) => unpack(fileOf(name).bytes);

/** What a reader works with, over these bytes as the whole file. */
export const contextOf = (file) => new ReadContext(
  new Bytes(file, file.length), { format: 'It', dialect: '', profile: 'it', madeWith: '', certain: true, title: '' }, TrackerLimitsK.Default, null, null);

export function moduleOf(name) {
  const read = formatReaderRead(bytesOf(name), TrackerLimitsK.Default, null, null);
  assert.ok(read.module, `${name}: ${read.issues.map((i) => `${i.code} ${i.message}`).join('; ')}`);
  return read.module;
}

const isCell = (value) => value !== null && typeof value === 'object' && 'volumeCommand' in value;
const plain = (value) => {
  if (value instanceof Map) return Object.fromEntries(value);
  if (isCell(value)) return [value.note, value.instrument, value.volumeCommand, value.volume, value.effect, value.param];
  return ArrayBuffer.isView(value) ? Array.from(value) : Array.isArray(value) ? value.map(plain) : value;
};

export function dig(from, path) {
  let at = from;
  for (const part of path.split('.')) {
    if (at === null) return null;
    assert.ok(part in Object(at), `${path}: there is no ${part}`);
    at = at[part];
  }
  return plain(at);
}

export function assertExpect(expect, model) {
  for (const [path, wanted] of Object.entries(expect)) {
    const found = dig(model, path);
    if (JSON.stringify(found) !== JSON.stringify(wanted)) assert.fail(`${path}: expected ${JSON.stringify(wanted)}, found ${JSON.stringify(found)}`);
  }
}
