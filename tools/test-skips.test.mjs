// #2523: the skip report counts skipped tests by reason, and fails when a run wrote no results.
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import { results, skipsByReason } from './test-skips.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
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
    assert.equal(run(path.join(dir, 'r'), '--max-skipped').code, 2);   // no number: an error, never a silent "no limit"
    assert.equal(run(path.join(dir, 'r'), '--max-skipped', 'x').code, 2);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('a reason with a backslash before a pipe stays in its own cell of the summary table', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'test-skips-'));
  try {
    const odd = trx.replace('set X=1 to run', 'path a\\|b and \\p and |');
    fs.writeFileSync(path.join(dir, 'a.trx'), odd);
    const summary = path.join(dir, 'summary.md');
    execFileSync(process.execPath, [path.join(here, 'test-skips.mjs'), dir, '--summary', summary], { encoding: 'utf8', stdio: 'pipe' });
    const row = fs.readFileSync(summary, 'utf8').split('\n').find((l) => l.includes('path a'));
    assert.equal(row, '| 1 | path a\\\\\\|b and \\\\p and \\| |');
    assert.equal(row.replace(/\\./g, '').split('|').length - 1, 3);   // only the three pipes of the table are not escaped
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('the command runs from a folder whose path has a space', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'test skips '));
  try {
    fs.mkdirSync(path.join(dir, 'tools'));
    fs.copyFileSync(path.join(here, 'test-skips.mjs'), path.join(dir, 'tools', 'test-skips.mjs'));
    fs.writeFileSync(path.join(dir, 'a.trx'), trx);
    const out = execFileSync(process.execPath, [path.join(dir, 'tools', 'test-skips.mjs'), dir], { encoding: 'utf8', stdio: 'pipe' });
    assert.match(out, /4 skipped, 2 ran/);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

// ---- what a run of the public CI says (ci.yml, release.yml): the scripts of the steps run here with a stand-in dotnet and gh ----

const has = (program) => spawnSync(program, ['--version']).status === 0;
const noShell = process.platform === 'win32' || !has('bash') ? 'needs bash with Unix programs' : false;

/** The text of a workflow: under public-root/ in the private repository, in its own place in the public one. */
const workflow = (name) => fs.readFileSync([path.join(here, '..', 'public-root', '.github', 'workflows', name), path.join(here, '..', '.github', 'workflows', name)]
  .find((f) => fs.existsSync(f)), 'utf8').replaceAll('\r\n', '\n');

/** The script of the `run: |` of the step with this name. */
function stepScript(text, step) {
  const lines = text.split('\n');
  const at = lines.findIndex((l) => l.trim() === `- name: ${step}`);
  assert.ok(at >= 0, `there is a step "${step}"`);
  const run = lines.findIndex((l, i) => i > at && l.trim() === 'run: |');
  const indent = lines[run].search(/\S/) + 2;
  const end = lines.findIndex((l, i) => i > run && l.trim() && l.search(/\S/) < indent);
  return lines.slice(run + 1, end < 0 ? undefined : end).map((l) => l.slice(indent)).join('\n');
}

/** Runs a script in a new folder with these stand-in programs first in the path; gives the exit code, the output and the run summary. */
function runStep(script, programs, env, prepare = () => {}) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'ci-step-'));
  try {
    const bin = path.join(dir, 'bin');
    fs.mkdirSync(bin);
    for (const [name, text] of Object.entries(programs)) fs.writeFileSync(path.join(bin, name), `#!/bin/bash\n${text}\n`, { mode: 0o755 });
    prepare(dir);
    const summary = path.join(dir, 'summary.md');
    const run = spawnSync('bash', ['-e', '-c', script], {
      cwd: dir, encoding: 'utf8', timeout: 60000, env: { ...process.env, PATH: `${bin}:${process.env.PATH}`, GITHUB_STEP_SUMMARY: summary, ...env },
    });
    return { code: run.status, out: run.stdout + run.stderr, summary: fs.existsSync(summary) ? fs.readFileSync(summary, 'utf8') : '' };
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
}

