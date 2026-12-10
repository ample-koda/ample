// Review 3 of #2021: a block written in a module or component file is read in that file's version (AmpleVersions.OfBlock), so every place of the browser
// that reads a block through the steps passes the block's version (blockVersion), not only the song's; else an ample 1 song that uses an ample 2 module
// strikes the module sampler's ties again and holds its humanize inside four beats in the preview, while the build joins them and keeps the song's bar.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';

const dir = fileURLToPath(new URL('../../app/', import.meta.url));
const files = readdirSync(dir, { recursive: true }).map(String).filter((f) => f.endsWith('.js'));

test('every stepParams call of the app reads the block version (blockVersion)', () => {
  const missing = [];
  for (const f of files) {
    const text = readFileSync(join(dir, f), 'utf8');
    for (const m of text.matchAll(/stepParams\(([^;\n]*)/g)) if (!/blockVersion\(/.test(m[1])) missing.push(`${f}: ${m[0].slice(0, 90)}`);
  }
  assert.deepEqual(missing, []);
});
