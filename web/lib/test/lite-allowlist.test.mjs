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
// a folder of which every module is served
const folders = [...body.matchAll(/StartsWithSegments\("(\/(?:lib|app)\/[^"]+)"/g)].map((m) => `${m[1]}/`);
const served = (url) => url.startsWith('/remix/') || listed.has(url) || folders.some((folder) => url.startsWith(folder));

/** The files that a module asks for: its imports, and with `threads` also the workers and worklets that it starts. */
function asked(url, source, threads) {
  const found = [...source.matchAll(/(?:from|import)\s*\(?\s*['"](\.{1,2}\/[^'"]*|\/[^'"]*)['"]/g)];
  if (threads) found.push(...source.matchAll(/new\s+URL\(\s*['"]([^'"]+)['"]\s*,\s*import\.meta\.url/g), ...source.matchAll(/addModule\(\s*['"](\/[^'"]+)['"]/g));
  return found.map((m) => new URL(m[1], `http://x${url}`).pathname);
}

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
    if (!served(url)) missing.push(url);
    todo.push(...asked(url, fs.readFileSync(file, 'utf8'), false));
  }
  assert.deepEqual(missing, [], 'imported by the Lite page but not served by serve --lite-only');
  assert.ok(seen.has('/lib/note-curves.mjs'));
});

test('every worker and worklet of the Lite page, and what they import, is on the Lite-only allowlist', () => {
  const seen = new Set(), todo = ['/remix/lite.js'], missing = [];
  while (todo.length) {
    const url = todo.pop();
    if (seen.has(url) || !/\.m?js$/.test(url)) continue;
    seen.add(url);
    const file = path.join(web, url);
    assert.ok(fs.existsSync(file), `${url} is asked for but does not exist`);
    if (!served(url)) missing.push(url);
    todo.push(...asked(url, fs.readFileSync(file, 'utf8'), true));
  }
  assert.deepEqual(missing, [], 'started by the Lite page but not served by serve --lite-only');
  for (const thread of ['parse-worker.js', 'sound-worker.js', 'sound-maker.js', 'sound-worklet.mjs']) assert.ok(seen.has(`/lib/tracker-host/${thread}`),
    `${thread} was not found: does this test still read how it is started?`);
});

test('a stylesheet of the Lite page is on the Lite-only allowlist', () => {
  const page = fs.readFileSync(path.join(web, 'remix', 'index.html'), 'utf8');
  const sheets = [...page.matchAll(/<link rel="stylesheet" href="(\/[^"]+)"/g)].map((m) => m[1]);
  assert.ok(sheets.includes('/styles/tracker.css'));
  assert.deepEqual(sheets.filter((url) => !served(url)), []);
});
