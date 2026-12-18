#!/usr/bin/env node
// Counts the skipped tests of a dotnet test run (#2523): a skipped test is reported with its reason, so a prerequisite that is missing on a runner
// (a Windows-only test on Linux, a tool that is not installed) shows in the run instead of hiding behind a green tick.
// Reads every .trx file under the folders it is given and prints one line per reason with its count, then the total. With --summary <file> it also
// appends a Markdown table to that file (GitHub's $GITHUB_STEP_SUMMARY). With --max-skipped <n> it fails when more than n tests were skipped.
// Usage: node tools/test-skips.mjs <folder>... [--summary <file>] [--max-skipped <n>]
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const decode = (text) => text
  .replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'")
  .replace(/&#x([0-9a-f]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16)))
  .replace(/&#(\d+);/g, (_, d) => String.fromCodePoint(Number(d)))
  .replace(/&amp;/g, '&');

/** Every result of a trx text: name, outcome and (for a skipped one) the reason. */
export function results(trx) {
  const found = [];
  for (const m of trx.matchAll(/<UnitTestResult\b([^>]*?)(\/>|>([\s\S]*?)<\/UnitTestResult>)/g)) {
    const attrs = m[1];
    const name = decode(attrs.match(/\btestName="([^"]*)"/)?.[1] ?? '?');
    const outcome = attrs.match(/\boutcome="([^"]*)"/)?.[1] ?? '?';
    const body = m[3] ?? '';
    const message = body.match(/<Message>([\s\S]*?)<\/Message>/)?.[1]
      ?? body.match(/<StdOut>([\s\S]*?)<\/StdOut>/)?.[1];
    found.push({ name, outcome, reason: message ? decode(message).trim() : '' });
  }
  return found;
}

/** The skipped results, grouped by reason, the largest group first. */
export function skipsByReason(all) {
  const groups = new Map();
  for (const r of all) {
    if (r.outcome !== 'NotExecuted') continue;
    const reason = r.reason || '(no reason given)';
    if (!groups.has(reason)) groups.set(reason, []);
    groups.get(reason).push(r.name);
  }
  return [...groups.entries()].sort((a, b) => b[1].length - a[1].length || a[0].localeCompare(b[0]));
}

function trxFiles(folder) {
  if (!fs.existsSync(folder)) return [];
  return fs.readdirSync(folder, { recursive: true }).map((f) => path.join(folder, String(f))).filter((f) => f.endsWith('.trx'));
}

function main(argv) {
  const folders = [];
  let summary = null;
  let max = null;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--summary') summary = argv[++i];
    else if (argv[i] === '--max-skipped') max = argv[++i] ?? '';
    else folders.push(argv[i]);
  }

  if (max !== null) {
    if (!/^\d+$/.test(max)) {
      console.error(`test-skips: --max-skipped needs a whole number, not '${max}'`);
      return 2;
    }

    max = Number(max);
  }

  const files = folders.flatMap(trxFiles);
  if (files.length === 0) {
    console.error(`test-skips: no .trx file under ${folders.join(', ') || '(no folder given)'}: the run wrote no results`);
    return 1;
  }

  const all = files.flatMap((f) => results(fs.readFileSync(f, 'utf8')));
  const groups = skipsByReason(all);
  const skipped = groups.reduce((n, [, names]) => n + names.length, 0);
  const ran = all.filter((r) => r.outcome !== 'NotExecuted').length;
  for (const [reason, names] of groups) console.log(`${String(names.length).padStart(5)}  ${reason}`);
  console.log(`test-skips: ${skipped} skipped, ${ran} ran, in ${files.length} result file(s)`);
  if (summary) {
    const rows = groups.map(([reason, names]) => `| ${names.length} | ${reason.replace(/\\/g, '\\\\').replace(/\|/g, '\\|').replace(/\s+/g, ' ')} |`);
    fs.appendFileSync(summary, [`### Skipped tests: ${skipped} (of ${skipped + ran})`, '', '| Tests | Reason |', '| ---: | --- |', ...rows, ''].join('\n') + '\n');
  }

  if (max !== null && skipped > max) {
    console.error(`test-skips: ${skipped} skipped, more than the ${max} this run allows`);
    return 1;
  }

  return 0;
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  process.exitCode = main(process.argv.slice(2));
}
