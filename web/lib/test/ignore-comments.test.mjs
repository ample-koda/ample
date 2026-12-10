import test from 'node:test';
import assert from 'node:assert/strict';
import { withoutSilenced, checkScopes, fileStrict } from '../ignore-comments.mjs';

const diag = (line, code, severity = 3) => ({ range: { start: { line, character: 0 }, end: { line, character: 1 } }, severity, code, message: 'x' });

test('a comment at the end of a line silences the warning or note with that code on that line only', () => {
  const text = 'a   # ample-ignore AMP2086\nb\n';
  const left = withoutSilenced([diag(0, 'AMP2086'), diag(0, 'AMP2089', 2), diag(1, 'AMP2086')], text);
  assert.deepEqual(left.map((d) => d.code + d.range.start.line), ['AMP20890', 'AMP20861']);
});

test('a comment line above silences the next line (a block header cannot end with a comment), several codes can be named', () => {
  const text = '# ample-ignore AMP2086, amp2089\nheader\nnext\n';
  const left = withoutSilenced([diag(1, 'AMP2086'), diag(1, 'AMP2089', 2), diag(2, 'AMP2086')], text);
  assert.deepEqual(left.map((d) => d.range.start.line), [2]);
});

test('an error is never silenced, and a # inside a string or a word is not a comment', () => {
  const text = 'x   # ample-ignore AMP2082\nname="a # ample-ignore AMP2086"\nword#ample-ignore AMP2086\n';
  const left = withoutSilenced([diag(0, 'AMP2082', 1), diag(1, 'AMP2086'), diag(2, 'AMP2086')], text);
  assert.equal(left.length, 3);
});

test('#ample-check directives switch warnings and notes off by line, next line and range; enable ends the range; errors stay', () => {
  const text = 'a  #ample-check: disable-line AMP2086\n# ample-check: disable-next-line AMP2089 -- why\nb\n#ample-check: disable AMP2021, AMP2086\nc\n#ample-check: enable AMP2021\nd\n';
  const all = [diag(0, 'AMP2086'), diag(0, 'AMP2089', 2), diag(2, 'AMP2089', 2), diag(4, 'AMP2021', 2), diag(4, 'AMP2021', 1), diag(6, 'AMP2021', 2), diag(6, 'AMP2086')];
  const left = withoutSilenced(all, text);
  assert.deepEqual(left.map((d) => d.code + '@' + d.range.start.line + ':' + d.severity), ['AMP2089@0:2', 'AMP2021@4:1', 'AMP2021@6:2']);
});

test('an unknown verb, a directive in a string and a directive without a code switch nothing off', () => {
  assert.deepEqual(checkScopes(['#ample-check: disabel AMP2021', 'x "#ample-check: disable AMP2021"', '#ample-check: disable']), []);
});

test('disable-next-line skips blank lines and comment lines to the next line of code', () => {
  const text = '#ample-check: disable-next-line AMP2021\n\n# why\ngain 54 dB\nnext\n';
  const left = withoutSilenced([diag(3, 'AMP2021', 2), diag(4, 'AMP2021', 2)], text);
  assert.deepEqual(left.map((d) => d.range.start.line), [4]);
});

test("the song's own strict makes the warnings that are left errors; notes stay notes", () => {
  const all = [diag(1, 'AMP2021', 2), diag(1, 'AMP2084', 3)];
  const strict = withoutSilenced(all, 'composition "x" { ample 2  strict on  tempo 120  master-seed 1 }\nx\n');
  assert.deepEqual(strict.map((d) => d.severity), [1, 3]);
  assert.deepEqual(withoutSilenced(all, 'composition "x" { ample 2  strict off  tempo 120  master-seed 1 }\nx\n').map((d) => d.severity), [2, 3]);
  assert.deepEqual(withoutSilenced(all, 'strict on\nx\n').map((d) => d.severity), [1, 3]);   // a component or module file
  assert.equal(fileStrict(['composition "strict on" { ample 2  tempo 120  master-seed 1 }']), null);   // a name is no setting
});

test('an empty, cut or refused check directive never throws and switches nothing off', () => {
  const spellings = ['#ample-check:', '#ample-check: ', '#ample-check: --', '#ample-check: -- why', '#ample-check:disable', '#ample-check: disable',
    '#ample-check: disable --', '#ample-check: disable --AMP2021', '#ample-check: disable ,,,', '#ample-check: disable AMP9999 -- why',
    '#ample-check: disable nope', '#ample-check: disable-next-line AMP2021', '#ample-check: enable', '#ample-check: enable AMP2021', '#  ample-check: disable'];
  for (const directive of spellings) {
    for (const strict of ['', 'strict on  ']) {
      const head = `composition "x" { ample 2  ${strict}tempo 120 }\n`;
      for (const text of [head + directive, head + directive + '\n', (head + directive + '\nvolume a {\n  gain 54 dB\n}\n').replace(/\n/g, '\r\n')]) {
        assert.doesNotThrow(() => checkScopes(text.replace(/\r\n/g, '\n').split('\n')), directive);
        const left = withoutSilenced([diag(1, 'AMP2021', 2)], text);
        assert.equal(left.length, 1, directive);
      }
    }
  }
});
