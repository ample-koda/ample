// #2523: the skip report counts skipped tests by reason, and fails when a run wrote no results.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { results, skipsByReason } from './test-skips.mjs';

const here = path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1'));
const trx = `<?xml version="1.0" encoding="utf-8"?><TestRun><Results>
<UnitTestResult testName="A.Ran" outcome="Passed" />
<UnitTestResult testName="A.Win" outcome="NotExecuted"><Output><ErrorInfo><Message>Windows only: a junction &amp; more</Message></ErrorInfo></Output></UnitTestResult>
<UnitTestResult testName="A.Win2" outcome="NotExecuted"><Output><ErrorInfo><Message>Windows only: a junction &amp; more</Message></ErrorInfo></Output></UnitTestResult>
<UnitTestResult testName="A.Bench" outcome="NotExecuted"><Output><StdOut>set X=1 to run</StdOut></Output></UnitTestResult>
<UnitTestResult testName="A.Bare" outcome="NotExecuted"></UnitTestResult>
<UnitTestResult testName="A.Failed" outcome="Failed"><Output><ErrorInfo><Message>boom</Message></ErrorInfo></Output></UnitTestResult>
</Results></TestRun>`;

test('skipped results are grouped by their reason, the largest group first, and other outcomes are not counted', () => {
  const groups = skipsByReason(results(trx));
  assert.deepEqual(groups, [
    ['Windows only: a junction & more', ['A.Win', 'A.Win2']],
    ['(no reason given)', ['A.Bare']],
    ['set X=1 to run', ['A.Bench']],
  ]);
});

test('the command prints the counts, writes the summary, fails on no results and over the limit', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'test-skips-'));
  try {
    const run = (...args) => {
      try {
        return { code: 0, out: execFileSync(process.execPath, [path.join(here, 'test-skips.mjs'), ...args], { encoding: 'utf8', stdio: 'pipe' }) };
      } catch (e) {
        return { code: e.status, out: String(e.stdout) + String(e.stderr) };
      }
    };
    assert.equal(run(path.join(dir, 'none')).code, 1);   // no results is a failure, never "0 skipped"
    fs.mkdirSync(path.join(dir, 'r', 'deep'), { recursive: true });
    fs.writeFileSync(path.join(dir, 'r', 'deep', 'a.trx'), trx);
    const summary = path.join(dir, 'summary.md');
    const ok = run(path.join(dir, 'r'), '--summary', summary);
    assert.equal(ok.code, 0);
    assert.match(ok.out, /4 skipped, 2 ran, in 1 result file/);
    assert.match(fs.readFileSync(summary, 'utf8'), /### Skipped tests: 4 \(of 6\)[\s\S]*\| 2 \| Windows only: a junction & more \|/);
    assert.equal(run(path.join(dir, 'r'), '--max-skipped', '3').code, 1);
    assert.equal(run(path.join(dir, 'r'), '--max-skipped', '4').code, 0);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});
