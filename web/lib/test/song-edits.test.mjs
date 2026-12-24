import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';

// The shared cases of the song edits (docs/song-edits.md). The rules are C# (src/Ample.Language/SongEdits); the web sends the edits as data. This file holds the web to them:
// every edit the pages send has a case, and a case has the shape that every runner reads.
const folder = new URL('../../../spec-tests/song-edits/', import.meta.url);
const textOf = (v) => (Array.isArray(v) ? v.join('\n') : v);
const cases = readdirSync(folder).filter((f) => f.endsWith('.json')).sort()
  .flatMap((file) => JSON.parse(readFileSync(new URL(file, folder), 'utf8')).cases.map((c) => ({ ...c, file })));

test('every case has a name, an edit, a text and one kind of result', () => {
  assert.ok(cases.length > 0);
  for (const c of cases) {
    const at = `${c.file}: ${c.name}`;
    assert.equal(typeof c.op?.type, 'string', at);
    assert.equal(typeof textOf(c.text), 'string', at);
    assert.equal(['text', 'same', 'error'].filter((k) => k in c.result).length, 1, at);
    for (const k of Object.keys(c.result)) assert.ok(['text', 'same', 'error', 'selection'].includes(k), `${at}: ${k}`);
  }
});

test('every edit the pages send has a shared case', () => {
  const families = new Set(cases.map((c) => c.op.type.split('.')[0]));
  const known = new Set(cases.map((c) => c.op.type));
  const app = new URL('../../app/', import.meta.url);
  const missing = [];
  for (const file of readdirSync(app, { recursive: true }).map(String).filter((f) => f.endsWith('.js'))) {
    const source = readFileSync(new URL(file.replaceAll('\\', '/'), app), 'utf8');
    for (const [, type] of source.matchAll(/type: '([a-z]+\.[a-z-]+)'/g)) if (families.has(type.split('.')[0]) && !known.has(type)) missing.push(`${file}: ${type}`);
  }
  assert.deepEqual(missing, []);
});
