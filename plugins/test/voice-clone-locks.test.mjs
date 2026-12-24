// The voice-clone plugin installs only what its lists name, with a sha256 each, and only after a person allowed it (security finding 177).
// Run: node --test plugins/test/voice-clone-locks.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { problemsOf } from '../../tools/lock-voice-clone.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const H = `--hash=sha256:${'a'.repeat(64)}`;

test('the lists in the repository are complete', () => {
  assert.match(execFileSync(process.execPath, [path.join(root, 'tools', 'lock-voice-clone.mjs'), '--check'], { encoding: 'utf8' }), /ok/);
});

test('a loose version, a package without a hash, an option or a missing first package is a problem', () => {
  assert.deepEqual(problemsOf('x', `# made\na==1 \\\n    ${H}\nb==2+cu124 ; python_version < '3.12' \\\n    ${H}\n`, 'a==1\n'), []);
  assert.equal(problemsOf('x', `a>=1 ${H}\n`).length, 1);
  assert.equal(problemsOf('x', `a ${H}\n`).length, 1);
  assert.equal(problemsOf('x', 'a==1\n').length, 1);
  assert.equal(problemsOf('x', `a==1 --hash=sha256:abc\n`).length, 1);
  assert.equal(problemsOf('x', `--index-url https://example.invalid\na==1 ${H}\n`).length, 1);
  assert.equal(problemsOf('x', `a==1 ${H} --global-option=x\n`).length, 1);
  assert.equal(problemsOf('x', `a==1 ${H}\n`, 'a==2\n').length, 1);
  assert.equal(problemsOf('x', '# nothing\n').length, 1);
});

test('the permission is off by default and never a part of the toolprint', () => {
  const schema = JSON.parse(fs.readFileSync(path.join(root, 'plugins', 'voice-clone', 'plugin.json'), 'utf8')).settings.schema;
  assert.equal(schema.properties.allowDownloads.default, false);
  assert.equal(schema.properties.allowDownloads['x-toolprint'], false);
});

test('the worker has no other way to install or fetch', () => {
  const worker = fs.readFileSync(path.join(root, 'plugins', 'voice-clone', 'worker.py'), 'utf8');
  assert.equal(worker.match(/"pip"/g).length, 1);
  assert.equal(worker.match(/install_dependencies\(\[\*exact,/g).length, 2);   // both with --require-hashes
  assert.match(worker, /exact = \["--require-hashes", "--no-deps", "--only-binary", ":all:"\]/);
  assert.match(worker, /WHISPER = \("[^"]+", "[0-9a-f]{40}"\)/);
  assert.doesNotMatch(worker, /WhisperModel\("/);   // by folder, never by name: a name is the newest state of the page
});
