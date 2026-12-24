// The modules a Remix project may hold and what one may weigh: the same rules as LitePolicy (LiteTests.Every_module_extension_goes_into_a_project).
import test from 'node:test';
import assert from 'node:assert/strict';
import { DEFAULT_LIMITS, MODULE_EXTENSIONS, checkFile, isModule, isTracker, sizeCap } from '../../remix/lite-paths.mjs';

const names = ['.mod', '.nst', '.m15', '.stk', '.wow', '.s3m', '.xm', '.it', '.mptm'];

test('every name of a module goes into a project, up to the module limit', () => {
  assert.deepEqual([...MODULE_EXTENSIONS].sort(), [...names].sort());
  for (const name of names) {
    const path = `modules/song${name}`;
    assert.ok(isModule(path) && isTracker(path), name);
    checkFile(path, DEFAULT_LIMITS.maxModuleBytes);
    checkFile(path.toUpperCase(), 10);
    assert.throws(() => checkFile(path, DEFAULT_LIMITS.maxModuleBytes + 1), /the most for this kind of file is 8192 KB/);
  }
});

test('the module limit of the server goes before the one of the page', () => {
  assert.equal(sizeCap('a.wow', { ...DEFAULT_LIMITS, maxModuleBytes: 1000 }), 1000);
  assert.throws(() => checkFile('a.wow', 1001, { ...DEFAULT_LIMITS, maxModuleBytes: 1000 }));
  assert.equal(sizeCap('a.wav'), DEFAULT_LIMITS.maxAudioBytes);
});
