import test from 'node:test';
import assert from 'node:assert/strict';
import { handMade } from './check-quotes.mjs';

const lines = (...l) => handMade(l.join('\n')).map((h) => h.line);
const linesIn = (file, ...l) => handMade(l.join('\n'), file).map((h) => h.line);

test('a flip at every quote is found, in C# and in the web', () => {
  assert.deepEqual(lines("char c = t[i];", "if (c == '\"') quoted = !quoted;"), [2]);
  assert.deepEqual(lines("if (t[k] === '\"') inString = !inString;"), [1]);
  assert.deepEqual(lines('if (c === "\\"") q = !q;'), [1]);
});

test('a look at the one character before the quote is found, also when the rule is asked nearby', () => {
  assert.deepEqual(lines("if (Quotes.Escape(t, ref k, s)) continue;", "if (t[k] == '\"' && t[k - 1] != '\\\\') s = !s;"), [2]);
});

test('a reader that asks the rule, or says why there is none, passes', () => {
  assert.deepEqual(lines("if (Quotes.Escape(t, ref i, quoted)) continue;", "if (c == '\"') quoted = !quoted;"), []);
  assert.deepEqual(lines("if (escapes(t, i, quoted)) i++;", "else if (c === '\"') quoted = !quoted;"), []);
  assert.deepEqual(lines("// quotes-ok: a sequence has no escape", "if (c == '\"') quoted = !quoted;"), []);
  assert.deepEqual(lines("// quotes-ok:", "if (c == '\"') quoted = !quoted;"), [2]);
});

test('the form with two branches is found: quoted = true in one branch, quoted = false in the other', () => {
  assert.deepEqual(lines("if (quoted) { if (c == '\"') quoted = false; continue; }", "if (c == '\"') quoted = true;"), [1, 2]);
  assert.deepEqual(lines("if (c === '\"') { inString = true; continue; }"), [1]);
  assert.deepEqual(lines("if (Quotes.Escape(t, ref i, quoted)) continue;", "if (quoted) { if (c == '\"') quoted = false; continue; }", "if (c == '\"') quoted = true;"), []);
  assert.deepEqual(lines("file = rest.Trim('\"'); inNotes = false;"), []);   // no test of a character against a quote
});

test('a search for the next quote is found in the readers of the language, not elsewhere', () => {
  assert.deepEqual(linesIn('src/Ample.Language/X.cs', "int end = text.IndexOf('\"', 1);"), [1]);
  assert.deepEqual(linesIn('web/lib/x.mjs', "const end = rest.indexOf('\"', 1);", "const last = rest.lastIndexOf('\"');"), [1, 2]);
  assert.deepEqual(linesIn('src/Ample.Server/X.cs', "int end = text.IndexOf('\"', 1);"), []);
  assert.deepEqual(linesIn('web/lib/x.mjs', "// quotes-ok: an SFZ line has no escape", "const end = rest.indexOf('\"', 1);"), []);
});

test('an ask in the function above is not the ask of this one', () => {
  const above = ["private static int A(string t)", "{", "    if (Quotes.Escape(t, ref i, q)) return 1;", "    return 0;", "}", ""];
  assert.deepEqual(lines(...above, "private static bool B(string t)", "{", "    if (c == '\"') q = !q;", "}"), [9]);
  assert.deepEqual(lines("function a(t) { return escapes(t, 0, true); }", "export function b(t) {", "  if (c === '\"') q = !q;", "}"), [3]);
  assert.deepEqual(lines("private static bool B(string t)", "{", "    if (Quotes.Escape(t, ref i, q)) continue;", "    if (c == '\"') q = !q;", "}"), []);
});
