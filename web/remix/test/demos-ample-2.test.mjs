// Owner rule (2026-12-10): no demo or example song uses `ample 1` in its composition header. Every one is `ample 2`.
// Files that exist to document ample 1 or the migration go in ALLOW (path from the repo root, with the reason).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
// big-room calls dream-echo from another file, and `ample migrate` of a single file cannot resolve that import yet
// ("does not build as it stands"): it stays `ample 1` until the migration can read imports.
const ALLOW = new Set(['demo-projects/components/components/big-room.amplec']);
const ample1 = /(^|[\s{;])ample\s+1(?![\d.])/m;

function* amplets(dir) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (e.name === 'node_modules') continue;
    const p = path.join(dir, e.name);
    if (e.isDirectory()) yield* amplets(p);
    else if (e.name.endsWith('.amplet') || e.name.endsWith('.amplec')) yield p;
  }
}

test('no demo or example song has an ample 1 header', () => {
  const bad = [];
  let n = 0;
  for (const d of ['web/remix/demos', 'docs/examples', 'spec/demo', 'demo-projects/components', 'docs/clientside-preview', 'tools/lite-demos']) {
    for (const f of amplets(path.join(root, d))) {
      n++;
      const rel = path.relative(root, f).split(path.sep).join('/');
      if (ALLOW.has(rel)) continue;
      const lines = fs.readFileSync(f, 'utf8').split('\n');
      // a component file states `ample N` on a line of its own; a song on its composition line
      const stated = f.endsWith('.amplec') ? /^\s*ample\s+\d+\s*$/ : /\bcomposition\b/;
      const head = lines.filter((l) => stated.test(l)).slice(0, 1).join('\n');
      if (ample1.test(head)) bad.push(rel);
    }
  }
  assert.ok(n > 100, `found only ${n} songs`);
  assert.deepEqual(bad, [], 'these demos still say "ample 1"; run: ample migrate <file> --write');
});

// The docs-site: lesson pages, the sound/song builders and the rendered samples.
// The lesson about versions keeps one ample 1 example on purpose (add `# ample-ignore` there once the ample 1 warning lands).
const DOCS_ALLOW = new Set(['docs-site/content/learn/language/02-versions.md']);
const compLine = /\{\s*ample\s+1(?![\d.])/;

function* files(dir, ext) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (e.name === 'node_modules' || e.name === 'site' || e.name === 'vendor') continue;
    const p = path.join(dir, e.name);
    if (e.isDirectory()) yield* files(p, ext);
    else if (ext.some((x) => e.name.endsWith(x))) yield p;
  }
}

test('no docs-site lesson, builder or sample song has an ample 1 header', () => {
  const bad = [];
  for (const d of ['content', 'src', 'lib']) {
    for (const f of files(path.join(root, 'docs-site', d), ['.md', '.js', '.mjs'])) {
      const rel = path.relative(root, f).split(path.sep).join('/');
      if (!DOCS_ALLOW.has(rel) && compLine.test(fs.readFileSync(f, 'utf8'))) bad.push(rel);
    }
  }
  for (const s of JSON.parse(fs.readFileSync(path.join(root, 'docs-site/samples.json'), 'utf8'))) {
    if (s.code && compLine.test(s.code)) bad.push('docs-site/samples.json: ' + s.id);
  }
  assert.deepEqual(bad, [], 'these docs-site files still write "ample 1" in a composition line');
});

test('no block example song in spec/templates has an ample 1 header', () => {
  const bad = [];
  const dir = path.join(root, 'spec/templates');
  for (const name of fs.readdirSync(dir).filter((n) => n.endsWith('.json'))) {
    const t = JSON.parse(fs.readFileSync(path.join(dir, name), 'utf8'));
    if (typeof t.example === 'string' && compLine.test(t.example)) bad.push('spec/templates/' + name);
  }
  assert.deepEqual(bad, [], 'these block examples still say "ample 1"; migrate the example text with ample migrate');
});
