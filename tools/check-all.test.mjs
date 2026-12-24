// check-all checks the repository it lives in, whatever that folder is called, and not a folder called "ample" next to it.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

const script = new URL('./check-all.sh', import.meta.url);
const slash = (text) => text.split(String.fromCharCode(92)).join('/');   // the paths of bash have slashes
const hasBash = spawnSync('bash', ['--version'], { encoding: 'utf8' }).status === 0;

test('check-all.sh names its own root and uses nothing of a neighbouring folder called ample', { skip: !hasBash }, () => {
  const base = fs.mkdtempSync(path.join(os.tmpdir(), 'check-all-'));
  try {
    for (const folder of ['other-name', 'ample']) {
      fs.mkdirSync(path.join(base, folder, 'tools'), { recursive: true });
      fs.copyFileSync(script, path.join(base, folder, 'tools', 'check-all.sh'));
    }
    const run = spawnSync('bash', ['other-name/tools/check-all.sh', '--skip-tests'], { cwd: base, encoding: 'utf8', timeout: 60000 });
    const output = `${run.stdout}\n${run.stderr}`;
    const own = slash(path.join(base, 'other-name'));
    const decoy = slash(path.join(base, 'ample'));
    assert.ok(output.includes(`check-all: repository root`), 'it says which root it uses');
    assert.ok(output.includes(own.slice(own.indexOf('check-all-'))), 'the root is the folder of the script');
    assert.ok(!output.includes(decoy.slice(decoy.indexOf('check-all-'))), 'the decoy folder is not touched');
    assert.notEqual(run.status, 0, 'there is no solution in the test folder: it stops');
  } finally {
    // failed once on Windows with EPERM, cause not known: it tries again for some 6 seconds, and then that error comes out
    fs.rmSync(base, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 });
  }
});

test('check-all.sh and check-all.ps1 run dotnet format --verify-no-changes (a scripted edit of C# is checked before the release)', () => {
  const sh = fs.readFileSync(script, 'utf8'), ps = fs.readFileSync(new URL('./check-all.ps1', import.meta.url), 'utf8');
  for (const [name, text] of [['check-all.sh', sh], ['check-all.ps1', ps]]) {
    const line = text.split('\n').find((l) => l.includes('dotnet format') && !l.trimStart().startsWith('#'));
    assert.ok(line, `${name} runs dotnet format`);
    assert.ok(line.includes('--verify-no-changes'), `${name}: --verify-no-changes`);
  }
});

test('check-all builds Serendipity with warnings as errors (it is not in the solution), in both scripts', () => {
  const sh = fs.readFileSync(script, 'utf8'), ps = fs.readFileSync(new URL('./check-all.ps1', import.meta.url), 'utf8');
  for (const [name, text] of [['check-all.sh', sh], ['check-all.ps1', ps]]) {
    const line = text.split('\n').find((l) => l.includes('dotnet build') && l.toLowerCase().includes('serendipity'));
    assert.ok(line, `${name} has a Serendipity build step`);
    for (const flag of ['-warnaserror', '-p:Experimental=true', '-p:EnableWindowsTargeting=true']) assert.ok(line.includes(flag), `${name}: ${flag}`);
  }
});

test('check-all runs every generator that has a --check, in both scripts (a merge that takes one side of a generated file makes nothing again)', () => {
  const tools = new URL('.', import.meta.url);
  const sh = fs.readFileSync(script, 'utf8'), ps = fs.readFileSync(new URL('./check-all.ps1', import.meta.url), 'utf8');
  const candidates = [...fs.readdirSync(tools).filter((f) => /^(gen-.*|spec-marker|vectors-sync)\.mjs$/.test(f)), 'guide/build.mjs'];
  const withCheck = candidates.filter((f) => fs.existsSync(new URL(f, tools))
    && /\.includes\(\s*'--check'\s*\)/.test(fs.readFileSync(new URL(f, tools), 'utf8')));
  // the public tree has fewer generators (some are of private corpora): 11 there, more here; the floor keeps a broken scan from passing with none
  assert.ok(withCheck.length >= 10, `found ${withCheck.length} generators with --check`);
  for (const f of withCheck) {
    const name = f.replace(/\.mjs$/, '');
    // the scripts name it as tools/<name>.mjs ... --check, or in their generator list
    const named = (text, list) => new RegExp(`${name.replace('/', '[\\\\/]+')}\\.mjs['"]?\\)? --check`).test(text) || list.includes(name);
    const shList = (sh.match(/for generator in ([^;]*);/) ?? ['', ''])[1].replace(/\\\n/g, ' ').split(/\s+/);
    const psList = [...((ps.match(/\$generators = @\(([^)]*)\)/) ?? ['', ''])[1]).matchAll(/'([^']+)'/g)].map((m) => m[1].replaceAll('\\', '/'));
    assert.ok(named(sh, shList), `check-all.sh runs ${f} --check`);
    assert.ok(named(ps, psList), `check-all.ps1 runs ${f} --check`);
  }
});

