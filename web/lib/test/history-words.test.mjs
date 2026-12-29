import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';

// The person reads "checkpoint" everywhere, in the web Studio as in the desktop one; "revision" is a word of the code (SC-41).
const web = new URL('../../', import.meta.url);
const read = (file) => readFileSync(new URL(file, web), 'utf8');
const files = [...readdirSync(new URL('app/', web)).filter((f) => f.endsWith('.js')).map((f) => `app/${f}`), 'lib/plain-hints.mjs', 'lib/koda-context.mjs'];

// a sentence of the code: a text between quotes with a space in it; a comment is not shown
const sentences = (code) => [...code.replace(/^\s*(\/\/|\/?\*).*$/gm, '').matchAll(/'(?:[^'\\\n]|\\.)*'|`(?:[^`\\]|\\.)*`/g)].map((m) => m[0]).filter((s) => s.includes(' '));

test('no text of the web Studio says revision where it means a checkpoint', () => {
  const found = files.flatMap((f) => sentences(read(f)).filter((s) => /\brevisions?\b/i.test(s)).map((s) => `${f}: ${s.slice(0, 120)}`));
  assert.deepEqual(found, []);
  const shown = read('index.html').split('<!--').map((part, i) => (i ? part.slice(part.indexOf('-->') + 3) : part)).join('');   // without the comments
  assert.doesNotMatch(shown, /\brevisions?\b/i);
});
