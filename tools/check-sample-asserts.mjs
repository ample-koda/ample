#!/usr/bin/env node
// Fails when a web test compares two computed arrays (`[...x]`, `Array.from(x)`, a typed array) with assert.deepEqual or
// deepStrictEqual. On a failure node prints a diff of the whole array: a take of 64,000 samples grew one test run to 9 GB.
// Use sameSamples / sameChannels from web/lib/test/sample-compare.mjs (first difference only).
// A comparison that is not of samples (sorted names, small objects) says so on the same line or the line above:
// `// sample-compare-ok: <reason>`.
// Usage: node tools/check-sample-asserts.mjs [--list]
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');

const call = /\bdeep(?:Strict)?Equal\s*\(/g;
const computed = /^(?:\[\s*\.\.\.|Array\.from\s*\(|(?:new\s+)?(?:Float32|Float64|Int16|Int32|Uint8)Array\b)/;
// A written value (array, object, text, number) bounds the diff; anything else is computed.
const literal = /^(?:\[(?!\s*\.\.\.)|\{|['"`]|-?\d|null\b|true\b|false\b|undefined\b)/;
// What a take looks like in these tests: channels, samples, a side, a render, a part of a typed array.
const audio = /\.channels\b|\bsamples\b|\.(?:left|right)\b|\brender\w*\s*\(|\bsubarray\s*\(|Float(?:32|64)Array|\[\s*\.\.\.|\bwhole\b|\btakes?\b/;
const refused = (x, y) => (computed.test(x) && computed.test(y)) || (!literal.test(x) && !literal.test(y) && (audio.test(x) || audio.test(y)));

/** The top-level arguments of the call whose `(` is at `open`, as trimmed text. */
export function argumentsAt(text, open) {
  const args = [];
  let depth = 0, start = open + 1, quote = null;
  for (let i = open; i < text.length; i++) {
    const c = text[i];
    if (quote) {
      if (c === '\\') i++;
      else if (c === quote) quote = null;
      continue;
    }
    if (c === '"' || c === '\'' || c === '`') quote = c;
    else if (c === '(' || c === '[' || c === '{') depth++;
    else if (c === ')' || c === ']' || c === '}') {
      depth--;
      if (depth === 0) { args.push(text.slice(start, i).trim()); return args; }
    } else if (c === ',' && depth === 1) { args.push(text.slice(start, i).trim()); start = i + 1; }
  }
  return args;
}

/** The comparisons in one file's text that the rule refuses: { line, text, marked }. */
export function findIn(text) {
  const lines = text.split(/\r?\n/);
  const hits = [];
  for (const m of text.matchAll(call)) {
    const [actual, expected] = argumentsAt(text, m.index + m[0].length - 1);
    if (!actual || !expected || !refused(actual, expected)) continue;
    if (/\.sort\s*\(/.test(actual) || /\.sort\s*\(/.test(expected)) continue;   // a take is never sorted: these are names or scores
    const line = text.slice(0, m.index).split('\n').length;
    const marked = /sample-compare-ok:/.test(lines[line - 1]) || (line > 1 && /sample-compare-ok:/.test(lines[line - 2]));
    hits.push({ line, text: lines[line - 1].trim(), marked });
  }
  return hits;
}

function files() {
  // --others: a new test file is checked before it is staged
  const args = ['ls-files', '--cached', '--others', '--exclude-standard', 'web/**/*.test.mjs', 'web/**/*.spec.mjs'];
  const out = execFileSync('git', args, { cwd: root, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  return out.split('\n').filter(Boolean);
}

export function check(listAll = false) {
  const hits = [];
  for (const file of files()) {
    for (const h of findIn(fs.readFileSync(path.join(root, file), 'utf8'))) hits.push({ file, ...h });
  }
  const errors = hits.filter((h) => !h.marked);
  for (const h of listAll ? hits : errors) console.log(`${h.marked ? 'ok   ' : 'error'} ${h.file}:${h.line}  ${h.text.slice(0, 140)}`);
  return errors.length;
}

if (process.argv[1] && path.resolve(process.argv[1]) === path.resolve(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1'))) {
  const errors = check(process.argv.includes('--list'));
  if (errors > 0) {
    console.error(`check-sample-asserts: ${errors} whole-array comparison(s) in web tests; use sameSamples/sameChannels from web/lib/test/sample-compare.mjs,`
      + ' or mark one that is not of samples with "// sample-compare-ok: <reason>"');
    process.exit(1);
  }
  console.log('check-sample-asserts: ok');
}
