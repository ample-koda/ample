// Tests for validate-spec.mjs: the real spec passes, and deliberate breakage is reported. Run: node --test ample/tools/validate-spec.test.mjs
import { test, after } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const ample = path.join(here, '..');
const run = root => spawnSync(process.execPath, [path.join(here, 'validate-spec.mjs')], { env: { ...process.env, AMPLE_ROOT: root }, encoding: 'utf8' });
// every copy is about 180 MB: they are removed when the file's tests end (they were left in the temp folder, one per test, every check-all run)
const made = [];
after(() => { for (const d of made) fs.rmSync(d, { recursive: true, force: true }); });
const copy = () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-spec-'));
  made.push(tmp);
  for (const d of ['spec', 'spec-tests', path.join('docs', 'language'), path.join('tests', 'Ample.Language.Tests')]) fs.cpSync(path.join(ample, d), path.join(tmp, d), { recursive: true });
  // the language docs link to plan pages that only the working repository has (the public tree has no such links): copy them where present, or every broken copy also
  // reports two dead links (the link check is tested by the real spec above)
  // and the file with the current `ample N`, which the spec version is compared with
  for (const f of [path.join('plan', 'README.md'), path.join('plan', '12-help-generator.md'), path.join('src', 'Ample.Language', 'AmpleVersions.cs')]) {
    if (fs.existsSync(path.join(ample, f))) fs.cpSync(path.join(ample, f), path.join(tmp, f));
  }
  return tmp;
};

test('the real spec validates', () => {
  const r = run(ample);
  assert.equal(r.status, 0, r.stderr);
});

test('a duplicate diagnostic code is reported', () => {
  const tmp = copy(); const f = path.join(tmp, 'spec', 'diagnostics.json');
  const j = JSON.parse(fs.readFileSync(f, 'utf8')); j.diagnostics.push({ ...j.diagnostics[0] }); fs.writeFileSync(f, JSON.stringify(j));
  const r = run(tmp); assert.notEqual(r.status, 0); assert.match(r.stderr, /duplicate code/);
});

test('a code without an invalid case or a wrong example is reported', () => {
  const tmp = copy(); const catalog = path.join(tmp, 'spec', 'diagnostics.json'), j = JSON.parse(fs.readFileSync(catalog, 'utf8'));
  j.diagnostics.find((d) => d.code === 'AMP2010').wrongExample = ''; fs.writeFileSync(catalog, JSON.stringify(j));
  fs.rmSync(path.join(tmp, 'spec-tests', 'invalid', 'AMP2010-cycle.expected-diagnostics.json'));
  fs.rmSync(path.join(tmp, 'spec-tests', 'invalid', 'AMP2010-cycle.amplet'));
  // another invalid case may expect AMP2010 too (AMP2017-tangled-note-graph does): take the code out of every expected file, so nothing covers it
  const invalid = path.join(tmp, 'spec-tests', 'invalid');
  for (const f of fs.readdirSync(invalid).filter((x) => x.endsWith('.expected-diagnostics.json'))) {
    const expected = JSON.parse(fs.readFileSync(path.join(invalid, f), 'utf8'));
    const kept = expected.filter((d) => d.code !== 'AMP2010');
    if (kept.length !== expected.length) fs.writeFileSync(path.join(invalid, f), JSON.stringify(kept));
  }
  const r = run(tmp); assert.notEqual(r.status, 0); assert.match(r.stderr, /AMP2010/);
});

test('grammar and prose that differ are reported', () => {
  const tmp = copy(); fs.appendFileSync(path.join(tmp, 'spec', 'grammar.ebnf'), 'extra = "x" ;\n');
  const r = run(tmp); assert.notEqual(r.status, 0); assert.match(r.stderr, /differs from spec\/grammar.ebnf/);
});

test('a page that names another spec version than spec/version.json is reported', () => {
  const tmp = copy(); fs.appendFileSync(path.join(tmp, 'docs', 'language', '01-overview.md'), '\nThis is spec version 0.1.\n');
  const r = run(tmp); assert.notEqual(r.status, 0); assert.match(r.stderr, /says spec version 0\.1, but spec\/version\.json says/);
});

test('a dead link in the prose is reported', () => {
  const tmp = copy(); fs.appendFileSync(path.join(tmp, 'docs', 'language', '01-overview.md'), '\n[x](nope.md)\n');
  const r = run(tmp); assert.notEqual(r.status, 0); assert.match(r.stderr, /dead link nope.md/);
});

test('an unknown port type in a template is reported', () => {
  const tmp = copy(); const f = path.join(tmp, 'spec', 'types.json');
  const j = JSON.parse(fs.readFileSync(f, 'utf8')); j.types = j.types.filter(t => t.id !== 'midi'); fs.writeFileSync(f, JSON.stringify(j));
  const r = run(tmp); assert.notEqual(r.status, 0); assert.match(r.stderr, /unknown port type midi/);
});
