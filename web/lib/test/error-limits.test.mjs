// The browser reads declared error types with the same limits as NoteLang.cs (ErrorDeclarationTests).
import test from 'node:test';
import assert from 'node:assert/strict';
import { helperTableFrom } from '../note-pipeline.mjs';

const chain = (count) => Array.from({ length: count }, (_, i) => (i === count - 1 ? `error E${i} { Int f${i} }` : `error E${i} extends E${i + 1} { Int f${i} }`));
const messages = (decls) => helperTableFrom(decls.map((text, i) => ({ text, line: i * 20 }))).issues.map((i) => i.issue.message);

test('an error type has at most 32 parents', () => {
  assert.deepEqual(messages(chain(33)), []);
  assert.deepEqual(messages(chain(34)), ['"E0" has more than 32 parents']);
});

test('an error type has at most 256 fields with those of its parents', () => {
  const wide = `error Wide { ${Array.from({ length: 200 }, (_, i) => 'Int a' + i).join(', ')} }`;
  const child = (n) => `error Child extends Wide { ${Array.from({ length: n }, (_, i) => 'Int b' + i).join(', ')} }`;
  assert.deepEqual(messages([wide, child(56)]), []);
  assert.deepEqual(messages([wide, child(57)]), ['"Child" has more than 256 fields with those of its parents']);
});

test('a field twice in a parent is said at the parent only', () => {
  assert.equal(messages(['error Base { Int n }', 'error Twice extends Base { Int n }', 'error A extends Twice { Int m }', 'error B extends Twice { Int m }']).length, 1);
});
