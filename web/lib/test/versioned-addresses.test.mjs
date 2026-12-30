import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

// The server gives every file of the page an address with the version (WebVersion.cs). A module finds another file beside itself (an import, or new URL('...', import.meta.url)),
// so it carries that version; an address from the root ('/lib/x.mjs') has none, and a worklet or a worker does not use the import map either.
const web = path.resolve(import.meta.dirname, '../..');
const files = ['app', 'lib', 'codemirror'].flatMap((folder) => fs.readdirSync(path.join(web, folder), { recursive: true })
  .map((name) => path.join(folder, String(name)))).filter((name) => /\.m?js$/.test(name) && !/[\\/]test[\\/]/.test(name));

test('no code of the page names a file of the page from the root', () => {
  assert.ok(files.length > 500, `${files.length} files`);
  const found = files.flatMap((name) => fs.readFileSync(path.join(web, name), 'utf8').split('\n').flatMap((line, i) => (
    /(?<!\/\/.*)['"`]\/(app|lib|styles|codemirror|vendor)\/[^'"`]*\.(m?js|css|wasm)/.test(line) ? [`${name}:${i + 1} ${line.trim().slice(0, 120)}`] : [])));
  assert.deepEqual(found, []);
});