// Every node guard that one of the two scripts runs, the other runs too (#2515, #2709): check-all.ps1 had lost seven of them without anyone seeing it.
// A guard that only one script may run goes in `onlyIn` with the reason; nothing else is excused.
const onlyIn = {
  sh: {},
  ps1: {},
};
const mustRun = [
  'tools/check-lesson-guards.mjs', 'tools/check-lesson-guards.test.mjs', 'tools/lessons.mjs', 'tools/lessons.test.mjs',
  'tools/check-sample-math.mjs', 'tools/check-sample-math.test.mjs',
  'tools/check-sample-math-js.mjs', 'tools/check-sample-math-js.test.mjs', 'tools/check-worklet-garbage.mjs', 'tools/check-worklet-garbage.test.mjs',
  'tools/exact-songs.mjs', 'tools/exact-songs.test.mjs', 'tools/old-songs.mjs', 'tools/publish/scan.test.mjs', 'tools/publish/verify-tree.test.mjs', 'tools/test-skips.test.mjs',
  'web/lib/test/lite-allowlist.test.mjs', 'web/lib/test/twin-vectors.test.mjs', 'tools/check-twin-vectors.mjs', 'tools/check-twin-vectors.test.mjs',
];

/** The node files a script runs: every `tools/`, `web/`, `faer/` or `editors/` path ending in .mjs, plus the names in its generator list (tools/<name>.mjs). */
function nodeFilesOf(text, generators) {
  const found = new Set([...text.matchAll(/\b(?:tools|web|faer|editors)[\\/][\w.\\/-]*?\.mjs\b/g)].map((m) => m[0].replaceAll('\\', '/')));
  for (const g of generators) found.add(`tools/${g.replaceAll('\\', '/')}.mjs`);
  return found;
}
const scripts = () => {
  const sh = fs.readFileSync(script, 'utf8'), ps = fs.readFileSync(new URL('./check-all.ps1', import.meta.url), 'utf8');
  const shGenerators = (sh.match(/for generator in ([^;]*);/) ?? ['', ''])[1].replace(/\\\n/g, ' ').split(/\s+/).filter(Boolean);
  const psGenerators = [...((ps.match(/\$generators = @\(([^)]*)\)/) ?? ['', ''])[1]).matchAll(/'([^']+)'/g)].map((m) => m[1]);
  return { sh: nodeFilesOf(sh, shGenerators), ps1: nodeFilesOf(ps, psGenerators) };
};

test('check-all.sh and check-all.ps1 run the same node guards, except what onlyIn names with a reason', () => {
  const { sh, ps1 } = scripts();
  assert.ok(sh.size > 30 && ps1.size > 30, `the parser found ${sh.size} and ${ps1.size} node files`);
  const missingInPs1 = [...sh].filter((f) => !ps1.has(f) && !(f in onlyIn.sh));
  const missingInSh = [...ps1].filter((f) => !sh.has(f) && !(f in onlyIn.ps1));
  assert.deepEqual(missingInPs1, [], 'run by check-all.sh, not by check-all.ps1');
  assert.deepEqual(missingInSh, [], 'run by check-all.ps1, not by check-all.sh');
});

test('every onlyIn entry has a reason and is a real difference (a stale entry is removed)', () => {
  const { sh, ps1 } = scripts();
  for (const [side, entries] of Object.entries(onlyIn)) {
    for (const [file, reason] of Object.entries(entries)) {
      assert.ok(typeof reason === 'string' && reason.length > 15, `${side} ${file} needs a reason`);
      const [own, other] = side === 'sh' ? [sh, ps1] : [ps1, sh];
      assert.ok(own.has(file) && !other.has(file), `${file} is not a difference any more: remove it from onlyIn.${side}`);
    }
  }
});

test('the guards of #2515 and the Lite allowlist test run in both scripts', () => {
  const { sh, ps1 } = scripts();
  for (const f of mustRun) {
    assert.ok(sh.has(f), `check-all.sh runs ${f}`);
    assert.ok(ps1.has(f), `check-all.ps1 runs ${f}`);
  }
});
