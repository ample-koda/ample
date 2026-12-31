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

/** A folder with stand-ins for the programs that check-all starts: they do nothing, fail on the word RED and write in new.txt on the word TOUCH. Gives an environment that finds them first. */
function standIns(bin, red = 'no such word', touch = 'no such word') {
  fs.mkdirSync(bin, { recursive: true });
  for (const program of ['dotnet', 'node', 'npx']) {
    fs.writeFileSync(path.join(bin, program), `#!/bin/sh\ncase "${program} $*" in *"$RED"*) exit 3 ;; *"$TOUCH"*) echo more >> new.txt ;; esac\nexit 0\n`, { mode: 0o755 });
  }
  return { ...process.env, PATH: `${bin}:${process.env.PATH}`, RED: red, TOUCH: touch };
}

/** check-all in a small git repository of its own, with the stand-ins. */
function runCheckAll(name, start, { args = [], red = 'no such word', touch = 'no such word', dirty = false } = {}) {
  const base = fs.mkdtempSync(path.join(os.tmpdir(), 'check-all-'));
  try {
    const repo = path.join(base, 'repo');
    fs.mkdirSync(path.join(repo, 'tools'), { recursive: true });
    fs.copyFileSync(new URL(name, import.meta.url), path.join(repo, 'tools', name));
    const git = (...a) => spawnSync('git', ['-c', 'user.name=t', '-c', 'user.email=t@localhost', ...a], { cwd: repo, encoding: 'utf8' }).stdout.trim();
    git('init', '-q');
    git('add', '.');
    git('commit', '-q', '--no-gpg-sign', '-m', 'one');
    if (dirty) fs.writeFileSync(path.join(repo, 'new.txt'), 'x');
    const env = standIns(path.join(base, 'bin'), red, touch);
    const run = spawnSync(start[0], [...start.slice(1), path.join(repo, 'tools', name), ...args], { cwd: base, encoding: 'utf8', timeout: 60000, env });
    return { status: run.status, lines: `${run.stdout}${run.stderr}`.trim().split(/\r?\n/), head: git('rev-parse', 'HEAD') };
  } finally {
    fs.rmSync(base, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 });
  }
}

const pwsh = process.env.AMPLE_TEST_PWSH || 'pwsh';
/** PowerShell that runs next to the stand-ins: one that was installed as a dotnet tool starts through `dotnet`, and does nothing here. */
function pwshRuns() {
  const bin = fs.mkdtempSync(path.join(os.tmpdir(), 'check-all-bin-'));
  try { return spawnSync(pwsh, ['-NoProfile', '-Command', "'here'"], { encoding: 'utf8', env: standIns(bin) }).stdout?.trim() === 'here'; }
  finally { fs.rmSync(bin, { recursive: true, force: true }); }
}
const hasPwsh = process.platform !== 'win32' && pwshRuns();
for (const [name, start, missing] of [['check-all.sh', ['bash'], !hasBash], ['check-all.ps1', [pwsh, '-NoProfile', '-File'], !hasPwsh]]) {
  const skip = missing || process.platform === 'win32' ? `needs ${start[0]} and stand-in programs of a Unix shell` : false;
  test(`${name} says on its first and last line which commit it checked, and what it left out`, { skip }, () => {
    const clean = runCheckAll(name, start);
    assert.equal(clean.status, 0, clean.lines.join('\n'));
    assert.ok(clean.lines.includes(`check-all: commit ${clean.head}, clean`), `the commit at the start: ${clean.lines.join(' / ')}`);
    const last = clean.lines.at(-1);
    assert.ok(last.startsWith(`check-all: passed on commit ${clean.head}, clean; left out: `), last);
    for (const part of ['performance and chaos suites', 'Studio tests (Serendipity)', 'Playwright parity tests', 'VS Code grammar tests', 'CodeMirror']) {
      assert.ok(last.includes(part), `${part} in: ${last}`);
    }
    assert.ok(!last.includes('old-song corpus'), 'the old songs did run');

    const dirty = runCheckAll(name, start, { dirty: true });
    assert.ok(dirty.lines.at(-1).startsWith(`check-all: passed on commit ${dirty.head} with 1 changed or new file(s); left out: `), dirty.lines.at(-1));

    const red = runCheckAll(name, start, { red: 'dotnet format' });
    assert.notEqual(red.status, 0);
    assert.ok(!red.lines.some((l) => l.includes('check-all: passed')), 'a red run never says passed');

    // the file was changed before the run and changes again during it: as many changed files, other content
    const moved = runCheckAll(name, start, { dirty: true, touch: 'dotnet format' });
    assert.notEqual(moved.status, 0, moved.lines.at(-1));
    assert.ok(moved.lines.some((l) => l.includes('the files changed during the run')), moved.lines.at(-1));
    assert.ok(!moved.lines.some((l) => l.includes('check-all: passed')), 'a run on two trees never says passed');
  });
}

