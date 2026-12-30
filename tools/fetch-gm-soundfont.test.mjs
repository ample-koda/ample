import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

// #2522: the browser jobs ran in the Playwright container, which has no unzip, and fetch-gm-soundfont.mjs unpacks the demo packs with it: every shard
// ended before the first browser test. This guard reads the programs the script starts on Linux and checks that every container job that runs the
// script installs each of them first.
const ROOT = dirname(dirname(fileURLToPath(import.meta.url)));
const SCRIPT = readFileSync(join(ROOT, 'tools', 'fetch-gm-soundfont.mjs'), 'utf8');

/**
 * The programs the script starts off Windows: the program named first in every child_process call that is not the Windows branch. The file form
 * (execFileSync, execFile, spawnSync, spawn: the program is the first argument) and the shell form (execSync, exec: the program is the first word of the
 * command) both count, so a new call of any kind is seen (#2522 review).
 */
export function linuxPrograms(script) {
  const calls = [
    /(?<![.\w])(?:execFileSync|execFile|spawnSync|spawn)\(\s*['"`]([a-z0-9._-]+)['"`]/g,
    /(?<![.\w])(?:execSync|exec)\(\s*['"`]([a-z0-9._-]+)/g,
  ];
  const found = new Set();
  for (const line of script.split(/\r?\n/)) {
    for (const pattern of calls) {
      for (const call of line.matchAll(pattern)) {
        const windowsOnly = line.includes("process.platform === 'win32'") && line.indexOf(call[0]) < line.indexOf(' else ');
        if (!windowsOnly) found.add(call[1]);
      }
    }
  }
  return [...found].sort();
}

/** The jobs of a workflow file, each as its name and its text (top-level keys under jobs:, two spaces in). */
export function jobsOf(workflow) {
  const lines = workflow.split(/\r?\n/);
  const start = lines.findIndex((l) => /^jobs:\s*$/.test(l));
  if (start < 0) return [];
  const jobs = [];
  for (let i = start + 1; i < lines.length; i++) {
    const head = /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(lines[i]);
    if (head) jobs.push({ name: head[1], lines: [] });
    else if (/^\S/.test(lines[i])) break;
    else if (jobs.length) jobs.at(-1).lines.push(lines[i]);
  }
  return jobs.map((j) => ({ name: j.name, text: j.lines.join('\n') }));
}

/** The problems of one workflow: a container job that runs the script before it installs a program the script needs. */
export function missingTools(workflow, programs) {
  const problems = [];
  for (const job of jobsOf(workflow)) {
    if (!/^ {4}container:/m.test(job.text)) continue;
    // the step that runs it (a cache key also names the file, as hashFiles(...), before the install)
    const run = job.text.search(/run:[^\n]*\btools\/fetch-gm-soundfont\.mjs/);
    if (run < 0) continue;
    const before = job.text.slice(0, run);
    for (const program of programs) {
      if (!new RegExp(`apt-get install[^\\n]*\\b${program}\\b`).test(before)) problems.push(`${job.name}: installs no ${program} before tools/fetch-gm-soundfont.mjs`);
    }
  }
  return problems;
}

test('the script starts unzip off Windows (the demo packs)', () => {
  assert.deepEqual(linuxPrograms(SCRIPT), ['unzip']);
});

test('every kind of child_process call counts, the Windows branch does not', () => {
  const script = [
    "execFileSync('unzip', ['-q'])",
    'spawnSync("tar", ["-x"])',
    "const child = spawn(`curl`, [url]);",
    "execSync('xz -d file.xz')",
    "exec(\"7z x a.7z\", done)",
    "execFile('zstd', ['-d'], done)",
    "if (process.platform === 'win32') execFileSync('powershell', []); else execFileSync('gzip', ['-d']);",
    "const m = /x/.exec('notaprogram');",
  ].join('\n');
  assert.deepEqual(linuxPrograms(script), ['7z', 'curl', 'gzip', 'tar', 'unzip', 'xz', 'zstd']);
});

test('every container job that runs the script installs the programs it starts first', () => {
  const folders = [join(ROOT, '.github', 'workflows'), join(ROOT, 'public-root', '.github', 'workflows')].filter((f) => existsSync(f));
  const problems = [];
  let checked = 0;
  for (const folder of folders) {
    for (const file of readdirSync(folder).filter((f) => f.endsWith('.yml'))) {
      const text = readFileSync(join(folder, file), 'utf8');
      if (text.includes('tools/fetch-gm-soundfont.mjs')) checked++;
      problems.push(...missingTools(text, linuxPrograms(SCRIPT)).map((p) => `${file} ${p}`));
    }
  }
  assert.ok(checked > 0, 'no workflow runs the script: the guard checks nothing');
  assert.deepEqual(problems, []);
});

test('a container job that runs the browser tests installs the encoder of the server first', () => {
  const folders = [join(ROOT, '.github', 'workflows'), join(ROOT, 'public-root', '.github', 'workflows')].filter((f) => existsSync(f));
  let checked = 0;
  for (const folder of folders) {
    for (const file of readdirSync(folder).filter((f) => f.endsWith('.yml'))) {
      for (const job of jobsOf(readFileSync(join(folder, file), 'utf8'))) {
        const run = job.text.search(/npx playwright test(?![^\n]*--list)/);
        if (!/^ {4}container:/m.test(job.text) || run < 0) continue;
        checked++;
        assert.match(job.text.slice(0, run), /apt-get install[^\n]*\bffmpeg\b/, `${file} ${job.name}: installs no ffmpeg, so Remix answers 503 on every MP3`);
      }
    }
  }
  assert.ok(checked > 0, 'no container job runs the browser tests: the guard checks nothing');
});

test('the check sees a container job without the install and passes one with it', () => {
  const head = `jobs:\n  shard:\n    runs-on: ubuntu-24.04\n    container:\n      image: x\n    steps:\n      - with:\n          key: k-\${{ hashFiles('tools/fetch-gm-soundfont.mjs') }}\n`;
  const job = (install) => `${head}${install}      - run: node tools/fetch-gm-soundfont.mjs --download --into\n`;
  assert.deepEqual(missingTools(job(''), ['unzip']), ['shard: installs no unzip before tools/fetch-gm-soundfont.mjs']);
  assert.deepEqual(missingTools(job('      - run: apt-get install -y unzip\n'), ['unzip']), []);
  // a job on a plain runner (ubuntu has unzip) is not a container job
  assert.deepEqual(missingTools('jobs:\n  test:\n    runs-on: ubuntu-24.04\n    steps:\n      - run: node tools/fetch-gm-soundfont.mjs --download\n', ['unzip']), []);
});

test('a pack that cannot be fetched fails only that pack, and a pack that fails once is tried again', async () => {
  const { fetchEach } = await import('./fetch-gm-soundfont.mjs');
  const tries = new Map();
  const pauses = [];
  const lines = [];
  const result = await fetchEach(['free/a', 'free/broken', 'free/flaky', 'free/z'], async (entry) => {
    tries.set(entry, (tries.get(entry) ?? 0) + 1);
    if (entry === 'free/broken') throw new Error('download failed (502)');
    if (entry === 'free/flaky' && tries.get(entry) === 1) throw new Error('socket hang up');
    return 'installed';
  }, { attempts: 3, pause: async (ms) => { pauses.push(ms); }, log: (line) => lines.push(line) });
  assert.deepEqual(result.installed, ['free/a: installed', 'free/flaky: installed', 'free/z: installed']);
  assert.deepEqual(result.failed, [{ entry: 'free/broken', reason: 'download failed (502)' }]);
  assert.deepEqual([...tries], [['free/a', 1], ['free/broken', 3], ['free/flaky', 2], ['free/z', 1]]);
  assert.deepEqual(pauses, [2000, 4000, 2000]);
  assert.equal(lines.length, 3);
});

test('the cache paths of the demo packs are the pack folders and their digest markers', async () => {
  const { packCachePaths } = await import('./fetch-gm-soundfont.mjs');
  assert.deepEqual(packCachePaths(['free/tr-808', 'licensed/x'], 'audio-packs'),
    ['audio-packs/free/tr-808', 'audio-packs/free/tr-808.sha256', 'audio-packs/licensed/x', 'audio-packs/licensed/x.sha256']);
});
