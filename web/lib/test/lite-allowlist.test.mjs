import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

// The public Lite (serve --lite-only) serves an allowlist of files from web/ (AmpleServer.LiteOnlyPath). Every module in the static import closure of the Lite page
// must be on it, or the page never gets ready there (a 404 on one module), while every other server serves it. A new import of a Lite module fails here, not in a browser.
const web = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const server = fs.readFileSync(path.join(web, '..', 'src', 'Ample.Server', 'AmpleServer.cs'), 'utf8');
const body = /private static bool LiteOnlyPath[\s\S]*?\n    }/.exec(server)?.[0] ?? '';
const listed = new Set([...body.matchAll(/"(\/[^"]+\.(?:mjs|js|css))"/g)].map((m) => m[1]));

test('every module that the Lite page imports is on the Lite-only allowlist', () => {
  assert.ok(listed.size > 10, 'the allowlist was not found in AmpleServer.cs');
  const seen = new Set(), todo = ['/remix/lite.js'], missing = [];
  while (todo.length) {
    const url = todo.pop();
    if (seen.has(url)) continue;
    seen.add(url);
    const file = path.join(web, url);
    assert.ok(fs.existsSync(file), `${url} is imported but does not exist`);
    if (!/\.m?js$/.test(url)) continue;
    if (!url.startsWith('/remix/') && !listed.has(url)) missing.push(url);
    const source = fs.readFileSync(file, 'utf8');
    for (const m of source.matchAll(/(?:from|import)\s*\(?\s*['"](\.{1,2}\/[^'"]*|\/[^'"]*)['"]/g)) todo.push(new URL(m[1], 'http://x' + url).pathname);
  }
  assert.deepEqual(missing, [], 'imported by the Lite page but not served by serve --lite-only');
  assert.ok(seen.has('/lib/note-curves.mjs'));
});