test('check-all.sh --skip-tests names the test projects and both song corpora as left out', { skip: !hasBash || process.platform === 'win32' }, () => {
  const last = runCheckAll('check-all.sh', ['bash'], { args: ['--skip-tests'] }).lines.at(-1);
  for (const part of ['test projects', 'old-song corpus', 'exact-song corpus', 'Playwright parity tests']) assert.ok(last.includes(part), `${part} in: ${last}`);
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

test('check-all checks the format of the Studio and its tests with Experimental, in both scripts (#2832)', () => {
  const sh = fs.readFileSync(script, 'utf8'), ps = fs.readFileSync(new URL('./check-all.ps1', import.meta.url), 'utf8');
  for (const [name, text] of [['check-all.sh', sh], ['check-all.ps1', ps]]) {
    const lines = text.split('\n');
    const line = lines.find((l) => /dotnet format "?\$part"? "?\$wpf_?file"? --verify-no-changes/i.test(l));
    assert.ok(line, `${name} checks the format of the WPF projects, style too`);
    const loop = lines.find((l) => /^\s*for(each)? .*Ample\.Serendipity/.test(l)) ?? '';
    for (const project of ['src/Ample.Serendipity', 'tests/Ample.Serendipity.Tests', 'tests/Ample.Serendipity.UiTests'])
      assert.ok(loop.includes(project), `${name}: ${project}`);
    assert.ok(lines.some((l) => /^\s*for(each)? .*whitespace.*style/.test(l)), `${name}: whitespace and style`);
    // without it Performance/ is not compiled, and the usings of it look unnecessary
    assert.ok(line.includes('Experimental=true') || text.includes("$env:Experimental = 'true'"), `${name}: Experimental`);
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
  'tools/exact-songs.mjs', 'tools/exact-songs.test.mjs', 'tools/old-songs.mjs', 'tools/publish/promote.mjs', 'tools/publish/scan.test.mjs',
  'tools/publish/verify-tree.test.mjs', 'tools/test-skips.test.mjs',
  'tools/check.mjs',   // mobile/tools/check.mjs: the mobile app (R7 of plan/android/review-2026-12-27)
  'web/lib/test/lite-allowlist.test.mjs', 'web/lib/test/twin-vectors.test.mjs', 'tools/check-twin-vectors.mjs', 'tools/check-twin-vectors.test.mjs',
  'tools/check-clip-note-readers.mjs', 'tools/check-clip-note-readers.test.mjs',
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

test('every project of the browser tests runs in check-all and in test:web, but the slow one', () => {
  const read = (name) => fs.readFileSync(new URL(name, import.meta.url), 'utf8');
  const names = [...read('../playwright.config.ts').matchAll(/\{ name: '([^']+)'/g)].map((m) => m[1]).filter((name) => name !== 'slow');
  assert.ok(names.includes('chromium') && names.includes('phone'), names.join(', '));
  for (const [where, text] of [['check-all.sh', read('./check-all.sh')], ['check-all.ps1', read('./check-all.ps1')], ['test:web', JSON.parse(read('../package.json')).scripts['test:web']]]) {
    for (const name of names) assert.ok(text.includes(`--project=${name}`), `${where} leaves out the project ${name}`);
  }
});
