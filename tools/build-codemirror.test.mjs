// The pins of the CodeMirror bundle build (#2799): an esbuild or a bundled package at another version than package-lock.json, or an input from
// outside the repository, is refused before a bundle is written or compared. These cases need no esbuild; the build itself runs in
// `node tools/build-codemirror.mjs --check` (check-all, where node_modules is installed).
import test from 'node:test';
import assert from 'node:assert/strict';
import { buildOptions, firstDifference, packageOf, pinProblems } from './build-codemirror.mjs';

const lock = { packages: {
  'node_modules/esbuild': { version: '0.28.2' },
  'node_modules/@codemirror/view': { version: '6.43.14' },
  'node_modules/crelt': { version: '1.0.7' },
} };
const installed = { '@codemirror/view': '6.43.14', crelt: '1.0.7' };
const inputs = ['web/codemirror/ample-language.js', 'spec/tokens.json', 'node_modules/@codemirror/view/dist/index.js', 'node_modules/crelt/index.js'];
const problemsOf = (over) => pinProblems({ lock, esbuildVersion: '0.28.2', inputs, installedVersion: (name) => installed[name], ...over });

test('the package of an input: scoped, plain, or the repository itself', () => {
  assert.equal(packageOf('node_modules/@codemirror/view/dist/index.js'), '@codemirror/view');
  assert.equal(packageOf('node_modules/crelt/index.js'), 'crelt');
  assert.equal(packageOf('node_modules\\crelt\\index.js'), 'crelt');
  assert.equal(packageOf('web/codemirror/ample-language.js'), null);
});

test('the build of the locked versions from the repository has no problem', () => {
  assert.deepEqual(problemsOf({}), []);
});

test('an esbuild of another version is refused', () => {
  assert.deepEqual(problemsOf({ esbuildVersion: '0.25.0' }), ['esbuild 0.25.0, package-lock.json has 0.28.2']);
});

test('a bundled package at another version than the lock is refused (an older or shared node_modules)', () => {
  assert.deepEqual(problemsOf({ installedVersion: (name) => (name === 'crelt' ? '1.0.6' : installed[name]) }), ['crelt 1.0.6, package-lock.json has 1.0.7']);
});

test('a bundled package that is not in the lock is refused', () => {
  assert.deepEqual(problemsOf({ inputs: [...inputs, 'node_modules/style-mod/src/style-mod.js'] }), ['style-mod is bundled but not in package-lock.json']);
});

test('an input from outside the repository is refused (nodePaths, a node_modules higher up)', () => {
  for (const outside of ['../scratch/node_modules/@codemirror/search/dist/index.js', '/tmp/x/node_modules/crelt/index.js', 'C:/x/node_modules/crelt/index.js']) {
    assert.deepEqual(problemsOf({ inputs: [...inputs, outside] }), [`${outside} is outside the repository`], outside);
  }
});

test('the options depend on nothing of the machine but the repository folder', () => {
  const a = buildOptions('/a'), b = buildOptions('/b');
  assert.equal(a.absWorkingDir, '/a');
  assert.deepEqual({ ...a, absWorkingDir: '' }, { ...b, absWorkingDir: '' });
  assert.deepEqual(a.entryPoints, ['web/codemirror/ample-language.js']);
  assert.equal(a.minify, true);
  assert.equal(a.write, false);
});

test('the first difference of two bundles, or -1 when they are the same bytes', () => {
  assert.equal(firstDifference(Buffer.from('abc'), Buffer.from('abc')), -1);
  assert.equal(firstDifference(Buffer.from('abc'), Buffer.from('abd')), 2);
  assert.equal(firstDifference(Buffer.from('abc'), Buffer.from('abcd')), 3);
});
