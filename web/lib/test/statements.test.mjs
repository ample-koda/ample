import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { splitStatements, textAfter } from '../statements.mjs';

// The shared corpus of the statements; tests/Ample.Language.Tests/StatementsTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/statements/cases.json', import.meta.url), 'utf8'));

test('every line of the corpus splits into the same statements', () => {
  for (const c of corpus.cases) {
    const prose = c.prose ? (name) => c.prose.includes(name) : null;
    assert.deepEqual(splitStatements(c.line, c.version, prose).map((s) => [s.text, s.column]), c.statements, c.id);
  }
});

test('text after a closing brace is found, a comment or a ; is not text', () => {
  assert.equal(textAfter('  }  gain -3 dB', 3), 5);
  assert.equal(textAfter('  }  # gain -3 dB', 3), -1);
  assert.equal(textAfter('  } ;', 3), -1);
  assert.equal(textAfter('  }', 3), -1);
});
