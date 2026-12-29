// The server gives a sound only to who sends the token of the tab (security finding 254: the cookie of the page opens the event stream and nothing else). An <audio>
// element and a link cannot send it, so no file of the page gives them an address of the server, and no fetch forgets the header: web/app/sound-source.js does it.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const app = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../app');
const pages = [app, path.resolve(app, '../remix')];
const files = pages.flatMap((page) => fs.readdirSync(page, { recursive: true }).map((name) => path.join(page, String(name))))
  .filter((name) => /\.m?js$/.test(name) && !/vendor|\.min\.|[\\/]test[\\/]/.test(name));

/** The bare addresses in a source text: each with the line it stands on. */
export function bareAddresses(text) {
  const found = [];
  const rules = [
    /new Audio\(\s*['"`]\/api\//g,                                    // new Audio('/api/...')
    /\.(?:src|href)\s*=\s*['"`]\/api\//g,                             // element.src = '/api/...'
    /\b(?:src|href):\s*['"`]\/api\//g,                                // el('audio', { src: '/api/...' })
    /\bnew Audio\(\s*(?:url|address|path|\w+\.url)\s*\)/g,            // an address that came from elsewhere
    /\.src\s*=\s*\w+\.url\b/g,
  ];
  for (const rule of rules) for (const hit of text.matchAll(rule)) found.push(hit.index);
  for (const hit of text.matchAll(/(?<![\w.])fetch\(/g)) {
    let depth = 0, end = hit.index + 5;
    for (; end < text.length; end++) { if (text[end] === '(') depth++; else if (text[end] === ')' && --depth === 0) break; }
    const call = text.slice(hit.index, end);
    if (/['"`]\/api\/|\(\s*(?:url|address|path|\w+\.url)\b/.test(call) && !/Token|headers/.test(call)) found.push(hit.index);
  }
  return found.sort((a, b) => a - b).map((at) => text.slice(0, at).split('\n').length);
}

test('no file of the page gives an address of the server to an element, or reads one without the token', () => {
  assert.ok(files.length > 100, `only ${files.length} files found`);
  const wrong = files.flatMap((name) => bareAddresses(fs.readFileSync(name, 'utf8')).map((line) => `${path.relative(path.resolve(app, '../..'), name)}:${line}`));
  assert.deepEqual(wrong, [], 'use web/app/sound-source.js: setSound for an element, readSound for the bytes, saveFile for a download');
});

test('the check sees every form that was wrong, and lets the right ones through', () => {
  for (const bad of ["audio.src = `/api/data/${id}`;", "new Audio('/api/library/audio?asset=1')", "el('audio', { src: `/api/tx/master` })", "await fetch(`/api/data/${id}`)", 'new Audio(stem.url)',
    'await fetch(item.url)', "fetch(`/api/project/audio?path=${encodeURIComponent(path)}`, { signal })"]) assert.equal(bareAddresses(bad).length, 1, bad);
  const right = ["fetch('/api/x', { headers: { 'X-Ample-Token': getToken() } })", "fetch('/login')", 'audio.src = url;', "setSound(audio, `/api/data/${id}`)", 'new Audio()'];
  for (const good of right) assert.deepEqual(bareAddresses(good), [], good);
});
