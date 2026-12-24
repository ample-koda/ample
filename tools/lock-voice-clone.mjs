// Makes the fixed package lists of the voice-clone plugin (plugins/voice-clone/requirements/*.txt) from the first packages in the *.in files next to them:
// one version of every package, with the sha256 of each of its files, for Python 3.11 to 3.13 (security finding 177).
//
//   node tools/lock-voice-clone.mjs           make the lists again (needs uv, PyPI and download.pytorch.org)
//   node tools/lock-voice-clone.mjs --check   read the lists only: every package has one version and a hash (no network; check-all runs this)
//
// Change a version in an .in file, run this, install every engine once with the plugin and listen to it: new versions can change the voice.
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const ENGINES = ['xtts', 'qwen3', 'chatterbox'];
const folder = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'plugins', 'voice-clone', 'requirements');
const CUDA_INDEX = 'https://download.pytorch.org/whl/cu124';
const HASH = /--hash=sha256:[0-9a-f]{64}(?![0-9a-f])/g;

/** What is wrong with a list: a package without an exact version or without a hash, a line pip would read as an option, or a first package that is not in it. */
export function problemsOf(name, text, wanted = '') {
  const problems = [];
  const entries = text.replace(/\r/g, '').replace(/ \\\n\s*/g, ' ').split('\n').filter((l) => l.trim() && !l.startsWith('#'));
  for (const entry of entries) {
    const first = entry.split(' ')[0];
    if (!/^[A-Za-z0-9][A-Za-z0-9._-]*==[A-Za-z0-9.+!_]+$/.test(first)) problems.push(`${name}: "${first}" is not one version of a package`);
    else if (!entry.match(HASH)) problems.push(`${name}: ${first} has no sha256`);
    if (/\s--(?!hash=sha256:)/.test(entry)) problems.push(`${name}: ${first} has an option`);
  }
  if (!entries.length) problems.push(`${name}: empty`);
  for (const line of wanted.split(/\r?\n/).filter(Boolean)) {
    if (!entries.some((e) => e.split(' ')[0] === line)) problems.push(`${name}: ${line} of the .in file is not in the list (run node tools/lock-voice-clone.mjs)`);
  }
  return problems;
}

function lockEngine(name) {
  const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-voice-lock-'));
  try {
    const wanted = fs.readFileSync(path.join(folder, `${name}.in`), 'utf8').split(/\r?\n/).filter(Boolean);
    const project = ['[project]', 'name = "voice-lock"', 'version = "0"', 'requires-python = ">=3.11,<3.14"', `dependencies = ${JSON.stringify(wanted)}`, ''];
    fs.writeFileSync(path.join(temp, 'pyproject.toml'), project.join('\n'));
    execFileSync('uv', ['lock', '-q'], { cwd: temp, stdio: 'inherit' });
    const format = ['--frozen', '--no-emit-project', '--no-annotate', '--no-header', '--format', 'requirements-txt'];
    const text = execFileSync('uv', ['export', '-q', ...format], { cwd: temp, encoding: 'utf8', maxBuffer: 1 << 26 });
    fs.writeFileSync(path.join(folder, `${name}.txt`), `# Made by tools/lock-voice-clone.mjs from the first packages in requirements/${name}.in. Do not edit: `
      + `every package has one version and the sha256 of its files.\n${text}`);
  } finally { fs.rmSync(temp, { recursive: true, force: true }); }
}

async function lockCuda() {
  let text = `# Made by tools/lock-voice-clone.mjs: the CUDA builds of PyTorch (index ${CUDA_INDEX}), installed before the list of the engine.\n`;
  const wanted = fs.readFileSync(path.join(folder, 'xtts.in'), 'utf8').split(/\r?\n/);
  for (const name of ['torch', 'torchaudio']) {
    const version = wanted.find((l) => l.startsWith(`${name}==`)).split('==')[1];
    const response = await fetch(`${CUDA_INDEX}/${name}/`);
    if (!response.ok) throw new Error(`${CUDA_INDEX}/${name}/: ${response.status}`);
    const page = await response.text();
    const file = new RegExp(`${name}-${version.replaceAll('.', '\\.')}%2Bcu124-cp31[123]-cp31[123]-(?:win_amd64|linux_x86_64)\\.whl#sha256=([0-9a-f]{64})`, 'g');
    const hashes = [...new Set([...page.matchAll(file)].map((m) => m[1]))].sort();
    if (hashes.length !== 6) throw new Error(`${name} ${version}+cu124: ${hashes.length} files found, 6 expected (3 Pythons, Windows and Linux)`);
    text += `${name}==${version}+cu124 \\\n${hashes.map((h) => `    --hash=sha256:${h}`).join(' \\\n')}\n`;
  }
  fs.writeFileSync(path.join(folder, 'cuda.txt'), text);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  if (!process.argv.includes('--check')) {
    for (const name of ENGINES) { console.log(`locking ${name}`); lockEngine(name); }
    console.log('reading the CUDA builds');
    await lockCuda();
  }
  const read = (file) => fs.readFileSync(path.join(folder, file), 'utf8');
  const problems = [...ENGINES.flatMap((name) => problemsOf(name, read(`${name}.txt`), read(`${name}.in`))), ...problemsOf('cuda', read('cuda.txt'))];
  for (const p of problems) console.error(p);
  if (problems.length) process.exit(1);
  console.log('lock-voice-clone: ok');
}
