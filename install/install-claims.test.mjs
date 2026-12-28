// The installers say what they do with the rights they have: AMPLE is started as root or administrator by a system install (security finding 256, SC-54).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

for (const name of ['install.sh', 'install.ps1']) {
  test(`${name} does not claim that AMPLE is never run with raised rights`, () => {
    const text = readFileSync(new URL(`./${name}`, import.meta.url), 'utf8');
    assert.doesNotMatch(text, /never run (as root|elevated)|never runs AMPLE|itself is never run/i);
  });
}
