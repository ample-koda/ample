import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { nextVersion } from '../next-version.mjs';

const { cases } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/nectar/next-version.json', import.meta.url), 'utf8'));
for (const c of cases) test(`the version after ${c.name} beside [${c.taken}] is ${c.next}`, () => assert.equal(nextVersion(c.name, c.taken), c.next));
