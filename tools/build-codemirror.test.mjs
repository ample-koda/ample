// The pins of the CodeMirror bundle build (#2799): an esbuild or a bundled package at another version than package-lock.json, or an input from
// outside the repository, is refused before a bundle is written or compared. These cases need no esbuild; the build itself runs in
// `node tools/build-codemirror.mjs --check` (check-all, where node_modules is installed).
import test from 'node:test';
import assert from 'node:assert/strict';
import { buildOptions, bundleMessage, firstDifference, OUTPUT, packageOf, packagesMessage, pinProblems, sourcesAfterBundle } from './build-codemirror.mjs';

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

test('the sources that changed after the bundle: asked of git from the commit of the bundle, packages and files outside the repository left out', () => {
  const asked = [];
  const git = (args) => { asked.push(args); return args[0] === 'log' ? 'abc123\n' : 'web/codemirror/ample-lexer.mjs\n'; };
  const all = ['web/codemirror/ample-lexer.mjs', 'web\\lib\\quotes.mjs', 'node_modules/crelt/index.js', '../other/node_modules/crelt/index.js', 'C:/x/y.js', '/tmp/x.js'];
  assert.deepEqual(sourcesAfterBundle(all, git), ['web/codemirror/ample-lexer.mjs']);
  assert.deepEqual(asked, [['log', '-1', '--format=%H', '--', OUTPUT], ['diff', '--name-only', 'abc123', '--', 'web/codemirror/ample-lexer.mjs', 'web/lib/quotes.mjs']]);
  assert.equal(sourcesAfterBundle(all, () => { throw new Error('no git'); }), null);
  assert.equal(sourcesAfterBundle(all, () => ''), null);
});

test('an old bundle is never called a thing of this machine, and other packages do not hide an old bundle', () => {
  const old = bundleMessage(['web/codemirror/ample-lexer.mjs'], 4, 371078, 371132);
  assert.match(old, /THE BUNDLE IS OLD/);
  assert.match(old, /it is not this machine/);
  assert.match(old, /web\/codemirror\/ample-lexer\.mjs/);
  assert.match(bundleMessage([], 4, 1, 2), /package-lock\.json/);

  const both = packagesMessage(['crelt 1.0.6, package-lock.json has 1.0.7'], ['web/codemirror/ample-lexer.mjs']);
  assert.match(both, /THE PACKAGES of this machine/);
  assert.match(both, /Not only the packages[\s\S]*web\/codemirror\/ample-lexer\.mjs/);
  assert.match(packagesMessage(['x'], []), /No source changed after the bundle was built/);
  assert.match(packagesMessage(['x'], null), /not known here/);
});
