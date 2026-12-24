// The commands of the extension must hand the tool its arguments as a list, never as a line for a shell (finding SA-17).
// Plain node tests: no VS Code needed. Run: node --test editors/vscode/test/commands.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.join(here, '..');
const { invocation } = createRequire(import.meta.url)(path.join(root, 'commands.js'));
const manifest = JSON.parse(fs.readFileSync(path.join(root, 'package.json'), 'utf8'));
const source = fs.readFileSync(path.join(root, 'extension.js'), 'utf8');

const hostile = [
  '$(touch PWNED).amplet', '`touch PWNED`.amplet', '"; touch PWNED; ".amplet', "'; touch PWNED; '.amplet",
  'a & touch PWNED & .amplet', 'a | touch PWNED.amplet', '$(Get-Process).amplet', 'a%PATH%b.amplet', 'new\nline.amplet', 'with space.amplet',
];

test('a song name stays one argument whatever it contains', () => {
  for (const name of hostile) {
    const file = path.join('/work/songs', name);
    assert.deepEqual(invocation('build', 'ample', file), { command: 'ample', args: ['build', file] }, name);
  }
});

test('a name that starts with a dash is not read as an option', () => {
  assert.deepEqual(invocation('build', 'ample', '-v.amplet').args, ['build', './-v.amplet']);
  assert.deepEqual(invocation('build', 'ample', '--help').args, ['build', './--help']);
});

test('no file means the current folder, and the other commands have fixed arguments', () => {
  assert.deepEqual(invocation('build', 'ample', undefined).args, ['build', '.']);
  assert.deepEqual(invocation('build', 'ample', '').args, ['build', '.']);
  assert.deepEqual(invocation('help', 'ample').args, ['serve', '--no-browser']);
  assert.deepEqual(invocation('history', 'ample').args, ['history', 'log']);
});

test('an empty command or an unknown kind is refused', () => {
  assert.throws(() => invocation('build', '', 'a.amplet'));
  assert.throws(() => invocation('build', '   ', 'a.amplet'));
  assert.throws(() => invocation('build', undefined, 'a.amplet'));
  assert.throws(() => invocation('format-disk', 'ample'));
});

test('the extension never types a line into a terminal', () => {
  const code = source.replace(/\/\/.*$/gm, '');
  assert.doesNotMatch(code, /sendText|createTerminal|ShellExecution|child_process|\bexec(Sync)?\(|\bspawn(Sync)?\(/);
  assert.match(code, /ProcessExecution/);
});

test('the commands check that the folder is trusted before they run anything', () => {
  const run = source.slice(source.indexOf('function run('), source.indexOf('async function activate'));
  assert.ok(run.indexOf('isTrusted') >= 0 && run.indexOf('isTrusted') < run.indexOf('executeTask'));
});

test('the program and its arguments can only come from the user settings, and untrusted folders are declared limited', () => {
  const props = manifest.contributes.configuration.properties;
  assert.equal(props['ample.server.command'].scope, 'machine');
  assert.equal(props['ample.server.args'].scope, 'machine');
  assert.equal(manifest.capabilities.untrustedWorkspaces.supported, 'limited');
  assert.ok(manifest.capabilities.untrustedWorkspaces.description.length > 20);
});