test('a red test project does not hide the projects behind it: all run, and the job names the red ones', { skip: noShell }, () => {
  const script = stepScript(workflow('ci.yml'), 'Test this group of test projects');
  const projects = ['Engine', 'Audio', 'Plugins'].map((p) => `Ample.${p}.Tests`);
  const prepare = (dir) => projects.forEach((p) => {
    fs.mkdirSync(path.join(dir, 'tests', p), { recursive: true });
    fs.writeFileSync(path.join(dir, 'tests', p, `${p}.csproj`), '');
  });
  const dotnet = 'echo "ran $2"; for r in $RED; do [[ "$2" == *"/$r.csproj" ]] && exit 1; done; exit 0';
  const red = runStep(script, { dotnet }, { GROUP: 'engine', RED: 'Ample.Engine.Tests Ample.Plugins.Tests' }, prepare);
  for (const p of projects) assert.match(red.out, new RegExp(`ran tests/${p}/`), `${p} ran`);
  assert.match(red.out, /::error::Red test projects: Ample\.Engine\.Tests Ample\.Plugins\.Tests\n/);
  assert.equal(red.code, 1);
  const green = runStep(script, { dotnet }, { GROUP: 'engine', RED: '' }, prepare);
  assert.equal(green.code, 0);
  assert.doesNotMatch(green.out, /::error::/);
});

test('a release says how the UI tests and the check of the sources stood, and neither decides', { skip: noShell || (has('jq') ? false : 'needs jq') }, () => {
  const text = workflow('release.yml');
  const script = stepScript(text, 'Read the result and record it');
  // gh api <address> --jq <expression>: the answer of the workflow in the address, through jq
  const gh = '[[ "$2" == *ui-tests.yml* ]] && data="$UI" || data="$CI_RUNS"; [[ -z "$data" ]] && exit 1; jq -r "$4" <<< "$data"';
  const runs = (...list) => JSON.stringify({ workflow_runs: list.map(([event, status, conclusion], i) => ({ event, status, conclusion, created_at: `2026-01-0${i + 1}`, html_url: `run${i + 1}` })) });
  const state = (ci, ui, note = '') => runStep(script, { gh }, { REPO: 'a/b', SHA: 'abc', RETEST: note, CI_RUNS: ci, UI: ui });
  const green = runs(['push', 'completed', 'success']);
  const redUi = state(green, runs(['push', 'completed', 'failure'], ['pull_request', 'completed', 'success']));
  assert.equal(redUi.code, 0, redUi.out);
  assert.match(redUi.summary, /result: \*\*success\*\* \(run1\)\n- UI tests, .*: failure \(run1\)/);
  assert.match(state(green, runs(['schedule', 'in_progress', null])).summary, /UI tests, .*: in_progress \(run1\)/);
  assert.match(state(green, runs()).summary, /UI tests, .*: missing/);
  const unread = state(green, '');   // a question that fails is no reason to stop
  assert.equal(unread.code, 0, unread.out);
  assert.match(unread.summary, /UI tests, .*: unknown \(not read\)/);
  // what decides is as it was: a red "Build and test" stops without a note, and goes on with one
  const redCi = runs(['push', 'completed', 'failure']);
  assert.equal(state(redCi, green).code, 1);
  const noted = state(redCi, green, 'ran it again: 5 of 5; ok by the owner');
  assert.equal(noted.code, 0);
  assert.match(noted.summary, /> ran it again: 5 of 5/);

  const say = stepScript(text, 'Say how the check of the sources stood');
  const failed = runStep(say, {}, { CHECK: 'failure' });
  assert.equal(failed.code, 0);
  assert.match(failed.summary, /\*\*failure\*\*/);
  assert.match(failed.out, /::warning::Check the sources is 'failure'/);
  assert.doesNotMatch(runStep(say, {}, { CHECK: 'success' }).out, /::warning::/);
  const draft = text.slice(text.indexOf('\n  draft:'));
  assert.match(draft, /\n    needs: \[[^\]]*\bcheck\b/, 'the draft waits for the check, or its result is empty');
  assert.doesNotMatch(draft.match(/\n    if: .*/)[0], /needs\.check\b/, 'and is not held back by it (owner, 2026-11-06)');
});
